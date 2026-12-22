// The "Tag and release" step of prerelease.yml, run for real against a throwaway origin. gh
// creates a release as a draft, uploads, then publishes, so an attempt cancelled or killed in
// between leaves the draft; the rerun found it with `gh release view`, which a draft answers,
// uploaded into it and stopped, and the manifest step then failed its checksum on a download a
// draft does not serve, every rerun the same way (#250). It also took any draft carrying the tag
// for its own. git is real; gh is the stand-in of release-bench.js. What finishing a release does
// in each case is tested once, in publish-release.test.js.

import { afterAll, describe, expect, setDefaultTimeout, test } from "bun:test";
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { BOT, bench, changes, cleanUp, git, leave, onOrigin, releasesOf, sh, tell, untell, zipsOf } from "./release-bench.js";

const steps = Bun.YAML.parse(readFileSync(resolve(".github/workflows/prerelease.yml"), "utf8")).jobs.publish.steps;
const TAG_STEP = steps.find((step) => step.name === "Tag and release").run;

const VERSION = "0.68.1.60";
const TAG = `unstable-${VERSION}`;
const [JF11, JF12] = zipsOf(VERSION);
const BUILT = { [JF11]: "jf11 build", [JF12]: "jf12 build" };

afterAll(cleanUp);
// Each test starts dozens of processes, which a busy machine makes slower than bun's five seconds.
setDefaultTimeout(30_000);

// An origin whose develop holds the commit the build is made from, the branch the workflow was
// dispatched from, and a runner's checkout of the first with the two zips the build jobs handed
// over. Only the workflow's commit has the script: a build can be made from one older than it.
// `gone` deletes that branch before the checkout, as merging its pull request does.
const sandbox = ({ gone = false } = {}) => {
    const box = bench("prerelease-resume");
    const seed = join(box.root, "seed");
    git(box.root, "init", "-q", "--bare", "-b", "develop", box.origin);
    // GitHub gives any commit it still has to who asks for it by its id.
    git(box.origin, "config", "uploadpack.allowAnySHA1InWant", "true");
    git(box.root, "init", "-q", "-b", "develop", seed);
    git(seed, "remote", "add", "origin", box.origin);
    writeFileSync(join(seed, ".gitignore"), "dist/\n");
    git(seed, "add", "-A");
    git(seed, "commit", "-q", "-m", "chore: what the unstable build is made from");
    box.sha = git(seed, "rev-parse", "HEAD");
    git(seed, "push", "-q", "origin", "develop");
    mkdirSync(join(seed, "scripts"));
    copyFileSync(resolve("scripts/publish-release.sh"), join(seed, "scripts/publish-release.sh"));
    git(seed, "add", "-A");
    git(seed, "commit", "-q", "-m", "ci: what the workflow runs from");
    box.workflow = git(seed, "rev-parse", "HEAD");
    git(seed, "push", "-q", "origin", "HEAD:refs/heads/ci/dispatched");
    if (gone) git(seed, "push", "-q", "origin", ":refs/heads/ci/dispatched");

    // What actions/checkout leaves with fetch-depth 0: every branch and tag, on the commit asked for.
    box.work = join(box.root, "work");
    git(box.root, "init", "-q", box.work);
    git(box.work, "remote", "add", "origin", box.origin);
    git(box.work, "fetch", "-q", "origin", "+refs/heads/*:refs/remotes/origin/*", "+refs/tags/*:refs/tags/*");
    git(box.work, "checkout", "-q", "--detach", box.sha);
    mkdirSync(join(box.work, "dist"));
    for (const [zip, content] of Object.entries(BUILT)) writeFileSync(join(box.work, "dist", zip), content);
    return box;
};

const run = (box) =>
    sh(box.work, ["bash", "--noprofile", "--norc", "-e", "-c", TAG_STEP], {
        ...box.env,
        VERSION,
        REF: "develop",
        SHA: box.sha,
        GITHUB_SHA: box.workflow,
    });

// An earlier attempt got as far as the tag.
const tagged = (box) => git(box.work, "push", "-q", "origin", `${box.sha}:refs/tags/${TAG}`);
const tagOnOrigin = (box) => onOrigin(box, `refs/tags/${TAG}`);
const published = { author: BOT, draft: false, prerelease: true, assets: BUILT };

describe("an unstable build's release", () => {
    test("a first attempt tags the commit and publishes the release", () => {
        const box = sandbox();

        expect(run(box).code).toBe(0);

        expect(tagOnOrigin(box)).toBe(box.sha);
        // A prerelease: published as a full release, the unstable build would become the
        // repository's latest in place of the stable one.
        expect(releasesOf(box, TAG)).toEqual([published]);
        expect(changes(box)).toEqual([`create ${TAG}`]);
    });

    test("the draft an attempt killed between gh's uploads left is finished and published", () => {
        const box = sandbox();
        tell(box, "kill-upload");
        expect(run(box).code).not.toBe(0);
        expect(releasesOf(box, TAG)).toEqual([{ ...published, draft: true, assets: { [JF11]: BUILT[JF11] } }]);

        untell(box, "kill-upload");
        expect(run(box).code).toBe(0);

        expect(releasesOf(box, TAG)).toEqual([published]);
        expect(changes(box)).toEqual([`upload ${JF12}`, `publish ${TAG}`]);
    });

    test("the release an attempt could not create is created under the tag it left", () => {
        const box = sandbox();
        tagged(box);

        expect(run(box).code).toBe(0);
        expect(releasesOf(box, TAG)).toEqual([published]);
    });

    test("a build is published after the branch the workflow was dispatched from is gone", () => {
        const box = sandbox({ gone: true });

        expect(run(box).code).toBe(0);
        expect(releasesOf(box, TAG)).toEqual([published]);
    });

    // Read as no release, a list gh failed to give left the tag pushed and a second release
    // created beside the workflow's own draft.
    test("a list of releases gh cannot give stops the build before anything is pushed", () => {
        const box = sandbox();
        tell(box, "fail-list");

        expect(run(box).code).not.toBe(0);

        expect(tagOnOrigin(box)).toBeNull();
        expect(changes(box)).toEqual([]);
    });

    test("a draft somebody made for the tag is left as it is", () => {
        const box = sandbox();
        tagged(box);
        leave(box, { tag: TAG, author: "a-maintainer", draft: true });

        const result = run(box);

        expect(result.code).not.toBe(0);
        expect(result.output).toContain("was made by a-maintainer, not by this workflow");
        expect(changes(box)).toEqual([]);
    });

    test("a draft waiting before the tag exists stops the build before the tag is pushed", () => {
        const box = sandbox();
        leave(box, { tag: TAG, author: "a-maintainer", draft: true });

        const result = run(box);

        expect(result.code).not.toBe(0);
        expect(result.output).toContain("Nothing was pushed");
        expect(tagOnOrigin(box)).toBeNull();
        expect(changes(box)).toEqual([]);
    });
});
