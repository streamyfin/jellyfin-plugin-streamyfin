import { afterEach, beforeEach, describe, expect, spyOn, test } from "bun:test";
import { dashboard, versionedServer } from "./versioned-server.js";
import { restored } from "../../Jellyfin.Plugin.Streamyfin/Pages/Other/index.js";

describe("the sentence after a restore", () => {
    test("names whose own notification choices came back", () => {
        expect(restored({ configuration: true, groups: 2, users: 0, preferences: 3 }))
            .toBe("Restored the configuration, 2 groups, the notification choices of 3 people.");
        expect(restored({ preferences: 1 })).toBe("Restored the notification choices of 1 person.");
    });

    test("an older report, without the choices, reads as before", () => {
        expect(restored({ configuration: true, groups: 1, users: 1 })).toBe("Restored the configuration, 1 group, 1 user.");
    });

    test("names the titles people wait for that came back", () => {
        expect(restored({ groups: 1, awaited: 3 })).toBe("Restored 1 group, the 3 titles people wait for.");
        expect(restored({ awaited: 1 })).toBe("Restored the 1 title people wait for.");
    });
});

// The page's own script against a dashboard made of stubs, as the Home tab's test runs it:
// the shared module is the real file.
const PAGES = new URL("../../Jellyfin.Plugin.Streamyfin/Pages/", import.meta.url).pathname;

window.Streamyfin ??= { shared: true };
globalThis.LibraryMenu ??= { setTabs() {} };
// The browser's constructor for a select's option, which happy-dom does not have.
globalThis.Option ??= function Option(text, value) {
    return Object.assign(document.createElement("option"), { text, value });
};
window.ApiClient = {
    getUrl: (path) => {
        const page = /configurationpage\?name=(.+)$/.exec(path);
        return page ? `${PAGES}${page[1]}` : `http://server/${path}`;
    },
};

const shared = await import(`${PAGES}shared.js`);
const jsYaml = await import(`${PAGES}Libraries/js-yaml.min.js`);
const mounted = [];
let server;
let alerts;
let before;
let opened = 0;

beforeEach(() => {
    before = { ajax: window.ApiClient.ajax, Dashboard: window.Dashboard, jsYaml: shared.tools.jsYaml };
    shared.tools.jsYaml = jsYaml;
    window.Dashboard = dashboard();
    alerts = window.Dashboard.alerts;
});

afterEach(() => {
    for (const node of mounted.splice(0)) node.remove();
    shared.setOnConfigUpdatedListener("after-other", undefined);
    shared.setYamlConfig(undefined);
    window.ApiClient.ajax = before.ajax;
    window.Dashboard = before.Dashboard;
    shared.tools.jsYaml = before.jsYaml;
});

// `config` is what the server holds, or undefined when it could not be read. The tab's module
// keeps its state for as long as the dashboard runs, so each test has its own.
const open = async (config) => {
    server = versionedServer(jsYaml, config ?? {});
    window.ApiClient.ajax = server.ajax;
    shared.setYamlConfig(config && server.holds, server.version);

    const host = document.createElement("div");
    host.innerHTML = await Bun.file(`${PAGES}Other/index.html`).text();
    document.body.appendChild(host);
    mounted.push(host);
    const view = host.firstElementChild;
    opened += 1;
    const { default: otherTab } = await import(`${PAGES}Other/index.js?test-${opened}`);
    otherTab(view);
    view.dispatchEvent(new Event("viewshow"));
    for (let tries = 0; tries < 200 && view.querySelector("#home-page").options.length === 0; tries += 1) {
        await new Promise((resolve) => setTimeout(resolve, 5));
    }
    return view;
};

const HELD = { settings: {}, other: { homePage: "Application" } };
const select = (view) => view.querySelector("#home-page");
const choose = (view, resource) => {
    select(view).value = resource;
    select(view).dispatchEvent(new Event("change"));
};
const settle = () => new Promise((resolve) => setTimeout(resolve, 20));
const save = async (view) => {
    view.querySelector("#save-other-btn").click();
    await settle();
};
const summary = (view) => view.querySelector("#sf-dock-summary").textContent;
// Another tab of this page read the configuration again, or saved.
const learn = () => shared.setYamlConfig(server.holds, server.version);

// The Yaml tab can store a configuration with no section for this tab. Its listener read
// the start page out of that missing section and threw, which stopped the tabs listening
// after it from hearing of the new configuration.
describe("a configuration without the Other section", () => {
    test("leaves the start page unchosen, and the tabs after this one still hear of it", async () => {
        const view = await open({ other: { homePage: "Notifications" } });
        const heard = [];
        shared.setOnConfigUpdatedListener("after-other", (config) => heard.push(config));
        expect(select(view).value).toBe("Notifications");

        shared.setYamlConfig("settings: {}\n", "v2");

        expect(heard).toEqual([{ settings: {} }]);
        expect(select(view).value).toBe("");
    });
});

describe("saving the start page", () => {
    // The tab made the configuration from nothing on its first change when the dashboard could not
    // read it, and its Save posted a document holding only the start page, which the server stored
    // over every other setting.
    test("sends nothing when no configuration was read, and says why", async () => {
        const view = await open(undefined);

        choose(view, "Home");
        await save(view);

        expect(server.posts).toEqual([]);
        expect(alerts).toEqual(["Nothing was saved: the configuration could not be read from the server. Reload the page to try again."]);
    });

    test("stores it, and nothing is left to save", async () => {
        const view = await open(HELD);

        choose(view, "Home");
        expect(summary(view)).toBe("Start page changed");
        await save(view);

        expect(server.stored()).toEqual({ settings: {}, other: { homePage: "Home" } });
        expect(summary(view)).toBe("Nothing to save");
        expect(view.querySelector("#save-other-btn").disabled).toBe(true);
    });

    test("chosen again as it was, there is nothing to save", async () => {
        const view = await open(HELD);

        choose(view, "Home");
        choose(view, "Application");

        expect(summary(view)).toBe("Nothing to save");
    });

    // The answer marked the start page saved whatever the select said by then, and Save stayed
    // enabled while the save was on its way.
    for (const [what, resource] of [["changed", "Targeting"], ["put back", "Application"]]) {
        test(`one ${what} while its save is on its way is still to save, and Save is held meanwhile`, async () => {
            const view = await open(HELD);
            const release = server.hold();

            choose(view, "Home");
            view.querySelector("#save-other-btn").click();
            choose(view, resource);
            const whileOnItsWay = view.querySelector("#save-other-btn").disabled;
            release();
            await settle();

            expect(server.posts).toHaveLength(1);
            expect(server.stored().other.homePage).toBe("Home");
            expect(whileOnItsWay).toBe(true);
            expect(select(view).value).toBe(resource);
            expect(summary(view)).toBe("Start page changed");
            expect(view.querySelector("#save-other-btn").disabled).toBe(false);

            await save(view);
            expect(server.stored().other.homePage).toBe(resource);
        });
    }

    test("one put back while a save that is then refused was on its way is not to save", async () => {
        const view = await open(HELD);
        const release = server.hold();
        server.refuses = "No.";

        choose(view, "Home");
        view.querySelector("#save-other-btn").click();
        choose(view, "Application");
        release();
        await settle();

        expect(summary(view)).toBe("Nothing to save");
    });

    // It went into the configuration every tab shares as it was chosen: the next save of another
    // tab stored it, and a Yaml text that was refused took it off the page (#284).
    test("one not saved stays here: another tab's save does not send it, a refused Yaml text leaves it", async () => {
        const view = await open(HELD);
        choose(view, "Home");

        expect(await shared.saveConfigWith((config) => ({ ...config, settings: { forwardSkipTime: { locked: false, value: 10 } } }))).toBe(true);
        expect(server.stored().other.homePage).toBe("Application");

        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });
        expect(await shared.saveYamlConfig("settings: {}\n")).toBe(false);

        expect(select(view).value).toBe("Home");
        expect(summary(view)).toBe("Start page changed");
        await save(view);
        expect(server.stored().other.homePage).toBe("Home");
        expect(server.stored().settings.forwardSkipTime.value).toBe(60);
    });

    test("one chosen elsewhere too is said before it is replaced", async () => {
        const view = await open(HELD);
        choose(view, "Home");
        server.elsewhere((config) => { config.other.homePage = "Targeting"; });

        await save(view);
        expect(server.stored().other.homePage).toBe("Targeting");
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("also changed and saved elsewhere");
        expect(select(view).value).toBe("Home");

        await save(view);
        expect(server.stored().other.homePage).toBe("Home");
        expect(alerts).toHaveLength(1);
    });

    test("one changed elsewhere is shown when none is chosen here", async () => {
        const view = await open(HELD);
        server.elsewhere((config) => { config.other.homePage = "Targeting"; });
        learn();

        expect(select(view).value).toBe("Targeting");
        expect(summary(view)).toBe("Nothing to save");
    });

    // The one found there by reading again read as somebody else's, and the next Save only said so.
    test("one stored whose answer was lost is this tab's own, and the one chosen since is saved", async () => {
        const logged = spyOn(console, "error").mockImplementation(() => {});
        const view = await open(HELD);
        const release = server.hold();
        server.lost = true;

        choose(view, "Home");
        view.querySelector("#save-other-btn").click();
        choose(view, "Notifications");
        release();
        await settle();
        expect(summary(view)).toBe("Start page changed");

        await save(view);
        logged.mockRestore();
        expect(server.stored().other.homePage).toBe("Notifications");
        expect(summary(view)).toBe("Nothing to save");
        expect(alerts).toEqual([]);
    });
});
