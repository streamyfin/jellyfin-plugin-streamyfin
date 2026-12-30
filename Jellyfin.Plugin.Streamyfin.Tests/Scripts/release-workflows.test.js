// The two workflows that publish: release.yml cuts a stable release from main, and
// prerelease.yml puts a build of develop on the unstable channel. Neither runs on a
// pull request, so the first run of a broken one is a publication. A step that fails
// there fails after a public tag, a commit on main and a release already exist.

import { describe, expect, test } from "bun:test";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { evaluate, unwrap } from "./expressions";

const workflows = ["release.yml", "prerelease.yml"];

const read = (name) => Bun.YAML.parse(readFileSync(resolve(".github/workflows", name), "utf8"));
const jobsOf = (name) => read(name).jobs;
const publishingOf = (name) => Object.values(jobsOf(name)).find((job) => job.steps.some((step) => step.name === "Tag and release"));

// The jobs that may sign, or store a signature. One that states no permissions has the
// workflow's, and "write-all" is every one of them.
const jobsThatSign = ({ permissions, jobs }) =>
    Object.entries(jobs)
        .filter(([, job]) => {
            const held = job.permissions ?? permissions ?? {};
            return held === "write-all" || held["id-token"] === "write" || held.attestations === "write";
        })
        .map(([id]) => id);

// The Makefile reads VERSION from the environment and computes one from the commits
// since the last tag when there is none. Once somebody types a version into the
// dispatch form, that computed number is a different one, so a job that leaves make
// to compute it names and stamps its zips with a version nobody released.
const settledVersion = "${{ needs.version.outputs.version }}";

// A VERSION set inside the command wins over the job's: on make's command line, as a
// prefix to the command, or exported first.
const versionAssigned = /(^|[\s;&|(])(export\s+)?VERSION=/m;

const makeStepsWithoutTheVersion = (jobs) => {
    const missing = [];
    for (const [id, job] of Object.entries(jobs)) {
        if (id === "version") continue;
        const needs = [job.needs ?? []].flat();
        for (const step of job.steps ?? []) {
            const run = step.run ?? "";
            if (!/\bmake\b/.test(run)) continue;
            const env = { ...(job.env ?? {}), ...(step.env ?? {}) };
            // Without the dependency the expression reads as an empty string.
            const settled = env.VERSION === settledVersion && needs.includes("version");
            if (!settled || versionAssigned.test(run)) missing.push(`${id}: ${step.name ?? run}`);
        }
    }
    return missing;
};

// The paths a `git commit` names after its options. Git refuses the whole commit when
// one of them is unknown to it, so a file that is only on disk does not count. A
// variable cannot be checked here, so those are left out.
const committedPaths = (run) => {
    const paths = [];
    for (const line of run.split("\n")) {
        const command = line.trim().match(/^git commit\b(.*)$/);
        if (!command) continue;
        const words = command[1].match(/"[^"]*"|'[^']*'|\S+/g) ?? [];
        for (let i = 0; i < words.length; i++) {
            if (["-m", "--message", "-F", "--file", "-C", "-c"].includes(words[i])) {
                i++;
                continue;
            }
            if (words[i].startsWith("-") || words[i].includes("$")) continue;
            paths.push(words[i]);
        }
    }
    return paths;
};

const knownToGit = (path) =>
    Bun.spawnSync(["git", "ls-files", "--error-unmatch", "--", path], { stdout: "ignore", stderr: "ignore" })
        .exitCode === 0;

// The version has to be computed in an assignment of its own. In any other position, an
// argument to echo for one, the step's shell ignores the script's exit code, so a version
// it refuses comes out empty from a step that succeeded.
const versionComputedInPassing = (run) =>
    run
        .split("\n")
        .filter((line) => line.includes("next-version.js"))
        .filter((line) => !/^\s*[A-Za-z_]\w*=\$\(node scripts\/next-version\.js\)\s*$/.test(line));

describe.each(workflows)("%s", (name) => {
    const jobs = jobsOf(name);
    const steps = Object.values(jobs).flatMap((job) => job.steps ?? []);

    test("every step that runs make gets the version the version job settled", () => {
        expect(makeStepsWithoutTheVersion(jobs)).toEqual([]);
    });

    test("every file a step commits by name is known to git", () => {
        const unknown = steps
            .flatMap((step) => committedPaths(step.run ?? ""))
            .filter((path) => !knownToGit(path));

        expect(unknown).toEqual([]);
    });

    test("a version the script refuses fails the step that computes it", () => {
        expect(steps.flatMap((step) => versionComputedInPassing(step.run ?? ""))).toEqual([]);
    });

    // Whoever can sign can say anything was built here, so the job that can does nothing else:
    // no checkout, no command, and no other job may.
    test("only the attest job can sign, and it runs nothing of the repository", () => {
        expect(jobsThatSign(Bun.YAML.parse(readFileSync(resolve(".github/workflows", name), "utf8")))).toEqual(["attest"]);
        expect(jobs.attest.permissions).toEqual({ "id-token": "write", attestations: "write" });
        expect(jobs.attest.steps.map((step) => step.uses?.split("@")[0])).toEqual(["actions/download-artifact", "actions/attest"]);
        expect(jobs.attest.steps[1].with["subject-path"]).toBe("dist/*.zip");
    });

    test("the zips are checked against their attestation before anything is public", () => {
        const publishing = publishingOf(name);
        const names = publishing.steps.map((step) => step.name ?? step.uses.split("@")[0]);
        const check = names.indexOf("Check what the zips are signed for");

        expect(publishing.needs).toContain("attest");
        expect(check).toBeGreaterThan(names.indexOf("actions/download-artifact"));
        expect(check).toBeLessThan(names.indexOf("Tag and release"));
    });
});

// The trial decides whether anything is published. GitHub skips a job that waits for a failed one
// unless its condition says otherwise, so that condition is tried here on every case.
describe.each(workflows)("%s, the trial", (name) => {
    const { on, jobs } = read(name);
    const publishing = publishingOf(name);
    const published = (needs, ticked, cancelled = false) => Boolean(evaluate(
        unwrap(publishing.if),
        { needs: Object.fromEntries(Object.entries(needs).map(([id, result]) => [id, { result }])), inputs: { publish_anyway: ticked } },
        { "cancelled()": cancelled },
    ));

    test.each([
        ["everything succeeded", { build: "success", attest: "success", trial: "success" }, false, true],
        ["the trial failed", { build: "success", attest: "success", trial: "failure" }, false, false],
        ["the trial failed and the box is ticked", { build: "success", attest: "success", trial: "failure" }, true, true],
        ["the trial ran out of time", { build: "success", attest: "success", trial: "cancelled" }, false, false],
        ["the build failed and the box is ticked", { build: "failure", attest: "skipped", trial: "skipped" }, true, false],
        ["the signature failed and the box is ticked", { build: "success", attest: "failure", trial: "success" }, true, false],
    ])("when %s: %j, box %j, published %j", (_, needs, ticked, expected) => {
        expect(published(needs, ticked)).toBe(expected);
    });

    test("a cancelled run publishes nothing, box ticked or not", () => {
        const needs = { build: "success", attest: "success", trial: "success" };

        expect(published(needs, false, true)).toBe(false);
        expect(published(needs, true, true)).toBe(false);
    });

    test("publishing waits for it, and the box is off unless somebody ticks it", () => {
        expect(publishing.needs).toEqual(["version", "build", "attest", "trial"]);
        expect(on.workflow_dispatch.inputs.publish_anyway).toMatchObject({ required: false, default: false, type: "boolean" });
    });

    test("holds no write and no secret, and keeps no token", () => {
        expect(jobs.trial.permissions).toEqual({ contents: "read" });
        expect(JSON.stringify(jobs.trial)).not.toContain("secrets.");
        expect(JSON.stringify(jobs.trial)).not.toContain("github.token");
        expect(jobs.trial.steps[0].with["persist-credentials"]).toBe(false);
    });

    test("tries the zips that will be published, with the script of the commit they were built from", () => {
        expect(jobs.trial.needs).toEqual(["version", "build"]);
        expect(jobs.trial.env).toEqual({ VERSION: settledVersion });
        expect(jobs.trial.steps[0].with.ref).toBe(jobs.build.steps[0].with.ref);
        expect(jobs.trial.steps.find((step) => step.uses?.startsWith("actions/download-artifact@")).with).toEqual({ path: "dist", "merge-multiple": true });
        expect(jobs.trial.steps.find((step) => step.name === "Try them").run).toBe('node scripts/trial all --zips dist --version "$VERSION" --logs trial-logs');
        expect(jobs.trial.steps.some((step) => step["continue-on-error"]) || jobs.trial["continue-on-error"]).toBeFalsy();
    });

    test("a publication the box let through says so first", () => {
        const [first] = publishing.steps;

        expect(first.name).toBe("Say when the trial was overruled");
        expect(first.if).toBe("${{ needs.trial.result != 'success' }}");
        expect(first.run).toContain("::warning::");
        expect(first.run).toContain("GITHUB_STEP_SUMMARY");
    });
});

// Run for real with a stand-in for gh: one zip that does not check out stops the job, and so
// does finding none, whichever comes first.
describe.each(workflows)("%s, the check of the attestations", (name) => {
    const { run } = Object.values(jobsOf(name)).flatMap((job) => job.steps).find((step) => step.name === "Check what the zips are signed for") ?? {};

    const check = (zips, refused = "", branch = "main") => {
        const root = mkdtempSync(join(tmpdir(), "attest-"));
        try {
            mkdirSync(join(root, "bin"));
            mkdirSync(join(root, "dist"));
            for (const zip of zips) writeFileSync(join(root, "dist", zip), zip);
            writeFileSync(
                join(root, "bin/gh"),
                `#!/bin/bash\necho "$*" >> "${root}/asked"\n[ -f "$3" ] && [ "$3" != "dist/${refused}" ]\n`,
                { mode: 0o755 },
            );
            const { exitCode } = Bun.spawnSync(["bash", "-e", "-c", run], {
                cwd: root,
                env: {
                    PATH: `${join(root, "bin")}:/usr/bin:/bin`,
                    GITHUB_REPOSITORY: "o/r",
                    GITHUB_SHA: "abc",
                    GITHUB_WORKFLOW_REF: `o/r/.github/workflows/${name}@refs/heads/${branch}`,
                },
            });
            return { exitCode, asked: readFileSync(join(root, "asked"), "utf8").trim().split("\n") };
        } finally {
            rmSync(root, { recursive: true, force: true });
        }
    };

    test("asks for each zip whether this workflow built it from this commit", () => {
        const wanted = (zip) =>
            `attestation verify dist/${zip} --repo o/r --signer-workflow o/r/.github/workflows/${name} --source-digest abc`;

        expect(check(["a.zip", "b.zip"])).toEqual({ exitCode: 0, asked: [wanted("a.zip"), wanted("b.zip")] });
    });

    test("asks for the workflow alone, also from a branch with an @ in its name", () => {
        expect(check(["a.zip"], "", "fix/a@b")).toEqual(check(["a.zip"]));
    });

    test("stops on the first zip that does not check out, and on none at all", () => {
        expect(check(["a.zip", "b.zip"], "a.zip").exitCode).not.toBe(0);
        expect(check(["a.zip", "b.zip"], "b.zip").exitCode).not.toBe(0);
        expect(check([]).exitCode).not.toBe(0);
    });
});

// Both push to main, so they wait for each other in one group; a group cancels the run
// waiting in it when another is dispatched, unless told to queue, and a waiting release
// cancelled that way would have to be dispatched again by hand.
test("the two workflows wait for each other, and a waiting run is never cancelled", () => {
    const concurrencyOf = (name) => Bun.YAML.parse(readFileSync(resolve(".github/workflows", name), "utf8")).concurrency;

    expect(workflows.map(concurrencyOf)).toEqual(
        workflows.map(() => ({ group: "publish-to-main", "cancel-in-progress": false, queue: "max" })),
    );
});

describe("the checks themselves", () => {
    const build = (step, job = {}) => ({ version: { steps: [] }, build: { needs: "version", ...job, steps: [step] } });

    test("a job that may sign through the workflow's own permissions is caught", () => {
        const own = { permissions: { contents: "read" } };

        expect(jobsThatSign({ permissions: { "id-token": "write" }, jobs: { build: {}, publish: own } })).toEqual(["build"]);
        expect(jobsThatSign({ permissions: "write-all", jobs: { build: {}, publish: own } })).toEqual(["build"]);
        expect(jobsThatSign({ jobs: { build: { permissions: { attestations: "write" } }, publish: {} } })).toEqual(["build"]);
    });

    test("a job that leaves the version to make is caught", () => {
        expect(makeStepsWithoutTheVersion(build({ name: "Build", run: "make build" }))).toEqual(["build: Build"]);
    });

    test("the version can come from the job or from the step", () => {
        const fromJob = build({ run: "make update-manifest" }, { env: { VERSION: settledVersion } });
        const fromStep = build({ env: { VERSION: settledVersion }, run: "make zip" });

        expect(makeStepsWithoutTheVersion(fromJob)).toEqual([]);
        expect(makeStepsWithoutTheVersion(fromStep)).toEqual([]);
    });

    test("a job that does not wait for the version job is caught", () => {
        const jobs = build({ name: "Zip", env: { VERSION: settledVersion }, run: "make zip" }, { needs: ["other"] });

        expect(makeStepsWithoutTheVersion(jobs)).toEqual(["build: Zip"]);
    });

    test("a version set inside the command is caught", () => {
        for (const run of ["make zip VERSION=1.0.0.0", "VERSION=1.0.0.0 make zip", "export VERSION=1.0.0.0\nmake zip"]) {
            const jobs = build({ name: "Zip", env: { VERSION: settledVersion }, run });

            expect(makeStepsWithoutTheVersion(jobs)).toEqual(["build: Zip"]);
        }
    });

    test("only the paths of a commit are read, not its message or its options", () => {
        const run = 'git add x\ngit commit -m "new release: ${VERSION} manifests" manifest.json old.json\ngit push';

        expect(committedPaths(run)).toEqual(["manifest.json", "old.json"]);
    });

    test("a file on disk that git does not track is not taken for a known one", () => {
        expect(knownToGit("Makefile")).toBe(true);
        expect(knownToGit("node_modules")).toBe(false);
    });

    test("a version computed inside echo's argument is caught, an assignment is not", () => {
        expect(versionComputedInPassing('echo "version=$(node scripts/next-version.js)" >> "$GITHUB_OUTPUT"')).toHaveLength(1);
        expect(versionComputedInPassing('version=$(node scripts/next-version.js)\necho "version=$version"')).toEqual([]);
    });
});
