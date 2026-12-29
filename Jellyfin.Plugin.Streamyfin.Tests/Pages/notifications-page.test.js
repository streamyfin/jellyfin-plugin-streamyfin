// The Notifications tab: its controls, built from the fields the server describes, and what its
// Save sends.
import { afterEach, beforeEach, describe, expect, spyOn, test } from "bun:test";
import { dashboard, versionedServer } from "./versioned-server.js";
import { control } from "../../Jellyfin.Plugin.Streamyfin/Pages/Notifications/index.js";

describe("a wait on the Notifications tab", () => {
    // Left empty, a wait is the event's own, which the server sends with the field. The box
    // said nothing, so an administrator could not tell what an empty one meant.
    test("says the event's own wait while it is empty", () => {
        expect(control({ control: "Number", minimum: 0, serverDefault: 5 }).placeholder).toBe("5 by default");
        expect(control({ control: "Number", minimum: 0, serverDefault: 300 }).placeholder).toBe("300 by default");
    });

    test("says nothing for a number the server gives no default for", () => {
        expect(control({ control: "Number", minimum: 0 }).placeholder).toBe("");
    });
});

// The page's own script against a dashboard made of stubs, as the Home tab's test runs it: the
// shared module, the form's theme and the wording editor are the real files.
const PAGES = new URL("../../Jellyfin.Plugin.Streamyfin/Pages/", import.meta.url).pathname;

window.Streamyfin ??= { shared: true };
globalThis.LibraryMenu ??= { setTabs() {} };
window.ApiClient = {
    getUrl: (path) => {
        const page = /configurationpage\?name=(.+)$/.exec(path);
        return page ? `${PAGES}${page[1]}` : `http://server/${path}`;
    },
};

const shared = await import(`${PAGES}shared.js`);
const jsYaml = await import(`${PAGES}Libraries/js-yaml.min.js`);
const { default: notificationsTab } = await import(`${PAGES}Notifications/index.js`);

const field = (key, name, extra = {}) => ({ key, title: name, category: key.split(".")[0], control: "Toggle", description: "", ...extra });
const FIELDS = [
    field("itemAdded.enabled", "Item added"),
    field("itemAdded.recentEventThreshold", "Wait", { control: "Number", minimum: 0, dependsOn: "itemAdded.enabled" }),
    field("sessionStarted.enabled", "Session started"),
    field("sessionStarted.users", "Accounts", { control: "List" }),
];
const SENTENCES = [
    { key: "ItemAdded", text: "{0} added", placeholders: 1, describes: "" },
    { key: "SessionStart", text: "Session started", placeholders: 0, describes: "" },
];
const HELD = {
    settings: { forwardSkipTime: { locked: false, value: 30 } },
    notifications: { itemAdded: { enabled: true, recentEventThreshold: 5 }, wording: [{ key: "ItemAdded", text: "{0} is here" }] },
};

describe("saving the Notifications tab", () => {
    const mounted = [];
    let server;
    let alerts;
    let before;
    let whileAsking;

    beforeEach(() => {
        before = { ajax: window.ApiClient.ajax, Dashboard: window.Dashboard, jsYaml: shared.tools.jsYaml };
        shared.tools.jsYaml = jsYaml;
        window.Dashboard = dashboard();
        alerts = window.Dashboard.alerts;
        whileAsking = () => {};
        shared.forgetKept();
    });

    afterEach(() => {
        for (const node of mounted.splice(0)) node.remove();
        shared.setYamlConfig(undefined);
        shared.forgetKept();
        window.ApiClient.ajax = before.ajax;
        window.Dashboard = before.Dashboard;
        shared.tools.jsYaml = before.jsYaml;
    });

    const open = async (config = HELD) => {
        server = versionedServer(jsYaml, config ?? {});
        window.ApiClient.ajax = async (request) => {
            const url = String(request.url);
            if (url.endsWith("config/yaml")) return server.ajax(request);
            if (url.endsWith("notifications/form")) {
                whileAsking();
                return { json: async () => FIELDS };
            }
            if (url.endsWith("notifications/sentences")) return { json: async () => SENTENCES };
            return { json: async () => ({}) };
        };
        shared.setYamlConfig(config ? server.holds : undefined, server.version);

        const host = document.createElement("div");
        host.innerHTML = await Bun.file(`${PAGES}Notifications/index.html`).text();
        document.body.appendChild(host);
        mounted.push(host);
        const view = host.firstElementChild;
        notificationsTab(view);
        view.dispatchEvent(new Event("viewshow"));
        for (let tries = 0; tries < 200 && view.querySelector("#sf-dock").hidden; tries += 1) {
            await new Promise((resolve) => setTimeout(resolve, 5));
        }
        return view;
    };

    const node = (view, key) => view.querySelector(`.sf-row[data-key="${key}"] [data-control]`);
    const change = (view, key, apply) => {
        apply(node(view, key));
        node(view, key).dispatchEvent(new Event("change", { bubbles: true }));
    };
    const tick = (view, key, on) => change(view, key, (box) => { box.checked = on; });
    const type = (view, key, value) => change(view, key, (box) => { box.value = value; });
    const settle = () => new Promise((resolve) => setTimeout(resolve, 20));
    const save = async (view) => {
        view.querySelector("#save-notification-btn").click();
        await settle();
    };
    const summary = (view) => view.querySelector("#sf-dock-summary").textContent;
    const wording = (view) => [...view.querySelectorAll(".sf-wording-text")];
    const write = (view, at, text) => {
        wording(view)[at].value = text;
        wording(view)[at].dispatchEvent(new Event("input", { bubbles: true }));
    };
    const learn = () => shared.setYamlConfig(server.holds, server.version);

    test("sends the fields changed here, over what the server holds of the rest", async () => {
        const view = await open();

        type(view, "itemAdded.recentEventThreshold", "9");
        type(view, "sessionStarted.users", "ann\nbob");
        expect(summary(view)).toBe("2 changes to save");
        await save(view);

        expect(server.stored()).toEqual({
            ...HELD,
            notifications: {
                ...HELD.notifications,
                itemAdded: { enabled: true, recentEventThreshold: 9 },
                sessionStarted: { users: ["ann", "bob"] },
            },
        });
        expect(summary(view)).toBe("Nothing to save");
        expect(view.querySelector("#save-notification-btn").disabled).toBe(true);
    });

    test("counts the fields that differ, not the clicks", async () => {
        const view = await open();

        tick(view, "itemAdded.enabled", false);
        tick(view, "itemAdded.enabled", true);
        // Off is what an event the configuration does not mention shows.
        tick(view, "sessionStarted.enabled", true);
        tick(view, "sessionStarted.enabled", false);
        expect(summary(view)).toBe("Nothing to save");

        tick(view, "itemAdded.enabled", false);
        type(view, "itemAdded.recentEventThreshold", "9");
        type(view, "itemAdded.recentEventThreshold", "8");
        expect(summary(view)).toBe("2 changes to save");
    });

    // Compared whole, two events changed on two sides read as one changed on both, and the Save
    // that followed undid the other one (#284).
    test("an event changed elsewhere is not the one changed here, and both are kept", async () => {
        const view = await open();
        server.elsewhere((config) => { config.notifications.sessionStarted = { enabled: true }; });

        tick(view, "itemAdded.enabled", false);
        await save(view);

        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("since this page read it");
        expect(node(view, "sessionStarted.enabled").checked).toBe(true);
        expect(node(view, "itemAdded.enabled").checked).toBe(false);

        await save(view);
        expect(server.stored().notifications.sessionStarted.enabled).toBe(true);
        expect(server.stored().notifications.itemAdded.enabled).toBe(false);
        expect(alerts).toHaveLength(1);
    });

    test("the same field changed on both sides is said before it is replaced", async () => {
        const view = await open();
        server.elsewhere((config) => { config.notifications.itemAdded.recentEventThreshold = 60; });

        type(view, "itemAdded.recentEventThreshold", "9");
        await save(view);

        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("also changed and saved elsewhere");
        expect(server.stored().notifications.itemAdded.recentEventThreshold).toBe(60);
        expect(node(view, "itemAdded.recentEventThreshold").value).toBe("9");

        await save(view);
        expect(server.stored().notifications.itemAdded.recentEventThreshold).toBe(9);
    });

    test("a box put back while its save is on its way is still to save", async () => {
        const view = await open();
        const release = server.hold();

        tick(view, "itemAdded.enabled", false);
        view.querySelector("#save-notification-btn").click();
        tick(view, "itemAdded.enabled", true);
        const whileOnItsWay = view.querySelector("#save-notification-btn").disabled;
        release();
        await settle();

        expect(whileOnItsWay).toBe(true);
        expect(server.stored().notifications.itemAdded.enabled).toBe(false);
        expect(node(view, "itemAdded.enabled").checked).toBe(true);
        expect(summary(view)).toBe("1 change to save");
        await save(view);
        expect(server.stored().notifications.itemAdded.enabled).toBe(true);
    });

    // Typed and not left yet, a field has told nobody: writing it again as the save was answered
    // took the text away under the cursor.
    test("a field being typed in as the save is answered keeps its text", async () => {
        const view = await open();
        const release = server.hold();

        tick(view, "itemAdded.enabled", false);
        view.querySelector("#save-notification-btn").click();
        node(view, "sessionStarted.users").value = "an";
        release();
        await settle();

        expect(node(view, "sessionStarted.users").value).toBe("an");
    });

    // An unsaved box was in the configuration every tab shares: any other save stored it, one the
    // server had just refused included, and a Yaml text that was refused took it off the page.
    test("what is not saved stays here: another tab's save does not send it, a refused Yaml text leaves it", async () => {
        const view = await open();
        tick(view, "itemAdded.enabled", false);

        expect(await shared.saveConfigWith((config) => ({ ...config, other: { homePage: "Home" } }))).toBe(true);
        expect(server.stored().notifications).toEqual(HELD.notifications);

        server.elsewhere((config) => { config.other.homePage = "Targeting"; });
        expect(await shared.saveYamlConfig("settings: {}\n")).toBe(false);

        expect(node(view, "itemAdded.enabled").checked).toBe(false);
        expect(summary(view)).toBe("1 change to save");
    });

    test("with no configuration read from the server, sends nothing and says why", async () => {
        const view = await open(null);

        tick(view, "itemAdded.enabled", true);
        await save(view);

        expect(server.posts).toEqual([]);
        expect(alerts).toEqual(["Nothing was saved: the configuration could not be read from the server. Reload the page to try again."]);
        expect(summary(view)).toBe("1 change to save");
    });

    test("a configuration that arrives while the form is asked for is the one shown", async () => {
        whileAsking = () => {
            server.elsewhere((config) => { config.notifications.itemAdded.recentEventThreshold = 42; });
            learn();
        };
        const view = await open();

        expect(node(view, "itemAdded.recentEventThreshold").value).toBe("42");
        expect(summary(view)).toBe("Nothing to save");
    });

    test("one stored whose answer was lost is this tab's own, and the one typed since is saved", async () => {
        const logged = spyOn(console, "error").mockImplementation(() => {});
        const view = await open();
        const release = server.hold();
        server.lost = true;

        type(view, "itemAdded.recentEventThreshold", "9");
        view.querySelector("#save-notification-btn").click();
        type(view, "itemAdded.recentEventThreshold", "10");
        release();
        await settle();
        expect(summary(view)).toBe("1 change to save");

        await save(view);
        logged.mockRestore();
        expect(server.stored().notifications.itemAdded.recentEventThreshold).toBe(10);
        expect(summary(view)).toBe("Nothing to save");
        expect(alerts).toEqual([]);
    });

    describe("the wording", () => {
        test("is sent only once it was touched", async () => {
            const view = await open();
            server.elsewhere((config) => { config.notifications.wording[0].text = "{0} arrived"; });
            learn();
            expect(wording(view).map(({ value }) => value)).toEqual(["{0} arrived"]);

            tick(view, "itemAdded.enabled", false);
            await save(view);
            expect(server.stored().notifications.wording).toEqual([{ key: "ItemAdded", text: "{0} arrived" }]);

            write(view, 0, "{0}, new");
            expect(summary(view)).toBe("1 change to save");
            await save(view);
            expect(server.stored().notifications.wording).toEqual([{ key: "ItemAdded", text: "{0}, new" }]);
            expect(summary(view)).toBe("Nothing to save");
        });

        test("being edited, stays as the page reads the configuration again", async () => {
            const view = await open();
            write(view, 0, "{0}, new");
            server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });
            learn();

            expect(wording(view).map(({ value }) => value)).toEqual(["{0}, new"]);
            expect(summary(view)).toBe("1 change to save");
            await save(view);
            expect(alerts).toEqual([]);
            expect(server.stored().notifications.wording[0].text).toBe("{0}, new");
        });

        test("changed on both sides, is said before it is replaced", async () => {
            const view = await open();
            write(view, 0, "{0}, new");
            server.elsewhere((config) => { config.notifications.wording[0].text = "{0} arrived"; });

            await save(view);

            expect(alerts[0]).toContain("also changed and saved elsewhere");
            expect(wording(view).map(({ value }) => value)).toEqual(["{0}, new"]);
        });

        test("emptied to be written again, keeps its row as the page reads the configuration again", async () => {
            const view = await open({ ...HELD, notifications: {} });
            view.querySelector(".sf-adder button").click();
            write(view, 0, "");
            learn();

            expect(wording(view)).toHaveLength(1);
            expect(summary(view)).toBe("Nothing to save");
        });

        // One letter at a time into whatever has the focus, as a keyboard does.
        const letters = (field, text) => {
            field.focus();
            for (const letter of text) {
                document.activeElement.value += letter;
                document.activeElement.dispatchEvent(new Event("input", { bubbles: true }));
            }
        };
        const problems = (view) => [...view.querySelectorAll(".sf-wording")].map((row) => row.querySelector(".sf-problem")?.textContent ?? "");

        test("typed a letter at a time, keeps its field and says what is wrong as it goes", async () => {
            const view = await open();
            const field = wording(view)[0];

            letters(field, " {1}");
            expect(document.activeElement).toBe(field);
            expect(wording(view)).toEqual([field]);
            expect(field.value).toBe("{0} is here {1}");
            expect(problems(view)).toEqual(["That sentence names 1 thing(s), so {1} has nothing to show."]);
            expect(field.closest(".sf-wording").classList.contains("is-invalid")).toBe(true);

            write(view, 0, "{0}, new");
            expect(problems(view)).toEqual([""]);
            expect(field.closest(".sf-wording").classList.contains("is-invalid")).toBe(false);
            await save(view);
            expect(server.stored().notifications.wording).toEqual([{ key: "ItemAdded", text: "{0}, new" }]);
        });

        test("added twice, is a duplicate until a language is typed into it", async () => {
            const view = await open();
            view.querySelector(".sf-adder button").click();
            expect(problems(view)).toEqual(["", "Another row already covers that sentence and language."]);

            const field = view.querySelectorAll(".sf-wording-locale")[1];
            letters(field, "fr");

            expect(document.activeElement).toBe(field);
            expect(field.value).toBe("fr");
            expect(problems(view)).toEqual(["", ""]);
            expect(view.querySelectorAll(".sf-wording.is-invalid")).toHaveLength(0);
        });
    });
});
