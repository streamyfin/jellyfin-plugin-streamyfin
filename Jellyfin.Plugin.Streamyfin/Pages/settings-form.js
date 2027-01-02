// The settings form, drawn by the plugin itself from the description the server serves
// at v1/settings/form. P3.1 had json-editor draw it from the JSON schema, which meant
// reshaping the schema four ways for one library, styling its DOM from the outside, and
// a property picker that never actually added a setting. Drawing it here costs one
// renderer and buys three things the schema route could not say: the three states a
// setting can be in, a dependency between two settings, and a search over all of them.
//
// Every setting is in one of three states, because the app has three behaviours: "free"
// leaves it to the user, "suggested" pushes the value once as a starting point the user
// can still change, and "locked" pins it. Free is the absence of the key; the other two
// are the stored { value, locked } pair. Only what is not free is written back.
//
// No DOM is touched at import time and nothing here reads window.ApiClient, so the
// module runs under a test DOM as it does in the dashboard. The page fetches the data
// and hands it in.

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

// A text written here and translated where it is shown, since this runs before the texts are read.
const later = (text) => text;

const STATES = ["free", "suggested", "locked"];

const STATE_LABELS = { free: later("Free"), suggested: later("Suggested"), locked: later("Locked") };

// A field the server describes, with the words it shows in the dashboard's language. Its key,
// its category and its group are what the pages know it by, and stay as they are, and so do
// the server's libraries, which are choices known by their id and named by the administrator.
const LIBRARY_ID = /^[0-9a-f]{32}$/i;
export const inWords = (field) => ({
    ...field,
    ...(field.title ? { title: t(field.title) } : {}),
    ...(field.description ? { description: t(field.description) } : {}),
    ...(field.options ? { options: field.options.map((option) => (LIBRARY_ID.test(option.value ?? "") ? option : { ...option, label: t(option.label) })) } : {}),
    ...(field.parts ? { parts: field.parts.map(inWords) } : {}),
});

// The state a setting takes when it is given a value: one the app reads only when locked is locked,
// since suggested it does nothing, or lifts the lock of the level above.
const firstState = (field) => (field.lockedOnly ? "locked" : "suggested");

export const stateOf = (entry) => {
    if (entry === null || entry === undefined || typeof entry !== "object" || Array.isArray(entry)) {
        return "free";
    }
    return entry.locked ? "locked" : "suggested";
};

// The fields arranged the way the app arranges them: one section per category, one card
// per group inside it. A field with no group shares a card named after its category.
// Declaration order is kept at every level, so the form reads in the order Settings.cs
// is written in.
export const sections = (fields) => {
    const out = [];
    const byCategory = new Map();

    for (const field of fields) {
        const category = field.category ?? "Other";
        let section = byCategory.get(category);
        if (!section) {
            section = { category, groups: [], byGroup: new Map() };
            byCategory.set(category, section);
            out.push(section);
        }

        const name = field.group || category;
        let group = section.byGroup.get(name);
        if (!group) {
            group = { name, fields: [] };
            section.byGroup.set(name, group);
            section.groups.push(group);
        }
        group.fields.push(field);
    }

    return out.map(({ category, groups }) => ({ category, groups }));
};

// The dashboard's theme is a user choice, not the OS's, and the stylesheet it loads names
// no theme, only backgrounds. Their luminance says whether the page is light or dark.
export const themeFromBackground = (color) => {
    const channels = String(color ?? "").match(/\d+(\.\d+)?/g);
    if (!channels || channels.length < 3) {
        return "dark";
    }
    const [r, g, b] = channels.map(Number);
    const luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
    return luminance > 0.5 ? "light" : "dark";
};

// The dashboard applies its theme stylesheet after the view is shown, so a page that
// asks at once reads the background of the theme being replaced and stays dark on a
// light dashboard. Nothing announces the swap, so this watches for it: the stylesheet
// arriving in the head, or a class landing on the root. The frames are the belt to that
// brace, since a theme already applied fires no mutation at all. The callback is for
// what cannot re-read a CSS variable, like the Monaco editor.
export const applyTheme = (element, changed, frames = 90, raf = globalThis.requestAnimationFrame) => {
    if (!element) return () => {};

    // .backgroundContainer is what the theme paints. <html> answers while that one is missing or
    // transparent, and not before: Jellyfin 10.11 keeps a dark .preload on it under every theme.
    const background = (from) => from && globalThis.getComputedStyle(from).backgroundColor;
    const read = () => {
        const painted = background(globalThis.document.querySelector(".backgroundContainer"));
        const none = !painted || /^rgba\(.*, 0\)$/.test(painted);
        return themeFromBackground(none ? background(globalThis.document.documentElement) : painted);
    };

    const settle = () => {
        const theme = read();
        if (element.dataset.sfTheme === theme) return;
        element.dataset.sfTheme = theme;
        if (typeof changed === "function") changed(theme);
    };

    element.dataset.sfTheme = read();

    let observer = null;
    const Observer = globalThis.MutationObserver;
    if (typeof Observer === "function") {
        observer = new Observer(settle);
        observer.observe(globalThis.document.head, { childList: true, subtree: true });
        observer.observe(globalThis.document.documentElement, { attributes: true, attributeFilter: ["class", "style"] });
    }

    const stop = () => observer?.disconnect();

    if (typeof raf !== "function") {
        return stop;
    }

    let left = frames;
    const again = () => {
        settle();
        if (--left > 0) {
            raf(again);
            return;
        }
        // The theme is decided by the time the dashboard has painted this many frames.
        // Watching for the rest of the session would outlive the page itself.
        stop();
    };
    raf(again);

    return stop;
};

// What a level inherits, given the levels above it from the least specific down. The
// server resolves the same way, most specific wins, so the Targeting tab can say what a
// group or a user falls through to without asking for a resolution per setting. Pass the
// app's declared defaults first, then the server's, then the groups a user belongs to in
// ascending priority, since the highest priority is the last to speak.
export const inherited = (...layers) => Object.assign({}, ...layers.map((layer) => layer ?? {}));

// The groups a user belongs to, least specific first, which is ascending priority. Two
// groups of the same priority keep the order the server listed them in.
export const groupsFor = (groups, userId) => (groups ?? [])
    .filter((group) => (group.userIds ?? []).includes(userId))
    .sort((a, b) => (a.priority ?? 0) - (b.priority ?? 0));

const el = (tag, className, text) => {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
};

// Descriptions are written with **emphasis** for the warnings that matter (the Seerr
// key, for one). Everything else is text, so this is the whole markdown the form knows.
const describe = (text) => {
    const p = el("p", "sf-desc");
    const parts = String(text).split(/\*\*(.+?)\*\*/);
    parts.forEach((part, index) => {
        if (!part) return;
        p.appendChild(index % 2 ? el("strong", null, part) : document.createTextNode(part));
    });
    return p;
};

// A part's key is its path in the value: byKind.cast is the cast of its byKind.
const partOf = (value, key) => key.split(".").reduce((at, name) => at?.[name], value);
const withPart = (value, key, part) => {
    const [name, ...rest] = key.split(".");
    return { ...value, [name]: rest.length ? withPart(value?.[name], rest.join("."), part) : part };
};

const typeDefault = (field) => {
    switch (field.control) {
        case "Toggle": return false;
        case "Text": case "Secret": return "";
        case "List": return [];
        // What the parts show before anybody touches them.
        case "Fields": return (field.parts ?? []).reduce((value, part) =>
            withPart(value, part.key, part.control === "Toggle" ? false : part.options?.[0]?.value ?? null), {});
        default: return null;
    }
};

// A shape with every part its value leaves out: from the default, or else what the part shows with
// nothing to show. Drawn and set through this, so what is stored is what was on screen.
const whole = (field, value, fallback) => (field.parts ?? []).reduce(
    (all, { key }) => (partOf(all, key) === undefined
        ? withPart(all, key, partOf(fallback, key) ?? partOf(typeDefault(field), key))
        : all),
    { ...fallback, ...value });

const formatBound = (n) => String(n);

// A refusal the route itself wrote says which of several things to do. Anything else,
// including losing the session, is the one sentence.
// ASP.NET writes the sentence as JSON, so it is read as JSON, as the Targeting page reads its
// own: taking the quotes off left an escaped quote or letter on screen as its escape (#242).
export const askingFailed = (error) => {
    let said = null;
    try { said = JSON.parse(typeof error?.body === "string" ? error.body : ""); } catch { /* not a sentence */ }

    return typeof said === "string" && said.trim() ? said.trim() : t("The server could not be asked.");
};

// What a probe answer reads as. The server says what it found and why; this only
// decides the sentence, so a test can hold the wording without a server.
// What each answer reads as and reads like. One table, since a tone and a sentence that
// disagree is how a hard failure ends up in the quiet italics of "nothing to try".
const OUTCOMES = {
    Ok: { tone: "sf-said--ok", said: later("Answered.") },
    // Not a pass. The Jellyfin address in the Marlin field answers 200 and lands here,
    // and green would read as confirmed.
    Reachable: { tone: "sf-said--maybe", said: later("Something answered, and nothing there says what it is.") },
    NotConfigured: { tone: "sf-said--quiet", said: later("Nothing to try yet.") },
    NotAUrl: { tone: "sf-said--no", said: later("That is not an address the server will open.") },
    WrongService: { tone: "sf-said--no", said: later("Something answered, but not this service.") },
    Down: { tone: "sf-said--no", said: later("The service answered that it is not working.") },
    Unreachable: { tone: "sf-said--no", said: later("Nothing answered at that address.") },
};

// A server that gained an outcome this page does not know. Red would call a healthy
// integration broken.
const UNKNOWN = { tone: "sf-said--quiet", said: later("The server gave an answer this page does not understand.") };

export const probeText = (health) => {
    if (!health) return t("The server gave no answer.");

    // Shown whole. The server bounds it, and a second cut here would put an ellipsis on
    // a string that had already lost its tail silently.
    if (health.outcome === "Ok" && health.version) return t("Answered, running {version}.", { version: health.version });

    return t(health.detail ?? (OUTCOMES[health.outcome] ?? UNKNOWN).said);
};

export const probeTone = (health) => (OUTCOMES[health?.outcome] ?? UNKNOWN).tone;

const boundsHint = (field) => {
    const parts = [];
    if (field.minimum !== null && field.minimum !== undefined && field.maximum !== null && field.maximum !== undefined) {
        parts.push(`${formatBound(field.minimum)}–${formatBound(field.maximum)}`);
    } else if (field.minimum !== null && field.minimum !== undefined) {
        parts.push(t("min {value}", { value: formatBound(field.minimum) }));
    } else if (field.maximum !== null && field.maximum !== undefined) {
        parts.push(t("max {value}", { value: formatBound(field.maximum) }));
    }
    if (field.step !== null && field.step !== undefined) {
        parts.push(t("step {value}", { value: formatBound(field.step) }));
    }
    return parts.join(" · ");
};

const buildControl = (field, cultures) => {
    let control;

    switch (field.control) {
        case "Toggle":
            control = el("input", "sf-check");
            control.type = "checkbox";
            break;
        case "Number":
            control = el("input", "sf-number");
            control.type = "number";
            if (field.minimum !== null && field.minimum !== undefined) control.setAttribute("min", String(field.minimum));
            if (field.maximum !== null && field.maximum !== undefined) control.setAttribute("max", String(field.maximum));
            if (field.step !== null && field.step !== undefined) control.setAttribute("step", String(field.step));
            else if (field.integer) control.setAttribute("step", "1");
            break;
        case "Text":
            control = el("input", "sf-text");
            control.type = "text";
            control.autocomplete = "off";
            break;
        case "Secret":
            control = el("input", "sf-text");
            control.type = "password";
            control.autocomplete = "off";
            break;
        case "Select":
            control = el("select", "sf-select");
            for (const option of field.options ?? []) {
                const node = el("option", null, option.label);
                node.value = option.value ?? "";
                control.appendChild(node);
            }
            break;
        case "List":
            // A list of values the app knows arrives with them, and boxes say what there
            // is to choose. One it could not enumerate stays a line per entry.
            if (field.options?.length) {
                control = el("div", "sf-checks");
                control.setAttribute("role", "group");
                break;
            }
            control = el("textarea", "sf-list");
            control.rows = 3;
            control.placeholder = t("One per line");
            break;
        case "Fields": {
            // A shape made only of switches and choices, the library's display options:
            // one control per part, each marked so that a change reaches the row.
            control = el("div", "sf-fields");
            control.setAttribute("role", "group");
            for (const part of field.parts ?? []) {
                const line = el("label", "sf-part");
                let input;
                if (part.control === "Toggle") {
                    input = el("input", "sf-check");
                    input.type = "checkbox";
                    line.append(input, el("span", null, part.title));
                } else {
                    input = el("select", "sf-select");
                    for (const option of part.options ?? []) {
                        const node = el("option", null, option.label);
                        node.value = option.value ?? "";
                        input.appendChild(node);
                    }
                    line.append(el("span", null, part.title), input);
                }
                input.dataset.part = part.key;
                // A part that only matters while another holds a value, Show titles under
                // the cover style, says so and is greyed out otherwise.
                if (part.dependsOn) line.dataset.depends = part.dependsOn;
                control.appendChild(line);
            }
            break;
        }
        case "Language": {
            control = el("select", "sf-select");
            const blank = el("option", null, t("Choose a language"));
            blank.value = "";
            control.appendChild(blank);
            for (const culture of cultures ?? []) {
                const node = el("option", null, culture.DisplayName);
                node.value = culture.ThreeLetterISOLanguageName;
                control.appendChild(node);
            }
            break;
        }
        default:
            return null;
    }

    control.setAttribute("data-control", field.control);
    control.setAttribute("aria-label", field.title ?? field.key);
    return control;
};

// The option a select shows while its setting is free and the plugin declares no
// default: the app decides, and the form says so instead of picking a value for it.
const APP_DEFAULT = "\u0000app-default";

const placeholderOption = (select) => {
    let option = [...select.options].find((o) => o.value === APP_DEFAULT);
    if (!option) {
        option = el("option", null, t("App default"));
        option.value = APP_DEFAULT;
        option.disabled = true;
        option.hidden = true;
        select.insertBefore(option, select.firstChild);
    }
    return option;
};

// The boxes of a list of known values, the chosen ones ticked. A stored value the list
// does not offer, typed on the Yaml tab or dropped by the app since, stays as a ticked
// box of its own rather than vanish on the next save.
const drawChecks = (control, field, chosen) => {
    const known = new Set(field.options.map((option) => option.value));
    // Once seen, an Other box stays for the life of the page, so unticking one by
    // mistake can be undone without discarding every other edit.
    const others = control.sfOthers ?? (control.sfOthers = []);
    for (const one of chosen) if (!known.has(one) && !others.includes(one)) others.push(one);
    const choices = [...field.options, ...others.map((one) => ({ value: one, label: t("Other ({value})", { value: one }) }))];

    // The same boxes ticked in place, so the one just toggled keeps the focus.
    const boxes = [...control.querySelectorAll("input[data-choice]")];
    if (boxes.length === choices.length && boxes.every((box, at) => box.value === choices[at].value)) {
        for (const box of boxes) box.checked = chosen.includes(box.value);
        return;
    }
    control.replaceChildren(...choices.map((option) => {
        const line = el("label", "sf-checkline");
        const box = el("input", "sf-check");
        box.type = "checkbox";
        box.value = option.value;
        box.checked = chosen.includes(option.value);
        box.dataset.choice = "";
        line.append(box, el("span", null, option.label));
        return line;
    }));
};

// A stored value the list does not offer, a language the app has since dropped or one
// typed on the Yaml tab, is shown as what it is rather than as an empty dropdown, and
// stays among the choices once another one is picked. Opening the page never loses it.
const ensureOption = (select, wanted) => {
    if (wanted !== "" && ![...select.options].some((option) => option.value === wanted)) {
        const other = el("option", null, t("Other ({value})", { value: wanted }));
        other.value = wanted;
        select.appendChild(other);
    }
};

const writeParts = (control, value) => {
    for (const input of control.querySelectorAll("[data-part]")) {
        const part = partOf(value, input.dataset.part);
        if (input.type === "checkbox") {
            input.checked = part === true;
            continue;
        }
        const wanted = part === undefined || part === null ? input.options[0]?.value ?? "" : String(part);
        // As for a dropdown of its own, or the next change to another part would store
        // an empty value.
        ensureOption(input, wanted);
        input.value = wanted;
    }
    for (const line of control.querySelectorAll("[data-depends]")) {
        // "imageStyle=cover|display=grid": any one of them is enough.
        const parents = line.dataset.depends.split("|").map((parent) => parent.split("="));
        const inert = parents.every(([key, wanted]) => control.querySelector(`[data-part="${key}"]`)?.value !== wanted);
        const [[part, wanted], other] = parents;
        line.classList.toggle("is-inert", inert);
        line.title = !inert
            ? ""
            : other
              ? t("Only matters while {part} is {value} or {otherPart} is {otherValue}", {
                    part, value: wanted, otherPart: other[0], otherValue: other[1],
                })
              : t("Only matters while {part} is {value}", { part, value: wanted });
        // Disabled as well, as in the app's sheet: greyed only, it still took a keypress.
        // A part is a box or a choice, never a value that could be refused, so this cannot
        // leave the row stuck with a problem nobody can fix.
        const own = line.querySelector("[data-part]");
        if (own) own.disabled = inert;
    }
};

const writeControl = (row) => {
    const { field, control, value } = row;
    if (!control) return;

    // No value at all: the setting is free and nothing declares what the app does.
    if (value === undefined) {
        switch (field.control) {
            case "Toggle":
                control.checked = false;
                control.indeterminate = true;
                control.title = t("The app decides until you set it");
                break;
            case "Select":
                placeholderOption(control).selected = true;
                break;
            case "List":
                if (field.options?.length) {
                    drawChecks(control, field, []);
                    break;
                }
                control.value = "";
                control.placeholder = t("App default");
                break;
            case "Fields":
                writeParts(control, row.fallback ?? {});
                break;
            default:
                control.value = "";
                control.placeholder = t("App default");
        }
        return;
    }

    switch (field.control) {
        case "Toggle":
            control.indeterminate = false;
            control.title = "";
            control.checked = value === true;
            break;
        case "Number":
            control.value = value === null || value === undefined ? "" : String(value);
            break;
        case "Select": {
            const wanted = value === null || value === undefined ? "" : String(value);
            ensureOption(control, wanted);
            control.value = wanted;
            break;
        }
        case "List": {
            const chosen = Array.isArray(value) ? value : [];
            if (field.options?.length) drawChecks(control, field, chosen);
            else control.value = chosen.join("\n");
            break;
        }
        case "Fields":
            // A part the value leaves out shows the default, which is what the server
            // fills it with, rather than the first choice and an unticked box.
            writeParts(control, whole(field, value, row.fallback));
            break;
        case "Language":
            // The config spells the two fields camelCase, the way YamlDotNet reads them; a
            // level written as JSON keeps the CLR names. Both open on the stored culture.
            control.value = value?.threeLetterISOLanguageName ?? value?.ThreeLetterISOLanguageName ?? "";
            break;
        default:
            control.value = value === null || value === undefined ? "" : String(value);
    }
    if (field.control !== "Toggle" && field.control !== "Select") {
        control.placeholder = field.control === "List" ? t("One per line") : "";
    }
};

const readControl = (row, cultures) => {
    const { field, control } = row;

    switch (field.control) {
        case "Toggle":
            return control.checked;
        case "Number":
            return control.value.trim() === "" ? null : Number(control.value);
        case "Select":
            return control.value === "" || control.value === APP_DEFAULT ? null : control.value;
        case "Text": case "Secret":
            // Only an address. It is tested trimmed and checked trimmed, so saving it
            // untrimmed means testing a value the form never stores. Everything else
            // keeps its edges: a token that ends in a space is a token, and the Yaml tab
            // would store it.
            return field?.address ? control.value.trim() : control.value;
        case "List": {
            if (!field.options?.length) return control.value.split(/\r?\n/).map((line) => line.trim()).filter(Boolean);
            const ticked = [...control.querySelectorAll("input[data-choice]:checked")].map((box) => box.value);
            // In the order the page opened with, then the current one, so unticking a box
            // and ticking it again is no change.
            const reference = [...new Set([...(row.listOrder ?? []), ...(Array.isArray(row.value) ? row.value : [])])];
            const kept = reference.filter((one) => ticked.includes(one));
            return [...kept, ...ticked.filter((one) => !kept.includes(one))];
        }
        case "Fields": {
            // From the default, then what is stored, so a part the value left out is
            // written as the server would read it, and a member the form does not offer,
            // the library's card style, keeps its value.
            return [...control.querySelectorAll("[data-part]")].reduce(
                (value, input) => withPart(value, input.dataset.part, input.type === "checkbox" ? input.checked : input.value),
                { ...(row.fallback ?? {}), ...(row.value ?? {}) });
        }
        case "Language": {
            const culture = (cultures ?? []).find((c) => c.ThreeLetterISOLanguageName === control.value);
            return culture
                ? { threeLetterISOLanguageName: culture.ThreeLetterISOLanguageName, displayName: culture.DisplayName }
                : null;
        }
        default:
            return control.value;
    }
};

// Absolute, http or https, with a host. The browser's parser alone is looser than the
// server's: "http:/host" with one slash, and "http:host", both parse here and are
// refused by Uri.TryCreate, so the form would pass a value the server then refuses as a
// banner over the whole save, which is what marking the field exists to avoid.
// Only the shape anyone can see. The server is the authority on what an address is,
// and every attempt to keep a second copy of its rule here disagreed with it in one
// direction or the other: the browser's URL parser accepts things .NET refuses and
// refuses things it accepts. A save the server turns down names the setting, and the
// dock's "Show me" goes to it.
const looksLikeAddress = (typed) => /^https?:\/\/[^/\\?#\s]+/i.test(typed.trim());

// What stops a set value from being saved. A free setting is never invalid, since nothing
// is written for it. An inert one is checked like any other: its value is still written,
// and a null would reach the store as a number it never was.
const problemOf = (row) => {
    if (row.state === "free") return null;
    const { field, value } = row;

    if (field.control === "Number") {
        if (value === null || Number.isNaN(value)) return t("Enter a number.");
        if (field.integer && !Number.isInteger(value)) return t("Enter a whole number.");
        const low = field.minimum ?? null;
        const high = field.maximum ?? null;
        if ((low !== null && value < low) || (high !== null && value > high)) {
            return low !== null && high !== null
                ? t("Enter a number between {low} and {high}.", { low, high })
                : low !== null ? t("Enter a number of at least {low}.", { low }) : t("Enter a number of at most {high}.", { high });
        }
    }

    // A choice whose value is null is a real answer, the playback quality's Auto, the app's
    // own default. Jellyfin's JSON options omit a null, so that option arrives with no value
    // key at all: compared strictly it looked absent, and it was refused as an empty field.
    if (field.control === "Select" && value === null && !(field.options ?? []).some((o) => (o.value ?? null) === null)) {
        return t("Choose a value.");
    }

    if ((field.control === "Text" || field.control === "Secret") && !String(value ?? "").trim()) {
        return t("Enter a value.");
    }

    // The obvious half of the server's rule, so a plain mistake is caught on the field.
    // Anything subtler is the server's to refuse, by name.
    if (field.address && !looksLikeAddress(String(value ?? ""))) {
        return t("Enter a whole address, starting with http:// or https://.");
    }

    if (field.control === "Language" && !value) return t("Choose a language.");

    return null;
};

// undefined (no value at all) and null (a chosen null) are different answers, and
// JSON.stringify drops the former, which is what keeps them apart here.
const snapshot = (row) => JSON.stringify({ state: row.state, value: row.value });

// A small line icon, drawn by the stylesheet of what it sits in.
const icon = (...paths) => {
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    for (const d of paths) {
        const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
        path.setAttribute("d", d);
        svg.appendChild(path);
    }
    return svg;
};

/// The line saying which app reads a setting, given what shared.js's appReads answers.
export const readsLine = () => {
    const line = el("p", "sf-reads");
    const say = (said) => {
        line.hidden = !said;
        line.classList.toggle("is-warn", Boolean(said?.warn));
        line.replaceChildren(
            ...(said?.warn ? [icon("M12 4 2.5 20h19z", "M12 10v4.5M12 17.4v.2")] : []),
            el("span", null, said?.text ?? ""));
    };
    say(null);
    return { line, say };
};

// Two modes. "settings" is the Application tab: every setting, in its category and group,
// answering "what does this server default to". "overrides" is a level on the Targeting
// tab, a group or one user: only what the level overrides is listed, in one card, and
// each override says what it falls through to. In that mode `defaults` is what the level
// inherits, which for a group is what everyone gets. `reads` answers which app reads a field
// in a state, or null when there is nothing to say, and `setReads` replaces it.
export const createForm = (mount, { fields: described = [], values = {}, defaults = {}, cultures = [], terse = false, keys = true, mode = "settings", probe = null, reads = () => null } = {}) => {
    const fields = described.map(inWords);
    const rows = new Map();
    const cards = [];
    const listeners = [];
    const overridesOnly = mode === "overrides";
    const arranged = overridesOnly
        ? [{ category: "Current overrides", groups: [{ name: "Current overrides", fields }] }]
        : sections(fields);
    let currentCategory = null;
    let query = "";
    // null, "set" (suggested or locked) or "locked". Like a search, a filter looks across
    // every category: "what have I set" is a question about the whole server.
    let stateFilter = null;

    const root = el("div", "sf-form");
    root.classList.toggle("is-terse", Boolean(terse));
    root.classList.toggle("is-keyless", !keys);
    // A level lists one setting after another, so it reads as a list rather than as a
    // grid of one-row cards. The page around it supplies the heading and the count.
    root.classList.toggle("is-overrides", overridesOnly);
    const grid = el("div", "sf-grid");
    root.appendChild(grid);

    const drawn = new Set(fields.map((f) => f.key));
    const undrawn = (settings) => Object.fromEntries(
        Object.entries(settings ?? {}).filter(([key]) => !drawn.has(key)));
    let passthrough = undrawn(values);

    const notify = () => {
        for (const listener of listeners) listener();
    };

    const setPressed = (row) => {
        for (const button of row.buttons) {
            button.setAttribute("aria-pressed", String(button.dataset.state === row.state));
        }
        for (const state of STATES) {
            row.el.classList.toggle(`is-${state}`, row.state === state);
        }
    };

    const refreshProblem = (row) => {
        const problem = problemOf(row);
        row.invalid = problem !== null;
        row.el.classList.toggle("is-invalid", row.invalid);
        row.problem.textContent = problem ?? "";
        row.problem.hidden = !row.invalid;
    };

    // A dependent setting is inert while the toggle it depends on is locked off at this
    // level: nobody can turn the toggle on, so the value changes nothing. Suggested off
    // is not inert, since a user can still turn the toggle on and then meet this value.
    // Inert greys the row and says why; it locks nothing, so the value can still be
    // corrected and validation applies as everywhere else. Disabling the control was
    // how a row could end up both untouchable and invalid, with Save held hostage.
    const refreshGating = (row) => {
        const parent = row.field.dependsOn ? rows.get(row.field.dependsOn) : undefined;
        const inert = parent !== undefined && parent.state === "locked" && parent.value === false;
        row.inert = inert;

        if (row.field.dependsOn) {
            const title = parent?.field.title ?? row.field.dependsOn;
            row.el.classList.toggle("is-inert", inert);
            row.why.textContent = inert
                ? t("“{setting}” is locked off here, so this changes nothing.", { setting: title })
                : t("Only matters while “{setting}” is on.", { setting: title });
        }

        // A composite setting has no control here, so it cannot go from free to set:
        // there would be no value to write.
        const noValueToSet = row.field.control === "Composite" && row.value === undefined;
        for (const button of row.buttons) {
            // Suggested, on a setting read only when locked, says how it is stored: not a choice.
            button.disabled = (noValueToSet && button.dataset.state !== "free")
                || (button.dataset.state === "suggested" && firstState(row.field) !== "suggested");
        }
    };

    // Offered on a set value that is not the app's own.
    const refreshReset = (row) => {
        if (!row.reset) return;
        const fallback = resetValue(row.field);
        row.reset.hidden = row.state === "free" || JSON.stringify(row.value) === JSON.stringify(fallback);
        if (row.resetLine) row.resetLine.hidden = row.reset.hidden;
    };

    const refreshReads = (row) => {
        const said = reads(row.field, row.state);
        row.reads.say(said);
        row.readsText = said?.text ?? "";
    };

    const refreshRow = (row) => {
        setPressed(row);
        refreshReads(row);
        // Assigning a control's value fires no input event, so a value put back by
        // Discard would otherwise keep an answer about the one that was there. Pressing
        // Locked on an address that did not move keeps its answer. An object rather than
        // the value itself, since a free row's value is undefined and that is not the
        // same as never having been probed.
        // Waiting counts: an ask in flight is about the address that was there, and the
        // answer would otherwise be painted next to the one that replaced it.
        const probed = row.probed;
        if (probed && (probed.waiting || probed.typed !== String(row.value ?? "").trim())) row.clearProbe?.();
        writeControl(row);
        refreshGating(row);
        refreshProblem(row);
        refreshReset(row);
        for (const dependent of rows.values()) {
            if (dependent.field.dependsOn !== row.field.key) continue;
            refreshGating(dependent);
            refreshProblem(dependent);
        }
    };

    // What the plugin declares as the app's default, or undefined when it declares
    // nothing. A declared entry with no value is a null the YAML writer omitted: for a
    // list that is an empty list, for a nullable choice it is the null option.
    const defaultValue = (field) => {
        const entry = defaults?.[field.key];
        if (!entry || typeof entry !== "object") return undefined;
        const value = entry.value ?? null;
        return field.control === "List" && value === null ? [] : value;
    };

    // What Reset puts back: the default the plugin declares, or else the app's own, which
    // the server reads from the app's source and sends with the field. A null the app sends
    // is a default, as the bitrate's Auto is; a field sent without one has none.
    const resetValue = (field) => {
        const declared = defaultValue(field);
        if (declared !== undefined) return declared;
        if (!Object.hasOwn(field, "appDefault")) return undefined;
        return field.control === "List" && field.appDefault === null ? [] : field.appDefault;
    };

    // The value a setting takes when it is set with nothing to start from.
    const firstValue = (field) => {
        if (field.control === "Toggle") return false;
        // A shape starts from its default, so setting it writes a whole one.
        if (field.control === "Fields") return structuredClone(defaultValue(field) ?? typeDefault(field));
        return typeDefault(field) === undefined ? null : typeDefault(field);
    };

    // What a level falls through to, said for a person: a choice by its label, a toggle
    // as on or off, a list as its items, and "the app's default" when the level above
    // declares nothing.
    const inheritedText = (field) => {
        const entry = defaults?.[field.key];
        if (!entry || typeof entry !== "object") return t("the app's default");
        return valueText(field, entry.value ?? null);
    };

    // A value said for a person: a choice by its label, a toggle as on or off, a list as
    // its items.
    const valueText = (field, value) => {
        switch (field.control) {
            case "Toggle": return value ? t("on") : t("off");
            case "Select": return (field.options ?? []).find((o) => (o.value ?? null) === value)?.label ?? String(value ?? t("nothing"));
            case "List": return Array.isArray(value) && value.length
                ? value.map((one) => (field.options ?? []).find((o) => o.value === one)?.label ?? one).join(", ")
                : t("nothing");
            case "Fields": return (field.parts ?? []).map((part) => {
                const one = partOf(value, part.key);
                return part.control === "Toggle"
                    ? `${part.title} ${one ? t("on") : t("off")}`
                    : `${part.title} ${(part.options ?? []).find((o) => o.value === one)?.label ?? one}`;
            }).join(", ");
            case "Language": return value?.displayName ?? value?.DisplayName ?? t("nothing");
            default: return value === null || value === "" ? t("nothing") : String(value);
        }
    };

    // A few words for a narrow card: the value when it is a word or a number, otherwise
    // only Reset, with the value in the title.
    const resetLabel = (field, value) => {
        const said = valueText(field, value);
        return field.control === "List" || field.control === "Fields" || said.length > 18 ? t("Reset") : t("Reset to {value}", { value: said });
    };

    const overridden = () => [...rows.values()].filter((row) => row.state !== "free").map((row) => row.field.key);

    const setState = (row, wanted) => {
        const state = wanted === "suggested" ? firstState(row.field) : wanted;
        if (row.state === state) return;
        if (row.field.control === "Composite" && state !== "free" && row.value === undefined) return;

        if (state === "free" && row.field.control !== "Composite") {
            row.value = defaultValue(row.field);
        } else if (row.value === undefined && row.field.control !== "Composite") {
            row.value = firstValue(row.field);
        }
        if (state !== "free" && row.field.control === "Fields") row.value = whole(row.field, row.value, row.fallback);
        row.state = state;
        refreshRow(row);
        if (overridesOnly) applyVisibility();
        notify();
    };

    // What a stored entry puts in a row.
    const fromStored = (field, stored) => {
        const state = stateOf(stored);
        return {
            state,
            value: state === "free"
                ? (field.control === "Composite" ? undefined : defaultValue(field))
                : (field.control === "List" ? (stored.value ?? []) : (stored.value ?? null)),
            // The order a list of known values was stored in, which ticking keeps.
            listOrder: field.control === "List" && Array.isArray(stored?.value) ? [...stored.value] : [],
        };
    };

    // The server now holds `settings`. A row nobody changed takes what it holds; a changed one
    // stays as it is, and Discard brings what it holds. `sent` is what `saving` gave when these
    // settings are the answer to this form's own save: a row still as it was sent is saved, and
    // one put back since is a change, though it reads as drawn. Answers the keys changed here
    // that the server also has otherwise than before, and not as here.
    const rebase = (settings, sent) => {
        const both = [];
        const taken = [];
        passthrough = undrawn(settings);

        for (const [key, row] of rows) {
            const before = row.baseline;
            const mine = snapshot(row);
            const next = fromStored(row.field, settings?.[key]);
            const theirs = snapshot(next);
            const untouched = sent && sent.get(key) !== before ? mine === sent.get(key) : mine === before;

            row.baseline = theirs;
            row.listOrder = next.listOrder;
            if (untouched || (row.field.control === "Composite" && next.value === undefined)) {
                if (mine === theirs) continue;
                row.state = next.state;
                row.value = next.value;
                refreshRow(row);
                taken.push(row);
                continue;
            }

            // Its value is edited on another tab: only its state is a change made here, unless
            // that state is free, which takes the value away.
            const stateOnly = row.field.control === "Composite" && row.state !== "free";
            if (stateOnly) row.value = next.value;
            const changedThere = stateOnly ? next.state !== JSON.parse(before).state : theirs !== before;
            if (!sent && changedThere && theirs !== snapshot(row)) both.push(key);
        }

        // Not the others: a row being changed here stays in view, whatever the filter.
        applyVisibility(taken);
        notify();
        return both;
    };

    const buildRow = (field) => {
        const row = {
            field,
            ...fromStored(field, values?.[field.key]),
            invalid: false,
            inert: false,
            el: el("div", "sf-row"),
            // What a shape falls back to for a part its value leaves out.
            fallback: field.control === "Fields" ? defaultValue(field) : undefined,
            control: field.control === "Composite" ? null : buildControl(field, cultures),
            buttons: [],
            reads: readsLine(),
            why: el("p", "sf-why"),
            problem: el("p", "sf-problem"),
            baseline: null,
        };
        row.el.dataset.key = field.key;

        const head = el("div", "sf-head");
        const lead = el("div", "sf-lead");
        if (field.control === "Toggle") lead.appendChild(row.control);

        const name = el("span", "sf-name", field.title ?? field.key);
        name.appendChild(el("i", "sf-key", field.key));
        lead.appendChild(name);
        head.appendChild(lead);

        const states = el("div", "sf-state");
        states.setAttribute("role", "group");
        states.setAttribute("aria-label", t("How this setting reaches users"));
        // A level has no "free": a setting is overridden here or it is not listed. The
        // way out is the drop button, which is what "free" means on that tab.
        const offered = (field.lockable === false ? ["free", "suggested"] : STATES)
            .filter((state) => !overridesOnly || state !== "free")
            .filter((state) => state !== "suggested" || firstState(field) === state || row.state === state);
        for (const state of offered) {
            const button = el("button", null, field.lockable === false && state === "suggested" ? t("Set") : t(STATE_LABELS[state]));
            button.type = "button";
            button.dataset.state = state;
            states.appendChild(button);
            row.buttons.push(button);
        }
        // Back to the app's own value, keeping the state. Only where there is one, and not
        // on a level, whose defaults are what the level above gives.
        if (!overridesOnly && field.control !== "Composite" && resetValue(field) !== undefined) {
            row.reset = el("button", "sf-reset");
            row.reset.type = "button";
            row.reset.append(icon("M3 12a9 9 0 1 0 3-6.7", "M3 4v5h5"), el("span", null, resetLabel(field, resetValue(field) ?? null)));
            row.reset.title = t("Put back the app's default, {value}", { value: valueText(field, resetValue(field) ?? null) });
            row.reset.setAttribute("aria-label", t("Put back the app's default for {setting}", { setting: field.title ?? field.key }));
            row.reset.addEventListener("click", () => {
                row.value = structuredClone(resetValue(field));
                refreshRow(row);
                notify();
            });
        }
        // Together, so the drop button never ends up alone on a line of its own.
        const ends = el("div", "sf-ends");
        ends.appendChild(states);
        if (overridesOnly) {
            const drop = el("button", "sf-drop", "\u00d7");
            drop.type = "button";
            drop.title = t("Stop overriding this setting");
            drop.setAttribute("aria-label", t("Stop overriding {setting}", { setting: field.title ?? field.key }));
            drop.addEventListener("click", () => setState(row, "free"));
            ends.appendChild(drop);
        }
        head.appendChild(ends);
        row.el.appendChild(head);

        if (field.description) row.el.appendChild(describe(field.description));
        row.el.appendChild(row.reads.line);

        if (field.dependsOn) {
            row.el.appendChild(row.why);
        } else {
            row.why.hidden = true;
        }

        if (field.control === "Composite") {
            // The home layout has a tab of its own to edit it on; any other shape is written on the Yaml tab.
            const [tab, tabName] = field.key === "home" ? ["Home", t("Home")] : ["Yaml", t("Yaml Editor")];
            const foot = el("div", "sf-foot");
            // Those tabs edit the server's configuration: on a level the link led to changing everyone's.
            const note = el("span", "sf-note", overridesOnly
                ? t("Set through the API. The {tab} tab edits the server's, not this one.", { tab: tabName })
                : `${t("Edited on the {tab} tab.", { tab: tabName })} `);
            if (!overridesOnly) {
                const link = el("a", null, t("Open the {tab} tab", { tab: tabName }));
                link.href = `#/configurationpage?name=${tab}`;
                note.appendChild(link);
            }
            foot.appendChild(note);
            row.el.appendChild(foot);
        } else if (field.control !== "Toggle") {
            const foot = el("div", "sf-foot");
            foot.appendChild(row.control);
            if (field.control === "Secret") {
                const reveal = el("button", "sf-reveal", t("Show"));
                reveal.type = "button";
                reveal.addEventListener("click", () => {
                    const masked = row.control.type === "password";
                    row.control.type = masked ? "text" : "password";
                    reveal.textContent = masked ? t("Hide") : t("Show");
                });
                foot.appendChild(reveal);
            }
            if (field.control === "Number") {
                const hint = boundsHint(field);
                if (hint) foot.appendChild(el("span", "sf-bounds", hint));
            }
            // An address is the one setting that can be wrong in a way nobody notices:
            // it saves, it looks right, and it shows up as an empty tab days later. The
            // server does the reaching, since it is the one that can see an internal
            // address a phone never will. No button when the page passed no way to ask.
            if (field.probe && probe) {
                const test = el("button", "sf-try", t("Test"));
                test.type = "button";
                // Three of these on a page, all reading "Test" to anything that lists
                // the buttons, unless each says what it tests.
                test.setAttribute("aria-label", t("Test {setting}", { setting: field.title ?? field.key }));
                // Always in the tree, empty: a live region that was hidden when its text
                // changed is not announced.
                const said = el("span", "sf-said");
                said.setAttribute("role", "status");

                // An answer is about the address that was tried, so it goes the moment
                // the value moves, whether someone typed it or Discard put it back.
                row.clearProbe = () => {
                    said.textContent = "";
                    said.className = "sf-said";
                    row.probed = null;
                    // Anything still in flight is about an address that is gone.
                    row.asking = (row.asking ?? 0) + 1;
                    test.disabled = false;
                };

                row.control?.addEventListener("input", row.clearProbe);

                test.addEventListener("click", () => {
                    const typed = String(row.control?.value ?? "").trim();
                    const mine = (row.asking = (row.asking ?? 0) + 1);
                    // What is being asked about, from the click rather than from the
                    // answer, so a Discard that lands first knows there is one in flight.
                    row.probed = { typed, waiting: true };

                    const show = (text, tone) => {
                        // An answer about an address the field no longer holds is not an
                        // answer about the field.
                        if (mine !== row.asking) return;
                        said.textContent = text;
                        said.className = `sf-said ${tone}`;
                        row.probed = { typed };
                        test.disabled = false;
                    };

                    test.disabled = true;
                    said.className = "sf-said";
                    said.textContent = t("Asking the server\u2026");

                    // The call itself inside the chain, not only its result: a helper
                    // that throws before returning a promise would otherwise escape both
                    // catch and finally, and leave the button disabled on "Asking".
                    Promise.resolve()
                        .then(() => probe(field.probe, typed))
                        .then((health) => show(probeText(health), probeTone(health)))
                        .catch((error) => show(askingFailed(error), "sf-said--no"));
                });

                foot.appendChild(test);
                foot.appendChild(said);
            }
            if (row.reset) foot.appendChild(row.reset);
            row.el.appendChild(foot);
        } else if (row.reset) {
            // A switch has its value in the title line, where Reset read as a fourth state.
            row.resetLine = el("div", "sf-foot sf-foot--reset");
            row.resetLine.appendChild(row.reset);
            row.el.appendChild(row.resetLine);
        }

        if (overridesOnly && field.control !== "Composite") {
            row.el.appendChild(el("p", "sf-from", t("everyone gets {value}", { value: inheritedText(field) })));
        }

        row.problem.hidden = true;
        row.el.appendChild(row.problem);

        rows.set(field.key, row);
        return row;
    };

    for (const section of arranged) {
        for (const group of section.groups) {
            const card = el("section", "sf-card");
            card.dataset.category = section.category;
            card.dataset.group = group.name;
            // A wide card splits its body into two columns, which is right for a
            // category of short toggles and wrong for a level, where each row carries a
            // value and the line saying what it falls through to.
            if (!overridesOnly && group.fields.length > 6) card.classList.add("sf-card--wide");

            if (!overridesOnly) {
                const header = el("header");
                header.appendChild(el("h2", null, t(group.name)));
                header.appendChild(el("span", "sf-count", String(group.fields.length)));
                card.appendChild(header);
            }

            const body = el("div", "sf-body");
            for (const field of group.fields) body.appendChild(buildRow(field).el);
            card.appendChild(body);

            grid.appendChild(card);
            cards.push(card);
        }
    }

    for (const row of rows.values()) refreshRow(row);
    for (const row of rows.values()) row.baseline = snapshot(row);

    root.addEventListener("click", (event) => {
        const button = event.target.closest?.(".sf-state button");
        if (!button || button.disabled) return;
        const row = rows.get(button.closest(".sf-row").dataset.key);
        setState(row, button.dataset.state);
    });

    root.addEventListener("change", (event) => {
        // The control itself, or the shape or list of boxes it is part of.
        const control = event.target?.closest?.("[data-control]");
        if (!control) return;
        const row = rows.get(control.closest(".sf-row").dataset.key);
        row.value = readControl(row, cultures);
        if (row.state === "free") row.state = firstState(row.field);
        refreshRow(row);
        notify();
    });

    // A value is read as it is typed, not only when the field is left: Reset and the
    // unsaved count followed it one click late, often the click on Suggested or Locked.
    // The control is not written back here, which would move the caret under the typing;
    // the change on leaving the field still does the full refresh.
    root.addEventListener("input", (event) => {
        const control = event.target?.closest?.("[data-control]");
        if (!control) return;
        const row = rows.get(control.closest(".sf-row").dataset.key);
        if (!row) return;
        row.value = readControl(row, cultures);
        if (row.state === "free") row.state = firstState(row.field);
        setPressed(row);
        refreshReads(row);
        refreshProblem(row);
        refreshReset(row);
        notify();
    });

    const matchesFilter = (row) => stateFilter === null
        || (stateFilter === "set" && row.state !== "free")
        || (stateFilter === "locked" && row.state === "locked");

    const applyVisibility = (some = rows.values()) => {
        const q = query.trim().toLowerCase();
        const narrowing = Boolean(q) || stateFilter !== null;
        for (const row of some) {
            const { title, key, description } = row.field;
            const matchesQuery = !q || [title, key, description, row.readsText].some((text) => String(text ?? "").toLowerCase().includes(q));
            const listed = !overridesOnly || row.state !== "free";
            row.el.hidden = !(listed && matchesQuery && matchesFilter(row));
        }
        for (const card of cards) {
            if (overridesOnly) {
                card.hidden = false;
                continue;
            }
            if (narrowing) {
                card.hidden = [...card.querySelectorAll(".sf-row")].every((r) => r.hidden);
            } else {
                card.hidden = currentCategory !== null && card.dataset.category !== currentCategory;
            }
        }
    };

    // A level opens on its overrides alone; the settings tab opens on everything.
    if (overridesOnly) applyVisibility();

    mount.textContent = "";
    mount.appendChild(root);

    return {
        root,
        toSettings: () => {
            const out = { ...passthrough };
            for (const row of rows.values()) {
                if (row.state === "free" || row.invalid) continue;
                const value = row.field.control === "List" ? (row.value ?? []) : (row.value ?? null);
                out[row.field.key] = { value, locked: row.state === "locked" };
            }
            return out;
        },
        invalid: () => [...rows.values()].filter((row) => row.invalid).map((row) => row.field.key),
        // A configuration stored before a rule existed can open the page already
        // refusing to save, and a count alone leaves an administrator hunting through
        // ninety settings for it. The page owns its search box, its filter and its
        // pills, so this names the setting and the page does the moving.
        firstProblem: () => {
            const row = [...rows.values()].find((one) => one.invalid);

            return row
                ? { key: row.field.key, title: row.field.title ?? row.field.key, category: row.field.category ?? "Other" }
                : null;
        },
        reveal: (key) => {
            const row = rows.get(key);
            if (!row) return false;

            row.el.scrollIntoView({ block: "center" });
            row.control?.focus?.();
            return true;
        },
        dirtyCount: () => [...rows.values()].filter((row) => snapshot(row) !== row.baseline).length,
        // The keys of the rows that differ from what the server holds.
        edited: () => [...rows].filter(([, row]) => snapshot(row) !== row.baseline).map(([key]) => key),
        reset: () => {
            for (const row of rows.values()) {
                const parsed = JSON.parse(row.baseline);
                row.state = parsed.state;
                row.value = "value" in parsed ? parsed.value : undefined;
            }
            for (const row of rows.values()) refreshRow(row);
            // A level lists the rows it overrides, so restoring the states has to put the
            // list back in step: an override added since the load goes, a dropped one
            // comes back.
            if (overridesOnly) applyVisibility();
            notify();
        },
        // The rows as they are, taken when a save is sent: its answer comes later, and the
        // rows changed meanwhile were not sent.
        saving: () => new Map([...rows].map(([key, row]) => [key, snapshot(row)])),
        rebase,
        search: (text) => {
            query = text ?? "";
            applyVisibility();
        },
        filter: (state) => {
            stateFilter = state === "set" || state === "locked" ? state : null;
            applyVisibility();
        },
        showCategory: (category) => {
            currentCategory = category ?? null;
            applyVisibility();
        },
        set: (key, state) => {
            const row = rows.get(key);
            if (row) setState(row, state);
        },
        setReads: (next) => {
            reads = next;
            for (const row of rows.values()) refreshReads(row);
            // The search reads these sentences.
            applyVisibility();
        },
        overridden,
        // What a level could still override: every drawable setting it does not yet.
        candidates: () => [...rows.values()]
            .filter((row) => row.state === "free" && row.field.control !== "Composite")
            .map((row) => ({ key: row.field.key, title: row.field.title ?? row.field.key, category: row.field.category ?? "Other" })),
        categories: () => arranged.map((section) => {
            const keys = section.groups.flatMap((group) => group.fields.map((f) => f.key));
            const states = keys.map((key) => rows.get(key)?.state);
            return {
                name: section.category,
                count: keys.length,
                set: states.filter((state) => state !== "free").length,
                locked: states.filter((state) => state === "locked").length,
            };
        }),
        groups: (category) => (arranged.find((section) => section.category === category)?.groups ?? [])
            .map((group) => ({ name: group.name, count: group.fields.length })),
        cardFor: (category, group) => cards.find((card) => card.dataset.category === category && card.dataset.group === group) ?? null,
        setTerse: (on) => root.classList.toggle("is-terse", Boolean(on)),
        setKeys: (on) => root.classList.toggle("is-keyless", !on),
        onChange: (listener) => listeners.push(listener),
        destroy: () => {
            mount.textContent = "";
            rows.clear();
            cards.length = 0;
            listeners.length = 0;
        },
    };
};
