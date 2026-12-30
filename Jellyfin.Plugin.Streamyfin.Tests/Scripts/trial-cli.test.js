// The command the workflows run: what makes the trial pass or fail, what it leaves behind, and
// what it says. Everything it does to the world goes through the stand-in of trial-bench.js.

import { afterAll, expect, test } from "bun:test";
import { readdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { all, fromOld, long, main, moves, short, update } from "../../scripts/trial";
import { bench, build, clean, folder, jellyfin, keeping, keepingOld, SAMPLE } from "./trial-bench";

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

const given = () => ({ image: "jellyfin/jellyfin:10.11", target: "jf11", plugin: build(), version: "0.72.0.0", logs: folder("logs-") });

test("the version before is put first, written to, stopped, replaced, and read again", async () => {
    const tools = bench(keeping());
    const result = await update(tools, given());
    const verbs = tools.ran.map(([, verb]) => verb).filter((verb) => ["start", "stop", "cp"].includes(verb));

    expect(result).toEqual({ ok: true, problems: [] });
    expect(tools.said).toContain("== update from 0.71.0.0 on jellyfin/jellyfin:10.11 with jf11");
    expect(tools.said).toContain("kept: everything written is served as before, and the 1 device is there");
    // media, the version before, then the database read with the server stopped, the build, the database again
    expect(verbs).toEqual(["cp", "cp", "start", "stop", "cp", "cp", "cp", "cp", "start", "stop", "cp", "cp", "cp"]);
});

test("a device that is gone after the update fails it", async () => {
    const tools = bench(keeping({ devicesAfter: [] }));

    expect((await update(tools, given())).problems).toEqual(["devices: 1 before, 0 of them after"]);
});

test("a value served differently after the update fails it, by its place", async () => {
    const tools = bench(keeping({ after: { "resolved.limited.rewindSkipTime.value": 10 } }));

    expect((await update(tools, given())).problems).toEqual(["data: resolved.limited.rewindSkipTime.value: 25 before, 10 after"]);
});

test("only what is logged since the build went in is read", async () => {
    const tools = bench(keeping());
    await update(tools, given());

    expect(tools.ran.findLast(([, verb]) => verb === "logs")).toContain("--since");
});

test("a version before that did not store what was written is said, and the build is not blamed", async () => {
    const tools = bench(keeping({ before: { "resolved.user.rewindSkipTime.value": 10 } }));

    expect((await update(tools, given())).problems).toEqual(["the version before did not store what was written: resolved.user.rewindSkipTime.value"]);
});

test("the long trial runs every scenario, whatever the one before said", async () => {
    const tools = bench(keeping({ devicesAfter: [] }));
    const result = await long(tools, { image11: "jellyfin/jellyfin:10.11", image12: "jellyfin/jellyfin:12", jf11: build(), jf12: build(), version: "0.72.0.0", logs: folder("logs-") });

    expect(result.ok).toBe(false);
    expect(tools.said.filter((line) => line.startsWith("== update from"))).toEqual([
        "== update from 0.71.0.0 on jellyfin/jellyfin:10.11 with jf11",
        "== update from 0.71.0.0 on jellyfin/jellyfin:12 with jf12",
        "== update from 0.68.1.0 on jellyfin/jellyfin:10.11 with jf11",
    ]);
    expect(tools.said).toContain("== Jellyfin moves from jellyfin/jellyfin:10.11 to jellyfin/jellyfin:12 with jf11");
});

test.each([
    [{ xmlAfter: "<changed/>" }, "the old XML changed"],
    [{ oldDatabaseAfter: "changed" }, "the old database changed"],
    [{ devicesAfter: [] }, "devices: the one 0.68.1.0 held is not in the new database"],
    [{ after: { "v1/config": { user: { value: 30, locked: false } } } }, 'data: forwardSkipTime for user by v1/config: {"value":45,"locked":true} before, {"value":30,"locked":false} after'],
])("from 0.68.1.0, %j fails it", async (broken, problem) => {
    const tools = bench(keepingOld(broken));

    expect((await fromOld(tools, { image: "jellyfin/jellyfin:10.11", plugin: build(), version: "0.72.0.0", logs: folder("logs-") })).problems).toEqual([problem]);
});

test("when Jellyfin moves, the table is played again on the 12 that took over the data", async () => {
    const tools = bench(keeping());
    const result = await moves(tools, { image11: "jellyfin/jellyfin:10.11", image12: "jellyfin/jellyfin:12", plugin: build(), version: "0.72.0.0", logs: folder("logs-") });

    expect(result).toEqual({ ok: true, problems: [] });
    expect(tools.said).toContain("== Jellyfin moves from jellyfin/jellyfin:10.11 to jellyfin/jellyfin:12 with jf11");
    expect(tools.said).toContain("routes: 60 rows, none differs");
});

test("a plugin Jellyfin 12 will not run after the move fails it", async () => {
    const tools = bench(keeping({ stateAfter: "Malfunctioned" }));

    expect((await moves(tools, { image11: "jellyfin/jellyfin:10.11", image12: "jellyfin/jellyfin:12", plugin: build(), version: "0.72.0.0", logs: folder("logs-") })).problems).toContain("Streamyfin is Malfunctioned, not Active");
});

test("the long trial is four scenarios, in this order", async () => {
    const tools = bench(keeping());
    await long(tools, { image11: "jellyfin/jellyfin:10.11", image12: "jellyfin/jellyfin:12", jf11: build(), jf12: build(), version: "0.72.0.0", logs: folder("logs-") });

    expect(tools.said.filter((line) => line.startsWith("== "))).toEqual([
        "== update from 0.71.0.0 on jellyfin/jellyfin:10.11 with jf11",
        "== update from 0.71.0.0 on jellyfin/jellyfin:12 with jf12",
        "== update from 0.68.1.0 on jellyfin/jellyfin:10.11 with jf11",
        "== Jellyfin moves from jellyfin/jellyfin:10.11 to jellyfin/jellyfin:12 with jf11",
    ]);
});

const line = (repeat) => ["short", "--image", "jellyfin/jellyfin:12", "--target", "jf11", "--plugin", build(), "--version", "0.71.0.0", "--logs", folder("logs-"), ...(repeat === undefined ? [] : ["--repeat", repeat])];
const started = (tools) => tools.ran.filter(([, verb]) => verb === "start").length;

test.each([[undefined, 1], ["", 1], ["1", 1], ["20", 20]])("--repeat %p starts %i servers", async (repeat, servers) => {
    const tools = bench({ answers: jellyfin() });

    expect(await main(line(repeat), tools)).toBe(0);
    expect(started(tools)).toBe(servers);
});

test.each(["0", "-1", "abc", "1.5"])("--repeat %p is refused before anything starts", async (repeat) => {
    const tools = bench({ answers: jellyfin() });

    expect(await main(line(repeat), tools)).toBe(2);
    expect(tools.said.join("\n")).toContain("--repeat takes a whole number, 1 or more");
    expect(started(tools)).toBe(0);
});

test("the first server that fails ends the repeats", async () => {
    let asked = 0;
    const tools = bench({ answers: jellyfin({ "GET /Plugins": () => [200, ++asked === 3 ? [] : [{ Name: "Streamyfin", Version: "0.71.0.0", Status: "Active" }]] }) });

    expect(await main(line("20"), tools)).toBe(1);
    expect(started(tools)).toBe(3);
});

test("each repeat says which it is, and keeps a log of its own when it fails", async () => {
    let asked = 0;
    const tools = bench({ answers: jellyfin({ "GET /Plugins": () => [200, ++asked === 2 ? [] : [{ Name: "Streamyfin", Version: "0.71.0.0", Status: "Active" }]] }) });
    const logs = folder("logs-");
    await main([...line("3").slice(0, -3), logs, "--repeat", "3"], tools);

    expect(tools.said.filter((said) => said.startsWith("== "))).toEqual(["== jf11 on jellyfin/jellyfin:12 (1 of 3)", "== jf11 on jellyfin/jellyfin:12 (2 of 3)"]);
    expect(readdirSync(logs)).toEqual(["jf11-on-jellyfin-jellyfin-12-2.log"]);
});

test("a version before that held no device proves nothing about devices, and is said", async () => {
    const tools = bench(keeping({ held: [] }));

    expect((await update(tools, given())).problems).toEqual(["the version before did not store what was written: the device"]);
});

test("what the plugin logs on 10.11 counts too, and is kept, though that container goes when Jellyfin moves", async () => {
    const given = keeping();
    let read = 0;
    const tools = bench({ ...given, outputs: { ...given.outputs, "docker logs": () => ({ stdout: read++ === 0 ? SAMPLE : "[21:14:03.114] [INF] [1] PluginManager: Loaded plugin: Streamyfin 0.72.0.0" }) } });
    const logs = folder("logs-");
    const { problems } = await moves(tools, { image11: "jellyfin/jellyfin:10.11", image12: "jellyfin/jellyfin:12", plugin: build(), version: "0.72.0.0", logs });

    expect(problems).toHaveLength(2);
    expect(problems[1]).toContain("carries no push token");
    expect(readFileSync(join(logs, readdirSync(logs)[0]), "utf8")).toContain("carries no push token");
});

// What a release hands over: one zip for each line of Jellyfin.
const zips = (...targets) => {
    const made = folder("zips-");
    for (const target of targets) writeFileSync(join(made, `streamyfin-0.72.0.0-${target}.zip`), "");
    return made;
};
const everything = () => ({ zips: zips("jf11", "jf12"), version: "0.72.0.0", logs: folder("logs-") });
const checks = (tools) => tools.ran.filter(([command, verb]) => command === "dotnet" && verb === "run");

test("each line gets the static check, then a server, for every build it is offered", async () => {
    const tools = bench(keepingOld());
    const result = await all(tools, everything());

    expect(result).toEqual({ ok: true, problems: [], shown: [] });
    expect(checks(tools)).toHaveLength(8);
    expect(checks(tools)[0]).toEqual(["dotnet", "run", "--project", "scripts/abi-check", "-c", "Release", "-p:JellyfinTarget=jf11", "--", expect.any(String), expect.stringMatching(/jellyfin$/)]);
    expect(checks(tools)[2].slice(6)).toEqual(["-p:JellyfinTarget=jf12", "--", expect.any(String), expect.stringMatching(/jellyfin$/), "Compat.Dtos.TenEleven"]);
    expect(tools.said.filter((said) => /^== jf1[12] on /.test(said))).toEqual([
        "== jf11 on jellyfin/jellyfin:10.11.9", "== jf11 on jellyfin/jellyfin:10.11",
        "== jf11 on jellyfin/jellyfin:12.0", "== jf12 on jellyfin/jellyfin:12.0",
        "== jf11 on jellyfin/jellyfin:12", "== jf12 on jellyfin/jellyfin:12",
        "== jf11 on jellyfin/jellyfin:unstable", "== jf12 on jellyfin/jellyfin:unstable",
    ]);
});

test("the long trial follows, on the last 10.11 and the last 12", async () => {
    const tools = bench(keepingOld());
    await all(tools, everything());

    expect(tools.said.filter((said) => said.startsWith("== ")).slice(8)).toEqual([
        "== update from 0.71.0.0 on jellyfin/jellyfin:10.11 with jf11",
        "== update from 0.71.0.0 on jellyfin/jellyfin:12 with jf12",
        "== update from 0.68.1.0 on jellyfin/jellyfin:10.11 with jf11",
        "== Jellyfin moves from jellyfin/jellyfin:10.11 to jellyfin/jellyfin:12 with jf11",
    ]);
});

test("each build goes where it belongs: its own zip, unpacked, on the check and on the server", async () => {
    const given = keepingOld();
    const unpacked = {};
    const tools = bench({ ...given, outputs: { ...given.outputs, "unzip -q": ([, zip, , to]) => {
        const target = /-(jf1\d)\.zip$/.exec(zip)?.[1];
        if (zip.includes("0.72.0.0")) unpacked[target] = to;
        return {};
    } } });
    await all(tools, everything());

    expect(Object.keys(unpacked)).toEqual(["jf11", "jf12"]);
    expect(checks(tools).map((ran) => ran[8])).toEqual(["jf11", "jf11", "jf11", "jf12", "jf11", "jf12", "jf11", "jf12"].map((target) => unpacked[target]));
});

test("what fails on the line that never blocks is shown, and the rest still decides", async () => {
    const tools = bench(keepingOld({ failing: "jellyfin/jellyfin:unstable" }));
    const result = await all(tools, everything());

    expect(result).toEqual({ ok: true, problems: [], shown: [
        "jf11 on unstable: Streamyfin is Malfunctioned, not Active",
        "jf12 on unstable: Streamyfin is Malfunctioned, not Active",
    ] });
    expect(tools.said).toContain("shown only: jf11 on unstable: Streamyfin is Malfunctioned, not Active");
});

test("what fails on any other line fails it, after everything has run", async () => {
    const tools = bench(keepingOld({ failing: "jellyfin/jellyfin:12.0" }));
    const result = await all(tools, everything());

    expect(result.ok).toBe(false);
    expect(result.problems).toEqual([
        "jf11 on 12.0: Streamyfin is Malfunctioned, not Active",
        "jf12 on 12.0: Streamyfin is Malfunctioned, not Active",
    ]);
    expect(tools.said.some((said) => said.startsWith("== Jellyfin moves"))).toBe(true);
});

test("a build the static check refuses fails it, with what the check printed, and its server still starts", async () => {
    const given = keepingOld();
    const tools = bench({ ...given, outputs: { ...given.outputs, "dotnet run --project scripts/abi-check -c Release -p:JellyfinTarget=jf11": { code: 1, stdout: "::error::Compat.Dtos.Of: gone\n" } } });
    const result = await all(tools, everything());

    expect(result.problems).toEqual(["jf11 on 10.11.9: the static check failed", "jf11 on 10.11: the static check failed"]);
    expect(tools.said).toContain("::error::Compat.Dtos.Of: gone");
    expect(tools.said).toContain("== jf11 on jellyfin/jellyfin:10.11.9");
});

test("an image that cannot be had is that line's problem, and the others still run", async () => {
    const given = keepingOld();
    const tools = bench({ ...given, outputs: { ...given.outputs,
        "docker image inspect jellyfin/jellyfin:unstable": { code: 1 },
        "docker pull jellyfin/jellyfin:unstable": { code: 1, stderr: "toomanyrequests" },
    } });
    const result = await all(tools, everything());

    expect(result.ok).toBe(true);
    expect(result.shown).toContain("unstable: could not pull jellyfin/jellyfin:unstable: toomanyrequests");
    expect(tools.said.some((said) => said.startsWith("== Jellyfin moves"))).toBe(true);
});

test("what fails in the long trial fails the whole, whatever the lines said", async () => {
    const tools = bench(keepingOld({ xmlAfter: "<changed/>" }));

    expect(await all(tools, everything())).toEqual({ ok: false, problems: ["updates: the old XML changed"], shown: [] });
});

test("a zip that is not there is said before anything starts", async () => {
    const tools = bench(keepingOld());
    const result = await all(tools, { ...everything(), zips: zips("jf11") });

    expect(result.ok).toBe(false);
    expect(result.problems).toEqual([expect.stringContaining("no streamyfin-0.72.0.0-jf12.zip in")]);
    expect(tools.said.join("\n")).toContain("FAILED no streamyfin-0.72.0.0-jf12.zip in");
    expect(tools.ran.some(([, verb]) => verb === "create")).toBe(false);
});

test("the command ends with 0 when only the line that never blocks failed, and with 1 for any other", async () => {
    const command = () => ["all", "--zips", zips("jf11", "jf12"), "--version", "0.72.0.0", "--logs", folder("logs-")];

    expect(await main(command(), bench(keepingOld({ failing: "jellyfin/jellyfin:unstable" })))).toBe(0);
    expect(await main(command(), bench(keepingOld({ failing: "jellyfin/jellyfin:12" })))).toBe(1);
});

test("the whole trial is told which version it tries: the zips are named after it", async () => {
    const tools = bench();

    expect(await main(["all", "--zips", folder(), "--logs", folder("logs-")], tools)).toBe(2);
    expect(tools.said).toContain("--version is missing");
});
