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
        "[21:14:07] [WRN] [9] Jellyfin.Plugin.Streamyfin.Api.StreamyfinController: Refused a device registration for 1f whose push token is 1048576 characters long",
    ]);
});

test("an entry the repository expects is let through", () => {
    const known = [{ pattern: "whose push token is", why: "the table sends a push token of a megabyte" }];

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
