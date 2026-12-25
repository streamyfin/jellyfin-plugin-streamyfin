// The admin pages in another language: their texts reach Crowdin, and come back on the page.

import { afterAll, afterEach, beforeAll, describe, expect, spyOn, test } from "bun:test";
import fs from "node:fs";
import { named, pageTexts, readResx, RESX, untranslated, writeResx } from "../../scripts/page-texts.js";

const PAGES = new URL("../../Jellyfin.Plugin.Streamyfin/Pages/", import.meta.url).pathname;

const before = {};
beforeAll(() => {
    for (const key of ["Streamyfin", "ApiClient", "LibraryMenu"]) before[key] = window[key];
    before.fetch = globalThis.fetch;
    window.Streamyfin = { shared: true };
    window.ApiClient = { getUrl: (address) => `http://server/${address}` };
});
afterAll(() => {
    globalThis.fetch = before.fetch;
    for (const key of ["Streamyfin", "ApiClient", "LibraryMenu"]) window[key] = before[key];
});
afterEach(() => { delete window.Streamyfin?.translate; });

const speaking = (words) => { window.Streamyfin.translate = (text) => words[text]; };

describe("the file Crowdin translates", () => {
    test("says what the pages say: bun scripts/page-texts.js --write", async () => {
        const held = fs.readFileSync(RESX, "utf8");

        expect(writeResx(await pageTexts(), readResx(held))).toBe(held);
    });

    test("leaves out no text a script shows: pass it through t()", () => {
        expect(untranslated()).toEqual([]);
    });

    test("keeps the name of a text it had, and gives two texts that start alike two names", () => {
        const names = named(["Next up", "Next Up", "Save"], new Map([["Store", "Save"]]));

        expect([...names]).toEqual([["Next up", "NextUp"], ["Next Up", "NextUp2"], ["Save", "Store"]]);
    });
});

describe("a page's own HTML", () => {
    const page = (html) => {
        const view = document.createElement("div");
        view.innerHTML = html;
        return view;
    };
    let shared;
    beforeAll(async () => { shared = await import(`${PAGES}shared.js`); });

    test("takes the texts, on one line or several, and what a field or a button says of itself", () => {
        const view = page(`<button title="Drag to move">
            Save
            changes <i>3</i></button><input placeholder="Find a user" aria-label="Group name">`);
        speaking({ "Save changes": "Enregistrer", "Drag to move": "Glisser", "Find a user": "Chercher", "Group name": "Nom" });

        shared.translateView(view);

        expect(view.querySelector("button").textContent.trim()).toMatch(/^Enregistrer\s+3$/);
        expect(view.querySelector("button").title).toBe("Glisser");
        expect(view.querySelector("input").placeholder).toBe("Chercher");
        expect(view.querySelector("input").getAttribute("aria-label")).toBe("Nom");
    });

    test("stays in English where a text has no translation, and in an English dashboard", () => {
        const html = "<p title=\"Reset\">Save changes</p>";
        const view = page(html);
        shared.translateView(view);
        expect(view.innerHTML).toBe(html);

        speaking({});
        shared.translateView(view);
        expect(view.innerHTML).toBe(html);
    });

    // A page is shown again without being read again.
    test("is translated once", () => {
        const view = page("<p>Home</p>");
        speaking({ Home: "Other", Other: "Home" });

        shared.translateView(view);
        shared.translateView(view);

        expect(view.textContent).toBe("Other");
    });

    const SENTENCE = "<p data-sf-sentence>See <a href=\"https://example.org/\">the guide</a> and <b>save</b>.</p>";
    const ENGLISH = "See <1>the guide</1> and <2>save</2>.";

    test("keeps a sentence's link when the translation moves it", () => {
        const view = page(SENTENCE);
        const link = view.querySelector("a");
        speaking({ [ENGLISH]: "<2>Enregistrez</2>, puis lisez <1>le guide</1>." });

        shared.translateView(view);

        expect(view.innerHTML)
            .toBe("<p data-sf-sentence=\"\"><b>Enregistrez</b>, puis lisez <a href=\"https://example.org/\">le guide</a>.</p>");
        expect(view.querySelector("a")).toBe(link);
    });

    for (const [what, said] of [
        ["loses an element", "Lisez <1>le guide</1>."],
        ["repeats one", "<1>Lisez</1> <1>le guide</1> et <2>enregistrez</2>."],
        ["names one the page does not have", "<1>Lisez</1> <2>le guide</2> <3>ici</3>."],
    ]) {
        test(`keeps the English sentence when the translation ${what}`, () => {
            const view = page(SENTENCE);
            speaking({ [ENGLISH]: said });

            shared.translateView(view);

            expect(view.textContent).toBe("See the guide and save.");
        });
    }

    test("never reads a translation as HTML", () => {
        const view = page(`<p>Home</p>${SENTENCE}`);
        const image = "<img src=x onerror=alert(1)>";
        speaking({ Home: image, [ENGLISH]: `${image} <1>${image}</1> <2>b</2>` });

        shared.translateView(view);

        expect(view.querySelector("img")).toBeNull();
        expect(view.querySelector("p").textContent).toBe(image);
    });
});

describe("the texts the server describes", () => {
    test("a setting is shown in the dashboard's language, and keeps what the pages know it by", async () => {
        const { inWords } = await import(`${PAGES}settings-form.js`);
        speaking({ Off: "Non", Title: "Titre", Help: "Aide", Part: "Partie", Movies: "Films", Music: "Musique" });

        expect(inWords({
            key: "a", category: "Music", title: "Title", description: "Help",
            options: [{ value: "off", label: "Off" }, { value: "f137a2dd21bbc1b99aa5c0f6bf02a805", label: "Movies" }],
            parts: [{ key: "b", title: "Part" }],
        })).toEqual({
            key: "a", category: "Music", title: "Titre", description: "Aide",
            // The second is a library, whose name is the administrator's.
            options: [{ value: "off", label: "Non" }, { value: "f137a2dd21bbc1b99aa5c0f6bf02a805", label: "Movies" }],
            parts: [{ key: "b", title: "Partie" }],
        });
    });

    test("an example's rows start with titles in that language", async () => {
        const { fromExample } = await import(`${PAGES}home-editor.js`);
        speaking({ "For You": "Pour vous" });

        expect(fromExample({ sections: [{ title: "For You" }, {}] }).map((section) => section.title)).toEqual(["Pour vous", undefined]);
    });
});

describe("the dashboard's language", () => {
    const jsYaml = `${PAGES}Libraries/js-yaml.min.js`;
    let asked;
    let answer;

    const load = async (language) => {
        asked = [];
        window.Streamyfin = undefined;
        document.documentElement.lang = language;
        globalThis.fetch = async () => new Response("{}");
        window.LibraryMenu = { setTabs() {} };
        window.ApiClient = {
            getUrl: (address) => (address.endsWith("js-yaml.js") ? jsYaml : `http://server/${address}`),
            ajax: async ({ url }) => {
                if (url.includes("v1/texts")) {
                    asked.push(url);
                    return answer();
                }
                return { json: async () => ({ Value: "settings: {}" }) };
            },
        };
        return import(`${PAGES}shared.js?texts-${language}-${Math.random()}`);
    };
    afterEach(() => {
        document.documentElement.lang = "";
        window.Streamyfin = { shared: true };
    });

    test("is asked for, and read before the page draws", async () => {
        answer = async () => ({ json: async () => ({ Home: "Accueil" }) });
        const shared = await load("fr");

        expect(asked).toEqual(["http://server/streamyfin/v1/texts?language=fr"]);
        expect(shared.StreamyfinTabs().map((tab) => tab.name)).toContain("Accueil");
        expect(shared.StreamyfinTabs().map((tab) => tab.name)).toContain("Targeting");
        expect(window.Streamyfin.shared).toBeDefined();
    });

    test("asks for nothing in English", async () => {
        await load("en-us");
        expect(asked).toEqual([]);
    });

    // The browser's language is set first and the user's replaces it once their settings came.
    test("is read again when it settles before the first page is shown", async () => {
        answer = async () => ({ json: async () => ({ Home: "Accueil" }) });
        const shared = await load("en-us");
        const reload = spyOn(window.location, "reload").mockImplementation(() => {});
        document.documentElement.lang = "fr";

        await shared.followLanguage();

        expect(shared.StreamyfinTabs().map((tab) => tab.name)).toContain("Accueil");
        expect(reload).not.toHaveBeenCalled();
        reload.mockRestore();
    });

    test("reloads the dashboard when it changed after a page was shown, and only then", async () => {
        answer = async () => ({ json: async () => ({ Home: "Accueil" }) });
        const shared = await load("en-us");
        const reload = spyOn(window.location, "reload").mockImplementation(() => {});
        shared.translateView(document.createElement("div"));

        for (const same of ["en-us", "en-gb"]) {
            document.documentElement.lang = same;
            await shared.followLanguage();
        }
        expect(reload).not.toHaveBeenCalled();

        document.documentElement.lang = "fr";
        // It never answers, so the page about to go draws nothing.
        const drew = await Promise.race([shared.followLanguage().then(() => true), new Promise((resolve) => setTimeout(resolve, 20, false))]);

        expect(reload).toHaveBeenCalledTimes(1);
        expect(drew).toBe(false);
        reload.mockRestore();
    });

    test("leaves the pages in English when the texts do not come", async () => {
        const logged = spyOn(console, "error").mockImplementation(() => {});
        answer = async () => { throw new TypeError("Failed to fetch"); };
        const shared = await load("fr");

        expect(shared.StreamyfinTabs().map((tab) => tab.name)).toContain("Home");
        expect(shared.getConfig()).toBeDefined();
        expect(logged).toHaveBeenCalled();
        logged.mockRestore();
    });
});
