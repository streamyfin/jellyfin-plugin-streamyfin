// What a tab does when something it asks for does not come (#322): a schema no tab needs to
// draw stops none of them, and a tab that cannot load names what failed.

import { afterAll, beforeAll, describe, expect, spyOn, test } from "bun:test";

const PAGES = new URL("../../Jellyfin.Plugin.Streamyfin/Pages/", import.meta.url).pathname;
const jsYaml = await import(`${PAGES}Libraries/js-yaml.min.js`);

const before = {};
let answerForm;

const refused = (path, status) => Object.defineProperty(new Response("", { status }), "url", { value: `http://server/${path}` });

beforeAll(() => {
    for (const key of ["Streamyfin", "ApiClient", "LibraryMenu"]) before[key] = window[key];
    before.fetch = globalThis.fetch;
    window.LibraryMenu = { setTabs() {} };
    window.ApiClient = {
        getUrl: (path) => ({
            "shared.js": `${PAGES}shared.js?load-failure`,
            "settings-form.js": `${PAGES}settings-form.js`,
            "js-yaml.js": `${PAGES}Libraries/js-yaml.min.js`,
        })[/configurationpage\?name=(.+)$/.exec(path)?.[1]] ?? `http://server/${path}`,
        ajax: async ({ url }) => {
            if (url.endsWith("settings/form")) return answerForm();
            return { json: async () => ({ Value: jsYaml.dump({ settings: {}, other: { homePage: "Home" } }) }) };
        },
        getCultures: async () => [],
        getInstalledPlugins: async () => [],
    };
});

afterAll(() => {
    globalThis.fetch = before.fetch;
    for (const key of ["Streamyfin", "ApiClient", "LibraryMenu"]) window[key] = before[key];
});

describe("a schema that does not come", () => {
    for (const [what, answer] of [
        ["refused by the server", async () => new Response("Error processing request.", { status: 500 })],
        ["never answered", async () => { throw new TypeError("Failed to fetch"); }],
    ]) {
        test(`${what} leaves the configuration read`, async () => {
            const logged = spyOn(console, "error").mockImplementation(() => {});
            delete window.Streamyfin;
            globalThis.fetch = answer;

            const shared = await import(`${PAGES}shared.js?schema-${what.replaceAll(" ", "-")}`);

            expect(shared.getJsonSchema()).toBeUndefined();
            expect(shared.getConfig()).toEqual({ settings: {}, other: { homePage: "Home" } });
            expect(shared.getDefaultConfig()).toBeDefined();
            expect(logged).toHaveBeenCalled();
            logged.mockRestore();
        });
    }
});

describe("a tab that cannot load", () => {
    for (const page of ["Application", "Targeting"]) {
        test(`says why on the ${page} tab`, async () => {
            const { whyNotLoaded } = await import(`${PAGES}${page}/index.js`);

            expect(whyNotLoaded(refused("streamyfin/v1/settings/form", 403)))
                .toBe("/streamyfin/v1/settings/form answered 403.");
            // ApiClient gives up on a request with nothing to say why.
            expect(whyNotLoaded(undefined)).toBe("the server did not answer in time.");
            // The one case the server's log has something about.
            expect(whyNotLoaded(refused("streamyfin/v1/settings/form", 500)))
                .toBe("/streamyfin/v1/settings/form answered 500. The server log has the reason.");
            expect(whyNotLoaded(new TypeError("Failed to fetch dynamically imported module: http://server/shared.js")))
                .toBe("Failed to fetch dynamically imported module: http://server/shared.js. The browser's console has more.");
            expect(whyNotLoaded(new SyntaxError("Unexpected reserved word")))
                .toBe("the browser could not read a script or an answer (Unexpected reserved word). An outdated browser does that, and so does a proxy that answers with a page of its own.");
        });
    }

    // ApiClient hands a text answer back as a string, where every other is a Response.
    test("says a page came where JSON was asked for", async () => {
        const { readJson, readKept } = await import(`${PAGES}shared.js?proxy-page`);
        answerForm = async () => "<html>Sign in</html>";

        for (const read of [readJson, readKept]) {
            const error = await read("streamyfin/v1/settings/form").catch((e) => e);
            expect(error).toBeInstanceOf(SyntaxError);
            expect(error.message).toBe("/streamyfin/v1/settings/form is not JSON");
        }
    });

    test("shows it in place of the settings", async () => {
        const logged = spyOn(console, "error").mockImplementation(() => {});
        delete window.Streamyfin;
        globalThis.fetch = async () => new Response("{}");
        answerForm = async () => { throw refused("streamyfin/v1/settings/form", 403); };
        const { default: applicationTab } = await import(`${PAGES}Application/index.js`);
        const host = document.createElement("div");
        host.innerHTML = await Bun.file(`${PAGES}Application/index.html`).text();
        const view = host.querySelector("[data-role='page']") ?? host;
        applicationTab(view);

        view.dispatchEvent(new Event("viewshow"));
        const status = view.querySelector("#sf-status");
        for (let tries = 0; tries < 200 && !status.classList.contains("is-error"); tries += 1) {
            await new Promise((resolve) => setTimeout(resolve, 5));
        }

        expect(status.textContent).toBe("The settings could not be loaded: /streamyfin/v1/settings/form answered 403.");
        logged.mockRestore();
    });
});
