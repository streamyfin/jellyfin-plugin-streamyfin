// The version before the one on trial, as the catalogue gives it: which one, and that the zip is
// the one it lists.

import { afterAll, expect, test } from "bun:test";
import { before, download, named, versions } from "../../scripts/trial/catalog";
import { bench, clean, md5 } from "./trial-bench";

afterAll(clean);

const at = (version, target, more = {}) => ({ version, targetAbi: target === "jf11" ? "10.11.9.0" : "12.0.0.0", sourceUrl: `https://github.com/streamyfin/jellyfin-plugin-streamyfin/releases/download/${version}/streamyfin-${version}${target ? `-${target}` : ""}.zip`, checksum: "0".repeat(32), ...more });
const LISTED = [at("0.71.0.0", "jf12"), at("0.71.0.0", "jf11"), at("0.70.1.0", "jf12"), at("0.70.1.0", "jf11"), at("0.68.1.0", "", { targetAbi: "10.11.11.0" })];

test("the version before is the first the catalogue lists, in the build of the line", () => {
    expect(before(LISTED, "jf11").sourceUrl).toMatch(/streamyfin-0\.71\.0\.0-jf11\.zip$/);
    expect(before(LISTED, "jf12").sourceUrl).toMatch(/streamyfin-0\.71\.0\.0-jf12\.zip$/);
});

test("a first version with no build for the line is said, not replaced by an older one", () => {
    expect(() => before(LISTED.filter((one) => one !== LISTED[1]), "jf11")).toThrow("0.71.0.0 has no jf11 build in the catalogue");
});

test("a version is found by its number, and one that is not there is said", () => {
    expect(named(LISTED, "0.68.1.0").targetAbi).toBe("10.11.11.0");
    expect(() => named(LISTED, "0.1.0.0")).toThrow("0.1.0.0 is not in the catalogue");
});

test("a catalogue that does not answer is said, and is not asked twice", async () => {
    const tools = bench({ answers: { "GET /streamyfin/jellyfin-plugin-streamyfin/main/manifest.json": [503, {}] } });

    await expect(versions(tools)).rejects.toThrow("the catalogue answered 503");
    expect(tools.asked).toHaveLength(1);
});

test("a zip that is not the one the catalogue gives the sum of is refused, and nothing is unpacked", async () => {
    const tools = bench({ answers: { "GET /streamyfin/jellyfin-plugin-streamyfin/releases/download/0.71.0.0/streamyfin-0.71.0.0-jf11.zip": [200, "not the zip"] } });

    await expect(download(tools, LISTED[1])).rejects.toThrow(`checksum of streamyfin-0.71.0.0-jf11.zip is ${md5("not the zip")}, the catalogue says ${"0".repeat(32)}`);
    expect(tools.ran.some(([command]) => command === "unzip")).toBe(false);
});

test("the right zip is unpacked into a folder of its own", async () => {
    const tools = bench({ answers: { "GET /streamyfin/jellyfin-plugin-streamyfin/releases/download/0.71.0.0/streamyfin-0.71.0.0-jf11.zip": [200, "the zip"] } });
    const folder = await download(tools, { ...LISTED[1], checksum: md5("the zip") });

    expect(tools.ran.find(([command]) => command === "unzip")).toEqual(["unzip", "-q", expect.stringContaining("streamyfin-0.71.0.0-jf11.zip"), "-d", folder]);
});
