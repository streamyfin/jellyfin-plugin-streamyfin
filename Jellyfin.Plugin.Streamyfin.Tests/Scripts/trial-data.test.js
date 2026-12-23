// What the trial stores before an update, and how it is read back and compared after.

import { afterAll, expect, test } from "bun:test";
import { devices, differences, fingerprints, lockOld, missing, read, write, writeOld } from "../../scripts/trial/data";
import { bench, clean, SEEN, served, sha256, storing } from "./trial-bench";

afterAll(clean);

const SERVER = { base: "http://127.0.0.1:1", id: "c1" };
const PEOPLE = {
    admin: { name: "admin", id: "A", token: "ta" }, user: { name: "alex", id: "U", token: "tu" },
    limited: { name: "kid", id: "L", token: "tl" }, disabled: { name: "dana", id: "D", token: "td" }, key: { name: "key", token: "tk" },
};

test("the seven writes, each by who makes it", async () => {
    const tools = bench({ answers: storing() });
    await write(tools, SERVER, PEOPLE);

    expect(tools.asked.map(({ who, method, path, body }) => [who, `${method} ${path}`, body])).toEqual([
        ["ta", "POST /streamyfin/v1/config/yaml", { value: "settings:\n  forwardSkipTime:\n    locked: true\n    value: 45\nnotifications:\n  itemAdded:\n    enabled: true\n" }],
        ["ta", "POST /streamyfin/v1/groups", { name: "trial data", priority: 5, settings: { rewindSkipTime: { value: 20 } }, userIds: ["U"] }],
        ["ta", "PUT /streamyfin/v1/users/L/settings", { settings: { rewindSkipTime: { value: 25 } } }],
        ["tu", "POST /streamyfin/v1/devices", { deviceId: "00000000-0000-4000-8000-00000000da7a", token: "ExponentPushToken[trial-data]" }],
        ["tu", "PUT /streamyfin/v1/notifications/mine", { events: { itemAdded: false } }],
        ["tu", "POST /streamyfin/v1/notifications/mine/pause", { hours: 24 }],
        ["tu", "POST /streamyfin/v1/notifications/mine/awaited", { mediaType: "movie", tmdbId: 603, title: "The Matrix", year: 1999 }],
    ]);
});

test.each([
    [{ "POST /streamyfin/v1/config/yaml": [200, { error: true, message: "no" }] }, "POST v1/config/yaml was refused: no"],
    [{ "POST /streamyfin/v1/config/yaml": [200, { Error: true, Message: "no" }] }, "POST v1/config/yaml was refused: no"],
    [{ "POST /streamyfin/v1/groups": [400, "taken"] }, "POST v1/groups answered 400"],
])("a write the server refuses stops there", async (answer, message) => {
    const tools = bench({ answers: storing(answer) });

    await expect(write(tools, SERVER, PEOPLE)).rejects.toThrow(message);
});

test("only what was written is read back, whatever else the server serves", async () => {
    const tools = bench({ answers: served() });

    expect(await read(tools, SERVER, PEOPLE)).toEqual(SEEN);
});

test("a setting served under `settings` or at the top reads the same", async () => {
    const tools = bench({ answers: served({ wrapped: true }) });

    expect((await read(tools, SERVER, PEOPLE)).resolved).toEqual(SEEN.resolved);
});

test("a value that changed is named by where it is", () => {
    const after = structuredClone(SEEN);
    after.resolved.user.rewindSkipTime.value = 10;
    after.awaited = [];

    expect(differences(SEEN, after, [])).toEqual(["resolved.user.rewindSkipTime.value: 20 before, 10 after", "awaited: 1 before, 0 after"]);
});

test("a difference the repository declares is let through", () => {
    const after = structuredClone(SEEN);
    after.resolved.user.rewindSkipTime.value = 10;

    expect(differences(SEEN, after, [{ path: "resolved.user.rewindSkipTime.value", why: "the default moved in 0.72" }])).toEqual([]);
});

test("a device is missing when it is gone or no longer the same, and one more is nothing to report", () => {
    const held = [{ deviceId: "a", token: "t1", userId: "u" }];

    expect(missing(held, [...held, { deviceId: "b", token: "t2", userId: "u" }])).toEqual([]);
    expect(missing(held, [])).toEqual(held);
    expect(missing(held, [{ deviceId: "a", token: "other", userId: "u" }])).toEqual(held);
});

test("the devices are read from a copy of the database, journal included, not from the server", async () => {
    const tools = bench({ outputs: { sqlite3: { stdout: '[{"DeviceId":"00000000-0000-4000-8000-00000000DA7A","Token":"ExponentPushToken[trial-data]","UserId":"U"}]' } } });
    const found = await devices(tools, { id: "c1" });
    const copied = tools.ran.filter(([, verb]) => verb === "cp").map(([, , from]) => from);
    const read = tools.ran.find(([command]) => command === "sqlite3");

    expect(copied).toEqual(["c1:/config/data/streamyfin.db", "c1:/config/data/streamyfin.db-wal", "c1:/config/data/streamyfin.db-shm"]);
    expect(read.slice(1, 3)).toEqual(["-readonly", "-json"]);
    expect(read.at(-1)).toBe("SELECT DeviceId, Token, UserId FROM DeviceTokens ORDER BY DeviceId");
    expect(found).toEqual([{ deviceId: "00000000-0000-4000-8000-00000000da7a", token: "ExponentPushToken[trial-data]", userId: "u" }]);
});

const OLD = "settings:\n  forwardSkipTime:\n    locked: false\n    value: 30\n  rewindSkipTime:\n    locked: false\n    value: 10\n";

test("0.68.1.0's YAML gets the one setting changed and nothing else", () => {
    expect(lockOld(OLD)).toBe("settings:\n  forwardSkipTime:\n    locked: true\n    value: 45\n  rewindSkipTime:\n    locked: false\n    value: 10\n");
});

test("a YAML without that setting stops the trial rather than writing nothing", () => {
    expect(() => lockOld("settings: {}\n")).toThrow("0.68.1.0's YAML has no forwardSkipTime block");
});

test("0.68.1.0 is written to through the routes it had", async () => {
    const tools = bench({ answers: storing({ "GET /streamyfin/config/yaml": [200, { Value: OLD }] }) });
    await writeOld(tools, SERVER, PEOPLE);

    expect(tools.asked.map(({ who, method, path }) => [who, `${method} ${path}`])).toEqual([
        ["ta", "GET /streamyfin/config/yaml"], ["ta", "POST /streamyfin/config/yaml"], ["tu", "POST /streamyfin/device"],
    ]);
    expect(tools.asked[1].body).toEqual({ Value: lockOld(OLD) });
    expect(tools.asked[2].body).toEqual({ deviceId: "00000000-0000-4000-8000-0000000a5a5a", token: "ExponentPushToken[trial-old]", userId: "U", timestamp: 133000000000000000 });
});

test("the old file and the old database are told apart by their bytes, a missing one by nothing", async () => {
    const tools = bench({ files: { "/config/plugins/configurations/Jellyfin.Plugin.Streamyfin.xml": "<xml/>" } });

    expect(await fingerprints(tools, { id: "c1" })).toEqual({ xml: sha256("<xml/>"), database: null });
});
