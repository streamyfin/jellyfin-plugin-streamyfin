// The two publishing steps of release.yml, run for real against a throwaway origin: a
// first attempt that stops part way, then the second attempt GitHub offers as "Re-run
// failed jobs". The tag, the commit on main and the release are public the moment they
// exist, so the second attempt has to finish what the first one started rather than
// stop on it, and nothing else may pass for that attempt. git is real; make and gh are
// stand-ins that record what they are asked, gh's in release-bench.js. What finishing a release
// does in each case is tested once, in publish-release.test.js.

import { afterAll, describe, expect, setDefaultTimeout, test } from "bun:test";
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { bench, changes, cleanUp, git, leave, onOrigin, releasesOf, sh, tell, untell, zipsOf } from "./release-bench.js";

const steps = Bun.YAML.parse(readFileSync(resolve(".github/workflows/release.yml"), "utf8")).jobs.release.steps;
const scriptOf = (name) => steps.find((step) => step.name === name).run;
const TAG_STEP = "Tag and release";
const MANIFEST_STEP = "Add both builds to the manifest";

const VERSION = "0.70.0.0";
const RUN = "101";

// The two make targets the steps run. update-manifest checks the zip against the one the
// release serves, as validate-and-update-manifest.js does by downloading it, reads each
// build's targetAbi from the tree it runs in, as the Makefile does from
// Directory.Build.props, stamps the time, and keeps one entry per version and line, the
// way place() does.
const MAKE = `#!/usr/bin/env bash
set -eu
case "$1" in
  update-version)
    printf '<AssemblyVersion>%s</AssemblyVersion>\\n' "$VERSION" > Jellyfin.Plugin.Streamyfin/Jellyfin.Plugin.Streamyfin.csproj ;;
  update-manifest)
    if [ -f "$STATE/fail-manifest" ]; then echo "Error verifying checksum for URL" >&2; exit 1; fi
    target="\${2#JELLYFIN_TARGET=}"
    zip="streamyfin-$VERSION-$target.zip"
    # What the download URL serves: the published release of the tag, drafts serve nothing.
    served=""
    for r in "$STATE"/releases/*; do
      [ -d "$r" ] && [ "$(cat "$r/tag")" = "$VERSION" ] && [ ! -f "$r/draft" ] && served="$r/assets/$zip"
    done
    if [ ! -f "$served" ] || [ "$(shasum "dist/$zip" | cut -d' ' -f1)" != "$(shasum "$served" | cut -d' ' -f1)" ]; then
      echo "Checksum mismatch for URL: $zip" >&2; exit 1
    fi
    node -e '
      const fs = require("fs");
      const [target, targetAbi] = process.argv.slice(1);
      const entry = { version: process.env.VERSION, target, targetAbi, timestamp: new Date().toISOString() };
      const kept = JSON.parse(fs.readFileSync("manifest.json", "utf8"))
        .filter((e) => !(e.version === entry.version && e.target === entry.target));
      fs.writeFileSync("manifest.json", JSON.stringify([...kept, entry]) + "\\n");
    ' "$target" "$(cat "abi/$target")" ;;
  *) echo "unexpected: make $*" >&2; exit 2 ;;
esac
`;

afterAll(cleanUp);
// Each test starts dozens of processes, which a busy machine makes slower than bun's five seconds.
setDefaultTimeout(30_000);

// An origin whose main carries the commit the release is dispatched on.
const sandbox = () => {
    const box = { ...bench("release-resume", { make: MAKE }), attempts: 0 };
    const { root } = box;

    git(root, "init", "-q", "--bare", "-b", "main", box.origin);
    box.seed = join(root, "seed");
    git(root, "init", "-q", "-b", "main", box.seed);
    mkdirSync(join(box.seed, "Jellyfin.Plugin.Streamyfin"));
    mkdirSync(join(box.seed, "abi"));
    writeFileSync(join(box.seed, "Jellyfin.Plugin.Streamyfin/Jellyfin.Plugin.Streamyfin.csproj"), "<AssemblyVersion>0.68.1.0</AssemblyVersion>\n");
    writeFileSync(join(box.seed, "abi/jf11"), "10.11.9.0");
    writeFileSync(join(box.seed, "abi/jf12"), "12.0.0.0");
    writeFileSync(join(box.seed, "manifest.json"), "[]\n");
    mkdirSync(join(box.seed, "scripts"));
    copyFileSync(resolve("scripts/publish-release.sh"), join(box.seed, "scripts/publish-release.sh"));
    writeFileSync(join(box.seed, ".gitignore"), "dist/\n");
    git(box.seed, "add", "-A");
    git(box.seed, "commit", "-q", "-m", "chore: what the release is dispatched on");
    git(box.seed, "remote", "add", "origin", box.origin);
    git(box.seed, "push", "-q", "origin", "main");
    box.dispatched = git(box.seed, "rev-parse", "HEAD");
    return box;
};

// A commit that reaches main from somewhere else, during the build or between attempts.
const landOnMain = (box, file, content, subject) => {
    git(box.seed, "pull", "-q", "--ff-only", "origin", "main");
    writeFileSync(join(box.seed, file), content);
    git(box.seed, "add", file);
    git(box.seed, "commit", "-q", "-m", subject);
    git(box.seed, "push", "-q", "origin", "main");
};

// What a runner starts each attempt with. actions/checkout fetches every branch and tag,
// then pins refs/remotes/origin/main to the commit the run was dispatched on and checks
// main out there, so on a rerun origin/main is stale until a step fetches it.
// The zips are the build jobs' artifacts: "Re-run failed jobs" hands the same ones back,
// "Re-run all jobs" builds them again, same size, other bytes.
const attempt = (box, { rebuilt = false } = {}) => {
    const dir = join(box.root, `attempt-${++box.attempts}`);
    git(box.root, "init", "-q", dir);
    git(dir, "remote", "add", "origin", box.origin);
    git(dir, "fetch", "-q", "origin", "+refs/heads/*:refs/remotes/origin/*", "+refs/tags/*:refs/tags/*");
    git(dir, "update-ref", "refs/remotes/origin/main", box.dispatched);
    git(dir, "checkout", "-q", "-B", "main", box.dispatched);
    mkdirSync(join(dir, "dist"));
    if (rebuilt) box.builds = (box.builds ?? 1) + 1;
    for (const target of ["jf11", "jf12"]) {
        writeFileSync(join(dir, "dist", `streamyfin-${VERSION}-${target}.zip`), `${target} built by run ${box.run ?? RUN}, build ${box.builds ?? 1}`);
    }
    return dir;
};

// A step the way the runner runs one when the workflow names no shell: bash -e.
const run = (box, dir, step, runId = RUN) =>
    sh(dir, ["bash", "--noprofile", "--norc", "-e", "-c", scriptOf(step)], {
        ...box.env,
        VERSION,
        GITHUB_SHA: box.dispatched,
        GITHUB_RUN_ID: runId,
    });

const releaseCommits = (box) =>
    git(box.root, "--git-dir", box.origin, "log", "--format=%s", "main").split("\n").filter((s) => s === `new release: ${VERSION}`);
const manifestOnMain = (box) =>
    JSON.parse(git(box.root, "--git-dir", box.origin, "show", "main:manifest.json")).map(({ target, targetAbi }) => ({ target, targetAbi }));
// The one release of the version, its zips by name.
const published = (box) => {
    const [release, ...others] = releasesOf(box, VERSION);
    expect(others).toEqual([]);
    return { draft: release.draft, assets: Object.keys(release.assets) };
};
// A draft a maintainer made by hand for the version, with the notes they are writing.
const NOTES = "Notes a maintainer is still writing";
const prepared = { author: "a-maintainer", draft: true, notes: NOTES };
const prepareDraft = (box) => leave(box, { tag: VERSION, ...prepared });
const untouched = { ...prepared, prerelease: false, assets: {} };
const BOTH = zipsOf(VERSION);
const ENTRIES = [
    { target: "jf11", targetAbi: "10.11.9.0" },
    { target: "jf12", targetAbi: "12.0.0.0" },
];

describe("publishing a release", () => {
    test("one attempt tags a commit naming its run, publishes the release and writes both entries", () => {
        const box = sandbox();
        const dir = attempt(box);

        expect(run(box, dir, TAG_STEP).code).toBe(0);
        expect(run(box, dir, MANIFEST_STEP).code).toBe(0);

        const tagged = onOrigin(box, `refs/tags/${VERSION}`);
        expect(git(box.root, "--git-dir", box.origin, "rev-parse", `${tagged}^`)).toBe(box.dispatched);
        expect(git(box.root, "--git-dir", box.origin, "log", "-1", "--format=%B", tagged)).toBe(`new release: ${VERSION}\n\nRelease-Run: ${RUN}`);
        expect(changes(box)).toEqual([`create ${VERSION}`]);
        expect(published(box)).toEqual({ draft: false, assets: BOTH });
        expect(manifestOnMain(box)).toEqual(ENTRIES);
    });
});

describe("a rerun of the same run", () => {
    test("creates the release a first attempt could not create, without a second release commit", () => {
        const box = sandbox();
        tell(box, "fail-create");
        expect(run(box, attempt(box), TAG_STEP).code).not.toBe(0);
        expect(onOrigin(box, `refs/tags/${VERSION}`)).not.toBeNull();

        untell(box, "fail-create");
        const second = attempt(box);
        const tag = run(box, second, TAG_STEP);
        expect(tag.code).toBe(0);
        expect(tag.output).toContain("was tagged by an earlier attempt of this run");
        expect(run(box, second, MANIFEST_STEP).code).toBe(0);

        expect(releaseCommits(box)).toHaveLength(1);
        expect(published(box)).toEqual({ draft: false, assets: BOTH });
        expect(manifestOnMain(box)).toEqual(ENTRIES);
    });

    test("creates the release again after an upload failed and gh cleaned its draft up", () => {
        const box = sandbox();
        tell(box, "fail-upload");
        expect(run(box, attempt(box), TAG_STEP).code).not.toBe(0);
        expect(releasesOf(box, VERSION)).toEqual([]);

        untell(box, "fail-upload");
        const second = attempt(box);
        expect(run(box, second, TAG_STEP).code).toBe(0);
        expect(run(box, second, MANIFEST_STEP).code).toBe(0);

        expect(changes(box)).toEqual([`create ${VERSION}`]);
        expect(published(box)).toEqual({ draft: false, assets: BOTH });
    });

    test("uploads the zip a killed attempt left out and publishes the draft it left", () => {
        const box = sandbox();
        // A cancelled job or a lost runner: gh is killed between two uploads.
        tell(box, "kill-upload");
        expect(run(box, attempt(box), TAG_STEP).code).not.toBe(0);
        expect(published(box)).toEqual({ draft: true, assets: [BOTH[0]] });

        untell(box, "kill-upload");
        const second = attempt(box);
        expect(run(box, second, TAG_STEP).code).toBe(0);
        expect(run(box, second, MANIFEST_STEP).code).toBe(0);

        expect(changes(box)).toEqual([`upload ${BOTH[1]}`, `publish ${VERSION}`]);
        expect(published(box)).toEqual({ draft: false, assets: BOTH });
    });

    test("writes the manifest a first attempt could not write, without uploading the zips again", () => {
        const box = sandbox();
        tell(box, "fail-manifest");
        const first = attempt(box);
        expect(run(box, first, TAG_STEP).code).toBe(0);
        expect(run(box, first, MANIFEST_STEP).code).not.toBe(0);

        untell(box, "fail-manifest");
        const second = attempt(box);
        expect(run(box, second, TAG_STEP).code).toBe(0);
        expect(run(box, second, MANIFEST_STEP).code).toBe(0);

        expect(changes(box)).toEqual([`create ${VERSION}`]);
        expect(releaseCommits(box)).toHaveLength(1);
        expect(manifestOnMain(box)).toEqual(ENTRIES);
    });

    test("uploads zips the build jobs built again, which have their old size and other bytes", () => {
        const box = sandbox();
        tell(box, "fail-manifest");
        const first = attempt(box);
        expect(run(box, first, TAG_STEP).code).toBe(0);
        expect(run(box, first, MANIFEST_STEP).code).not.toBe(0);

        untell(box, "fail-manifest");
        const second = attempt(box, { rebuilt: true });
        expect(run(box, second, TAG_STEP).code).toBe(0);
        const manifest = run(box, second, MANIFEST_STEP);

        expect(manifest.output).not.toContain("Checksum mismatch");
        expect(manifest.code).toBe(0);
        expect(changes(box)).toEqual([`create ${VERSION}`, `upload ${BOTH[0]}`, `upload ${BOTH[1]}`]);
        expect(manifestOnMain(box)).toEqual(ENTRIES);
    });

    test("fails when gh cannot say which releases exist, rather than create a second one", () => {
        const box = sandbox();
        tell(box, "fail-create");
        expect(run(box, attempt(box), TAG_STEP).code).not.toBe(0);

        untell(box, "fail-create");
        tell(box, "fail-list");
        expect(run(box, attempt(box), TAG_STEP).code).not.toBe(0);

        expect(changes(box)).toEqual([]);
    });

    test("takes each targetAbi from the commit the zips were built from, not from main as it is by then", () => {
        const box = sandbox();
        tell(box, "fail-manifest");
        const first = attempt(box);
        expect(run(box, first, TAG_STEP).code).toBe(0);
        expect(run(box, first, MANIFEST_STEP).code).not.toBe(0);
        landOnMain(box, "abi/jf12", "12.0.3.0", "build: raise the jf12 floor");

        untell(box, "fail-manifest");
        const second = attempt(box);
        expect(run(box, second, TAG_STEP).code).toBe(0);
        expect(run(box, second, MANIFEST_STEP).code).toBe(0);

        expect(manifestOnMain(box)).toEqual(ENTRIES);
        expect(git(box.root, "--git-dir", box.origin, "log", "-2", "--format=%s", "main").split("\n"))
            .toEqual([`new release: ${VERSION} manifests`, "build: raise the jf12 floor"]);
    });
});

describe("a tag this run did not make stops it before anything is published", () => {
    const refused = (box, dir, runId = RUN) => {
        const before = onOrigin(box, "refs/heads/main");
        const tag = run(box, dir, TAG_STEP, runId);
        expect(tag.code).not.toBe(0);
        expect(tag.output).toContain(`::error::${VERSION} is already tagged`);
        expect(onOrigin(box, "refs/heads/main")).toBe(before);
    };

    test("another run dispatched on the same commit", () => {
        const box = sandbox();
        const first = attempt(box);
        expect(run(box, first, TAG_STEP).code).toBe(0);
        expect(run(box, first, MANIFEST_STEP).code).toBe(0);
        const log = changes(box);

        box.run = "202";
        refused(box, attempt(box), "202");

        expect(changes(box)).toEqual(log);
        expect(releasesOf(box, VERSION)[0].assets[BOTH[1]]).toBe(`jf12 built by run ${RUN}, build 1`);
    });

    test("a release commit for this version made on top of another commit", () => {
        const box = sandbox();
        landOnMain(box, "elsewhere.txt", "x\n", "fix: something else");
        git(box.seed, "commit", "-q", "--allow-empty", "-m", `new release: ${VERSION}`, "-m", `Release-Run: ${RUN}`);
        git(box.seed, "tag", VERSION);
        git(box.seed, "push", "-q", "origin", "main", `refs/tags/${VERSION}`);

        refused(box, attempt(box));
        expect(changes(box)).toEqual([]);
    });

    test("a commit on top of the dispatched one that is not a release commit", () => {
        const box = sandbox();
        git(box.seed, "commit", "-q", "--allow-empty", "-m", "chore: not a release", "-m", `Release-Run: ${RUN}`);
        git(box.seed, "tag", VERSION);
        git(box.seed, "push", "-q", "origin", "main", `refs/tags/${VERSION}`);

        refused(box, attempt(box));
        expect(changes(box)).toEqual([]);
    });
});

describe("a draft somebody prepared for the version is never this run's to publish", () => {
    test("one there before the run stops it before anything is pushed", () => {
        const box = sandbox();
        prepareDraft(box);
        const before = onOrigin(box, "refs/heads/main");

        const tag = run(box, attempt(box), TAG_STEP);

        expect(tag.code).not.toBe(0);
        expect(tag.output).toContain(`::error::A release for ${VERSION} exists already`);
        expect(tag.output).toContain("Nothing was pushed");
        expect(onOrigin(box, `refs/tags/${VERSION}`)).toBeNull();
        expect(onOrigin(box, "refs/heads/main")).toBe(before);
        expect(changes(box)).toEqual([]);
        expect(releasesOf(box, VERSION)).toEqual([untouched]);
    });

    test("one made while a first attempt could not create the release stops the rerun, which leaves it alone", () => {
        const box = sandbox();
        tell(box, "fail-create");
        expect(run(box, attempt(box), TAG_STEP).code).not.toBe(0);
        expect(onOrigin(box, `refs/tags/${VERSION}`)).not.toBeNull();
        untell(box, "fail-create");
        prepareDraft(box);

        const tag = run(box, attempt(box), TAG_STEP);

        expect(tag.code).not.toBe(0);
        expect(tag.output).toContain(`::error::The release for ${VERSION} was made by a-maintainer`);
        expect(changes(box)).toEqual([]);
        expect(releasesOf(box, VERSION)).toEqual([untouched]);
    });

});

test("nothing is pushed when gh cannot say which releases exist", () => {
    const box = sandbox();
    tell(box, "fail-list");

    const tag = run(box, attempt(box), TAG_STEP);

    expect(tag.code).not.toBe(0);
    expect(tag.output).toContain("HTTP 502");
    expect(onOrigin(box, `refs/tags/${VERSION}`)).toBeNull();
    expect(releaseCommits(box)).toHaveLength(0);
});

test("the tag never reaches origin when main moved during the build, and the error says to start again", () => {
    const box = sandbox();
    const dir = attempt(box);
    landOnMain(box, "elsewhere.txt", "a commit that reached main during the build\n", "fix: something merged meanwhile");
    const moved = onOrigin(box, "refs/heads/main");

    const tag = run(box, dir, TAG_STEP);

    expect(tag.code).not.toBe(0);
    expect(tag.output).toContain("start the workflow again from main");
    expect(onOrigin(box, `refs/tags/${VERSION}`)).toBeNull();
    expect(onOrigin(box, "refs/heads/main")).toBe(moved);
    expect(changes(box)).toEqual([]);
});
