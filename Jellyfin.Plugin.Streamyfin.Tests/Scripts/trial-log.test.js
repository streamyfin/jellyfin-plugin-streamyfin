// What is read of a server's log: which entries are the plugin's, which of them the repository
// expects, and which are Jellyfin's own.

import { expect, test } from "bun:test";
import { entries, verdict } from "../../scripts/trial/log";
import { SAMPLE } from "./trial-bench";

const first = (entry) => entry.text.split("\n")[0];

test("an entry is a dated line with the lines under it, and what comes before the first is dropped", () => {
    const read = entries(SAMPLE);

    expect(read.map((entry) => entry.level)).toEqual(["INF", "WRN", "ERR", "ERR", "WRN"]);
    expect(read[2].text).toContain("Compat.Dtos.Of");
});

test("an error that names the plugin only in its trace fails the trial", () => {
    expect(verdict(SAMPLE, []).unexpected.map(first)).toEqual([
        "[21:14:05] [ERR] [9] Jellyfin.Api.Middleware.ExceptionMiddleware: Error processing request. URL GET /Users/Me.",
        "[21:14:07] [WRN] [9] Jellyfin.Plugin.Streamyfin.Api.StreamyfinController: Refused a device registration for 1f that carries no push token",
    ]);
});

test("an entry the repository expects is let through", () => {
    const known = [{ pattern: "carries no push token", why: "a registration with no token is sent on purpose" }];

    expect(verdict(SAMPLE, known).unexpected).toHaveLength(1);
});

test("an error of Jellyfin's own is shown and fails nothing", () => {
    const { unexpected, others } = verdict(SAMPLE, []);

    expect(others.map(first)).toEqual([expect.stringContaining("accessing the plugin manifest")]);
    expect(unexpected.map(first).join()).not.toContain("plugin manifest");
});

test("a line of information that names the plugin is nothing to report", () => {
    expect(verdict("[21:14:03] [INF] [1] PluginManager: Loaded plugin: Streamyfin 0.71.0.0", [])).toEqual({ unexpected: [], others: [] });
});

test("every entry the repository expects says why", () => {
    for (const { pattern, why } of require("../../scripts/trial/known-log-entries.json")) {
        expect(pattern.length).toBeGreaterThan(8);
        expect(why.length).toBeGreaterThan(8);
    }
});

test("what the repository expects of a push token is the refusal the table asks for, and nothing of the migration", () => {
    const known = require("../../scripts/trial/known-log-entries.json");
    const said = (from, message) => `[21:14:07] [WRN] [9] Jellyfin.Plugin.Streamyfin.${from}: ${message}`;
    const refused = said("Api.StreamyfinController", "Refused a device registration for 1f whose push token is 1048576 characters long");
    const failed = said("Db.PluginDatabase", "Could not remove the registrations whose push token is too long. This is tried again on the next start");
    const removed = said("Db.PluginDatabase", "Removed 2 device registration(s) whose push token is longer than 4096 characters");

    expect(verdict([refused, failed, removed].join("\n"), known).unexpected.map(first)).toEqual([failed, removed]);
});

test("Jellyfin 12 dates its entries to the millisecond, and they are read all the same", () => {
    const twelve = SAMPLE.replace(/^\[(\d\d:\d\d:\d\d)\]/gm, "[$1.114]");

    expect(entries(twelve).map((entry) => entry.level)).toEqual(["INF", "WRN", "ERR", "ERR", "WRN"]);
    expect(verdict(twelve, []).unexpected).toHaveLength(2);
});
