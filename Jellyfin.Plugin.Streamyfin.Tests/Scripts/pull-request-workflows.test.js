// The two workflows that look after a pull request: its title, and the label it gets when it
// stops merging. Both stopped in December 2026 without a red check on any pull request: GitHub
// blocks pull_request_target on public repositories, and a blocked run ends before its first job.

import { describe, expect, test } from "bun:test";
import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";

const folder = resolve(".github/workflows");
const workflows = Object.fromEntries(readdirSync(folder)
    .filter((name) => /\.ya?ml$/.test(name))
    .map((name) => [name, Bun.YAML.parse(readFileSync(resolve(folder, name), "utf8"))]));

// `on` is a name, a list of names or a map of them.
const eventsOf = ({ on }) => typeof on === "string" ? [on] : Array.isArray(on) ? on : Object.keys(on);

describe("pull request workflows", () => {
    test("none starts on the event GitHub blocks", () => {
        expect(Object.keys(workflows).filter((name) => eventsOf(workflows[name]).includes("pull_request_target"))).toEqual([]);
    });

    // workflow_run names the workflow it follows, and a name nothing answers to never fires.
    test("the conflict label follows a workflow every push to a pull request starts", () => {
        const [followed] = workflows["housekeeping.yml"].on.workflow_run.workflows;
        const title = Object.values(workflows).find(({ name }) => name === followed);

        expect(title.on.pull_request.types).toEqual(expect.arrayContaining(["opened", "synchronize", "reopened"]));
        expect(Object.keys(title.on.pull_request)).toEqual(["types"]);
        // And every day, for one that conflicts as it is pushed: GitHub starts no check for it.
        expect(workflows["housekeeping.yml"].on.schedule).toHaveLength(1);
        expect(workflows["housekeeping.yml"].jobs.conflicts.if).toBe("github.event_name != 'workflow_dispatch'");
    });
});
