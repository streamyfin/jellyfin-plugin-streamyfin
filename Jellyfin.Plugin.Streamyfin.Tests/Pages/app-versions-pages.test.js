// The Application and Targeting tabs counting devices, against a dashboard made of stubs. The
// shared module and the form are the real files, the shared module as a copy of its own, loaded
// the way application-save.test.js does.

import { afterAll, afterEach, beforeAll, describe, expect, test } from "bun:test";
import { dashboard, versionedServer } from "./versioned-server.js";

const PAGES = new URL("../../Jellyfin.Plugin.Streamyfin/Pages/", import.meta.url).pathname;
const jsYaml = await import(`${PAGES}Libraries/js-yaml.min.js`);

const ALEX = "11111111111111111111111111111111";
const SAM = "22222222222222222222222222222222";
const KIM = "33333333333333333333333333333333";
const KEY = "neverTranscodeAtMax";
const FIELDS = [{
    key: KEY, category: "Playback controls", group: "Quality", title: "Never transcode at Max", description: "", control: "Toggle",
    lockable: true, minimum: null, maximum: null, step: null, options: [], dependsOn: null, since: "0.56.0", unread: false,
}];
const LOCKED = { [KEY]: { value: true, locked: true } };
const GROUP = { id: "g", name: "Kids", priority: 0, settings: LOCKED, userIds: [SAM] };
const DEVICES = { days: 30, latest: "0.55.2", users: { [ALEX]: { "0.56.0": 1, "0.55.2": 1 }, [SAM]: { "0.55.2": 1 } } };

let answerDevices = async () => DEVICES;
const ANSWERS = {
    "streamyfin/v1/settings/form": async () => FIELDS,
    "streamyfin/v1/devices/versions": () => answerDevices(),
    "streamyfin/v1/groups": async () => [GROUP],
    "streamyfin/v1/notifications/events": async () => [],
    [`streamyfin/v1/users/${ALEX}/settings`]: async () => ({ settings: LOCKED }),
    [`streamyfin/v1/users/${KIM}/settings`]: async () => ({ settings: LOCKED }),
    "streamyfin/config/default": async () => ({ Value: jsYaml.dump({ settings: {} }) }),
};
const page = (name) => ({
    "shared.js": `${PAGES}shared.js?app-versions`,
    "settings-form.js": `${PAGES}settings-form.js`,
    "own-choices.js": `${PAGES}own-choices.js`,
    "js-yaml.js": `${PAGES}Libraries/js-yaml.min.js`,
})[name];

const kept = {};
let shared;
const tabs = {};

beforeAll(async () => {
    for (const key of ["Streamyfin", "ApiClient", "Dashboard", "LibraryMenu"]) kept[key] = window[key];
    kept.fetch = globalThis.fetch;

    const server = versionedServer(jsYaml, { settings: LOCKED });
    delete window.Streamyfin;
    window.ApiClient = {
        getUrl: (path) => page(/configurationpage\?name=(.+)$/.exec(path)?.[1]) ?? `http://server/${path}`,
        ajax: async (request) => {
            const path = String(request.url).replace("http://server/", "");
            if (path === "streamyfin/config/yaml") return server.ajax(request);
            const answer = await (ANSWERS[path] ?? (async () => ({})))();
            return { json: async () => answer };
        },
        getCultures: async () => [],
        getInstalledPlugins: async () => [],
        getUsers: async () => [{ Id: ALEX, Name: "alex" }, { Id: SAM, Name: "sam" }, { Id: KIM, Name: "kim" }],
    };
    window.LibraryMenu = { setTabs() {} };
    window.Dashboard = dashboard();
    globalThis.fetch = async () => new Response("{}");

    shared = await import(page("shared.js"));
    shared.setYamlConfig(server.holds, server.version);
    for (const tab of ["Application", "Targeting"]) tabs[tab] = (await import(`${PAGES}${tab}/index.js`)).default;
});

afterAll(() => {
    for (const [key, value] of Object.entries(kept)) {
        if (key === "fetch") globalThis.fetch = value;
        else window[key] = value;
    }
});

let view;
const until = async (done) => {
    for (let tries = 0; tries < 200 && !done(); tries += 1) await new Promise((resolve) => setTimeout(resolve, 5));
};
const open = async (tab) => {
    shared.forgetKept();
    const host = document.createElement("div");
    host.innerHTML = await Bun.file(`${PAGES}${tab}/index.html`).text();
    document.body.appendChild(host);
    view = host.querySelector("[data-role='page']");
    tabs[tab](view);
    view.dispatchEvent(new Event("viewshow"));
    await until(() => view.querySelector("#sf-editor .sf-row"));
};
afterEach(() => {
    view.dispatchEvent(new Event("viewhide"));
    view.parentElement.remove();
    answerDevices = async () => DEVICES;
});

const seen = () => view.querySelector("#sf-seen");
const reads = () => view.querySelector(`.sf-row[data-key="${KEY}"] .sf-reads`);

describe("the Application tab", () => {
    test("counts every device of the server", async () => {
        await open("Application");

        expect(seen().textContent).toStartWith("Devices seen with the Streamyfin app in the last 30 days: 3");
        expect(reads().textContent).toBe("Read by the app 0.56 and later. Devices that run it: 1 of 3.");
    });

    test("draws the form without the line when the devices cannot be read", async () => {
        answerDevices = async () => { throw new Response("", { status: 500 }); };
        await open("Application");

        expect(view.querySelector(`.sf-row[data-key="${KEY}"] .sf-state`)).not.toBeNull();
        expect(view.querySelector("#sf-status").hidden).toBe(true);
        expect(seen().hidden).toBe(true);
        expect(reads().hidden).toBe(true);
    });
});

describe("the Targeting tab", () => {
    test("counts the members of the group, and again as one is ticked and put back", async () => {
        await open("Targeting");
        const NONE = "Read by the app 0.56 and later. Devices that run it: 0 of 1. It changes nothing for now.";

        expect(seen().textContent).toStartWith("Devices of this group seen with the Streamyfin app in the last 30 days: 1");
        expect(reads().textContent).toBe(NONE);
        expect(reads().classList.contains("is-warn")).toBe(true);

        view.querySelector(`#sf-members input[value="${ALEX}"]`).click();
        expect(seen().textContent).toContain("in the last 30 days: 3");
        expect(reads().textContent).toBe("Read by the app 0.56 and later. Devices that run it: 1 of 3.");

        view.querySelector("#sf-discard").click();
        expect(seen().textContent).toContain("in the last 30 days: 1");
        expect(reads().textContent).toBe(NONE);
    });

    test("counts one person's, and says when they have none", async () => {
        await open("Targeting");
        const pick = async (id, said) => {
            const picker = view.querySelector("#sf-user");
            picker.value = id;
            picker.dispatchEvent(new Event("change"));
            await until(() => seen().textContent.startsWith(said));
        };

        await pick(ALEX, "Devices of this person");
        expect(seen().textContent).toStartWith("Devices of this person seen with the Streamyfin app in the last 30 days: 2");
        expect(reads().textContent).toBe("Read by the app 0.56 and later. Devices that run it: 1 of 2.");

        await pick(KIM, "No device");
        expect(seen().textContent).toBe("No device of this person has used the Streamyfin app in the last 30 days.");
        expect(reads().textContent).toBe("Read by the app 0.56 and later.");
        expect(reads().classList.contains("is-warn")).toBe(false);
    });
});

describe("the button that clears a level", () => {
    test("says what it clears, for one person and for a group", async () => {
        await open("Targeting");
        const button = view.querySelector("#sf-delete");
        expect(button.textContent).toBe("Delete this group");

        const person = view.querySelector("#sf-user");
        person.value = ALEX;
        person.dispatchEvent(new Event("change"));
        await until(() => view.querySelector("#sf-level-title").textContent === "alex");
        expect(button.textContent).toBe("Clear this user's settings");

        view.querySelector('[data-group-id="g"]').click();
        await until(() => view.querySelector("#sf-level-title").textContent === "Kids");
        expect(button.textContent).toBe("Delete this group");
    });
});

// Both read <html> on their own once, which Jellyfin 10.11 keeps dark under a light theme (#398).
describe("the dashboard's theme", () => {
    for (const tab of ["Application", "Targeting"]) {
        test(`is the painted one on the ${tab} tab`, async () => {
            const painted = document.createElement("div");
            painted.className = "backgroundContainer";
            painted.style.backgroundColor = "rgb(242, 242, 242)";
            document.body.append(painted);
            document.documentElement.style.backgroundColor = "rgb(16, 16, 16)";
            try {
                await open(tab);
                expect(view.querySelector("#sf-app").dataset.sfTheme).toBe("light");
            } finally {
                painted.remove();
                document.documentElement.removeAttribute("style");
            }
        });
    }
});
