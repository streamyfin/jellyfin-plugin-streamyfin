// The Home tab's own markup, under the stylesheet the plugin serves with it. happy-dom
// computes the cascade but lays nothing out, so what is held here is what the rules say
// about the page, not where a browser ends up drawing it.

import { afterEach, beforeEach, describe, expect, test } from "bun:test";

const read = (path) => Bun.file(new URL(`../../Jellyfin.Plugin.Streamyfin/Pages/${path}`, import.meta.url)).text();

const mounted = [];

const mount = async () => {
    const style = document.createElement("style");
    style.textContent = await read("settings-form.css");
    const host = document.createElement("div");
    host.innerHTML = await read("Home/index.html");
    document.head.appendChild(style);
    document.body.appendChild(host);
    mounted.push(style, host);
    return host;
};

afterEach(() => {
    for (const node of mounted.splice(0)) node.remove();
});

describe("the top row", () => {
    // The row stretched its children, so the "Add" label kept its text at the top of
    // the height the picker and the button give it, level with the small "Home" beside
    // the page title rather than with the two controls it names.
    test("the label, the kind picker and the button are centred on one line", async () => {
        const host = await mount();
        const actions = host.querySelector(".sf-actions");

        expect([...actions.children].map((child) => child.id || child.tagName.toLowerCase()))
            .toEqual(["label", "sf-new-kind", "sf-add"]);
        expect(getComputedStyle(actions).alignItems).toBe("center");
    });
});

// The page's own script, run against a dashboard made of stubs: the shared module and the
// two helpers are the real files, the server is a schema and the examples file.
const PAGES = new URL("../../Jellyfin.Plugin.Streamyfin/Pages/", import.meta.url).pathname;
const SCHEMA = {
    definitions: {
        SectionOrientation: { type: "string", enum: ["vertical", "horizontal"] },
        Latest: {
            properties: {
                parentId: { title: "Parent id", type: ["null", "string"] },
                limit: { title: "Page limit", type: ["integer", "null"] },
            },
        },
    },
};
const FOLDERS = [
    { Name: "Movies", ItemId: "f137a2dd21bbc1b99aa5c0f6bf02a805", CollectionType: "movies" },
    { Name: "Shows", ItemId: "a656b907eb3a73532e40e44b968d0225", CollectionType: "tvshows" },
];
let folders = async () => FOLDERS;
let examples = async () => [];
// What a save of the layout is answered with, and the documents it sent.
let answerSave = async () => ({ Error: false });
let saved = [];

window.Streamyfin = { shared: true };
globalThis.LibraryMenu = { setTabs() {} };
window.ApiClient = {
    getUrl: (path) => {
        const page = /configurationpage\?name=(.+)$/.exec(path);
        return page ? `${PAGES}${page[1]}` : `http://server/${path}`;
    },
    ajax: async ({ type = "GET", url, data }) => {
        if (type === "POST" && String(url).includes("config/yaml")) {
            saved.push(JSON.parse(data).Value);
            const answer = await answerSave();
            return { json: async () => answer };
        }
        if (String(url).includes("Library/VirtualFolders")) return { json: folders };
        if (String(url).includes("home-examples.json")) return { json: examples };
        return { json: async () => SCHEMA };
    },
};

const shared = await import(`${PAGES}shared.js`);
const { default: homeTab } = await import(`${PAGES}Home/index.js`);
const jsYaml = await import(`${PAGES}Libraries/js-yaml.min.js`);

afterEach(() => {
    folders = async () => FOLDERS;
    examples = async () => [];
    answerSave = async () => ({ Error: false });
    saved = [];
    shared.forgetKept();
});

const serveExamples = (answer) => {
    examples = async () => (await answer()).json();
};

const open = async (sections, config = { settings: { home: { locked: false, value: { sections } } } }) => {
    shared.setConfig(config);
    const host = await mount();
    const view = host.querySelector(".sf-page") ?? host;
    homeTab(view);
    view.dispatchEvent(new Event("viewshow"));
    for (let tries = 0; tries < 200 && !view.querySelector("#sf-dock:not([hidden])"); tries += 1) {
        await new Promise((resolve) => setTimeout(resolve, 5));
    }
    return view;
};

const titles = (view) => [...view.querySelectorAll(".sf-card header input.sf-text")].map((input) => input.value);
const cards = (view) => [...view.querySelectorAll(".sf-card")];

// happy-dom drops the dataTransfer a DragEvent is created with, so it is put back.
const dragEvent = (type, data) => {
    const event = new DragEvent(type, { bubbles: true, cancelable: true });
    Object.defineProperty(event, "dataTransfer", { value: data });
    return event;
};

const three = [
    { title: "A", kind: "latest", orientation: "horizontal", latest: {} },
    { title: "B", kind: "latest", orientation: "horizontal", latest: {} },
    { title: "C", kind: "latest", orientation: "horizontal", latest: {} },
];

// The boxes on this tab are a section's switches. Their legend is the other tabs', from
// shared.js where it has one; otherwise the banner and its switch stay out of sight.
describe("the legend", () => {
    test("is a banner of its own, opened by the Legend switch", async () => {
        const host = await mount();
        // Named after the tab, which remembers whether it was closed.
        const banner = host.querySelector('#sf-legend-banner[data-sf-legend-banner="Home"]');

        expect(banner.querySelector("#sf-legend")).not.toBeNull();
        expect(banner.parentElement.closest(".sf-banner")).toBeNull();
        expect(host.querySelector(".sf-top #sf-legend-toggle").getAttribute("aria-controls")).toBe("sf-legend-banner");
    });

    test("says what a box says, or stays out of sight without the shared legend", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open([]);
        const banner = view.querySelector("#sf-legend-banner");

        if (shared.drawLegend) {
            expect([...banner.querySelectorAll(".sf-legend-item")].map((item) => item.textContent)).toEqual(["On", "Off"]);
        } else {
            expect(banner.hidden).toBe(true);
            expect(view.querySelector("#sf-legend-toggle").hidden).toBe(true);
        }
    });
});

describe("moving a section", () => {
    test("dragged by its handle, it lands where it is dropped, and the move is said", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open(structuredClone(three));
        const data = new DataTransfer();
        // Not implemented by happy-dom, which throws rather than leave the picture alone.
        data.setDragImage = () => {};

        cards(view)[0].querySelector(".sf-grip").dispatchEvent(dragEvent("dragstart", data));
        const over = dragEvent("dragover", data);
        cards(view)[2].dispatchEvent(over);
        cards(view)[2].dispatchEvent(dragEvent("drop", data));

        expect(over.defaultPrevented).toBe(true);
        expect(titles(view)).toEqual(["B", "C", "A"]);
        expect(view.querySelector("#sf-moved").textContent).toBe("A moved to place 3 of 3.");
        expect(view.querySelector("#sf-save").disabled).toBe(false);
    });

    // A file dropped on a card read as section 0, and text dropped into a field as the
    // section its number named.
    test("a drop that did not start on a handle is left to the browser", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open(structuredClone(three));
        const data = new DataTransfer();
        data.setData("text/plain", "1");

        const over = dragEvent("dragover", data);
        const drop = dragEvent("drop", data);
        cards(view)[2].querySelector("input.sf-text").dispatchEvent(over);
        cards(view)[2].querySelector("input.sf-text").dispatchEvent(drop);

        expect(over.defaultPrevented).toBe(false);
        expect(drop.defaultPrevented).toBe(false);
        expect(titles(view)).toEqual(["A", "B", "C"]);
        expect(view.querySelector("#sf-moved").textContent).toBe("");
        expect(view.querySelector("#sf-save").disabled).toBe(true);
    });

    test("an arrow says the move, and the focus stays on the section moved", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open(structuredClone(three));

        cards(view)[0].querySelector('[data-move="down"]').click();

        expect(titles(view)).toEqual(["B", "A", "C"]);
        expect(view.querySelector("#sf-moved").textContent).toBe("A moved to place 2 of 3.");
        expect(document.activeElement).toBe(cards(view)[1].querySelector('[data-move="down"]'));

        // Each arrow names the section it moves, and follows a new title.
        const title = cards(view)[1].querySelector("header input.sf-text");
        title.value = "Renamed";
        title.dispatchEvent(new Event("change"));
        expect(cards(view)[1].querySelector('[data-move="down"]').getAttribute("aria-label")).toBe("Move down: Renamed");

        // At the bottom the same arrow is off, so the focus takes the other one.
        cards(view)[1].querySelector('[data-move="down"]').click();

        expect(titles(view)).toEqual(["B", "C", "Renamed"]);
        expect(document.activeElement).toBe(cards(view)[2].querySelector('[data-move="up"]'));
    });
});

describe("a section's card", () => {
    // The menu said Wide while the app and the preview drew posters.
    test("one that names no shape shows the posters the app draws", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open([{ title: "A", kind: "latest", latest: {} }]);

        expect(cards(view)[0].querySelector(".sf-body select").value).toBe("vertical");
        expect(view.querySelector(".sf-pcard").classList.contains("is-portrait")).toBe(true);
    });

    // A kind written in YAML that the dashboard does not know has no words of its own,
    // and the help line read "undefined: undefined".
    test("one of a kind the dashboard does not know has no help line", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open([{ title: "Later", kind: "watchlist" }]);

        expect(cards(view)[0].querySelector(".sf-kind-help")).toBeNull();
        expect(cards(view)[0].textContent).not.toContain("undefined");
    });

    test("one of a known kind says what fills it", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open([{ title: "A", kind: "latest", latest: {} }]);

        expect(cards(view)[0].querySelector(".sf-kind-help").textContent).toBe("Recently added: What arrived most recently, newest first.");
    });
});

describe("a section's library", () => {
    const libraryRow = (view) => [...cards(view)[0].querySelectorAll(".sf-row")].find((row) => row.textContent.includes("Library"));

    test("is picked from the server's libraries by name, the id standing behind it", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open([{ title: "A", kind: "latest", latest: { parentId: "a656b907eb3a73532e40e44b968d0225" } }]);
        const select = libraryRow(view).querySelector("select");

        expect([...select.options].map((option) => option.textContent)).toEqual(["None, everyone sees the row", "Movies", "Shows"]);
        expect(select.value).toBe("a656b907eb3a73532e40e44b968d0225");

        select.value = "f137a2dd21bbc1b99aa5c0f6bf02a805";
        select.dispatchEvent(new Event("change"));
        expect(view.querySelector("#sf-save").disabled).toBe(false);
    });

    // Removed from the server since: kept, and shown as the id it is.
    test("one the server no longer has is kept and shown as its id", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open([{ title: "A", kind: "latest", latest: { parentId: "0badc0de0badc0de0badc0de0badc0de" } }]);
        const select = libraryRow(view).querySelector("select");

        expect(select.value).toBe("0badc0de0badc0de0badc0de0badc0de");
        expect(select.selectedOptions[0].textContent).toBe("Other (0badc0de0badc0de0badc0de0badc0de)");
    });

    test("is typed as an id when the libraries cannot be read", async () => {
        const quiet = console.error;
        console.error = () => {};
        serveExamples(async () => new Response("[]"));
        folders = async () => {
            throw new Error("offline");
        };
        try {
            const view = await open([{ title: "A", kind: "latest", latest: { parentId: "abc" } }]);
            const row = [...cards(view)[0].querySelectorAll(".sf-row")].find((one) => one.textContent.includes("Parent id"));

            expect(row.querySelector("input.sf-text").value).toBe("abc");
        } finally {
            console.error = quiet;
        }
    });
});

describe("the examples", () => {
    test("come from the file the plugin serves", async () => {
        serveExamples(async () => new Response(await read("home-examples.json")));
        const view = await open([]);

        const names = [...view.querySelectorAll("#sf-example option")].map((option) => option.textContent);
        expect(names).toEqual(JSON.parse(await read("home-examples.json")).map((example) => example.name));
        expect(view.querySelector(".sf-examples").hidden).toBe(false);
    });

    test("a page that cannot read them still edits, without the picker", async () => {
        const quiet = console.error;
        console.error = () => {};
        serveExamples(async () => {
            throw new Error("offline");
        });
        try {
            const view = await open(structuredClone(three));

            expect(view.querySelector(".sf-examples").hidden).toBe(true);
            expect(titles(view)).toEqual(["A", "B", "C"]);
        } finally {
            console.error = quiet;
        }
    });
});

// The tab put its layout into the configuration every tab shares, and on a refusal put back a
// copy of the whole configuration from before: a change another tab made while the save was
// on its way went with it (#262).
describe("saving the layout", () => {
    let alerts;
    let before;

    beforeEach(() => {
        before = shared.tools.jsYaml;
        shared.tools.jsYaml = jsYaml;
        alerts = [];
        window.Dashboard = {
            showLoadingMsg() {},
            hideLoadingMsg() {},
            processPluginConfigurationUpdateResult() {},
            alert: (message) => alerts.push(message),
        };
        serveExamples(async () => new Response("[]"));
    });

    afterEach(() => {
        shared.tools.jsYaml = before;
        shared.setConfig(undefined);
    });

    // An answer held back until the test lets it go.
    const held = (answer) => {
        let release;
        const gate = new Promise((resolve) => { release = resolve; });
        answerSave = async () => {
            await gate;
            return answer;
        };
        return release;
    };
    const settle = () => new Promise((resolve) => setTimeout(resolve, 20));

    // As the dashboard does, from what the server sent.
    const read = (config) => shared.setYamlConfig(jsYaml.dump(config));
    const layout = (sections) => ({ settings: { home: { locked: false, value: { sections } } } });

    test("a refused layout comes out of what the tabs share, and another tab's change made meanwhile stays", async () => {
        const config = { ...layout(structuredClone(three)), other: { homePage: "Application" } };
        read(config);
        const view = await open(structuredClone(three), structuredClone(config));
        const release = held({ Error: true, Message: "No." });

        view.querySelector("#sf-add").click();
        view.querySelector("#sf-save").click();
        shared.setConfig({ ...shared.getConfig(), other: { homePage: "Home" } });
        release();
        await settle();

        expect(saved).toHaveLength(1);
        expect(shared.getConfig().settings.home.value.sections).toEqual(three);
        expect(shared.getConfig().other).toEqual({ homePage: "Home" });
        // What the administrator wrote stays on screen, still to save.
        expect(cards(view)).toHaveLength(4);
        expect(view.querySelector("#sf-save").disabled).toBe(false);
        expect(alerts).toEqual(["No."]);
    });

    // Save stayed enabled while the layout was on its way, and a second click sent it again.
    test("Save is held while the layout is on its way, and given back after it", async () => {
        read(layout(structuredClone(three)));
        const view = await open(structuredClone(three));
        const release = held({ Error: false });

        view.querySelector("#sf-add").click();
        view.querySelector("#sf-save").click();
        view.querySelector("#sf-add").click();
        const whileOnItsWay = view.querySelector("#sf-save").disabled;
        release();
        await settle();

        expect(whileOnItsWay).toBe(true);
        expect(saved).toHaveLength(1);
        expect(view.querySelector("#sf-save").disabled).toBe(false);
    });

    test("a layout stored while it was changed again keeps the later change to save", async () => {
        read(layout(structuredClone(three)));
        const view = await open(structuredClone(three));
        const release = held({ Error: false });

        view.querySelector("#sf-add").click();
        view.querySelector("#sf-save").click();
        view.querySelector("#sf-add").click();
        release();
        await settle();

        expect(jsYaml.load(saved[0]).settings.home.value.sections).toHaveLength(4);
        expect(cards(view)).toHaveLength(5);
        expect(view.querySelector("#sf-save").disabled).toBe(false);
    });

    // A field emptied and filled again while the save was on its way puts its key last: the same
    // layout, which the tab compared as text and called not saved.
    test("a layout changed and changed back while it is on its way reads as saved", async () => {
        const sections = [{ title: "A", kind: "latest", orientation: "horizontal", latest: { limit: 5, parentId: "f137a2dd21bbc1b99aa5c0f6bf02a805" } }];
        read(layout(structuredClone(sections)));
        const view = await open(structuredClone(sections));
        const release = held({ Error: false });
        const limit = cards(view)[0].querySelector("input.sf-number");

        view.querySelector("#sf-add").click();
        view.querySelector("#sf-save").click();
        for (const value of ["", "5"]) {
            limit.value = value;
            limit.dispatchEvent(new Event("change"));
        }
        release();
        await settle();

        expect(view.querySelector("#sf-save").disabled).toBe(true);
    });

    // The tab is drawn once and kept: a layout stored from the Yaml tab never showed here, and
    // the next save put the old one back.
    test("a layout changed elsewhere is drawn, unless this one is being edited", async () => {
        read(layout(structuredClone(three)));
        const view = await open(structuredClone(three));

        shared.setYamlConfig(jsYaml.dump(layout(three.slice(0, 1))));
        expect(titles(view)).toEqual(["A"]);
        expect(view.querySelector("#sf-save").disabled).toBe(true);

        view.querySelector("#sf-add").click();
        shared.setYamlConfig(jsYaml.dump(layout(structuredClone(three))));
        expect(cards(view)).toHaveLength(2);
        expect(view.querySelector("#sf-save").disabled).toBe(false);
    });

    // Drawn without the configuration, the tab starts from an empty layout, and its save posted
    // a document holding only that layout, which the server stored over every other setting.
    test("with no configuration read from the server, Save sends nothing and says why", async () => {
        const view = await open([], null);

        view.querySelector("#sf-add").click();
        view.querySelector("#sf-save").click();
        await settle();

        expect(saved).toEqual([]);
        expect(alerts).toEqual(["Nothing was saved: the configuration could not be read from the server. Reload the page to try again."]);
    });
});
