export const SCHEMA_URL = window.ApiClient.getUrl('streamyfin/config/schema');
export const YAML_URL = window.ApiClient.getUrl('streamyfin/config/yaml');
export const DEFAULT_URL = window.ApiClient.getUrl('streamyfin/config/default');
export const NOTIFICATION_URL = window.ApiClient.getUrl('streamyfin/notification');
export const tools = {jsYaml: undefined};

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

// A text written here and translated where it is shown, since this runs before the texts are read.
const later = (text) => text;

// Answers that change only when the plugin is updated or the server's libraries move,
// kept a few minutes. Every move between tabs asked for the same descriptions again, one
// round trip after the other: nothing at home, most of a second on a phone or a VPN.
// A failed answer is not kept, a save forgets everything, and each caller gets its own
// copy, so a page that changes what it was handed does not change it for the next one.
const KEPT_FOR = 5 * 60 * 1000;
const kept = new Map();

export const remembered = (key, load, maxAge = KEPT_FOR) => {
    const entry = kept.get(key);
    if (entry && Date.now() - entry.at < maxAge) return entry.answer.then(structuredClone);

    const answer = Promise.resolve().then(load);
    kept.set(key, { answer, at: Date.now() });
    answer.catch(() => {
        if (kept.get(key)?.answer === answer) kept.delete(key);
    });
    return answer.then(structuredClone);
};

// A GET of the server's, by path. ApiClient hands a text answer back as a string, which is
// what the page of a proxy is.
export const readJson = (path) =>
    window.ApiClient.ajax({ type: "GET", url: window.ApiClient.getUrl(path), contentType: "application/json" })
        .then((response) => {
            if (typeof response === "string") throw new SyntaxError(`/${path} is not JSON`);
            return response.json();
        });

// The same, kept as above.
export const readKept = (path, maxAge) => remembered(path, () => readJson(path), maxAge);

export const forgetKept = () => kept.clear();

// What the other tabs ask for first, fetched once one tab has drawn, so moving to them
// does not wait on the network either.
export const KEPT_DESCRIPTIONS = [
    "streamyfin/v1/settings/form",
    "streamyfin/v1/notifications/form",
    "streamyfin/v1/notifications/events",
    "streamyfin/v1/devices/versions",
];
export const warmKept = () => {
    for (const path of KEPT_DESCRIPTIONS) readKept(path).catch(() => {});
};

// How many devices run each version of the app, account by account, or null when the server did
// not say: the pages work without it.
export const readDevices = () => readKept("streamyfin/v1/devices/versions")
    .then((answer) => (answer?.users ? answer : null))
    .catch(() => null);

const plainId = (id) => String(id).replace(/-/g, "").toLowerCase();

/** The devices of some people, or everyone's when `ids` is left out: how many, and of each version. */
export const devicesOf = (answer, ids) => {
    if (!answer) return null;

    const wanted = ids && new Set(ids.map(plainId));
    const versions = {};
    for (const [id, theirs] of Object.entries(answer.users)) {
        if (wanted && !wanted.has(plainId(id))) continue;
        for (const [version, count] of Object.entries(theirs)) versions[version] = (versions[version] ?? 0) + count;
    }
    const total = Object.values(versions).reduce((sum, count) => sum + count, 0);
    return { days: answer.days, latest: answer.latest, total, versions };
};

const compareVersions = (a, b) => {
    const [left, right] = [a, b].map((version) => version.split(".").map(Number));
    const at = left.findIndex((part, index) => part !== right[index]);
    return at < 0 ? 0 : left[at] - right[at];
};

// A version as the server writes it. ">0.55.2" is the one after that, which has no number yet:
// any version past 0.55.2 is 0.55.3 or more.
const versionFrom = (written) => {
    if (!written.startsWith(">")) return written;
    const [major, minor, patch] = written.slice(1).split(".").map(Number);
    return `${major}.${minor}.${patch + 1}`;
};

const shortVersion = (version) => version.replace(/^(\d+\.\d+)\.0$/, "$1");

/**
 * What to say of the apps that read a setting, or null when there is nothing worth saying.
 *
 * @param field Its `since`, `until` and `unread`, as the form gives them. `server` when the
 *     server acts on it too, so it changes something whatever the apps are.
 * @param state "free", "suggested" or "locked".
 * @param seen What devicesOf answered.
 */
export const appReads = ({ since, until, unread, server = false }, state, seen) => {
    const set = state !== "free";
    const say = (parts, warn = false) => ({ text: (warn ? [...parts, t("It changes nothing for now.")] : parts).join(" "), warn });

    if (unread) return say([t("No app reads it yet.")], set);
    if (!since && !until) return null;

    const from = versionFrom(since ?? until);
    const reading = Object.entries(seen?.versions ?? {})
        .filter(([version]) => (compareVersions(version, from) >= 0) === Boolean(since))
        .reduce((sum, [, count]) => sum + count, 0);
    const counted = seen?.total ? [t("Devices that run it: {count} of {total}.", { count: reading, total: seen.total })] : [];

    // Never a warning: a newer app can still carry the value over to what replaced the setting.
    if (until) return say([t("Read by the app before {version}.", { version: shortVersion(from) }), ...counted]);

    const read = since.startsWith(">")
        ? t("Read by apps newer than {version}.", { version: since.slice(1) })
        : t("Read by the app {version} and later.", { version: shortVersion(since) });
    if (!seen) return null;
    if (!seen.total) return compareVersions(from, seen.latest) > 0 ? say([read]) : null;
    if (reading === seen.total || (reading > 0 && !set)) return null;
    return say([read, ...counted], reading === 0 && set && !server);
};

const SEEN = {
    server: {
        some: later("Devices seen with the Streamyfin app in the last {days} days: {total}"),
        none: later("No device has used the Streamyfin app on this server in the last {days} days."),
    },
    group: {
        some: later("Devices of this group seen with the Streamyfin app in the last {days} days: {total}"),
        none: later("No device of this group has used the Streamyfin app in the last {days} days."),
    },
    user: {
        some: later("Devices of this person seen with the Streamyfin app in the last {days} days: {total}"),
        none: later("No device of this person has used the Streamyfin app in the last {days} days."),
    },
};

/** The line above the settings: how many devices the sentences under them count, and their versions. */
export const drawSeen = (line, seen, whose = "server") => {
    line.hidden = !seen;
    if (!seen) return;

    const phone = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    phone.setAttribute("viewBox", "0 0 24 24");
    phone.setAttribute("aria-hidden", "true");
    const shape = document.createElementNS("http://www.w3.org/2000/svg", "path");
    shape.setAttribute("d", "M9 3h6a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2zM11 17.5h2");
    phone.appendChild(shape);

    const text = document.createElement("span");
    text.textContent = t(SEEN[whose][seen.total ? "some" : "none"], { days: seen.days, total: seen.total });
    if (seen.total) {
        const versions = document.createElement("span");
        versions.className = "sf-seen-versions";
        versions.textContent = Object.entries(seen.versions)
            .sort(([a], [b]) => compareVersions(b, a))
            // Unbreakable inside one version, so a long list wraps between two.
            .map(([version, count]) => `${version}\u00a0×\u00a0${count}`)
            .join(" · ");
        text.append(" ", versions);
    }
    line.replaceChildren(phone, text);
};

// Asking the server to try an address, for whichever page drew the button. Here rather
// than in each page because both tabs draw the same form from the same description, and
// a third hand rolled ApiClient wrapper is a third place to forget when this changes.
// Asking before something that cannot be undone. Jellyfin's own dialog when the
// dashboard offers one, the browser's otherwise, and a refusal on anything unexpected
// so a broken dialog never reads as a yes.
export const confirmed = (message) => new Promise((resolve) => {
    if (!window.Dashboard?.confirm) {
        resolve(window.confirm(message));
        return;
    }

    let answered = false;
    const answer = (yes) => {
        if (!answered) {
            answered = true;
            resolve(yes);
        }
    };

    // Both dashboards this plugin supports, 10.11.11 and 12.0.0, hand back undefined and
    // answer through the callback, true for yes and false for no. Reading the return value
    // therefore read every cancelled question as a yes: deleting a settings group went
    // ahead when the administrator clicked Cancel. The promise shape is still handled, for
    // a dashboard that has one and ignores the callback.
    const returned = window.Dashboard.confirm(message, "Streamyfin", (yes) => answer(yes !== false));

    if (typeof returned?.then === "function") {
        returned.then(() => answer(true), () => answer(false));
    }

    // A dialog that answers neither way leaves this pending, so nothing that cannot be
    // undone happens. Saying yes on an answer that never came is the one outcome worth
    // avoiding.
});

// The dock's way out of a page that opens already refusing to save. Here rather than in
// each page because both tabs draw the same form and the same dock, and writing it twice
// is what let one copy leak a listener per tab switch.
export const wireFindProblem = (button, form, signal, goTo) => {
    if (!button) return;

    button.addEventListener(
        "click",
        () => {
            const found = form()?.firstProblem();
            if (found) goTo(found);
        },
        signal ? { signal } : undefined);
};

// The Descriptions and Keys switches in the top row of every tab that lists settings.
// One choice for the whole dashboard, kept in the browser: help text switched off on one
// tab is off on the others, since it was turned off for the settings and not for a tab.
const DESCRIPTIONS_KEY = "streamyfin.admin.descriptions";
const KEYS_KEY = "streamyfin.admin.keys";
const LEGEND_KEY = "streamyfin.admin.legend";

const recall = (key) => {
    try {
        return window.localStorage.getItem(key);
    } catch {
        return null;
    }
};

const keep = (key, value) => {
    try {
        window.localStorage.setItem(key, value);
    } catch {
        // A dashboard that blocks storage just forgets the choice.
    }
};

export const showsDescriptions = () => recall(DESCRIPTIONS_KEY) !== "off";
// The YAML keys are for the hands that live in the Yaml tab; everyone else sees names.
export const showsKeys = () => recall(KEYS_KEY) === "on";

// Each tab's legend is shown until it is closed on that tab, which leaves the others as
// they were: an administrator who knows the boxes on one tab may not know the states on
// another. The banner names its tab.
const legendKey = (view) => `${LEGEND_KEY}.${view?.querySelector?.("[data-sf-legend-banner]")?.dataset.sfLegendBanner ?? ""}`;
export const showsLegend = (view) => recall(legendKey(view)) !== "off";

const DISPLAY_SWITCHES = [
    ["sf-terse", () => showsDescriptions(), (view, on) => keep(DESCRIPTIONS_KEY, on ? "on" : "off")],
    ["sf-keys", () => showsKeys(), (view, on) => keep(KEYS_KEY, on ? "on" : "off")],
    ["sf-legend-toggle", (view) => showsLegend(view), (view, on) => keep(legendKey(view), on ? "on" : "off")],
];

const paintSwitch = (toggle, on) => {
    toggle.setAttribute("aria-pressed", String(on));
    const pip = toggle.querySelector(".sf-pip");
    if (pip) pip.textContent = on ? t("ON") : t("OFF");
};

// A card a page draws outside its form follows the switches by carrying this attribute:
// the Targeting tab's events card kept its help text with Descriptions off.
// The legend's banner shows with its tab's Legend switch.
const applyToFollowers = (view, choice) => {
    for (const node of view.querySelectorAll("[data-sf-follows-display]")) {
        node.classList.toggle("is-terse", !choice.descriptions);
        node.classList.toggle("is-keyless", !choice.keys);
    }
    for (const banner of view.querySelectorAll("[data-sf-legend-banner]")) {
        banner.hidden = !choice.legend;
    }
};

// Both choices as the view's switches show them, or as remembered for one it lacks.
const shown = (view) => {
    const pressed = (id, read) => {
        const toggle = view.querySelector(`#${id}`);
        return toggle ? toggle.getAttribute("aria-pressed") === "true" : read();
    };
    return {
        descriptions: pressed("sf-terse", showsDescriptions),
        keys: pressed("sf-keys", showsKeys),
        legend: pressed("sf-legend-toggle", () => showsLegend(view)),
    };
};

// Shows the remembered choices on whichever switches the view has, and hands them to
// apply as { descriptions, keys }. For a view shown again, after another tab changed them.
export const paintDisplaySwitches = (view, apply) => {
    for (const [id, read] of DISPLAY_SWITCHES) {
        const toggle = view.querySelector(`#${id}`);
        if (toggle) paintSwitch(toggle, read(view));
    }
    const choice = { descriptions: showsDescriptions(), keys: showsKeys(), legend: showsLegend(view) };
    applyToFollowers(view, choice);
    apply(choice);
};

// Wires the switches for one showing of the view, the listeners dropped with signal. A
// click applies what was clicked: storage only remembers it, and a dashboard that
// refuses to store would otherwise show a switch saying one thing and a page another.
export const wireDisplaySwitches = (view, signal, apply) => {
    for (const [id, , write] of DISPLAY_SWITCHES) {
        const toggle = view.querySelector(`#${id}`);
        if (!toggle) continue;
        toggle.addEventListener("click", () => {
            const on = toggle.getAttribute("aria-pressed") !== "true";
            write(view, on);
            paintSwitch(toggle, on);
            // Both as the switches show them now, not as they were when this was wired: a
            // view wired once is repainted when another tab changes the other switch.
            const choice = shown(view);
            applyToFollowers(view, choice);
            apply(choice);
        }, { signal });
    }
    // The banner's own cross is its tab's Legend switch turned off.
    for (const close of view.querySelectorAll("[data-sf-legend-close]")) {
        close.addEventListener("click", () => {
            keep(legendKey(view), "off");
            const toggle = view.querySelector("#sf-legend-toggle");
            if (toggle) paintSwitch(toggle, false);
            const choice = { ...shown(view), legend: false };
            applyToFollowers(view, choice);
            apply(choice);
        }, { signal });
    }
    paintDisplaySwitches(view, apply);
};

// What the states and the boxes mean, in the shapes the rows draw them in, as a banner
// at the top of every tab that has either: a setting's three states and three boxes on
// the Application tab, a level's on the Targeting tab, and the two boxes alone where
// nothing is free or locked. Its cross and the Legend switch close it on every tab.
const BOXES = [
    ["box", "on", later("On"), null],
    ["box", "off", later("Off"), null],
];
const LEGENDS = {
    settings: {
        states: [later("How a setting reaches users"), [
            ["edge", "free", later("Free"), later("each user decides")],
            ["edge", "suggested", later("Suggested"), later("your value, set once as each user's starting point")],
            ["edge", "locked", later("Locked"), later("your value, and users cannot change it")],
        ]],
        boxes: [later("What a box says"), [...BOXES, ["box", "unset", later("Not set"), later("the app uses its own default")]]],
        note: later("Only what you set here travels. Everything else stays the app's own default."),
    },
    // A level has no Free and no unset box: a setting is overridden there or falls through.
    level: {
        states: [later("How this level reaches its users"), [
            ["edge", "suggested", later("Suggested"), later("this level's value, set once as each user's starting point")],
            ["edge", "locked", later("Locked"), later("this level's value, and users cannot change it")],
            ["edge", "free", later("Not listed"), later("the level above decides")],
        ]],
        boxes: [later("What a box says"), BOXES],
        note: null,
    },
    boxes: {
        states: null,
        boxes: [later("What a box says"), BOXES],
        note: null,
    },
};

const legendMark = (shape, state) => {
    if (shape === "box") {
        const box = document.createElement("input");
        box.type = "checkbox";
        box.className = "sf-check";
        box.disabled = true;
        box.tabIndex = -1;
        box.checked = state === "on";
        box.indeterminate = state === "unset";
        box.setAttribute("aria-hidden", "true");
        return box;
    }
    const edge = document.createElement("i");
    edge.className = `sf-edge is-${state}`;
    return edge;
};

export const drawLegend = (mount, { kind = "settings" } = {}) => {
    if (!mount) return;
    const legend = LEGENDS[kind] ?? LEGENDS.settings;
    mount.replaceChildren();
    mount.classList.toggle("is-single", !legend.states);
    mount.setAttribute("aria-label", legend.states ? t("What the boxes and states mean") : t("What the boxes mean"));
    for (const [heading, items] of [legend.states, legend.boxes].filter(Boolean)) {
        const column = document.createElement("div");
        column.className = "sf-legend-col";
        const title = document.createElement("p");
        title.className = "sf-legend-h";
        title.textContent = t(heading);
        column.appendChild(title);
        for (const [shape, state, name, text] of items) {
            const item = document.createElement("div");
            item.className = "sf-legend-item";
            const words = document.createElement("span");
            const bold = document.createElement("b");
            bold.textContent = t(name);
            words.appendChild(bold);
            if (text) words.appendChild(document.createTextNode(` ${t(text)}`));
            item.append(legendMark(shape, state), words);
            column.appendChild(item);
        }
        mount.appendChild(column);
    }
    if (legend.note) {
        const note = document.createElement("p");
        note.className = "sf-legend-note";
        note.textContent = t(legend.note);
        mount.appendChild(note);
    }
};

export const probeIntegration = (kind, address) =>
    window.ApiClient.ajax({
        type: "POST",
        url: window.ApiClient.getUrl("streamyfin/v1/integrations/probe"),
        contentType: "application/json",
        data: JSON.stringify({ kind, url: address }),
    }).then((response) => response.json())
        // ApiClient rejects with the Response itself, not with something wrapping one.
        // The route refuses some requests with a sentence of its own, and losing it
        // behind "the server could not be asked" hides which of several things to fix.
        .catch(async (rejected) => {
            const response = typeof rejected?.text === "function" ? rejected : rejected?.response;
            const body = await response?.text?.().catch(() => null);
            const error = rejected instanceof Error ? rejected : new Error("probe failed");
            throw Object.assign(error, { body, status: response?.status });
        });

// region texts
// The pages are written in English and each text is looked up by its English. The server gives
// what it has in the dashboard's language; a text it does not have stays in English.
let textsLanguage = "";
let anyPageShown = false;
const dashboardLanguage = () => {
    const { lang } = document.documentElement;
    return /^en\b/i.test(lang) ? "" : lang;
};
const readTexts = async () => {
    textsLanguage = dashboardLanguage();
    let texts;
    if (textsLanguage) {
        texts = await readJson(`streamyfin/v1/texts?language=${encodeURIComponent(textsLanguage)}`)
            .then((answer) => new Map(Object.entries(answer)))
            .catch((error) => console.error(error));
    }
    window.Streamyfin = { ...window.Streamyfin, translate: texts && ((text) => texts.get(text)) };
};

// Each page asks before it draws. The dashboard changes its language, or its user, without a
// reload, while the pages keep what they drew from one showing to the next: only a reload puts
// them all in the new one. Before any page was shown, the texts are only read again, so a
// language that settles while the dashboard starts cannot reload it over and over.
export const followLanguage = async () => {
    if (dashboardLanguage() === textsLanguage) return;
    if (!anyPageShown) {
        await readTexts();
        return;
    }
    window.location.reload();
    await new Promise(() => {});
};

const oneLine = (text) => text.replace(/\s+/g, " ").trim();
const SHOWN_ATTRIBUTES = ["aria-label", "placeholder", "title"];

// A sentence with a link or a bold word in it is one text, "Once saved, they <1>replace</1> it",
// so a translation can order it its own way. The elements themselves are kept and only take new
// words: nothing a translation holds is ever read as HTML.
const translateSentence = (element, translate) => {
    const inside = [...element.children];
    const english = oneLine([...element.childNodes].map((node) => {
        const at = inside.indexOf(node) + 1;
        return at ? `<${at}>${node.textContent}</${at}>` : node.nodeValue ?? "";
    }).join(""));
    const parts = translate(english)?.split(/<(\d+)>(.*?)<\/\1>/s);
    // One that lost or repeated an element would lose the link with it.
    const kept = parts?.filter((part, at) => at % 3 === 1).map(Number).sort((a, b) => a - b);
    if (kept?.length !== inside.length || kept.some((at, index) => at !== index + 1)) return;

    element.replaceChildren(...parts.flatMap((part, at) => {
        if (at % 3 === 0) return [document.createTextNode(part)];
        if (at % 3 === 2) return [];
        inside[part - 1].textContent = parts[at + 1];
        return [inside[part - 1]];
    }));
};

// The texts a page's HTML holds, translated once, before the page draws anything of its own.
const translated = new WeakSet();
export const translateView = (view) => {
    anyPageShown = true;
    const translate = window.Streamyfin?.translate;
    if (!translate || translated.has(view)) return;
    translated.add(view);

    for (const sentence of view.querySelectorAll("[data-sf-sentence]")) translateSentence(sentence, translate);

    for (const element of view.querySelectorAll("*")) {
        for (const name of SHOWN_ATTRIBUTES) {
            const said = element.hasAttribute(name) && translate(oneLine(element.getAttribute(name)));
            if (said) element.setAttribute(name, said);
        }
        if (element.closest("[data-sf-sentence]")) continue;
        for (const node of element.childNodes) {
            const said = node.nodeType === Node.TEXT_NODE && node.nodeValue.trim() && translate(oneLine(node.nodeValue));
            // The spaces around it keep it apart from what stands beside it.
            if (said) node.nodeValue = node.nodeValue.replace(/^(\s*).*?(\s*)$/s, (all, before, after) => before + said + after);
        }
    }
};
// endregion texts

// region private variables
let schema = undefined;
let defaultConfig = undefined;
// What the server holds, as it last said it: a read, or the answer to a save. Its configuration,
// and the version of it, which goes back with a save made from it. Nothing a tab has not saved is
// ever in it, and there is none until the configuration is read.
let held = undefined;
// endregion private variables

// region listeners
const onSchemaLoadedListeners = {};
const onConfigLoadedListeners = {};

export const setOnSchemaUpdatedListener = (key, listener) => {
    onSchemaLoadedListeners[key] = listener;
}

export const setOnConfigUpdatedListener = (key, listener) => {
    onConfigLoadedListeners[key] = listener;
}

// One tab that throws on what it is handed stops neither the others nor the save that told
// them: a configuration the server stored has to reach every tab.
const triggerConfigListeners = (raw, cause) => {
    Object.values(onConfigLoadedListeners).forEach((listener) => {
        try {
            listener?.(held?.config, raw, cause);
        } catch (error) {
            console.error(error);
        }
    });
}

// What a listener is told as the cause when the configuration was read again after a save that
// was not stored, as far as the page can tell. After one that was, it is the flag of its tab.
export const REREAD = "reread";

// A tab raises its own when it is told of a configuration that changed something it is changing
// too. Its next save says so instead of sending anything, once: the one after it is the answer.
export const flag = () => {
    let up = false;
    return {
        raise: () => { up = true; },
        taken: () => {
            const was = up;
            up = false;
            return was;
        },
    };
};
// endregion listeners

// region getters/setters
export const getJsonSchema = () => schema;
const setSchema = (value) => {
    schema = value
    Object.values(onSchemaLoadedListeners).forEach(listener => listener?.(schema, value));
}

export const getDefaultConfig = () => defaultConfig;
export const getConfig = () => held?.config;

const took = ({ Value, Version }, cause) => {
    held = { config: tools.jsYaml.load(Value) ?? {}, version: Version };
    triggerConfigListeners(Value, cause);
};

export const setYamlConfig = (value, at) => {
    if (value === undefined) held = undefined;
    else took({ Value: value, Version: at });
}
// endregion getters/setters

// region helpers
export const setPage = (resource) => {
    const tabs = StreamyfinTabs();
    
    const index = tabs.findIndex(tab => tab.resource === resource);

    if (index === -1) {
        console.error(`Failed to find tab for ${resource}`);
        return;
    }

    console.log(`${tabs[index].name} loaded`)

    LibraryMenu.setTabs(tabs[index].resource, index, StreamyfinTabs)
}

// Nothing is saved until the configuration was read from the server: a tab drawn without it
// starts from nothing, and its save would post a document holding only that tab's part, which the
// server stores over everything else.
const notRead = () => {
    Dashboard.alert(t("Nothing was saved: the configuration could not be read from the server. Reload the page to try again."));
    return false;
};

// A value as the server writes it back, for comparing two of them: its keys in order, since the
// forms write a setting as { value, locked } and the server's document reads back as
// { locked, value }; without a member that is null or empty, an empty string, list or map, since
// YamlDotNet writes the document without them (SerializationHelper's OmitNull and
// OmitEmptyCollections) and the forms write an empty setting as one; and a number or a boolean as
// its text, since a string such as 5.1 or true is written without quotes and read back as one.
// Members first, so a map left empty by its members is left out too.
const empty = (value) => value === undefined || value === null || value === ""
    || (typeof value === "object" && Object.keys(value).length === 0);
const written = (value) => {
    if (Array.isArray(value)) return value.map(written);
    if (typeof value === "number" || typeof value === "boolean") return String(value);
    if (!value || typeof value !== "object") return value;

    const out = {};
    for (const key of Object.keys(value).sort()) {
        const member = written(value[key]);
        if (!empty(member)) out[key] = member;
    }
    return out;
};

// Whether two values hold the same as the server writes them back.
export const same = (a, b) => {
    const text = (value) => {
        const shown = written(value);
        return JSON.stringify(empty(shown) && !Array.isArray(shown) ? null : shown);
    };
    return text(a) === text(b);
};

const CHANGED_ELSEWHERE = later("Nothing was saved: the configuration was changed and saved elsewhere since this page read it. "
    + "The page now shows it, with your changes still in place. Save again to store them.");
const CHANGED_BOTH = later("Nothing was saved: what you changed here was also changed and saved elsewhere in the meantime. "
    + "Your change is still on this page. Save again to put it in place of the other.");
const YAML_CHANGED = later("Nothing was saved: the configuration was changed and saved elsewhere since this text was read. "
    + "Your text is still here. Save again to put it in place of what is stored now.");
const UNANSWERED = later("The server did not answer, so this page cannot tell whether that was saved. "
    + "It has read the configuration again: what is still marked as changed was not stored.");
const UNREACHABLE = later("Nothing was saved, as far as this page can tell: the server cannot be reached. Your changes are still here.");

// Sends a document made from the configuration the page holds, and resolves to whether the server
// stored it. `under` is the flag of the tab that saves, `both` what to say when it is up, and
// `elsewhere` when the server refuses a document made from an older configuration.
//
// Nothing is merged and nothing is sent twice: the page takes what the server holds, each tab
// keeps what was changed on it, and the administrator's next Save is made from that.
const save = async (document, under, both, elsewhere) => {
    if (under.taken()) {
        Dashboard.alert(t(both));
        return false;
    }

    const answer = await send(document, held.version);
    if (answer.stored) {
        stored(answer.stored, under);
        return true;
    }
    if (answer.refused !== undefined) {
        Dashboard.alert(answer.refused);
        return false;
    }

    // Made from an older configuration, or never answered: the page no longer knows what the
    // server holds.
    const found = await readAgain(answer.older ? undefined : document, under);
    if (found === undefined) Dashboard.alert(t(UNREACHABLE));
    else if (answer.older) Dashboard.alert(t(under.taken() ? both : elsewhere));
    else if (!found) Dashboard.alert(t(UNANSWERED));
    return found === true;
};

// The server stored what the tab of this flag sent.
const stored = (answer, under) => {
    Dashboard.processPluginConfigurationUpdateResult();
    forgetKept();
    took(answer, under);
};

// The save of every tab but Yaml: `edit` is given what the server holds and gives it back with
// what was changed on that tab, and nothing else.
export const saveConfigWith = (edit, under = flag()) => (held
    ? save(edit(structuredClone(held.config)), under, CHANGED_BOTH, CHANGED_ELSEWHERE)
    : Promise.resolve(notRead()));

// The Yaml tab's save. A document with nothing in it is sent all the same, so the server says why
// it is not saved.
export const saveYamlConfig = (text, under = flag()) => {
    if (!held) return Promise.resolve(notRead());

    let document;
    try {
        document = tools.jsYaml.load(text);
    } catch (error) {
        Dashboard.alert(unreadable(error));
        return Promise.resolve(false);
    }
    return save(document, under, YAML_CHANGED, YAML_CHANGED);
};

// Reads the configuration again, and resolves to whether it is `document`, the one that was sent
// and not answered for, or to undefined when the server cannot be asked. When it is, that save was
// stored, and the tabs hear of it as of any other.
const readAgain = (document, under) => window.ApiClient.ajax({type: 'GET', url: YAML_URL, contentType: 'application/json'})
    .then(async (response) => {
        const answer = await response.json();
        const found = document !== undefined && same(tools.jsYaml.load(answer.Value), document);
        if (found) stored(answer, under);
        else took(answer, REREAD);
        return found;
    })
    .catch((error) => {
        console.error(error);
        return undefined;
    });

// js-yaml says where it stopped as a line and a column counted from 0.
const unreadable = (error) => error?.mark
    ? t("Nothing was saved: the Yaml cannot be read at line {line}, column {column} ({reason}).",
        { line: error.mark.line + 1, column: error.mark.column + 1, reason: error.reason })
    : t("Nothing was saved: the Yaml cannot be read ({reason}).", { reason: error?.message ?? error });

// The server says where a document it refuses goes wrong, counted in the document the page
// wrote from the configuration, which nobody sees: even the Yaml tab's text is read and written
// again before it is sent. The sentence after it is what can be acted on.
const withoutPlace = (message) => String(message ?? "").replace(/^Line \d+, column \d+: /, "");

// Sends a document made from the configuration at `version`, and resolves to what became of it:
// `stored`, the server's answer; `refused`, the sentence to show; `older`, when that version is no
// longer the one it holds; or none of them, when no answer came, or one without the document, from
// a plugin that went back to a version before this page's.
const send = (document, version) => {
    Dashboard.showLoadingMsg();

    //todo: potentially just keep it as json? we only need to convert only for editor reasons
    // convert config back to yaml
    const data = JSON.stringify({
        Value: tools.jsYaml.dump(document),
        Version: version,
    });

    return window.ApiClient.ajax({type: 'POST', url: YAML_URL, data, contentType: 'application/json'})
        .then(async (response) => {
            const answer = await response.json();
            if (answer.Error) return { refused: withoutPlace(answer.Message) };
            return answer.Value === undefined ? {} : { stored: answer };
        })
        .catch((error) => {
            // ApiClient rejects with the Response itself.
            if (error?.status === 409) return { older: true };
            console.error(error);
            return {};
        })
        .finally(Dashboard.hideLoadingMsg);
}

export const getElValue = (el) => {
    const isArray = el.getAttribute('data-is-array') === "true";

    const valueKey = el.type === 'checkbox' ? 'checked' : el.type === 'number' ? 'valueAsNumber' : 'value';

    // Check any rules set on number input
    if (el.type === "number" && !el.checkValidity?.()) {
        return null
    }

    let value = el[valueKey];

    if (isArray) {
        if (value !== undefined && value !== '') {
            value = value.split(',').map(v => v.trim());
        } else {
            // For array fields, preserve empty arrays instead of converting to null
            value = [];
        }
    } else {
        // For non-array fields, convert empty strings to null
        if (value === '' || value === 'null') {
            value = null
        }
    }

    if (typeof value === 'number' && isNaN(value)) {
        value = null
    }

    return value ?? null
}

export const setDomValues = (dom, obj) => {
    dom.querySelectorAll('[data-key-name][data-prop-name]').forEach(el => {
        const key = el.getAttribute('data-key-name');
        const prop = el.getAttribute('data-prop-name');

        el[el.type === 'checkbox' ? 'checked' : 'value'] = obj?.[key]?.[prop] ?? null;
    })
}

// Once per element and event: a tab wires its controls each time it is shown. Kept per id, a
// view Jellyfin drew again, new elements under the same ids, was never wired, and its controls
// did nothing until the page was reloaded.
const registeredEventListeners = new WeakMap();
export const keyedEventListener = (el, type, listener) => {
    const types = registeredEventListeners.get(el) ?? new Set();
    if (types.has(type)) return;

    types.add(type);
    registeredEventListeners.set(el, types);
    el.addEventListener(type, listener);
}
// endregion helpers

export const StreamyfinTabs = () => [
    {
        href: "configurationpage?name=Application",
        resource: "Application",
        name: t("Application")
    },
    {
        href: "configurationpage?name=Home",
        resource: "Home",
        name: t("Home")
    },
    {
        href: "configurationpage?name=Targeting",
        resource: "Targeting",
        name: t("Targeting")
    },
    {
        href: "configurationpage?name=Notifications",
        resource: "Notifications",
        name: t("Notifications")
    },
    {
        href: "configurationpage?name=Other",
        resource: "Other",
        name: t("Other")
    },
    {
        href: "configurationpage?name=Yaml",
        resource: "Yaml",
        name: t("Yaml Editor")
    },
];

// region on Shared init
if (!window.Streamyfin?.shared) {
    // Asked with the rest and waited for at the end. Without them the pages are in English.
    const texts = readTexts();

    // import json-yaml library
    await import(window.ApiClient.getUrl("web/configurationpage?name=js-yaml.js")).then(async (jsYaml) => {
        tools.jsYaml = jsYaml;
        
        // The default configuration is awaited with the rest, so a page that imports this
        // module can read getDefaultConfig() as soon as the import resolves. The Application
        // page shows a free setting's default from it.
        await window.ApiClient.ajax({type: 'GET', url: DEFAULT_URL, contentType: 'application/json'})
            .then(async function (response) {
                const {Value} = await response.json();
                defaultConfig = jsYaml.load(Value)
            })
            .catch((error) => console.error(error))

        // fetch schema
        // We want to define any pages first before setting any values
        // Its failure stops nothing: the Home tab asks for it again and the Yaml editor reads
        // its own. It stopped every tab, the ones that never read it included (#322).
        await fetch(SCHEMA_URL)
            .then(async (response) => {
                if (!response.ok) throw new Error(`${SCHEMA_URL} answered ${response.status}`);
                setSchema(await response.json());
            })
            .catch((error) => console.error(error));

        // fetch configuration
        await window.ApiClient.ajax({type: 'GET', url: YAML_URL, contentType: 'application/json'})
            .then(async function (response) {
                console.log("Getting actual config")
                const {Value, Version} = await response.json();
                setYamlConfig(Value, Version)
            })
            .catch((error) => console.error(error));
    })
    await texts;

    // For developers when reviewing in console
    window.Streamyfin = {
        ...window.Streamyfin,
        shared: {
            setOnSchemaUpdatedListener,
            setOnConfigUpdatedListener,
            setYamlConfig,
            setPage,
            saveConfigWith,
            saveYamlConfig,
            flag,
            getJsonSchema,
            getDefaultConfig,
            getConfig,
            StreamyfinTabs,
            keyedEventListener,
            getElValue,
            setDomValues,
            SCHEMA_URL,
            YAML_URL,
            DEFAULT_URL,
            NOTIFICATION_URL,
            tools
        }
    }
}
// endregion on Shared init
