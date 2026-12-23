// The throwaway Jellyfin the trial runs on: how it is made, reached, set up and removed.

import { afterAll, expect, test } from "bun:test";
import { existsSync, readFileSync } from "node:fs";
import { basename, join } from "node:path";
import server from "../../scripts/trial/server";
import { bench, build, clean, jellyfin } from "./trial-bench";

afterAll(clean);

test("is created with a port Docker picks, two volumes of its own, and nothing from the runner's disk", async () => {
    const tools = bench();
    const made = await server.create(tools, "jellyfin/jellyfin:12");
    const create = tools.ran.find(([, verb]) => verb === "create");

    expect(create.slice(2, 6)).toEqual(["-p", "127.0.0.1::8096", "--add-host", "exp.host:127.0.0.1"]);
    expect(create.filter((_, i) => create[i - 1] === "-v")).toEqual([`${made.config}:/config`, `${made.cache}:/cache`]);
    expect(made.config).not.toBe(made.cache);
    expect(create.at(-1)).toBe("jellyfin/jellyfin:12");
});

test("an image that is not there is pulled once, and one that cannot be is named", async () => {
    const tools = bench({ outputs: { "docker image inspect": { code: 1 }, "docker pull": { code: 1, stderr: "toomanyrequests" } } });

    await expect(server.create(tools, "jellyfin/jellyfin:12")).rejects.toThrow("could not pull jellyfin/jellyfin:12");
    expect(tools.ran.filter(([, verb]) => verb === "pull")).toHaveLength(1);
});

test("is reached on the port read back after every start", async () => {
    const tools = bench({ answers: jellyfin(), ports: ["127.0.0.1:49201", "127.0.0.1:49307"] });
    const made = await server.create(tools, "jellyfin/jellyfin:12");

    expect(await server.boot(tools, made)).toBe("http://127.0.0.1:49201");
    await server.stop(tools, made);
    expect(await server.boot(tools, made)).toBe("http://127.0.0.1:49307");
});

test("that never answers is said so at the limit, on the clock rather than by waiting", async () => {
    const tools = bench({ answers: {} });
    const made = await server.create(tools, "jellyfin/jellyfin:12");

    await expect(server.boot(tools, made)).rejects.toThrow("Jellyfin did not answer within 120 s");
    expect(tools.now()).toBeGreaterThanOrEqual(120000);
});

test("gets the build as a catalogue install leaves it, after the version it had is gone", async () => {
    const tools = bench();
    const made = await server.create(tools, "jellyfin/jellyfin:10.11");
    await server.putPlugin(tools, made, { folder: build(), version: "0.71.0.0", abi: "10.11.9.0" });

    const verbs = tools.ran.map(([, verb]) => verb);
    const copy = tools.ran.findLast(([, verb]) => verb === "cp");
    const placed = join(copy[2], "Streamyfin_0.71.0.0");

    expect(tools.ran.find(([, verb]) => verb === "run").at(-1)).toBe("rm -rf /config/plugins/Streamyfin_*");
    expect(verbs.indexOf("run")).toBeLessThan(verbs.lastIndexOf("cp"));
    expect([basename(copy[2]), copy[3]]).toEqual(["plugins", `${made.id}:/config/`]);
    expect(existsSync(join(placed, "Jellyfin.Plugin.Streamyfin.dll"))).toBe(true);
    expect(JSON.parse(readFileSync(join(placed, "meta.json"), "utf8"))).toMatchObject({
        guid: "1e9e5d38-6e67-4615-8719-e98a5c34f004", name: "Streamyfin", version: "0.71.0.0",
        targetAbi: "10.11.9.0", status: "Active", autoUpdate: false,
    });
});

test("has its wizard finished in the order Jellyfin wants, and its administrator signed in", async () => {
    const tools = bench({ answers: jellyfin() });
    const made = await server.create(tools, "jellyfin/jellyfin:12");
    await server.boot(tools, made);
    tools.asked.length = 0;

    const admin = await server.firstSetUp(tools, made);

    expect(tools.asked.map(({ method, path }) => `${method} ${path}`)).toEqual([
        "GET /Startup/Configuration", "POST /Startup/Configuration", "GET /Startup/User", "POST /Startup/User",
        "POST /Startup/RemoteAccess", "POST /Startup/Complete", "POST /Users/AuthenticateByName",
    ]);
    expect(admin).toMatchObject({ name: "admin", id: "admin-id", token: "admin-token" });
    expect(tools.hidden).toContain("admin-token");
    expect(tools.said.join("\n")).not.toContain(admin.password);
});

test("carries a token in the header and never in the address", async () => {
    const tools = bench({ answers: jellyfin() });
    const made = { base: "http://127.0.0.1:1" };

    await server.call(tools, made, { name: "admin", token: "admin-token" }, "GET", "/Plugins");
    await server.call(tools, made, null, "GET", "/Plugins");

    expect(tools.asked[0].headers.Authorization).toBe('MediaBrowser Client="trial", Device="ci", DeviceId="trial-admin", Version="1.0", Token="admin-token"');
    expect(tools.asked[0].path).toBe("/Plugins");
    expect(tools.asked[1].headers.Authorization).toBeUndefined();
});

test("is removed whatever Docker answers", async () => {
    const tools = bench({ outputs: { "docker rm": { code: 1 }, "docker volume rm": { code: 1 } } });
    const made = await server.create(tools, "jellyfin/jellyfin:12");

    await expect(server.remove(tools, made)).resolves.toBeUndefined();
});

test("that cannot be made leaves nothing behind it, and says what failed", async () => {
    const removed = (tools) => tools.ran
        .filter(([, verb, action]) => verb === "rm" || (verb === "volume" && action === "rm"))
        .map((line) => line.slice(1).join(" "));
    // The rollback failing too must not hide the first error.
    const refused = { code: 1, stderr: "in use" };

    const noCopy = bench({ outputs: { "docker cp": { code: 1, stderr: "no space left" }, "docker rm": refused, "docker volume rm": refused } });
    await expect(server.create(noCopy, "jellyfin/jellyfin:12")).rejects.toThrow("docker cp failed: no space left");
    expect(removed(noCopy)).toEqual(["rm -f container-3", "volume rm volume-1 volume-2"]);

    let volumes = 0;
    const oneVolume = bench({ outputs: { "docker volume create": () => (++volumes === 1 ? { stdout: "volume-1\n" } : { code: 1, stderr: "no space left" }) } });
    await expect(server.create(oneVolume, "jellyfin/jellyfin:12")).rejects.toThrow("docker volume failed: no space left");
    expect(removed(oneVolume)).toEqual(["volume rm volume-1"]);
});

test("another image that cannot be started from leaves the server and its volumes as they were", async () => {
    let copies = 0;
    const tools = bench({ outputs: { "docker cp": () => (++copies === 1 ? {} : { code: 1, stderr: "no space left" }) } });
    const made = await server.create(tools, "jellyfin/jellyfin:10.11");

    await expect(server.onVolumesOf(tools, made, "jellyfin/jellyfin:12")).rejects.toThrow("no space left");
    expect(tools.ran.filter(([, verb]) => verb === "rm").map(([, , , id]) => id)).toEqual(["container-4"]);
    expect(tools.ran.some(([, verb, action]) => verb === "volume" && action === "rm")).toBe(false);
});

test("the six callers are made, the disabled one signed in before it is disabled", async () => {
    const tools = bench({ answers: jellyfin() });
    const made = { base: "http://127.0.0.1:1" };
    const all = await server.people(tools, made, { name: "admin", id: "admin-id", token: "admin-token" });
    const asked = tools.asked.map(({ method, path }) => `${method} ${path}`);

    expect(asked.filter((one) => one.startsWith("POST /Library/VirtualFolders"))).toHaveLength(4);
    expect(tools.asked.find(({ path }) => path.startsWith("/Library/VirtualFolders?name=Movies")).path).toContain("refreshLibrary=false");
    expect(tools.asked.find(({ path }) => path === "/Users/kid-id/Policy").body).toMatchObject({ EnableAllFolders: false, EnabledFolders: ["movies-id", "shows-id"] });
    expect(asked.lastIndexOf("POST /Users/AuthenticateByName")).toBeLessThan(asked.indexOf("POST /Users/dana-id/Policy"));
    expect(tools.asked.find(({ path }) => path === "/Users/dana-id/Policy").body).toMatchObject({ IsDisabled: true });
    expect(Object.keys(all)).toEqual(["admin", "user", "limited", "disabled", "key", "libraries"]);
    expect(all.key).toEqual({ name: "key", token: "key-token" });
    expect(tools.hidden).toEqual(expect.arrayContaining(["alex-token", "kid-token", "dana-token", "key-token"]));
});

test("another image takes over the same two volumes, and the container before it goes", async () => {
    const tools = bench();
    const made = await server.create(tools, "jellyfin/jellyfin:10.11");
    const moved = await server.onVolumesOf(tools, made, "jellyfin/jellyfin:12");
    const created = tools.ran.filter(([, verb]) => verb === "create").at(-1);

    expect([moved.config, moved.cache]).toEqual([made.config, made.cache]);
    expect(moved.id).not.toBe(made.id);
    expect(created.at(-1)).toBe("jellyfin/jellyfin:12");
    expect(tools.ran.some(([, verb, flag, id]) => verb === "rm" && flag === "-f" && id === made.id)).toBe(true);
    expect(tools.ran.some(([, verb, action]) => verb === "volume" && action === "rm")).toBe(false);
    expect(tools.ran.filter(([, verb, from]) => verb === "cp" && from.endsWith("/media"))).toHaveLength(2);
});

test("a file that is not in the server comes out as nothing, not as an error", async () => {
    const tools = bench({ outputs: { "docker cp": { code: 1, stderr: "Could not find the file" } } });

    expect(await server.takeOut(tools, { id: "c1" }, "/config/data/streamyfin_plugin.db")).toBeNull();
});
