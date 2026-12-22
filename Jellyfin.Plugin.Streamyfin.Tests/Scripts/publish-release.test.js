// scripts/publish-release.sh, which release.yml and prerelease.yml both call for what a rerun finds
// under a tag: how many releases carry it, and finishing the one an earlier attempt left (#317).

import { afterAll, describe, expect, test } from "bun:test";
import { mkdirSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { BOT, bench, changes, cleanUp, leave, releasesOf, sh, tell, zipsOf } from "./release-bench.js";

const SCRIPT = resolve("scripts/publish-release.sh");
const TAG = "0.70.0.0";
const [JF11, JF12] = zipsOf(TAG);
const BUILT = { [JF11]: "jf11 build", [JF12]: "jf12 build" };

afterAll(cleanUp);

const sandbox = () => {
    const box = bench("publish-release");
    mkdirSync(join(box.root, "dist"));
    for (const [zip, content] of Object.entries(BUILT)) writeFileSync(join(box.root, "dist", zip), content);
    return box;
};
const run = (box, ...args) => sh(box.root, ["bash", SCRIPT, ...args], box.env);
const count = (box) => run(box, "count", TAG);
const finish = (box) => run(box, "finish", TAG, `dist/${JF11}`, `dist/${JF12}`);

describe("count", () => {
    test("no release at all, or none under the tag, is none", () => {
        const box = sandbox();
        expect(count(box)).toEqual({ code: 0, output: "0\n" });

        leave(box, { tag: "0.69.0.0" });
        expect(count(box)).toEqual({ code: 0, output: "0\n" });
    });

    test("drafts count, and so does each release of a tag that has several", () => {
        const box = sandbox();
        leave(box, { tag: TAG });
        leave(box, { tag: TAG, draft: true, author: "a-maintainer" });

        expect(count(box)).toEqual({ code: 0, output: "2\n" });
    });

    // gh gives the newest first, a page at a time.
    test("one is found behind a hundred newer ones", () => {
        const box = sandbox();
        leave(box, { tag: TAG, draft: true });
        for (let i = 1; i <= 100; i++) leave(box, { tag: `0.69.0.${i}` });

        expect(count(box)).toEqual({ code: 0, output: "1\n" });
    });

    for (const [reason, file, says] of [
        ["gh cannot give", "fail-list", "HTTP 502"],
        ["that is not a list", "odd-list", "gh did not answer the list of releases"],
    ]) {
        test(`a list ${reason} is a failure, not none`, () => {
            const box = sandbox();
            tell(box, file);

            const result = count(box);

            expect(result.code).not.toBe(0);
            expect(result.output).toContain(says);
            expect(result.output).not.toMatch(/^\d+$/m);
        });
    }
});

describe("finish", () => {
    // gh uploads one zip after the other: the one it finished is this build's, and only the
    // other is sent before the draft is published.
    test("a draft with one of the zips gets the other and is published", () => {
        const box = sandbox();
        leave(box, { tag: TAG, draft: true, prerelease: true, assets: { [JF11]: BUILT[JF11] } });

        expect(finish(box).code).toBe(0);

        expect(changes(box)).toEqual([`upload ${JF12}`, `publish ${TAG}`]);
        expect(releasesOf(box, TAG)).toEqual([{ author: BOT, draft: false, prerelease: true, assets: BUILT }]);
    });

    // "Re-run all jobs" builds the zips again, and a zip is not built byte for byte the same
    // twice: the release keeps its names, so the assets are compared by their digest and
    // replaced, which gh does only with --clobber.
    test("zips of another build are replaced, and a published release is not published again", () => {
        const box = sandbox();
        leave(box, { tag: TAG, assets: { [JF11]: "jf11 older", [JF12]: "jf12 older" } });

        expect(finish(box).code).toBe(0);

        expect(changes(box)).toEqual([`upload ${JF11}`, `upload ${JF12}`]);
        expect(releasesOf(box, TAG)[0].assets).toEqual(BUILT);
    });

    test("a release that holds these zips already is left alone", () => {
        const box = sandbox();
        leave(box, { tag: TAG, assets: BUILT });

        expect(finish(box).code).toBe(0);
        expect(changes(box)).toEqual([]);
    });

    const prepared = { tag: TAG, author: "a-maintainer", draft: true, notes: "Notes a maintainer is still writing" };

    for (const [what, releases, says] of [
        ["a draft somebody prepared", [prepared], `::error::The release for ${TAG} was made by a-maintainer`],
        ["the workflow's draft beside one somebody prepared", [{ tag: TAG, draft: true, assets: { [JF11]: BUILT[JF11] } }, prepared], `::error::2 releases carry ${TAG}`],
        ["a release that is gone", [], `::error::0 releases carry ${TAG}`],
    ]) {
        test(`${what} stops it, and nothing changes`, () => {
            const box = sandbox();
            for (const release of releases) leave(box, release);
            const before = releasesOf(box, TAG);

            const result = finish(box);

            expect(result.code).not.toBe(0);
            expect(result.output).toContain(says);
            expect(changes(box)).toEqual([]);
            expect(releasesOf(box, TAG)).toEqual(before);
        });
    }

    test("a list gh cannot give stops it before anything changes", () => {
        const box = sandbox();
        leave(box, { tag: TAG, draft: true });
        tell(box, "fail-list");

        expect(finish(box).code).not.toBe(0);
        expect(changes(box)).toEqual([]);
    });
});

test("called any other way, it says how and reaches nothing", () => {
    const box = sandbox();
    leave(box, { tag: TAG, draft: true });

    for (const args of [[], ["count"], ["finish", TAG], ["publish", TAG]]) {
        const result = run(box, ...args);
        expect(result.code).toBe(2);
        expect(result.output).toContain("usage: publish-release.sh");
    }
    expect(changes(box)).toEqual([]);
});
