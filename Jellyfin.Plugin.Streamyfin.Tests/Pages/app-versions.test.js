// Which app reads a setting, and how many of the server's devices run it: the line above the
// settings, and the sentence under the ones not every device reads.

import { afterAll, afterEach, describe, expect, test } from "bun:test";
import { createForm } from "../../Jellyfin.Plugin.Streamyfin/Pages/settings-form.js";

window.ApiClient ??= { getUrl: (path) => `http://server/${path}` };
window.Streamyfin ??= { shared: true };

const { appReads, devicesOf, drawSeen, readDevices, forgetKept } = await import("../../Jellyfin.Plugin.Streamyfin/Pages/shared.js");

const ALEX = "11111111111111111111111111111111";
const SAM = "22222222222222222222222222222222";
const answer = (users, latest = "0.55.2") => ({ days: 30, latest, users });

describe("the devices of some people", () => {
    const all = answer({ [ALEX]: { "0.55.2": 2, "0.56.0": 1 }, [SAM]: { "0.55.2": 1, "0.54.1": 1 } });

    test("are everyone's when nobody is named, by version", () => {
        expect(devicesOf(all)).toEqual({ days: 30, latest: "0.55.2", total: 5, versions: { "0.55.2": 3, "0.56.0": 1, "0.54.1": 1 } });
    });

    test("are those of the people named, however their id is written", () => {
        expect(devicesOf(all, ["11111111-1111-1111-1111-111111111111"])).toMatchObject({ total: 3, versions: { "0.55.2": 2, "0.56.0": 1 } });
        expect(devicesOf(all, ["99999999999999999999999999999999"])).toMatchObject({ total: 0, versions: {} });
        expect(devicesOf(all, [])).toMatchObject({ total: 0 });
    });

    test("are unknown when the server did not say", () => {
        expect(devicesOf(null, [ALEX])).toBeNull();
    });
});

describe("the sentence under a setting", () => {
    // Twelve devices, of which `newer` run 0.56.0 and the others 0.55.2.
    const twelve = (newer) => devicesOf(answer({ [ALEX]: { "0.56.0": newer, "0.55.2": 12 - newer } }));
    const nobody = devicesOf(answer({}));
    const SINCE = { since: "0.56.0" };
    const READ = "Read by the app 0.56 and later.";
    const NOTHING = "It changes nothing for now.";

    test("is not there for a setting every app reads", () => {
        for (const state of ["free", "suggested", "locked"]) {
            for (const seen of [twelve(0), nobody, null]) expect(appReads({ unread: false }, state, seen)).toBeNull();
        }
    });

    test("is not there once every device reads it", () => {
        for (const state of ["free", "suggested", "locked"]) expect(appReads(SINCE, state, twelve(12))).toBeNull();
    });

    test("counts the devices on a setting some read, once it is set", () => {
        expect(appReads(SINCE, "free", twelve(1))).toBeNull();
        for (const state of ["suggested", "locked"]) {
            expect(appReads(SINCE, state, twelve(1))).toEqual({ text: `${READ} Devices that run it: 1 of 12.`, warn: false });
        }
    });

    test("warns on a setting no device reads, once it is set", () => {
        expect(appReads(SINCE, "free", twelve(0))).toEqual({ text: `${READ} Devices that run it: 0 of 12.`, warn: false });
        for (const state of ["suggested", "locked"]) {
            expect(appReads(SINCE, state, twelve(0))).toEqual({ text: `${READ} Devices that run it: 0 of 12. ${NOTHING}`, warn: true });
        }
    });

    // The app still carries a locked one over to the setting that replaced it.
    test("always says a retired setting is one, and never that it changes nothing", () => {
        const retired = { until: "0.56.0" };
        for (const state of ["free", "suggested", "locked"]) {
            expect(appReads(retired, state, twelve(1))).toEqual({ text: "Read by the app before 0.56. Devices that run it: 11 of 12.", warn: false });
            expect(appReads(retired, state, twelve(12))).toEqual({ text: "Read by the app before 0.56. Devices that run it: 0 of 12.", warn: false });
            expect(appReads(retired, state, nobody)).toEqual({ text: "Read by the app before 0.56.", warn: false });
        }
    });

    test("says a setting no app reads, whatever the devices", () => {
        for (const seen of [twelve(0), nobody, null]) {
            expect(appReads({ unread: true }, "free", seen)).toEqual({ text: "No app reads it yet.", warn: false });
            expect(appReads({ unread: true }, "locked", seen)).toEqual({ text: `No app reads it yet. ${NOTHING}`, warn: true });
        }
    });

    test("with no device to count, says only what needs an app newer than the last one released", () => {
        for (const state of ["free", "locked"]) {
            expect(appReads(SINCE, state, nobody)).toEqual({ text: READ, warn: false });
            expect(appReads({ since: "0.55.0" }, state, nobody)).toBeNull();
            expect(appReads({ since: "0.55.2" }, state, nobody)).toBeNull();
            expect(appReads({ since: ">0.55.2" }, state, nobody)).toEqual({ text: "Read by apps newer than 0.55.2.", warn: false });
        }
    });

    test("without the server's answer, says only what depends on no device", () => {
        expect(appReads(SINCE, "locked", null)).toBeNull();
        expect(appReads({ until: "0.56.0" }, "locked", null)).toEqual({ text: "Read by the app before 0.56.", warn: false });
    });

    test("compares versions as numbers, and shortens one that ends in zero", () => {
        const seen = devicesOf(answer({ [ALEX]: { "0.55.2": 1, "0.55.10": 1, "0.100.0": 1 } }));

        expect(appReads({ since: "0.55.10" }, "locked", seen).text).toBe("Read by the app 0.55.10 and later. Devices that run it: 2 of 3.");
        expect(appReads({ since: "0.56.0" }, "locked", seen).text).toBe(`${READ} Devices that run it: 1 of 3.`);
        expect(appReads({ since: "1.0.0" }, "free", seen).text).toBe("Read by the app 1.0 and later. Devices that run it: 0 of 3.");
    });

    // develop still carries the last tag's version, so the next one has no number yet.
    test("counts the devices past the last release for a version not numbered yet", () => {
        const seen = devicesOf(answer({ [ALEX]: { "0.55.2": 2, "0.55.3": 1 } }));

        expect(appReads({ since: ">0.55.2" }, "locked", seen).text).toBe("Read by apps newer than 0.55.2. Devices that run it: 1 of 3.");
        expect(appReads({ until: ">0.55.2" }, "locked", seen).text).toBe("Read by the app before 0.55.3. Devices that run it: 2 of 3.");
    });

    test("does not say a setting the server acts on changes nothing", () => {
        expect(appReads({ since: "0.56.0", server: true }, "locked", twelve(0)))
            .toEqual({ text: `${READ} Devices that run it: 0 of 12.`, warn: false });
    });
});

describe("the line above the settings", () => {
    const drawn = (seen, whose) => {
        const line = document.createElement("p");
        line.hidden = true;
        drawSeen(line, seen, whose);
        return line;
    };
    const some = devicesOf(answer({ [ALEX]: { "0.54.1": 1, "0.55.2": 11 } }));
    const none = devicesOf(answer({}));

    test("counts the devices and lists their versions, newest first", () => {
        const line = drawn(some);

        expect(line.hidden).toBe(false);
        expect(line.textContent).toBe("Devices seen with the Streamyfin app in the last 30 days: 12 0.55.2\u00a0×\u00a011 · 0.54.1\u00a0×\u00a01");
    });

    test("says whose devices they are", () => {
        expect(drawn(some, "group").textContent).toStartWith("Devices of this group seen with the Streamyfin app in the last 30 days: 12");
        expect(drawn(some, "user").textContent).toStartWith("Devices of this person seen with the Streamyfin app in the last 30 days: 12");
    });

    test("says there is none", () => {
        expect(drawn(none).textContent).toBe("No device has used the Streamyfin app on this server in the last 30 days.");
        expect(drawn(none, "group").textContent).toBe("No device of this group has used the Streamyfin app in the last 30 days.");
        expect(drawn(none, "user").textContent).toBe("No device of this person has used the Streamyfin app in the last 30 days.");
    });

    test("is not there without the server's answer, and is drawn over rather than added to", () => {
        const line = drawn(some);
        drawSeen(line, none);
        expect(line.textContent).toStartWith("No device");
        drawSeen(line, null);
        expect(line.hidden).toBe(true);
    });
});

describe("asking the server", () => {
    const before = window.ApiClient;
    afterAll(() => { window.ApiClient = before; });
    afterEach(() => forgetKept());

    const answering = (ajax) => { window.ApiClient = { getUrl: (path) => path, ajax }; };

    test("gives its answer", async () => {
        const asked = [];
        answering(async ({ url }) => { asked.push(url); return { json: async () => answer({}) }; });

        expect(await readDevices()).toEqual(answer({}));
        expect(asked).toEqual(["streamyfin/v1/devices/versions"]);
    });

    test("gives nothing when it refuses, or answers something else", async () => {
        answering(async () => { throw new Response("", { status: 500 }); });
        expect(await readDevices()).toBeNull();
        forgetKept();
        answering(async () => ({ json: async () => ({}) }));
        expect(await readDevices()).toBeNull();
    });
});

describe("a row of the form", () => {
    const field = (key, extra = {}) => ({
        key, category: "Playback controls", group: "Quality", title: key, description: `About ${key}`, control: "Toggle",
        lockable: true, minimum: null, maximum: null, step: null, options: [], dependsOn: null, unread: false, ...extra,
    });
    const FIELDS = [field("neverTranscodeAtMax", { since: "0.56.0" }), field("forwardSkip"), field("quality", { control: "Number", since: "0.56.0" })];
    const seen = (users) => (one, state) => appReads(one, state, devicesOf(answer(users)));
    const OLD = { [ALEX]: { "0.55.2": 2 } };

    let mount;
    const formOf = (options = {}) => {
        mount = document.createElement("div");
        document.body.appendChild(mount);
        return createForm(mount, { fields: FIELDS, reads: seen(OLD), ...options });
    };
    afterEach(() => mount.remove());
    const rowOf = (key) => mount.querySelector(`.sf-row[data-key="${key}"]`);
    const line = (key) => rowOf(key).querySelector(".sf-reads");

    test("carries the sentence under its description, and nothing where there is none", () => {
        formOf();

        expect(line("neverTranscodeAtMax").textContent).toBe("Read by the app 0.56 and later. Devices that run it: 0 of 2.");
        expect(line("neverTranscodeAtMax").previousElementSibling.className).toBe("sf-desc");
        expect(line("forwardSkip").hidden).toBe(true);
    });

    // Hidden descriptions are for who knows the settings, not for who locks one nothing reads.
    test("keeps it with the descriptions hidden", async () => {
        const css = await Bun.file(new URL("../../Jellyfin.Plugin.Streamyfin/Pages/settings-form.css", import.meta.url)).text();
        const style = document.createElement("style");
        style.textContent = css;
        document.head.appendChild(style);
        document.body.classList.add("sf-page");
        formOf({ terse: true });

        expect(getComputedStyle(rowOf("neverTranscodeAtMax").querySelector(".sf-desc")).display).toBe("none");
        expect(getComputedStyle(line("neverTranscodeAtMax")).display).not.toBe("none");

        document.body.classList.remove("sf-page");
        style.remove();
    });

    test("follows its state", () => {
        const form = formOf();
        const warned = () => line("neverTranscodeAtMax").classList.contains("is-warn");

        expect(warned()).toBe(false);
        form.set("neverTranscodeAtMax", "locked");
        expect(warned()).toBe(true);
        expect(line("neverTranscodeAtMax").textContent).toEndWith("It changes nothing for now.");
        expect(line("neverTranscodeAtMax").querySelector("svg")).not.toBeNull();
        form.set("neverTranscodeAtMax", "free");
        expect(warned()).toBe(false);
        expect(line("neverTranscodeAtMax").querySelector("svg")).toBeNull();
    });

    test("follows a value typed into it, before the field is left", () => {
        formOf();
        const typed = rowOf("quality").querySelector("[data-control]");
        typed.value = "4";
        typed.dispatchEvent(new Event("input", { bubbles: true }));

        expect(line("quality").classList.contains("is-warn")).toBe(true);
    });

    test("follows the people counted", () => {
        const form = formOf();
        form.set("neverTranscodeAtMax", "locked");
        form.setReads(seen({ ...OLD, [SAM]: { "0.56.0": 1 } }));

        expect(line("neverTranscodeAtMax").textContent).toBe("Read by the app 0.56 and later. Devices that run it: 1 of 3.");
    });

    test("is found by it", () => {
        const form = formOf();
        form.search("0.56");

        expect(rowOf("neverTranscodeAtMax").hidden).toBe(false);
        expect(rowOf("forwardSkip").hidden).toBe(true);
    });

    // Ticking a member on the Targeting tab changes the counts under a search already typed.
    test("is found as it reads now, once the devices change", () => {
        const form = formOf();
        form.search("0 of 2");
        expect(rowOf("neverTranscodeAtMax").hidden).toBe(false);

        form.setReads(seen({ ...OLD, [SAM]: { "0.56.0": 1 } }));
        expect(rowOf("neverTranscodeAtMax").hidden).toBe(true);

        form.setReads(seen(OLD));
        expect(rowOf("neverTranscodeAtMax").hidden).toBe(false);
    });
});
