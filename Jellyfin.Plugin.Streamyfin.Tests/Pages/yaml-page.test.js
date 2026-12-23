// The Yaml tab's own script against a dashboard made of stubs, with an editor that keeps a text
// and tells when it changes, which is all the tab asks of Monaco to save.
import { afterEach, beforeEach, describe, expect, spyOn, test } from "bun:test";
import { dashboard, versionedServer } from "./versioned-server.js";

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
const { default: yamlTab } = await import(`${PAGES}YamlEditor/index.js`);

const fakeMonaco = () => {
    let models = [];
    const fake = {
        editor: {
            setTheme() {},
            getModels: () => models,
            getEditors: () => [],
            createModel: (text) => {
                let value = text;
                const listeners = [];
                const model = {
                    getValue: () => value,
                    // As Monaco's, it tells its listeners of a text set by a script too.
                    setValue: (next) => {
                        value = next;
                        for (const listener of listeners) listener({ eol: "\n", changes: [{ text: next }] });
                    },
                    listeners,
                    dispose: () => { models = models.filter((one) => one !== model); },
                };
                models = [...models, model];
                return model;
            },
            create: (host, { model, ...options }) => {
                // The options of the editor on screen.
                fake.options = options;
                return {
                    getModel: () => model,
                    onDidChangeModelContent: (listener) => model.listeners.push(listener),
                    updateOptions: (next) => Object.assign(options, next),
                    trigger() {},
                    dispose() {},
                };
            },
        },
        languages: {
            registerCompletionItemProvider: (language, provider) => {
                fake.completion = provider;
                return { dispose() {} };
            },
            CompletionItemKind: {},
        },
        Uri: { parse: (uri) => uri },
        Range: class { constructor(...at) { this.at = at; } },
    };
    return fake;
};

const HELD = { settings: { forwardSkipTime: { locked: false, value: 30 } }, notifications: { itemAdded: { enabled: true } } };
const TEXT = "settings:\n  rewindSkipTime:\n    value: 5\n";

describe("the Yaml tab", () => {
    const mounted = [];
    let server;
    let alerts;
    let before;

    beforeEach(() => {
        before = { ajax: window.ApiClient.ajax, Dashboard: window.Dashboard, jsYaml: shared.tools.jsYaml };
        shared.tools.jsYaml = jsYaml;
        window.Dashboard = dashboard();
        alerts = window.Dashboard.alerts;
        window.monaco = fakeMonaco();
        globalThis.monacoYaml = { configureMonacoYaml: () => ({ dispose() {} }) };
        spyOn(console, "log").mockImplementation(() => {});
    });

    afterEach(() => {
        console.log.mockRestore();
        for (const { host, view } of mounted.splice(0)) {
            view.dispatchEvent(new Event("viewhide"));
            host.remove();
        }
        shared.setOnConfigUpdatedListener("yaml-editor", undefined);
        shared.setYamlConfig(undefined);
        delete window.monaco;
        delete globalThis.monacoYaml;
        window.ApiClient.ajax = before.ajax;
        window.Dashboard = before.Dashboard;
        shared.tools.jsYaml = before.jsYaml;
    });

    const settle = () => new Promise((resolve) => setTimeout(resolve, 20));
    const show = async (view) => {
        view.dispatchEvent(new Event("viewshow"));
        for (let tries = 0; tries < 200 && !monaco.editor.getModels().length; tries += 1) {
            await new Promise((resolve) => setTimeout(resolve, 5));
        }
        await settle();
    };
    const open = async () => {
        server = versionedServer(jsYaml, HELD);
        window.ApiClient.ajax = async (request) => (String(request.url).endsWith("config/yaml")
            ? server.ajax(request)
            : { json: async () => ({ Items: [] }) });
        shared.setYamlConfig(server.holds, server.version);

        const host = document.createElement("div");
        host.innerHTML = await Bun.file(`${PAGES}YamlEditor/index.html`).text();
        document.body.appendChild(host);
        const view = host.firstElementChild;
        mounted.push({ host, view });
        yamlTab(view);
        await show(view);
        return view;
    };

    const model = () => monaco.editor.getModels()[0];
    const summary = (view) => view.querySelector("#sf-dock-summary").textContent;
    const save = async (view) => {
        view.querySelector("#save-btn").click();
        await settle();
    };
    const learn = () => shared.setYamlConfig(server.holds, server.version);

    test("opens on what the server holds, with nothing to save", async () => {
        const view = await open();

        expect(jsYaml.load(model().getValue())).toEqual(HELD);
        expect(summary(view)).toBe("Nothing to save");

        const held = model().getValue();
        model().setValue(TEXT);
        expect(summary(view)).toBe("Edited, not saved");
        model().setValue(held);
        expect(summary(view)).toBe("Nothing to save");
    });

    test("shows what the server made of the document it stored", async () => {
        const view = await open();
        const folded = { settings: { rewindSkipTime: { locked: false, value: 5 } } };
        server.keep = () => jsYaml.dump(folded);

        model().setValue(TEXT);
        await save(view);

        expect(jsYaml.load(model().getValue())).toEqual(folded);
        expect(summary(view)).toBe("Nothing to save");
        expect(view.querySelector("#save-btn").disabled).toBe(true);
    });

    test("a text nobody touched follows the configuration, and is not to save", async () => {
        const view = await open();

        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });
        learn();

        expect(jsYaml.load(model().getValue()).settings.forwardSkipTime.value).toBe(60);
        expect(summary(view)).toBe("Nothing to save");
    });

    // What is offered with the cursor between these two parts of a line.
    const offered = async (before, after = "", { collectionsFail = false } = {}) => {
        const libraries = [{ Id: "f1", Name: "Movies" }];
        const collections = [{ Id: "c1", Name: "Trilogy" }];
        window.ApiClient.getCurrentUserId = () => "u1";
        // As the dashboard's: the raw response, unless the request says it wants JSON.
        window.ApiClient.ajax = async ({ url, dataType }) => {
            if (collectionsFail && !url.endsWith("/Views")) throw new Error("offline");
            const answer = { Items: url.endsWith("/Views") ? libraries : collections };
            return dataType === "json" ? answer : { json: async () => answer };
        };

        const { suggestions } = await monaco.completion.provideCompletionItems(
            { getLineContent: () => before + after },
            { lineNumber: 1, column: before.length + 1 },
        );
        delete window.ApiClient.getCurrentUserId;
        return suggestions;
    };

    // Jellyfin reads a collection as a parentId for the items route only. The others answer with
    // nothing, or with every library's titles.
    test("a parentId is offered the libraries, and the collections for an items section", async () => {
        await open();
        const suggestions = await offered("  parentId: ");

        expect(suggestions.map(({ insertText, label }) => [insertText, label.label, label.description])).toEqual([
            ["f1", "Movies", "Library"],
            ["c1", "Trilogy", "Collection, for an items section only"],
        ]);
    });

    // The value is what stands between the key, with its quote, and the end of the value. The
    // cursor is at the bar, and a name may hold a colon, or even a key, of its own.
    test.each([
        ["nothing yet", "  parentId: ", "|", ""],
        ["an opened quote", '  parentId: "', "|", '"'],
        ["a name", "  - id: ", "Tri|", ""],
        ["a name with a colon", "  parentId: ", "Sci-Fi: Mov|", ""],
        ["a quoted name with a colon", '  parentId: "', "Sci-Fi: |", '"'],
        ["a name that reads as a key", "  parentId: ", "My id: Fi|", ""],
        ["an id, from its start", "  parentId: ", "|0123abcd", ""],
        ["an id, from its middle", "  parentId: ", "0123|abcd", "  # Movies"],
        ["a quoted id, from its middle", "  parentId: '", "0123|abcd", "' # Movies"],
        ["a quoted name with a quote of its own", "  parentId: '", "|Kid''s Movies", "' # Movies"],
        ["a name with an escaped quote", '  parentId: "', 'The |\\"Best\\" Of', '"'],
        ["a name with a comma", "  parentId: ", "|Movies, TV", ""],
        ["a name with a hash", "  parentId: ", "|Movies#1", " # Movies"],
        ["a quoted name with a hash", '  parentId: "', "Films #1|", '"'],
        ["a quoted name, from inside its doubled quote", "  parentId: '", "L'|'Été", "'"],
        ["a name, from the space after it", "  parentId: ", "Dune |", "# Movies"],
        ["a quoted name that reads as a key, between braces", '  - { parentId: "', "Movies, id: Fi|", '" }'],
        ["nothing, before a comment", "  parentId: ", "|", "# Movies"],
        ["a key after a quoted one", '  - { title: "A, B", parentId: ', "Tri|", ", limit: 5 }"],
        ["a key between braces after another", "  items: { parentId: ", "Tri|", " }"],
        ["a key in a list between brackets", "  sections: [{ parentId: ", "Tri|", " }]"],
        ["a key after lists and braces", "  - { filters: [IsPlayed, IsFavorite], items: { limit: 5 }, parentId: ", "Tri|", " }"],
        ["a key of braces opened on a line above", "    parentId: ", "01|23", ","],
        ["the last key of braces opened above", "    parentId: ", "01|23", " }, # Movies"],
        ["a name that ends with a bracket", "  parentId: ", "|Movies [4K]", ""],
        ["the last key of a line", "  - { id: a, parentId: ", "01|23", " }"],
        ["the first key of a line", "  - { parentId: ", "01|23", ", limit: 5 }"],
    ])("picking one replaces the whole value: %s", async (_what, key, value, rest) => {
        const [typed, left] = value.split("|");
        await open();
        const suggestions = await offered(key + typed, left + rest);

        expect(suggestions.map(({ range }) => range.at)).toEqual(
            Array(2).fill([1, key.length + 1, 1, key.length + typed.length + left.length + 1]),
        );
    });

    test.each([
        ["after its closing quote", '  parentId: "Movies"', " # Movies"],
        ["in a comment", "  parentId: f1 # Mov", ""],
        ["in the next key's value", "  - { parentId: f1, limit: 5", " }"],
        ["in another key's value", "  title: Mov", ""],
        ["in a name that reads as a key", '  title: "Movies, id: Fi', '"'],
    ])("nothing is offered with the cursor out of the value: %s", async (_what, before, after) => {
        await open();

        expect(await offered(before, after)).toEqual([]);
    });

    test("the libraries are offered when the collections cannot be read", async () => {
        const warned = spyOn(console, "warn").mockImplementation(() => {});
        await open();
        const suggestions = await offered("  parentId: ", "", { collectionsFail: true });
        warned.mockRestore();

        expect(suggestions.map(({ insertText }) => insertText)).toEqual(["f1"]);
    });

    // The list opens on the colon, and YAML reads no value without a space after it, nor a comment
    // without one before.
    test("picking one adds the space YAML wants on either side", async () => {
        await open();

        expect((await offered("  parentId:")).map(({ insertText }) => insertText)).toEqual([" f1", " c1"]);
        expect((await offered("  parentId: ")).map(({ insertText }) => insertText)).toEqual(["f1", "c1"]);
        expect((await offered("  parentId: ", "# Movies")).map(({ insertText }) => insertText)).toEqual(["f1 ", "c1 "]);
    });

    // Another tab's save, answered while a text was being typed here, replaced the text: only a
    // configuration read again after an answer that never came left it alone (#284).
    test("a text being typed stays when the configuration changes, and that is said before it is sent", async () => {
        const view = await open();
        model().setValue(TEXT);
        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });
        learn();

        expect(model().getValue()).toBe(TEXT);
        expect(summary(view)).toBe("Edited, not saved");

        await save(view);
        expect(server.posts).toEqual([]);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("Your text is still here");
        expect(view.querySelector("#save-btn").disabled).toBe(false);

        await save(view);
        expect(jsYaml.load(server.posts[0].Value)).toEqual(jsYaml.load(TEXT));
        expect(alerts).toHaveLength(1);
        expect(summary(view)).toBe("Nothing to save");
    });

    test("a text refused as made from an older configuration stays, and Save again puts it in place", async () => {
        const view = await open();
        model().setValue(TEXT);
        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });

        await save(view);
        expect(server.stored().settings.forwardSkipTime.value).toBe(60);
        expect(model().getValue()).toBe(TEXT);
        expect(alerts).toHaveLength(1);
        expect(alerts[0]).toContain("Your text is still here");

        await save(view);
        expect(server.stored()).toEqual(jsYaml.load(TEXT));
        expect(alerts).toHaveLength(1);
    });

    test("an example loaded while the text is on its way is still to save", async () => {
        const view = await open();
        const release = server.hold();

        model().setValue(TEXT);
        view.querySelector("#save-btn").click();
        model().setValue("settings: {}\n");
        release();
        await settle();

        expect(model().getValue()).toBe("settings: {}\n");
        expect(summary(view)).toBe("Edited, not saved");
        expect(view.querySelector("#save-btn").disabled).toBe(false);
    });

    // Each showing added its own listeners to the two buttons, and those of the editors already
    // taken down threw on every click.
    test("shown a second time, its buttons act on the editor on screen only", async () => {
        const view = await open();
        view.dispatchEvent(new Event("viewhide"));
        await show(view);
        const errors = [];
        const failed = (event) => { errors.push(event.message); event.preventDefault(); };
        window.addEventListener("error", failed);

        try {
            view.querySelector("#example-btn").click();
            model().setValue(TEXT);
            await save(view);
        } finally {
            window.removeEventListener("error", failed);
        }

        expect(errors).toEqual([]);
        expect(server.posts).toHaveLength(1);
    });

    // It opens on the configuration from before that save: a text typed over it undid the save.
    test("shown again while a save is on its way, it is read only until that one is answered", async () => {
        const view = await open();
        const release = server.hold();

        model().setValue(TEXT);
        view.querySelector("#save-btn").click();
        view.dispatchEvent(new Event("viewhide"));
        await show(view);
        const whileOnItsWay = { readOnly: monaco.options.readOnly, held: view.querySelector("#save-btn").disabled };
        release();
        await settle();

        expect(whileOnItsWay).toEqual({ readOnly: true, held: true });
        expect(monaco.options.readOnly).toBe(false);
        expect(jsYaml.load(model().getValue())).toEqual(jsYaml.load(TEXT));
        expect(summary(view)).toBe("Nothing to save");

        model().setValue("other:\n  homePage: Home\n");
        expect(view.querySelector("#save-btn").disabled).toBe(false);
    });

    test("shown again while a save is on its way that is then refused, it can be typed in", async () => {
        const view = await open();
        const release = server.hold();
        server.refuses = "Skip time accepts 0 to 60, and this is 600.";

        model().setValue(TEXT);
        view.querySelector("#save-btn").click();
        view.dispatchEvent(new Event("viewhide"));
        await show(view);
        release();
        await settle();

        expect(alerts).toEqual([server.refuses]);
        expect(monaco.options.readOnly).toBe(false);
    });

    // The server gives the document back without the comment, so the two texts differ.
    test("a text stored whose answer was lost is no longer to save", async () => {
        const logged = spyOn(console, "error").mockImplementation(() => {});
        const view = await open();
        server.keep = (yaml) => jsYaml.dump(jsYaml.load(yaml));
        server.lost = true;

        model().setValue(`# Ours\n${TEXT}`);
        await save(view);
        logged.mockRestore();
        server.lost = false;

        expect(summary(view)).toBe("Nothing to save");

        model().setValue("other:\n  homePage: Home\n");
        await save(view);
        expect(alerts).toEqual([]);
        expect(server.stored()).toEqual({ other: { homePage: "Home" } });
    });

    test("shown again after a text was left unsaved, it opens on what the server holds", async () => {
        const view = await open();
        model().setValue(TEXT);
        view.dispatchEvent(new Event("viewhide"));
        server.elsewhere((config) => { config.settings.forwardSkipTime.value = 60; });
        learn();
        await show(view);

        expect(jsYaml.load(model().getValue()).settings.forwardSkipTime.value).toBe(60);
        expect(summary(view)).toBe("Nothing to save");

        model().setValue(TEXT);
        await save(view);
        expect(alerts).toEqual([]);
        expect(server.stored()).toEqual(jsYaml.load(TEXT));
    });
});
