// The build that every pull request runs can also be started by hand, on a branch whose
// build.yml has the trigger. Which jobs run, and which run a new one cancels, is worked out
// here from the file's own conditions, for each event that starts it.

import { describe, expect, test } from "bun:test";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { NEVER_BLOCKS } from "../../scripts/trial";

const build = Bun.YAML.parse(readFileSync(resolve(import.meta.dir, "../../.github/workflows/build.yml"), "utf8"));

// The part of GitHub's expression syntax build.yml uses: contexts, strings, ==, !=, !, &&,
// || and always(). Strings compare without case, as GitHub compares them.
const evaluate = (expression, context) => {
    const tokens = expression.match(/'(?:[^']|'')*'|[A-Za-z_][\w.-]*\(\)|[A-Za-z_][\w.-]*|==|!=|&&|\|\||[!()]/g) ?? [];
    let at = 0;
    const primary = () => {
        const token = tokens[at++];
        if (token === "(") {
            const inner = or();
            if (tokens[at++] !== ")") throw new Error(`no closing parenthesis in ${expression}`);
            return inner;
        }
        if (token === "!") return !primary();
        if (token === "always()") return true;
        if (token?.startsWith("'")) return token.slice(1, -1).replaceAll("''", "'");
        if (token === undefined || token.endsWith("()")) throw new Error(`cannot read ${token} in ${expression}`);
        return token.split(".").reduce((object, key) => object?.[key], context) ?? null;
    };
    const comparison = () => {
        let left = primary();
        while (tokens[at] === "==" || tokens[at] === "!=") {
            const operator = tokens[at++];
            const right = primary();
            const same = typeof left === "string" && typeof right === "string"
                ? left.toLowerCase() === right.toLowerCase()
                : left === right;
            left = operator === "==" ? same : !same;
        }
        return left;
    };
    const and = () => {
        let left = comparison();
        while (tokens[at] === "&&") {
            at++;
            const right = comparison();
            left = left && right;
        }
        return left;
    };
    const or = () => {
        let left = and();
        while (tokens[at] === "||") {
            at++;
            const right = and();
            left = left || right;
        }
        return left;
    };
    const result = or();
    if (at !== tokens.length) throw new Error(`cannot read ${expression}`);
    return result;
};

const unwrap = (expression) => expression.trim().replace(/^\$\{\{([\s\S]*)\}\}$/, "$1");
const runs = (context) => Object.entries(build.jobs)
    .filter(([, job]) => job.if === undefined || evaluate(unwrap(String(job.if)), context))
    .map(([id]) => id);
const group = (context) => build.concurrency.group.replace(/\$\{\{([^}]*)\}\}/g, (_, expression) => String(evaluate(expression, context)));

const REPOSITORY = "streamyfin/jellyfin-plugin-streamyfin";
const event = (event_name, ref, payload = {}) => ({ github: { event_name, ref, repository: REPOSITORY, event: payload } });
const pullRequest = (from) => event("pull_request", "refs/pull/7/merge", { pull_request: { head: { repo: { full_name: from } } } });

test("the build can be started by hand", () => {
    expect(Object.keys(build.on)).toContain("workflow_dispatch");
});

// A run started by hand has no pull request, so the jobs that read one stay out of it, and a
// job added without a condition shows up here to be decided on.
describe("the jobs that run", () => {
    test.each([
        ["started by hand", event("workflow_dispatch", "refs/heads/fix/something"), ["build", "abi", "updates", "pages"]],
        ["on a push to develop", event("push", "refs/heads/develop"), ["build", "abi", "updates", "pages"]],
        ["on a push to main", event("push", "refs/heads/main"), ["build", "abi", "pages"]],
        ["for a pull request from a branch here", pullRequest(REPOSITORY), ["dependencies", "build", "abi", "comment-start", "comment", "pages"]],
        ["for a pull request from a fork", pullRequest("someone/jellyfin-plugin-streamyfin"), ["dependencies", "build", "abi", "pages"]],
    ])("%s", (_, context, jobs) => {
        expect(runs(context)).toEqual(jobs);
    });
});

describe("a new run", () => {
    test("cancels the one before it of the same event on the same ref", () => {
        expect(group(event("push", "refs/heads/develop"))).toBe(group(event("push", "refs/heads/develop")));
    });

    test("started by hand leaves the push's run on that ref alone, and a push leaves it alone", () => {
        expect(group(event("workflow_dispatch", "refs/heads/develop"))).not.toBe(group(event("push", "refs/heads/develop")));
    });
});

describe("the conditions are read as GitHub reads them", () => {
    test.each([
        ["github.event_name == 'PULL_REQUEST'", true],
        ["!(github.event_name == 'pull_request')", false],
        ["always() || github.event_name == 'push'", true],
        ["github.event.pull_request.head.repo.full_name == github.repository", false],
        ["github.event_name != 'push' && github.event_name == 'pull_request'", true],
    ])("%s", (expression, expected) => {
        expect(evaluate(expression, pullRequest("someone/fork"))).toBe(expected);
    });

    test("a condition they cannot read fails rather than passes", () => {
        expect(() => evaluate("contains(github.ref, 'main')", pullRequest(REPOSITORY))).toThrow();
    });
});

describe("the trial on a real server", () => {
    const steps = build.jobs.abi.steps;
    const names = steps.map((step) => step.name ?? step.uses.split("@")[0]);
    const trial = steps.find((step) => step.name === "Start Jellyfin with each build");
    const kept = steps.find((step) => step.name === "Keep the server's log when the trial failed");

    test("comes after the static check, and runs whatever that check said", () => {
        expect(names.indexOf("Start Jellyfin with each build")).toBeGreaterThan(names.indexOf("Compile every method against it"));
        expect(steps.find((step) => step.name === "Take Jellyfin out of its image").id).toBe("jellyfin");
        expect(trial.if).toBe("${{ !cancelled() && steps.jellyfin.outcome == 'success' }}");
    });

    test("is given every build the line is offered, on the image the job pulled", () => {
        expect(trial.run).toContain("for build in ${{ matrix.builds }}");
        expect(trial.run).toContain('--image "jellyfin/jellyfin:${{ matrix.jellyfin }}"');
        expect(trial.run).toContain('--plugin "builds/Jellyfin.Plugin.Streamyfin-$build"');
    });

    test("the trial can be repeated from the form, and is run once by everything else", () => {
        expect(build.on.workflow_dispatch.inputs.repeat).toMatchObject({ required: false, default: "1", type: "string" });
        expect(trial.env).toEqual({ REPEAT: "${{ inputs.repeat }}" });
        expect(trial.run).toContain('--repeat "$REPEAT"');
    });

    test("needs no secret and no write, so the pull request of a fork runs it", () => {
        expect(JSON.stringify(build.jobs.abi)).not.toContain("secrets.");
        expect(build.jobs.abi.permissions).toBeUndefined();
        expect(build.permissions).toEqual({ contents: "read" });
    });

    test("keeps the server's log for a week when it failed", () => {
        expect(kept.if).toBe("${{ failure() }}");
        expect(kept.with).toMatchObject({ name: "trial-logs-${{ matrix.jellyfin }}", path: "trial-logs/", "retention-days": 7 });
    });
});

describe("the long trial", () => {
    const updates = build.jobs.updates;
    const run = updates.steps.find((step) => step.name === "Update, and read back what was written").run;

    test("waits for the builds, and takes the last 10.11 and the last 12 the short trial runs on", () => {
        const lines = build.jobs.abi.strategy.matrix.include.map((line) => String(line.jellyfin));

        expect(updates.needs).toBe("build");
        expect(lines).toEqual(expect.arrayContaining(["10.11", "12"]));
        expect(run).toContain("--image11 jellyfin/jellyfin:10.11 --image12 jellyfin/jellyfin:12");
    });

    test("needs no secret and no write, and cannot hold a runner for ever", () => {
        expect(JSON.stringify(updates)).not.toContain("secrets.");
        expect(updates.permissions).toBeUndefined();
        expect(updates["timeout-minutes"]).toBe(30);
    });
});

// Before a publication the same lines run on one machine, from a list the script reads. It is kept
// beside the matrix, which GitHub cannot read from a file without a job of its own.
describe("the trial before a publication", () => {
    test("runs the lines of the build", () => {
        expect(require("../../scripts/trial/lines.json")).toEqual(build.jobs.abi.strategy.matrix.include);
    });

    test("never blocks on the line the build lets fail, and on no other", () => {
        expect(build.jobs.abi["continue-on-error"]).toBe(`\${{ matrix.jellyfin == '${NEVER_BLOCKS}' }}`);
    });
});
