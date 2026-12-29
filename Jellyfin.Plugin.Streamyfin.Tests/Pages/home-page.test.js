// The Home tab's own markup, under the stylesheet the plugin serves with it. happy-dom
// computes the cascade but lays nothing out, so what is held here is what the rules say
// about the page, not where a browser ends up drawing it.

import { afterEach, beforeEach, describe, expect, test } from "bun:test";
import { dashboard, versionedServer } from "./versioned-server.js";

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
let devices = async () => ({});
// What holds the configuration, made anew by each test that opens the tab.
let server;

window.Streamyfin = { shared: true };
globalThis.LibraryMenu = { setTabs() {} };
window.ApiClient = {
    getUrl: (path) => {
        const page = /configurationpage\?name=(.+)$/.exec(path);
        return page ? `${PAGES}${page[1]}` : `http://server/${path}`;
    },
    ajax: async (request) => {
        const { url } = request;
        if (String(url).endsWith("config/yaml")) return server.ajax(request);
        if (String(url).includes("Library/VirtualFolders")) return { json: folders };
        if (String(url).includes("home-examples.json")) return { json: examples };
        if (String(url).endsWith("v1/devices/versions")) return { json: devices };
        return { json: async () => SCHEMA };
    },
};

const shared = await import(`${PAGES}shared.js`);
const { default: homeTab } = await import(`${PAGES}Home/index.js`);
const jsYaml = await import(`${PAGES}Libraries/js-yaml.min.js`);
let yamlBefore;

beforeEach(() => {
    yamlBefore = shared.tools.jsYaml;
    shared.tools.jsYaml = jsYaml;
});

afterEach(() => {
    folders = async () => FOLDERS;
    examples = async () => [];
    devices = async () => ({});
    shared.forgetKept();
    shared.setYamlConfig(undefined);
    shared.tools.jsYaml = yamlBefore;
});

const serveExamples = (answer) => {
    examples = async () => (await answer()).json();
};

// `config` is what the server holds, or null when it could not be read.
const open = async (sections, config = layout(sections)) => {
    server = versionedServer(jsYaml, config ?? {});
    if (config) shared.setYamlConfig(server.holds, server.version);
    const host = await mount();
    const view = host.querySelector(".sf-page") ?? host;
    homeTab(view);
    view.dispatchEvent(new Event("viewshow"));
    for (let tries = 0; tries < 200 && !view.querySelector("#sf-dock:not([hidden])"); tries += 1) {
        await new Promise((resolve) => setTimeout(resolve, 5));
    }
    return view;
};

const layout = (sections) => ({ settings: { home: { locked: false, value: { sections } } } });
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

        expect(cards(view)[0].querySelector(".sf-kind-help").textContent).toBe("Recently added · What arrived most recently, newest first.");
    });
});

describe("a section's library", () => {
    const libraryRow = (view) => [...cards(view)[0].querySelectorAll(".sf-row")].find((row) => row.textContent.includes("Library"));

    test("is picked from the server's libraries by name, the id standing behind it", async () => {
        serveExamples(async () => new Response("[]"));
        const view = await open([{ title: "A", kind: "latest", latest: { parentId: "a656b907eb3a73532e40e44b968d0225" } }]);
        const select = libraryRow(view).querySelector("select");

        expect([...select.options].map((option) => option.textContent)).toEqual(["Every library", "Movies", "Shows"]);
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

describe("saving the layout", () => {
    let alerts;

    beforeEach(() => {
        window.Dashboard = dashboard();
        alerts = window.Dashboard.alerts;
        serveExamples(async () => new Response("[]"));
    });

    const settle = () => new Promise((resolve) => setTimeout(resolve, 20));
    const click = (view, id) => view.querySelector(`#${id}`).click();
    const save = async (view) => {
        click(view, "sf-save");
        await settle();
    };
    const toSave = (view) => !view.querySelector("#sf-save").disabled;
    const storedTitles = () => server.stored().settings.home.value.sections.map(({ title }) => title);
    // Another tab of this page read the configuration again, or saved.
    const learn = () => shared.setYamlConfig(server.holds, server.version);

    // It went into the configuration every tab shares as it was sent, and on a refusal it took
    // what another tab changed meanwhile out with it (#262).
    test("a refused layout is nowhere but on screen, still to save", async () => {
        const view = await open(structuredClone(three));
        server.refuses = "No.";

        click(view, "sf-add");
        await save(view);

        expect(server.posts).toHaveLength(1);
        expect(shared.getConfig()).toEqual(layout(three));
        expect(cards(view)).toHaveLength(4);
        expect(toSave(view)).toBe(true);
        expect(alerts).toEqual(["No."]);
    });

    // Save stayed enabled while the layout was on its way, and a second click sent it again.
    test("Save is held while the layout is on its way, and a change made meanwhile is still to save", async () => {
        const view = await open(structuredClone(three));
        const release = server.hold();

        click(view, "sf-add");
        click(view, "sf-save");
        click(view, "sf-add");
        const whileOnItsWay = toSave(view);
        release();
        await settle();

        expect(whileOnItsWay).toBe(false);
        expect(server.posts).toHaveLength(1);
        expect(storedTitles()).toHaveLength(4);
        expect(cards(view)).toHaveLength(5);
        expect(toSave(view)).toBe(true);
    });

    test("a layout stored is no longer to save, and is shown as the server keeps it", async () => {
        const view = await open(structuredClone(three));
        server.keep = (yaml) => jsYaml.dump(layout([...jsYaml.load(yaml).settings.home.value.sections].map((section) => ({ ...section, title: `${section.title}!` }))));

        click(view, "sf-add");
        await save(view);

        expect(titles(view).slice(0, 3)).toEqual(["A!", "B!", "C!"]);
        expect(toSave(view)).toBe(false);
    });

    // A field emptied and filled again while the save was on its way puts its key last: the same
    // layout, which the tab compared as text and called not saved.
    test("a layout changed and changed back while it is on its way reads as saved", async () => {
        const view = await open([{ title: "A", kind: "latest", orientation: "horizontal", latest: { limit: 5, parentId: "f137a2dd21bbc1b99aa5c0f6bf02a805" } }]);
        const release = server.hold();
        const limit = cards(view)[0].querySelector("input.sf-number");

        click(view, "sf-add");
        click(view, "sf-save");
        for (const value of ["", "5"]) {
            limit.value = value;
            limit.dispatchEvent(new Event("change"));
        }
        release();
        await settle();

        expect(toSave(view)).toBe(false);
    });

    test("a layout put back as it was while it is on its way is still to save", async () => {
        const view = await open(structuredClone(three));
        const release = server.hold();

        click(view, "sf-add");
        click(view, "sf-save");
        click(view, "sf-discard");
        release();
        await settle();

        expect(cards(view)).toHaveLength(3);
        expect(toSave(view)).toBe(true);
        await save(view);
        expect(storedTitles()).toEqual(["A", "B", "C"]);
    });

    // The tab is drawn once and kept: a layout stored from the Yaml tab never showed here, and
    // the next save put the old one back.
    test("a layout changed elsewhere is drawn, unless this one is being edited", async () => {
        const view = await open(structuredClone(three));

        server.elsewhere((config) => { config.settings.home.value.sections.splice(1); });
        learn();
        expect(titles(view)).toEqual(["A"]);
        expect(toSave(view)).toBe(false);

        click(view, "sf-add");
        server.elsewhere((config) => { config.settings.home.value.sections = structuredClone(three); });
        learn();
        expect(cards(view)).toHaveLength(2);
        expect(toSave(view)).toBe(true);
    });

    // Kept on screen, and then stored over the other one without a word: the page had learned of
    // it from another tab's save, so the server saw nothing old in this one (#284).
    test("a layout changed elsewhere under this one is said before anything is sent, then replaced", async () => {
        const view = await open(structuredClone(three));
        click(view, "sf-add");
        server.elsewhere((config) => { config.settings.home.value.sections.splice(1); });
        learn();

        await save(view);
        expect(server.posts).toEqual([]);
        expect(storedTitles()).toEqual(["A"]);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("also changed and saved elsewhere");

        await save(view);
        expect(storedTitles()).toHaveLength(4);
        expect(toSave(view)).toBe(false);
        expect(alerts).toHaveLength(1);
    });

    test("Discard shows the layout changed elsewhere, and the next change is saved without a word", async () => {
        const view = await open(structuredClone(three));
        click(view, "sf-add");
        server.elsewhere((config) => { config.settings.home.value.sections.splice(1); });
        learn();

        click(view, "sf-discard");
        expect(titles(view)).toEqual(["A"]);

        click(view, "sf-add");
        await save(view);
        expect(storedTitles()).toHaveLength(2);
        expect(alerts).toEqual([]);
    });

    test("a setting changed elsewhere, not the layout, is only said to be there", async () => {
        const view = await open(structuredClone(three));
        server.elsewhere((config) => { config.settings.forwardSkipTime = { locked: false, value: 60 }; });

        click(view, "sf-add");
        await save(view);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("since this page read it");

        await save(view);
        expect(storedTitles()).toHaveLength(4);
        expect(server.stored().settings.forwardSkipTime.value).toBe(60);
    });

    test("a layout stored whose answer was lost is no longer to save, unless it was discarded since", async () => {
        const quiet = console.error;
        console.error = () => {};
        const view = await open(structuredClone(three));
        server.lost = true;

        click(view, "sf-add");
        await save(view);
        expect(cards(view)).toHaveLength(4);
        expect(toSave(view)).toBe(false);

        const release = server.hold();
        click(view, "sf-add");
        click(view, "sf-save");
        click(view, "sf-discard");
        release();
        await settle();
        console.error = quiet;

        expect(storedTitles()).toHaveLength(5);
        expect(cards(view)).toHaveLength(4);
        expect(toSave(view)).toBe(true);
        expect(alerts).toEqual([]);
    });

    // Drawn without the configuration, the tab starts from an empty layout, and its save posted
    // a document holding only that layout, which the server stored over every other setting.
    test("with no configuration read from the server, Save sends nothing and says why", async () => {
        const view = await open([], null);

        click(view, "sf-add");
        await save(view);

        expect(server.posts).toEqual([]);
        expect(alerts).toEqual(["Nothing was saved: the configuration could not be read from the server. Reload the page to try again."]);
    });
});

// The same sentence as under a setting, for the sections and the libraries an older app does not read.
describe("which app reads a section", () => {
    const seen = (versions) => { devices = async () => ({ days: 30, latest: "0.55.2", users: { someone: versions } }); };
    const said = (view) => [...view.querySelectorAll(".sf-reads:not([hidden])")].map((line) => line.textContent);
    const UPCOMING = [{ title: "Soon", kind: "upcoming", orientation: "horizontal", upcoming: {} }];
    const FROM = "Read by the app 0.56 and later.";

    test("is said under a section no device draws", async () => {
        seen({ "0.55.2": 3 });
        const view = await open(structuredClone(UPCOMING));

        expect(said(view)).toEqual([`${FROM} Devices that run it: 0 of 3. It changes nothing for now.`]);
        expect(view.querySelector(".sf-reads").previousElementSibling.className).toContain("sf-kind-help");
    });

    test("is said under a library once one is picked, without calling it useless", async () => {
        seen({ "0.55.2": 2, "0.56.0": 1 });
        const view = await open(structuredClone(three.slice(0, 1)));
        expect(said(view)).toEqual([]);

        const library = [...view.querySelectorAll(".sf-card select")].at(-1);
        library.value = FOLDERS[0].ItemId;
        library.dispatchEvent(new Event("change"));
        expect(said(view)).toEqual([`${FROM} Devices that run it: 1 of 3.`]);

        library.value = "";
        library.dispatchEvent(new Event("change"));
        expect(said(view)).toEqual([]);
    });

    test("is not said when the devices are not known, nor when all read it", async () => {
        expect(said(await open(structuredClone(UPCOMING)))).toEqual([]);
        shared.forgetKept();
        seen({ "0.56.0": 3 });
        expect(said(await open(structuredClone(UPCOMING)))).toEqual([]);
    });
});
