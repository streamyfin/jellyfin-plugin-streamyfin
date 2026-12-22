// The Application tab's own script saving, against a dashboard made of stubs. The shared module
// and the form are the real files; the shared module is a copy of its own, loaded under a query
// so it starts the way the dashboard starts it, reading the defaults a free setting shows,
// rather than the copy the other tests load without them.

import { afterAll, afterEach, beforeAll, describe, expect, spyOn, test } from "bun:test";
import { dashboard, versionedServer } from "./versioned-server.js";

const PAGES = new URL("../../Jellyfin.Plugin.Streamyfin/Pages/", import.meta.url).pathname;
const jsYaml = await import(`${PAGES}Libraries/js-yaml.min.js`);

const field = (key, control, title) => ({
    key, category: "Playback controls", group: "Skip and seek", title, description: "", control,
    lockable: true, minimum: null, maximum: null, step: null, options: null, dependsOn: null,
});
const FIELDS = [
    field("forwardSkipTime", "Number", "Forward skip time"),
    field("enableDoubleTapToSeek", "Toggle", "Double tap to seek"),
];
const DEFAULTS = {
    settings: { forwardSkipTime: { locked: false, value: 30 }, enableDoubleTapToSeek: { locked: false, value: false } },
};

// What the server holds as each test starts.
const STORED = () => ({ settings: { forwardSkipTime: { locked: false, value: 30 } }, other: { homePage: "Application" } });
let server;
const served = {};

const page = (name) => ({
    "shared.js": `${PAGES}shared.js?application-save`,
    "settings-form.js": `${PAGES}settings-form.js`,
    "js-yaml.js": `${PAGES}Libraries/js-yaml.min.js`,
})[name];

const ajax = async (request) => {
    const path = String(request.url);
    if (path.endsWith("streamyfin/config/default")) return { json: async () => ({ Value: jsYaml.dump(DEFAULTS) }) };
    if (path.endsWith("streamyfin/config/yaml")) return server.ajax(request);
    if (path.endsWith("streamyfin/v1/settings/form")) return { json: async () => FIELDS };
    return { json: async () => ({}) };
};

let shared;
let applicationTab;

beforeAll(async () => {
    for (const key of ["Streamyfin", "ApiClient", "Dashboard", "LibraryMenu"]) served[key] = window[key];
    for (const key of ["fetch"]) served[key] = globalThis[key];

    server = versionedServer(jsYaml, STORED());
    delete window.Streamyfin;
    window.ApiClient = {
        getUrl: (path) => page(/configurationpage\?name=(.+)$/.exec(path)?.[1]) ?? `http://server/${path}`,
        ajax,
        getCultures: async () => [],
        getInstalledPlugins: async () => [],
    };
    window.LibraryMenu = { setTabs() {} };
    globalThis.fetch = async () => new Response("{}");

    shared = await import(page("shared.js"));
    ({ default: applicationTab } = await import(`${PAGES}Application/index.js`));
});

afterAll(() => {
    for (const [key, value] of Object.entries(served)) {
        if (key === "fetch") globalThis.fetch = value;
        else window[key] = value;
    }
});

const mounted = [];
let alerts;

const show = async (view) => {
    view.dispatchEvent(new Event("viewshow"));
    for (let tries = 0; tries < 200 && !view.querySelector('#sf-editor .sf-row[data-key="forwardSkipTime"]'); tries += 1) {
        await new Promise((resolve) => setTimeout(resolve, 5));
    }
};

const open = async (from = STORED()) => {
    server = versionedServer(jsYaml, from);
    window.Dashboard = dashboard();
    alerts = window.Dashboard.alerts;
    // As the dashboard does, from what the server sent.
    shared.setYamlConfig(server.holds, server.version);
    const host = document.createElement("div");
    host.innerHTML = await Bun.file(`${PAGES}Application/index.html`).text();
    document.body.appendChild(host);
    mounted.push(host);
    const view = host.querySelector("[data-role='page']") ?? host;
    applicationTab(view);
    await show(view);
    return view;
};

afterEach(() => {
    for (const node of mounted.splice(0)) node.remove();
});

const state = (view, key, to) => view.querySelector(`.sf-row[data-key="${key}"] .sf-state button[data-state="${to}"]`).click();
const summary = (view) => view.querySelector("#sf-dock-summary").textContent;
const box = (view, key) => view.querySelector(`.sf-row[data-key="${key}"] [data-control]`);
const type = (view, key, value) => {
    const node = box(view, key);
    node.value = value;
    node.dispatchEvent(new Event("change", { bubbles: true }));
};
const settle = () => new Promise((resolve) => setTimeout(resolve, 20));
const save = async (view) => {
    view.querySelector("#sf-save").click();
    await settle();
};
const sent = (at) => jsYaml.load(server.posts[at].Value).settings;

describe("saving the Application tab", () => {
    // The answer marked the whole form saved, a change made while the save was on its way
    // included, and nothing ever sent that change.
    test("a change made while the save is on its way is still to save once it is stored", async () => {
        const view = await open();
        const release = server.hold();

        state(view, "forwardSkipTime", "locked");
        view.querySelector("#sf-save").click();
        state(view, "enableDoubleTapToSeek", "locked");
        release();
        await settle();

        expect(sent(0).enableDoubleTapToSeek).toBeUndefined();
        expect(summary(view)).toBe("1 unsaved");
    });

    test("a value put back while its save is on its way is still to save", async () => {
        const view = await open();
        const release = server.hold();

        type(view, "forwardSkipTime", "10");
        view.querySelector("#sf-save").click();
        type(view, "forwardSkipTime", "30");
        release();
        await settle();

        expect(box(view, "forwardSkipTime").value).toBe("30");
        expect(summary(view)).toBe("1 unsaved");
        await save(view);
        expect(server.stored().settings.forwardSkipTime.value).toBe(30);
    });

    // Shown again before the answer came, the tab showed the edit as saved, though it could still
    // be refused.
    test("a tab shown again while its save is on its way shows what the server holds, then the edit", async () => {
        const view = await open();
        const release = server.hold();

        type(view, "forwardSkipTime", "10");
        view.querySelector("#sf-save").click();
        view.dispatchEvent(new Event("viewhide"));
        await show(view);
        const before = box(view, "forwardSkipTime").value;
        release();
        await settle();

        expect(before).toBe("30");
        expect(box(view, "forwardSkipTime").value).toBe("10");
        expect(summary(view)).toBe("Nothing to save");
    });

    test("a tab shown again shows nothing of an edit that was refused", async () => {
        const view = await open();
        const release = server.hold();
        server.refuses = "No.";

        type(view, "forwardSkipTime", "10");
        view.querySelector("#sf-save").click();
        view.dispatchEvent(new Event("viewhide"));
        await show(view);
        release();
        await settle();

        expect(alerts).toEqual(["No."]);
        expect(box(view, "forwardSkipTime").value).toBe("30");
        expect(summary(view)).toBe("Nothing to save");
    });

    // The form sent every setting it draws, those nobody touched as they were when it was drawn;
    // then only the changed ones, but went on showing the old value of the others, which the next
    // click on one of them put back (#284).
    test("a setting changed elsewhere is shown, and locking it keeps the new value", async () => {
        const view = await open();
        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });

        state(view, "enableDoubleTapToSeek", "locked");
        await save(view);

        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("since this page read it");
        expect(box(view, "forwardSkipTime").value).toBe("60");
        expect(summary(view)).toBe("1 unsaved");

        await save(view);
        state(view, "forwardSkipTime", "locked");
        await save(view);

        expect(server.stored().settings).toEqual({
            forwardSkipTime: { locked: true, value: 60 },
            enableDoubleTapToSeek: { locked: true, value: false },
        });
        expect(alerts).toHaveLength(1);
    });

    test("the same setting changed on both sides is said, and the next Save puts this one in place", async () => {
        const view = await open();
        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });

        type(view, "forwardSkipTime", "10");
        await save(view);

        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("also changed and saved elsewhere");
        expect(server.stored().settings.forwardSkipTime.value).toBe(60);
        expect(box(view, "forwardSkipTime").value).toBe("10");

        await save(view);
        expect(server.stored().settings.forwardSkipTime.value).toBe(10);
        expect(alerts).toHaveLength(1);
    });

    // Told by another tab's save rather than by its own refusal.
    test("a setting changed under an edit is said before anything is sent, unless the edit was discarded", async () => {
        const view = await open();
        type(view, "forwardSkipTime", "10");
        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });
        shared.setYamlConfig(server.holds, server.version);

        await save(view);
        expect(server.posts).toEqual([]);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("also changed and saved elsewhere");

        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 50; });
        shared.setYamlConfig(server.holds, server.version);
        view.querySelector("#sf-discard").click();
        expect(box(view, "forwardSkipTime").value).toBe("50");

        state(view, "enableDoubleTapToSeek", "locked");
        await save(view);
        expect(alerts).toHaveLength(1);
        expect(server.posts).toHaveLength(1);
    });

    // A proxy that answers 504 once the server stored the save: the tab kept the change to save,
    // and Discard then showed the old value while the server held the new one.
    test("a save whose answer is lost, which the server stored, leaves only what was put back since to save", async () => {
        const view = await open();
        const release = server.hold();
        server.lost = true;
        const logged = spyOn(console, "error").mockImplementation(() => {});
        const { value } = box(view, "forwardSkipTime");

        try {
            type(view, "forwardSkipTime", "10");
            state(view, "enableDoubleTapToSeek", "locked");
            view.querySelector("#sf-save").click();
            type(view, "forwardSkipTime", value);
            release();
            await settle();
        } finally {
            logged.mockRestore();
        }

        expect(server.stored().settings.forwardSkipTime.value).toBe(10);
        expect(box(view, "forwardSkipTime").value).toBe(value);
        expect(summary(view)).toBe("1 unsaved");
        expect(alerts).toEqual([]);
    });

    // Save stayed enabled while the save was on its way, and a second click sent the same edit
    // again, which the answers then had to reconcile with itself.
    test("Save is held while its answer is on its way, and given back after it", async () => {
        const view = await open();
        const release = server.hold();

        state(view, "forwardSkipTime", "locked");
        view.querySelector("#sf-save").click();
        state(view, "enableDoubleTapToSeek", "locked");
        const whileOnItsWay = view.querySelector("#sf-save").disabled;
        release();
        await settle();

        expect(whileOnItsWay).toBe(true);
        expect(server.posts).toHaveLength(1);
        expect(view.querySelector("#sf-save").disabled).toBe(false);
    });

    // The form sends every setting, the ones it does not draw as they were when it was drawn:
    // one another tab changed since, its save then refused and put back, was sent again.
    test("a setting the tab does not draw is sent as the server holds it when Save is clicked", async () => {
        const view = await open({ ...STORED(), settings: { ...STORED().settings, notDrawn: { locked: false, value: 1 } } });
        server.elsewhere((config) => { config.settings.notDrawn.value = 2; });
        shared.setYamlConfig(server.holds, server.version);

        state(view, "forwardSkipTime", "locked");
        await save(view);

        expect(sent(0).notDrawn).toEqual({ locked: false, value: 2 });
    });

    // The answer marked the form the page held then, and a tab left meanwhile holds none: the
    // click's handler threw, which the dashboard logs.
    test("a tab left before its save is answered takes the answer without an error", async () => {
        const view = await open();
        const release = server.hold();
        const logged = spyOn(console, "error").mockImplementation(() => {});

        let errors;
        try {
            state(view, "forwardSkipTime", "locked");
            view.querySelector("#sf-save").click();
            view.dispatchEvent(new Event("viewhide"));
            release();
            await settle();
            errors = logged.mock.calls.map((call) => String(call[0]));
        } finally {
            logged.mockRestore();
        }

        expect(errors).toEqual([]);
        expect(server.stored().settings.forwardSkipTime.locked).toBe(true);
    });
});
