// Asking the person before doing something they cannot undo.
//
// Measured on throwaway servers running 10.11.11 and 12.0.0: the dashboard's own
// `Dashboard.confirm(message, title, callback)` returns undefined and answers through the
// callback, `true` for yes and `false` for no. Reading its return value therefore reads
// every cancelled confirmation as a yes, which is what deleted a settings group when the
// administrator clicked Annuler.

import { afterEach, beforeEach, describe, expect, spyOn, test } from "bun:test";
import { dashboard, versionedServer } from "./versioned-server.js";

// shared.js asks the dashboard for its address as it loads, and loads the configuration
// unless a page has already done it, so both are in place before the module is.
window.ApiClient = { getUrl: (path) => `http://server/${path}` };
window.Streamyfin = { shared: true };

const {
    confirmed,
    drawLegend,
    flag,
    forgetKept,
    getConfig,
    KEPT_DESCRIPTIONS,
    keyedEventListener,
    paintDisplaySwitches,
    readKept,
    REREAD,
    same,
    saveConfigWith,
    saveYamlConfig,
    setOnConfigUpdatedListener,
    setYamlConfig,
    tools,
    warmKept,
    wireDisplaySwitches,
} = await import("../../Jellyfin.Plugin.Streamyfin/Pages/shared.js");

// The library the dashboard loads as js-yaml.js, so what is read and written here is what
// the pages read and write.
const jsYaml = await import("../../Jellyfin.Plugin.Streamyfin/Pages/Libraries/js-yaml.min.js");

afterEach(() => {
    delete window.Dashboard;
    delete window.confirm;
});

describe("confirmed", () => {
    test("a dashboard that answers through its callback is believed", async () => {
        const asked = [];
        window.Dashboard = {
            confirm(message, title, callback) {
                asked.push({ message, title });
                callback(false);
            },
        };

        expect(await confirmed("Delete the group?")).toBe(false);
        expect(asked).toEqual([{ message: "Delete the group?", title: "Streamyfin" }]);

        window.Dashboard.confirm = (message, title, callback) => callback(true);

        expect(await confirmed("Delete the group?")).toBe(true);
    });

    test("a dashboard that hands back a promise is believed too", async () => {
        window.Dashboard = { confirm: () => Promise.resolve() };
        expect(await confirmed("Go ahead?")).toBe(true);

        window.Dashboard = { confirm: () => Promise.reject(new Error("no")) };
        expect(await confirmed("Go ahead?")).toBe(false);
    });

    test("the first answer is the one, whichever shape it arrives in", async () => {
        window.Dashboard = {
            confirm(message, title, callback) {
                callback(false);
                return Promise.resolve();
            },
        };

        expect(await confirmed("Delete the group?")).toBe(false);
    });

    test("without a dashboard it is the browser's own question", async () => {
        delete window.Dashboard;
        window.confirm = () => false;

        expect(await confirmed("Delete the group?")).toBe(false);

        window.confirm = () => true;

        expect(await confirmed("Delete the group?")).toBe(true);
    });

    test("a dashboard that never answers never says yes", async () => {
        window.Dashboard = { confirm: () => undefined };

        const answer = await Promise.race([
            confirmed("Delete the group?"),
            new Promise((resolve) => setTimeout(() => resolve("still waiting"), 50)),
        ]);

        expect(answer).toBe("still waiting");
    });
});

// The Descriptions and Keys switches were on the Application tab only, Descriptions alone
// on Targeting, and neither on Notifications, so an administrator could hide the keys
// on one tab and find them everywhere else.
describe("the display switches", () => {
    const view = (...ids) => {
        const root = document.createElement("div");
        for (const id of ids) {
            const button = document.createElement("button");
            button.id = id;
            button.innerHTML = '<span class="sf-pip"></span>';
            root.appendChild(button);
        }
        return root;
    };

    afterEach(() => window.localStorage.clear());

    test("show the remembered choice and hand it over at once", () => {
        window.localStorage.setItem("streamyfin.admin.descriptions", "off");
        const root = view("sf-terse", "sf-keys");
        const applied = [];

        wireDisplaySwitches(root, undefined, (choice) => applied.push(choice));

        expect(applied).toEqual([{ descriptions: false, keys: false, legend: true }]);
        expect(root.querySelector("#sf-terse").getAttribute("aria-pressed")).toBe("false");
        expect(root.querySelector("#sf-terse .sf-pip").textContent).toBe("OFF");
    });

    test("a click flips one switch, remembers it, and hands both over", () => {
        const root = view("sf-terse", "sf-keys");
        const applied = [];
        wireDisplaySwitches(root, undefined, (choice) => applied.push(choice));

        root.querySelector("#sf-keys").click();

        expect(applied.at(-1)).toEqual({ descriptions: true, keys: true, legend: true });
        expect(window.localStorage.getItem("streamyfin.admin.keys")).toBe("on");
        expect(root.querySelector("#sf-keys .sf-pip").textContent).toBe("ON");
    });

    test("one tab's choice is the next tab's", () => {
        const first = view("sf-terse");
        wireDisplaySwitches(first, undefined, () => {});
        first.querySelector("#sf-terse").click();

        const applied = [];
        paintDisplaySwitches(view("sf-terse", "sf-keys"), (choice) => applied.push(choice));

        expect(applied).toEqual([{ descriptions: false, keys: false, legend: true }]);
    });

    test("a click applies what was clicked even when storage refuses it", () => {
        const root = view("sf-terse", "sf-keys");
        const applied = [];
        wireDisplaySwitches(root, undefined, (choice) => applied.push(choice));
        const setItem = Storage.prototype.setItem;
        Storage.prototype.setItem = () => { throw new Error("full"); };
        try {
            root.querySelector("#sf-terse").click();
        } finally {
            Storage.prototype.setItem = setItem;
        }

        expect(root.querySelector("#sf-terse").getAttribute("aria-pressed")).toBe("false");
        expect(applied.at(-1)).toEqual({ descriptions: false, keys: false, legend: true });
    });

    // Notifications wires its switches once and repaints them on each showing. A click
    // after another tab had changed the other switch applied that switch's old value.
    test("a click after another tab's change applies both switches as shown", () => {
        const root = view("sf-terse", "sf-keys");
        const applied = [];
        wireDisplaySwitches(root, undefined, (choice) => applied.push(choice));

        window.localStorage.setItem("streamyfin.admin.descriptions", "off");
        paintDisplaySwitches(root, () => {});
        root.querySelector("#sf-keys").click();

        expect(applied.at(-1)).toEqual({ descriptions: false, keys: true, legend: true });
    });

    // The Targeting tab's events card is outside the form, and kept its help text with
    // Descriptions off.
    test("a card that follows the switches hides its help and its keys with them", () => {
        const root = view("sf-terse", "sf-keys");
        const card = document.createElement("section");
        card.setAttribute("data-sf-follows-display", "");
        root.appendChild(card);
        wireDisplaySwitches(root, undefined, () => {});

        expect(card.classList.contains("is-terse")).toBe(false);
        expect(card.classList.contains("is-keyless")).toBe(true);

        root.querySelector("#sf-terse").click();
        root.querySelector("#sf-keys").click();

        expect(card.classList.contains("is-terse")).toBe(true);
        expect(card.classList.contains("is-keyless")).toBe(false);
    });

    // A tab of its own, with the banner naming it.
    const tab = (name, ...ids) => {
        const root = view(...ids);
        const banner = document.createElement("div");
        banner.setAttribute("data-sf-legend-banner", name);
        const cross = document.createElement("button");
        cross.setAttribute("data-sf-legend-close", "");
        banner.appendChild(cross);
        root.appendChild(banner);
        return { root, banner, cross };
    };

    test("the Legend switch shows and hides its own tab's banner", () => {
        const application = tab("Application", "sf-terse", "sf-legend-toggle");
        wireDisplaySwitches(application.root, undefined, () => {});

        expect(application.banner.hidden).toBe(false);
        application.root.querySelector("#sf-legend-toggle").click();
        expect(application.banner.hidden).toBe(true);
        expect(window.localStorage.getItem("streamyfin.admin.legend.Application")).toBe("off");

        application.root.querySelector("#sf-legend-toggle").click();
        expect(application.banner.hidden).toBe(false);
    });

    // Closed on one tab, the legend stays on the others, and stays closed on that one.
    test("the cross closes the banner on its own tab only, and that tab remembers it", () => {
        const application = tab("Application", "sf-terse", "sf-legend-toggle");
        const applied = [];
        wireDisplaySwitches(application.root, undefined, (choice) => applied.push(choice));

        application.cross.click();

        expect(application.banner.hidden).toBe(true);
        expect(application.root.querySelector("#sf-legend-toggle").getAttribute("aria-pressed")).toBe("false");
        expect(applied.at(-1)).toMatchObject({ descriptions: true, legend: false });

        const targeting = tab("Targeting", "sf-legend-toggle");
        paintDisplaySwitches(targeting.root, () => {});
        expect(targeting.banner.hidden).toBe(false);
        expect(targeting.root.querySelector("#sf-legend-toggle .sf-pip").textContent).toBe("ON");

        const again = tab("Application", "sf-legend-toggle");
        paintDisplaySwitches(again.root, () => {});
        expect(again.banner.hidden).toBe(true);
    });

    test("a view without one of the switches is still wired", () => {
        const root = view("sf-terse");
        const applied = [];

        wireDisplaySwitches(root, undefined, (choice) => applied.push(choice));
        root.querySelector("#sf-terse").click();

        expect(applied.at(-1)).toEqual({ descriptions: false, keys: false, legend: true });
    });
});

// The banner that explains the three states can be closed for good, and nothing said what
// a box with a dash meant.
describe("the legend", () => {
    const items = (mount) => [...mount.querySelectorAll(".sf-legend-item")].map((item) => item.textContent);
    const headings = (mount) => [...mount.querySelectorAll(".sf-legend-h")].map((heading) => heading.textContent);

    test("names the three states and the three boxes, each in the shape the rows use", () => {
        const mount = document.createElement("div");

        drawLegend(mount);

        expect(headings(mount)).toEqual(["How a setting reaches users", "What a box says"]);
        expect(items(mount)).toEqual([
            "Free each user decides",
            "Suggested your value, set once as each user's starting point",
            "Locked your value, and users cannot change it",
            "On",
            "Off",
            "Not set the app uses its own default",
        ]);
        expect([...mount.querySelectorAll(".sf-edge")].map((edge) => edge.className)).toEqual([
            "sf-edge is-free",
            "sf-edge is-suggested",
            "sf-edge is-locked",
        ]);
        const boxes = mount.querySelectorAll("input.sf-check");
        expect([...boxes].map((box) => [box.checked, box.indeterminate, box.disabled])).toEqual([
            [true, false, true],
            [false, false, true],
            [false, true, true],
        ]);
        expect(mount.querySelector(".sf-legend-note").textContent).toContain("Only what you set here travels");
    });

    // On a level there is no Free and nothing unset: a setting is listed there or the
    // level above decides it.
    test("on a level, says what a level does", () => {
        const mount = document.createElement("div");

        drawLegend(mount, { kind: "level" });

        expect(items(mount)).toContain("Not listed the level above decides");
        expect(items(mount).some((text) => text.startsWith("Free"))).toBe(false);
        expect(mount.querySelectorAll("input.sf-check")).toHaveLength(2);
        expect(mount.querySelector(".sf-legend-note")).toBeNull();
    });

    // Notifications and Home have boxes and nothing free or locked.
    test("where nothing is free or locked, says what a box says and nothing else", () => {
        const mount = document.createElement("div");

        drawLegend(mount, { kind: "boxes" });

        expect(headings(mount)).toEqual(["What a box says"]);
        expect(items(mount)).toEqual(["On", "Off"]);
        expect(mount.classList.contains("is-single")).toBe(true);
    });

    test("is drawn once however often the page is shown", () => {
        const mount = document.createElement("div");

        drawLegend(mount);
        drawLegend(mount);

        expect(mount.querySelectorAll(".sf-legend-item")).toHaveLength(6);
    });
});

// Moving between tabs asked for the same descriptions again each time, one round trip
// after another, which a phone or a VPN turns into most of a second per tab.
describe("answers kept between tabs", () => {
    let asked;

    beforeEach(() => {
        asked = [];
        forgetKept();
        window.ApiClient.ajax = async ({ type = "GET", url }) => {
            asked.push(`${type} ${url.replace("http://server/", "")}`);
            return { json: async () => (type === "POST" ? { Error: false, Value: "{}" } : { fields: [{ key: "forwardSkipTime" }] }) };
        };
    });

    afterEach(() => {
        delete window.ApiClient.ajax;
    });

    test("a description asked for twice is fetched once, and each caller gets its own copy", async () => {
        const first = await readKept("streamyfin/v1/settings/form");
        first.fields.push({ key: "changed by the first page" });

        const second = await readKept("streamyfin/v1/settings/form");

        expect(asked).toEqual(["GET streamyfin/v1/settings/form"]);
        expect(second.fields).toEqual([{ key: "forwardSkipTime" }]);
    });

    test("one older than it may be is asked for again", async () => {
        await readKept("streamyfin/v1/settings/form");
        await readKept("streamyfin/v1/settings/form", 0);

        expect(asked).toHaveLength(2);
    });

    test("a failed answer is not kept", async () => {
        window.ApiClient.ajax = async ({ url }) => {
            asked.push(url);
            throw new Error("offline");
        };

        await expect(readKept("streamyfin/v1/settings/form")).rejects.toThrow("offline");
        await expect(readKept("streamyfin/v1/settings/form")).rejects.toThrow("offline");

        expect(asked).toHaveLength(2);
    });

    test("a save forgets them, so nothing read before it is shown after", async () => {
        window.Dashboard = { showLoadingMsg() {}, hideLoadingMsg() {}, processPluginConfigurationUpdateResult() {}, alert() {} };
        tools.jsYaml = { dump: (value) => JSON.stringify(value), load: (text) => JSON.parse(text) };
        setYamlConfig(JSON.stringify({ settings: {} }));
        await readKept("streamyfin/v1/settings/form");

        expect(await saveConfigWith((config) => config)).toBe(true);
        await readKept("streamyfin/v1/settings/form");

        expect(asked).toEqual(["GET streamyfin/v1/settings/form", "POST streamyfin/config/yaml", "GET streamyfin/v1/settings/form"]);
    });

    test("warming asks once for what each other tab starts with", async () => {
        warmKept();
        warmKept();
        await Promise.all(KEPT_DESCRIPTIONS.map((path) => readKept(path)));

        expect(asked).toEqual(KEPT_DESCRIPTIONS.map((path) => `GET ${path}`));
    });
});

// The server writes its document back through YamlDotNet without a member that is null or empty,
// an empty string or map included, and writes a string such as 5.1 or true without quotes, which
// js-yaml then reads as a number or a boolean. The page compares a setting as it is written back.
describe("comparing a setting as the server writes it back", () => {
    test("a member that is null, an empty list, an empty string or an empty map is one left out", () => {
        expect(same({ locked: false, value: null }, { locked: false })).toBe(true);
        expect(same({ value: [], locked: false }, { locked: false })).toBe(true);
        expect(same({ value: { custom: { endpoint: "" } } }, { value: { custom: {} } })).toBe(true);
        expect(same({ value: { custom: {} } }, {})).toBe(true);
        expect(same({ locked: false, value: "x" }, { locked: false })).toBe(false);
    });

    test("a string the server writes without quotes is the number or the boolean read back", () => {
        expect(same({ value: "5.1" }, { value: 5.1 })).toBe(true);
        expect(same({ value: "true" }, { value: true })).toBe(true);
        expect(same({ value: "5.1" }, { value: 5 })).toBe(false);
    });

    test("a list keeps its empty and null items, which are not members", () => {
        expect(same(["", null], [])).toBe(false);
        expect(same({ locked: true, value: { b: 1, a: 2 } }, { value: { a: 2, b: 1 }, locked: true })).toBe(true);
    });
});

// Every tab saves the whole configuration, made from what the server last said it holds plus what
// was changed on that tab. The server refuses one made from an older configuration, and the page
// then reads it again and says so, rather than going over what was saved elsewhere (#284).
describe("saving", () => {
    const FULL = {
        settings: { forwardSkipTime: { locked: false, value: 30 }, rewindSkipTime: { locked: false, value: 15 } },
        notifications: { itemAdded: { enabled: true } },
        other: { homePage: "Application" },
    };
    const NOT_READ = "Nothing was saved: the configuration could not be read from the server. Reload the page to try again.";
    const skip = (key, value) => (config) => ({ ...config, settings: { ...config.settings, [key]: { locked: false, value } } });
    let server;
    let alerts;
    let heard;
    let logged;
    let yamlBefore;

    beforeEach(() => {
        yamlBefore = tools.jsYaml;
        tools.jsYaml = jsYaml;
        heard = [];
        server = versionedServer(jsYaml, FULL);
        window.ApiClient.ajax = server.ajax;
        window.Dashboard = dashboard();
        alerts = window.Dashboard.alerts;
        logged = spyOn(console, "error").mockImplementation(() => {});
        setYamlConfig(server.holds, server.version);
        setOnConfigUpdatedListener("save-test", (config, raw, cause) => heard.push({ config, raw, cause }));
    });

    afterEach(() => {
        logged.mockRestore();
        setOnConfigUpdatedListener("save-test", undefined);
        setOnConfigUpdatedListener("throws", undefined);
        delete window.ApiClient.ajax;
        setYamlConfig(undefined);
        tools.jsYaml = yamlBefore;
    });

    test("what the server stored is what the page holds, and every tab hears of it once, with whose save it was", async () => {
        const under = flag();
        server.keep = (yaml) => jsYaml.dump({ ...jsYaml.load(yaml), added: { by: "the server" } });

        expect(await saveConfigWith(skip("forwardSkipTime", 10), under)).toBe(true);

        expect(getConfig()).toEqual({ ...skip("forwardSkipTime", 10)(FULL), added: { by: "the server" } });
        expect(heard).toEqual([{ config: getConfig(), raw: server.holds, cause: under }]);
        expect(server.reads).toBe(0);
        expect(alerts).toEqual([]);
    });

    test("one save after the other is each made from the version before it", async () => {
        const read = server.version;
        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(true);
        const first = server.version;
        expect(await saveConfigWith(skip("rewindSkipTime", 5))).toBe(true);

        expect(server.posts.map(({ Version }) => Version)).toEqual([read, first]);
        expect(server.stored()).toEqual({
            ...FULL,
            settings: { forwardSkipTime: { locked: false, value: 10 }, rewindSkipTime: { locked: false, value: 5 } },
        });
    });

    // The server says where a document it refuses goes wrong in the document the page wrote from
    // the configuration, which nobody sees: the Yaml tab's own text is read and written again
    // before it is sent.
    test("a document refused for what it holds is said without the place, and nothing moves", async () => {
        server.refuses = "Line 1, column 1: Property 'setings' not found on type 'Config'.";

        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(false);

        expect(alerts).toEqual(["Property 'setings' not found on type 'Config'."]);
        expect(getConfig()).toEqual(FULL);
        expect(heard).toEqual([]);
        expect(server.reads).toBe(0);
    });

    test("a configuration changed elsewhere is read again and said, and the next save is made from it", async () => {
        server.elsewhere((config) => { config.settings.rewindSkipTime.value = 5; });
        const theirs = server.stored();

        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(false);

        expect(server.stored()).toEqual(theirs);
        expect(getConfig()).toEqual(theirs);
        expect(heard.map(({ cause }) => cause)).toEqual([REREAD]);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("was changed and saved elsewhere since this page read it");

        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(true);
        expect(server.stored()).toEqual(skip("forwardSkipTime", 10)(theirs));
        expect(alerts).toHaveLength(1);
    });

    test("what a tab finds changed under its own edit, as it is read again, is what is said", async () => {
        const under = flag();
        setOnConfigUpdatedListener("save-test", () => under.raise());
        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });

        expect(await saveConfigWith(skip("forwardSkipTime", 10), under)).toBe(false);

        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("what you changed here was also changed and saved elsewhere");
        // Said once: the next save is the administrator's answer.
        setOnConfigUpdatedListener("save-test", undefined);
        expect(await saveConfigWith(skip("forwardSkipTime", 10), under)).toBe(true);
    });

    test("a tab that knows already says it before anything is sent, once", async () => {
        const under = flag();
        under.raise();

        expect(await saveConfigWith(skip("forwardSkipTime", 10), under)).toBe(false);

        expect(server.posts).toEqual([]);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("what you changed here was also changed and saved elsewhere");
        expect(await saveConfigWith(skip("forwardSkipTime", 10), under)).toBe(true);
    });

    // A proxy that gives up once the server stored it: read again, it is this tab's own save.
    test("an answer that never came is a save all the same when the server holds what was sent", async () => {
        const under = flag();
        server.lost = true;

        expect(await saveConfigWith(skip("forwardSkipTime", 10), under)).toBe(true);

        expect(heard).toEqual([{ config: skip("forwardSkipTime", 10)(FULL), raw: server.holds, cause: under }]);
        expect(alerts).toEqual([]);
    });

    test("an answer that never came is said as such when the server holds something else", async () => {
        const under = flag();
        setOnConfigUpdatedListener("save-test", (config, raw, cause) => {
            heard.push(cause);
            under.raise();
        });
        server.keep = () => jsYaml.dump(skip("forwardSkipTime", 60)(FULL));
        server.lost = true;

        expect(await saveConfigWith(skip("forwardSkipTime", 10), under)).toBe(false);

        expect(heard).toEqual([REREAD]);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("cannot tell whether that was saved");
        expect(under.taken()).toBe(true);
    });

    // A page left open while the plugin went back to a version before this one, which answers a
    // save without the document.
    test("a server that does not say what it stored is asked, and the next save still sends everything", async () => {
        const { ajax } = server;
        window.ApiClient.ajax = async (request) => {
            const { Value } = await (await ajax(request)).json();
            return { json: async () => (request.type === "POST" ? { Error: false } : { Value }) };
        };

        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(true);
        expect(await saveConfigWith(skip("rewindSkipTime", 5))).toBe(true);

        expect(server.stored()).toEqual(skip("rewindSkipTime", 5)(skip("forwardSkipTime", 10)(FULL)));
        expect(alerts).toEqual([]);
    });

    test("a server that cannot be reached leaves the page as it is, and says so", async () => {
        const { ajax } = server;
        window.ApiClient.ajax = async (request) => {
            // Refused as older first, then gone.
            if (request.type === "POST") return ajax(request);
            throw new TypeError("Failed to fetch");
        };
        server.elsewhere((config) => { config.settings.rewindSkipTime.value = 5; });
        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(false);

        window.ApiClient.ajax = ajax;
        server.down = true;
        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(false);

        expect(alerts).toHaveLength(2);
        for (const said of alerts) expect(said).toContain("the server cannot be reached");
        expect(getConfig()).toEqual(FULL);
        expect(heard).toEqual([]);
    });

    // The Home tab draws without the configuration, from an empty layout, and its save posted
    // a document holding only that layout, which the server stored over every other setting.
    test("with no configuration read from the server, nothing is sent and the page says why", async () => {
        setYamlConfig(undefined);

        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(false);
        expect(await saveYamlConfig("settings: {}\n")).toBe(false);

        expect(server.posts).toEqual([]);
        expect(alerts).toEqual([NOT_READ, NOT_READ]);
    });

    test("an edit that changes what it is handed does not change what the page holds", async () => {
        server.refuses = "No.";

        await saveConfigWith((config) => {
            config.settings.forwardSkipTime.value = 10;
            return config;
        });

        expect(jsYaml.load(server.posts[0].Value).settings.forwardSkipTime.value).toBe(10);
        expect(getConfig()).toEqual(FULL);
    });

    test("of two saves on their way at once, the second is refused and says so, and nothing is lost", async () => {
        const release = server.hold();
        const first = saveConfigWith(skip("forwardSkipTime", 10));

        expect(await saveConfigWith(skip("rewindSkipTime", 5))).toBe(false);
        release();
        expect(await first).toBe(true);

        expect(alerts).toHaveLength(1);
        expect(await saveConfigWith(skip("rewindSkipTime", 5))).toBe(true);
        expect(server.stored()).toEqual({
            ...FULL,
            settings: { forwardSkipTime: { locked: false, value: 10 }, rewindSkipTime: { locked: false, value: 5 } },
        });
    });

    test("a tab that throws on the new configuration stops neither the save nor the tabs after it", async () => {
        setOnConfigUpdatedListener("save-test", undefined);
        setOnConfigUpdatedListener("throws", () => {
            throw new TypeError("null is not an object (evaluating 'one.key')");
        });
        setOnConfigUpdatedListener("save-test", (config) => heard.push(config));

        expect(await saveConfigWith(skip("forwardSkipTime", 10))).toBe(true);

        expect(heard).toHaveLength(1);
        expect(logged.mock.calls).toHaveLength(1);
    });

    describe("the Yaml tab's text", () => {
        const TEXT = "settings:\n  rewindSkipTime:\n    value: 5\n";

        // The server folds Seerr's block and the old spellings into the keys, so the document as
        // written is not what the other tabs save next.
        test("stored, is what the server made of it, for the next tab that saves", async () => {
            const under = flag();
            const folded = { settings: { rewindSkipTime: { locked: false, value: 5 } } };
            server.keep = () => jsYaml.dump(folded);

            expect(await saveYamlConfig(TEXT, under)).toBe(true);

            expect(getConfig()).toEqual(folded);
            expect(heard).toEqual([{ config: folded, raw: server.holds, cause: under }]);
        });

        // Set before it was sent, a refused document stayed there, and the next save from another
        // tab sent it again with that tab's change.
        test("refused, leaves the configuration as it was, for the next tab that saves", async () => {
            server.refuses = "Nothing was saved: the Yaml is empty.";

            expect(await saveYamlConfig("settings: {}\n")).toBe(false);

            expect(alerts).toEqual(["Nothing was saved: the Yaml is empty."]);
            expect(getConfig()).toEqual(FULL);
        });

        test("made from an older configuration, is not stored until Save is clicked again", async () => {
            server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });

            expect(await saveYamlConfig(TEXT)).toBe(false);

            expect(server.stored().settings.forwardSkipTime.value).toBe(60);
            expect(getConfig()).toEqual(server.stored());
            expect(heard.map(({ cause }) => cause)).toEqual([REREAD]);
            expect(alerts).toHaveLength(1);
            expect(alerts[0]).toContain("since this text was read. Your text is still here");

            expect(await saveYamlConfig(TEXT)).toBe(true);
            expect(server.stored()).toEqual({ settings: { rewindSkipTime: { value: 5 } } });
        });

        test("under which the configuration changed already, is not sent before that is said", async () => {
            const under = flag();
            under.raise();

            expect(await saveYamlConfig(TEXT, under)).toBe(false);

            expect(server.posts).toEqual([]);
            expect(alerts).toHaveLength(1);
            expect(alerts[0]).toContain("since this text was read. Your text is still here");
        });

        // The server judges a document that sets nothing, `{}` as much as a blank one, and says
        // so in the sentence it answers with.
        test("with nothing in it, is sent, so the server can say why it is not saved", async () => {
            server.refuses = "Nothing was saved: the Yaml is empty.";

            for (const text of ["", "# only a comment\n", "---\n"]) {
                expect(await saveYamlConfig(text)).toBe(false);
            }

            expect(server.posts.map(({ Value }) => jsYaml.load(Value) ?? null)).toEqual([null, null, null]);
            expect(alerts).toEqual(Array(3).fill("Nothing was saved: the Yaml is empty."));
        });

        test("that cannot be read, is not sent, and says where it stops", async () => {
            expect(await saveYamlConfig("settings:\n  forwardSkipTime: [1\n")).toBe(false);
            // js-yaml reads one document, and says so without a place in the file.
            expect(await saveYamlConfig("settings: {}\n---\nother: {}\n")).toBe(false);

            expect(server.posts).toEqual([]);
            expect(alerts).toEqual([
                "Nothing was saved: the Yaml cannot be read at line 3, column 1 (unexpected end of the stream within a flow collection).",
                "Nothing was saved: the Yaml cannot be read (expected a single document in the stream, but found more).",
            ]);
            expect(heard).toEqual([]);
        });
    });
});

// A tab wires its controls every time it is shown, through keyedEventListener, which kept one
// listener per id for as long as the dashboard ran. Jellyfin keeps a view while the person moves
// between the plugin's tabs, but draws it again, as new elements under the same ids, after they
// leave for its home screen: the Other tab's select, Save, backup and restore, and the
// Notifications tab's Save, then did nothing until the page was reloaded.
describe("listening to a tab's controls", () => {
    test("a view drawn again listens with its own elements, under the same ids", () => {
        const heard = [];
        const first = document.createElement("button");
        const second = document.createElement("button");
        first.id = "sf-keyed-drawn-again";
        second.id = "sf-keyed-drawn-again";

        keyedEventListener(first, "click", () => heard.push("first"));
        keyedEventListener(second, "click", () => heard.push("second"));
        second.click();

        expect(heard).toEqual(["second"]);
    });

    test("a tab shown twice still listens once", () => {
        const heard = [];
        const button = document.createElement("button");
        button.id = "sf-keyed-shown-twice";

        keyedEventListener(button, "click", () => heard.push("once"));
        keyedEventListener(button, "click", () => heard.push("twice"));
        button.click();

        expect(heard).toEqual(["once"]);
    });
});
