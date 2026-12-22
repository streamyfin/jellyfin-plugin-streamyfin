// The command the workflows run: what makes the trial pass or fail, what it leaves behind, and
// what it says. Everything it does to the world goes through the stand-in of trial-bench.js.

import { afterAll, expect, test } from "bun:test";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { main, short } from "../../scripts/trial";
import { bench, build, clean, folder, jellyfin, SAMPLE } from "./trial-bench";

afterAll(clean);

const options = () => ({ image: "jellyfin/jellyfin:12", target: "jf11", plugin: build(), version: "0.71.0.0", logs: folder("logs-") });
const removed = (tools) => tools.ran.some(([, verb, flag]) => verb === "rm" && flag === "-f");

test("a build that loads and is active passes, and leaves nothing behind", async () => {
    const tools = bench({ answers: jellyfin() });

    expect(await short(tools, options())).toEqual({ ok: true, problems: [] });
    expect(tools.ran.filter(([, verb]) => verb === "volume").map(([, , action]) => action)).toEqual(["create", "create", "rm"]);
    expect(removed(tools)).toBe(true);
    expect(tools.said).toContain("Streamyfin 0.71.0.0 is Active on Jellyfin 12.4.0");
});

test.each([
    [[{ Name: "Streamyfin", Version: "0.71.0.0", Status: "Malfunctioned" }], "Streamyfin is Malfunctioned, not Active"],
    [[{ Name: "Streamyfin", Version: "0.70.1.0", Status: "Active" }], "Streamyfin is 0.70.1.0, not 0.71.0.0"],
    [[], "Streamyfin is not in the list of plugins"],
])("plugins reported as %j fail it", async (plugins, problem) => {
    const tools = bench({ answers: jellyfin({ "GET /Plugins": [200, plugins] }) });

    expect(await short(tools, options())).toEqual({ ok: false, problems: [problem] });
    expect(removed(tools)).toBe(true);
});

test("the log of a server that failed is kept before the server goes", async () => {
    const tools = bench({ answers: jellyfin({ "GET /Plugins": [200, []] }), outputs: { "docker logs": { stdout: "[21:14:03] [ERR] [1] X: boom" } } });
    const given = options();
    await short(tools, given);
    const verbs = tools.ran.map(([, verb]) => verb);

    expect(readFileSync(join(given.logs, "jf11-on-jellyfin-jellyfin-12.log"), "utf8")).toContain("boom");
    expect(verbs.indexOf("logs")).toBeLessThan(verbs.lastIndexOf("rm"));
});

test("a server that never answers fails it in those words, and is removed", async () => {
    const tools = bench({ answers: {} });

    expect((await short(tools, options())).problems).toEqual(["Jellyfin did not answer within 120 s"]);
    expect(removed(tools)).toBe(true);
});

test("without --version, the one the project carries is expected", async () => {
    const tools = bench({ answers: jellyfin(), outputs: { "dotnet msbuild": { stdout: "0.71.0.0\n" } } });

    expect(await main(["short", "--image", "jellyfin/jellyfin:12", "--target", "jf11", "--plugin", build(), "--logs", folder("logs-")], tools)).toBe(0);
});

test("a command line it cannot read ends with 2 and says how to call it", async () => {
    const tools = bench();

    expect(await main(["short", "--image"], tools)).toBe(2);
    expect(tools.said.join("\n")).toContain("usage: node scripts/trial short --image");
});

test("an entry that names the plugin fails the trial, and Jellyfin's own are only shown", async () => {
    const tools = bench({ answers: jellyfin(), outputs: { "docker logs": { stdout: SAMPLE } } });
    const result = await short(tools, options());

    expect(result.problems).toEqual([
        "log: [21:14:05] [ERR] [9] Jellyfin.Api.Middleware.ExceptionMiddleware: Error processing request. URL GET /Users/Me.",
        "log: [21:14:07] [WRN] [9] Jellyfin.Plugin.Streamyfin.Api.StreamyfinController: Refused a device registration for 1f that carries no push token",
    ]);
    expect(tools.said).toContain("log: 3 entries name the plugin, 2 not expected");
    expect(tools.said.join("\n")).toContain("Jellyfin's own errors, shown only:");
    expect(tools.summarised.join("\n")).toContain("accessing the plugin manifest");
});

test("a log where nothing names the plugin is one that was not read, not a clean one", async () => {
    const tools = bench({ answers: jellyfin(), outputs: { "docker logs": { stdout: "21:14:03 info: Loaded plugin: Streamyfin 0.71.0.0" } } });

    expect((await short(tools, options())).problems).toEqual(["log: nothing in it names the plugin, so nothing was checked"]);
});

test("a log Docker cannot give fails the trial, and the server still goes", async () => {
    const tools = bench({ answers: jellyfin(), outputs: { "docker logs": { code: 1, stderr: "no such container" } } });

    expect((await short(tools, options())).problems).toEqual(["docker logs failed: no such container"]);
    expect(removed(tools)).toBe(true);
});

test("the first sixteen reads leave together, before anything else is asked of the plugin", async () => {
    let waiting = 0, most = 0;
    const slow = async () => { most = Math.max(most, ++waiting); await Promise.resolve(); waiting--; return [200, { value: "" }]; };
    const tools = bench({ answers: jellyfin({ "GET /streamyfin/config/yaml": slow, "GET /streamyfin/config/default": slow }) });
    await short(tools, options());
    const plugin = tools.asked.filter(({ path }) => path.startsWith("/streamyfin/"));

    expect(most).toBe(16);
    expect(plugin.slice(0, 16).map(({ path }) => path).sort()).toEqual([...Array(8).fill("/streamyfin/config/default"), ...Array(8).fill("/streamyfin/config/yaml")]);
    expect(tools.asked.findIndex(({ path }) => path === "/Users/New")).toBeGreaterThan(tools.asked.indexOf(plugin[15]));
    expect(tools.said).toContain("first reads: 16 of 16 answered 200");
});

test("one of them answering 500 fails the trial and says how many", async () => {
    let asked = 0;
    const tools = bench({ answers: jellyfin({ "GET /streamyfin/config/yaml": () => [++asked === 3 ? 500 : 200, {}] }) });

    expect((await short(tools, options())).problems).toContain("first reads: 1 of 16 did not answer 200 (500)");
});

test("a row that differs fails the trial and is printed as the file would hold it", async () => {
    const tools = bench({ answers: jellyfin({ "GET /streamyfin/v1/groups": [200, []] }) });
    const result = await short(tools, options());

    expect(result.problems).toContain("routes: 1 rows differ");
    expect(tools.summarised.join("\n")).toContain('{"route":"GET v1/groups","expect":{"anonymous":200,"user":200,"limited":200,"disabled":200,"admin":200,"key":200}}');
});
