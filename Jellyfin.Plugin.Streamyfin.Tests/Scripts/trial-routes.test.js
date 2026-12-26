// The table of what every route answers every kind of caller, and how it is read.

import { afterAll, expect, test } from "bun:test";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fill, load, mismatches, play, values } from "../../scripts/trial/routes";
import { bench, clean } from "./trial-bench";

afterAll(clean);

const text = readFileSync(resolve("scripts/trial/routes.json"), "utf8");
const row = (over = {}) => ({ route: "GET v1/config", expect: { anonymous: 401, user: 200, limited: 200, disabled: 401, admin: 200, key: 200 }, ...over });
const table = (...rows) => JSON.stringify(rows);

test("the file is written the way a seen row is printed, one row a line", () => {
    const rows = load(text);

    expect(text).toBe(`[\n${rows.map((one) => JSON.stringify(one)).join(",\n")}\n]\n`);
    expect(rows).toHaveLength(59);
});

test.each([
    ["a caller is missing", row({ expect: { anonymous: 401, user: 200, limited: 200, disabled: 401, admin: 200 } }), "GET v1/config: no status for key"],
    ["a caller nobody knows", row({ expect: { ...row().expect, guest: 200 } }), "GET v1/config: guest is not a caller"],
    ["a status that is not one", row({ expect: { ...row().expect, admin: "200" } }), "GET v1/config: admin expects 200, which is not a status"],
    ["a route with no method", row({ route: "v1/config" }), "v1/config: a route is a method and a path"],
])("a row where %s is refused", (_, bad, message) => {
    expect(() => load(table(bad))).toThrow(message);
});

test("the same route twice needs a case to tell them apart", () => {
    expect(() => load(table(row(), row()))).toThrow("GET v1/config: twice, and no case says why");
    expect(load(table(row(), row({ case: "a second time" })))).toHaveLength(2);
});

const PEOPLE = { admin: { name: "admin", id: "A", token: "ta" }, user: { name: "alex", id: "U", token: "tu" }, limited: { name: "kid", id: "L", token: "tl" }, disabled: { name: "dana", id: "D", token: "td" }, key: { name: "key", token: "tk" } };
const FIXTURES = { groupId: "G", groupName: "trial fixture", yaml: "settings: {}\n" };

test("a row's values go into its path and into every string of its body", () => {
    const filled = fill({ route: "PUT v1/groups/{groupId}/members", body: { userIds: ["{userId}"] } }, values(PEOPLE, FIXTURES, "admin", 7));

    expect(filled).toEqual({ method: "PUT", path: "/streamyfin/v1/groups/G/members", body: { userIds: ["U"] } });
});

test("a value nobody gave stops the trial rather than being sent as written", () => {
    expect(() => fill({ route: "PUT v1/groups/{nope}" }, values(PEOPLE, FIXTURES, "admin", 1))).toThrow("no value for {nope} in PUT v1/groups/{nope}");
});

test.each([["user", "U"], ["limited", "L"], ["admin", "A"], ["key", "U"], ["anonymous", "00000000-0000-0000-0000-000000000000"]])(
    "{callerId} for %s is %s", (caller, id) => {
        expect(values(PEOPLE, FIXTURES, caller, 1).callerId).toBe(id);
    });

test("{uuid} is new for every request, and {n} is the count it was given", () => {
    const [one, two] = [values(PEOPLE, FIXTURES, "admin", 1), values(PEOPLE, FIXTURES, "admin", 2)];

    expect(one.uuid).not.toBe(two.uuid);
    expect([one.n, two.n]).toEqual(["1", "2"]);
    expect(one.hugeToken).toHaveLength(1048576);
});

test("each caller is asked, in the order of the file, and what they got is set beside what was written", async () => {
    const rows = load(table(row({ route: "GET v1/groups", expect: { anonymous: 401, user: 403, limited: 403, disabled: 401, admin: 200, key: 200 } })));
    const tools = bench({ answers: { "GET /streamyfin/v1/groups": ({ who }) => [who === null ? 401 : 200, []] } });
    const results = await play(tools, { base: "http://127.0.0.1:1" }, PEOPLE, rows, FIXTURES);

    expect(tools.asked.map(({ who }) => who)).toEqual([null, "tu", "tl", "td", "ta", "tk"]);
    expect(results[0].seen).toEqual({ anonymous: 401, user: 200, limited: 200, disabled: 200, admin: 200, key: 200 });
    expect(mismatches(results)).toEqual(['{"route":"GET v1/groups","expect":{"anonymous":401,"user":200,"limited":200,"disabled":200,"admin":200,"key":200}}']);
});

test("a request with no answer is a status the row did not expect, and is not asked again", async () => {
    const rows = load(table(row()));
    const tools = bench({ answers: {} });
    const results = await play(tools, { base: "http://127.0.0.1:1" }, PEOPLE, rows, FIXTURES);

    expect(results[0].seen.user).toBe(0);
    expect(tools.asked).toHaveLength(6);
});

test("every value the table names is one the trial gives", () => {
    const given = values(PEOPLE, FIXTURES, "admin", 1);

    for (const one of load(text)) expect(() => fill(one, given)).not.toThrow();
});
