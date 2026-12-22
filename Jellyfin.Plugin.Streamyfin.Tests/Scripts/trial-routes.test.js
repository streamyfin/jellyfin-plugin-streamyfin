// The table of what every route answers every kind of caller, and how it is read.

import { expect, test } from "bun:test";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { load } from "../../scripts/trial/routes";

const text = readFileSync(resolve("scripts/trial/routes.json"), "utf8");
const row = (over = {}) => ({ route: "GET v1/config", expect: { anonymous: 401, user: 200, limited: 200, disabled: 401, admin: 200, key: 200 }, ...over });
const table = (...rows) => JSON.stringify(rows);

test("the file is written the way a seen row is printed, one row a line", () => {
    const rows = load(text);

    expect(text).toBe(`[\n${rows.map((one) => JSON.stringify(one)).join(",\n")}\n]\n`);
    expect(rows).toHaveLength(58);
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
