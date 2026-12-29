// The Application page: the server's defaults for every setting, drawn by settings-form.js
// from the description the plugin serves at v1/settings/form. This file fetches what the
// form needs, builds the navigation around it, and writes the admin's edits back.
//
// What a save writes is the form's own answer: every setting the admin set, as its
// { value, locked } pair, and nothing for a setting left free. There is no diff against
// what was loaded, because the three states make the intent explicit: free is the key's
// absence. Settings the form cannot draw yet (the home layout, the library options) pass
// through untouched, so a save never loses what the Yaml tab wrote.

const PLUGIN_ID = "1e9e5d38-6e67-4615-8719-e98a5c34f004";

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

// One glyph per category the app uses, as the elements of a 16 by 16 line icon. A
// category without one shows its name alone.
const ICONS = {
    "Playback controls": [["path", "M3 5.5h10M3 8h10M3 10.5h6"]],
    "Home and appearance": [["path", "M2 6.5L8 2l6 4.5V13H2z"]],
    "Audio and subtitles": [["path", "M2 10h3l3 3V3L5 6H2z"]],
    "Media segment skip": [["path", "M4 3v10l8-5z"]],
    "Music": [["circle", { cx: "5", cy: "12", r: "2" }], ["path", "M7 12V4l6-1.5V10"]],
    "Audiobooks": [["path", "M8 4C6.5 3 4.5 2.5 2 2.5V12c2.5 0 4.5.5 6 1.5 1.5-1 3.5-1.5 6-1.5V2.5c-2.5 0-4.5.5-6 1.5zM8 4v9.5"]],
    "Downloads": [["path", "M8 2v8M4.5 6.5L8 10l3.5-3.5M3 13h10"]],
    "Plugins": [["path", "M6 2v3M10 2v3M3 5h10v8H3z"]],
    "Security": [["path", "M8 2l5 2v4c0 3-2 5-5 6-3-1-5-3-5-6V4z"]],
    "Advanced": [["circle", { cx: "8", cy: "8", r: "2" }], ["path", "M8 1v2M8 13v2M1 8h2M13 8h2"]],
};

const SVG = "http://www.w3.org/2000/svg";

const iconFor = (category) => {
    const shapes = ICONS[category];
    if (!shapes) return null;

    const svg = document.createElementNS(SVG, "svg");
    svg.setAttribute("viewBox", "0 0 16 16");
    svg.setAttribute("fill", "none");
    svg.setAttribute("stroke", "currentColor");
    svg.setAttribute("stroke-width", "1.5");
    svg.setAttribute("aria-hidden", "true");

    for (const [tag, attributes] of shapes) {
        const shape = document.createElementNS(SVG, tag);
        const entries = typeof attributes === "string" ? { d: attributes } : attributes;
        for (const [name, value] of Object.entries(entries)) shape.setAttribute(name, value);
        svg.appendChild(shape);
    }
    return svg;
};

// These reject when the request fails rather than answering with a fallback, so the
// answers kept between tabs never hold a failure; the page's fallbacks go on after them.
const readVersion = async () => {
    const plugins = await window.ApiClient.getInstalledPlugins();
    return plugins.find((plugin) => plugin.Id?.replace(/-/g, "") === PLUGIN_ID.replace(/-/g, ""))?.Version ?? null;
};

const readCultures = () => window.ApiClient.getCultures();

// Kept between tabs. A page whose request failed draws without them, and the next visit
// asks again.
export const keptCultures = (shared) => shared.remembered("cultures", readCultures).catch(() => []);
export const keptVersion = (shared) => shared.remembered("version", readVersion).catch(() => null);

// Why the tab did not load, in words an administrator can act on: it used to send them to the
// server's log, which has nothing about a request that was refused or never left (#322). In
// this file, and the same in the Targeting tab's, since shared.js may be what did not load.
export const whyNotLoaded = (error) => {
    // ApiClient rejects with the response itself.
    if (typeof error?.status === "number") {
        const said = error.url
            ? t("{path} answered {status}.", { path: new URL(error.url).pathname, status: error.status })
            : t("The server answered {status}.", { status: error.status });
        return error.status >= 500 ? `${said} ${t("The server log has the reason.")}` : said;
    }
    if (error instanceof SyntaxError) {
        return t("the browser could not read a script or an answer ({reason}). An outdated browser does that, and so does a proxy that answers with a page of its own.",
            { reason: error.message });
    }
    return `${error?.message ?? error}. ${t("The browser's console has more.")}`;
};

export default function (view) {
    let form = null;
    let renderer = null;
    // This tab's save while it is on its way: the form it was sent from, and its rows as they were
    // sent. Save is held until the answer, since a second click sent the same edit again.
    let sending = null;
    // Raised when a setting being edited here was changed elsewhere, see shared.js.
    let under = null;
    // The dashboard keeps the page's DOM between tab switches and fires viewshow again,
    // so every listener added here is tied to one showing and dropped on viewhide.
    // Without that a second showing would save twice.
    let showing = null;

    const el = (id) => view.querySelector(`#${id}`);
    const listen = (id, type, handler) => el(id).addEventListener(type, handler, { signal: showing.signal });

    const setStatus = (text, error = false) => {
        const status = el("sf-status");
        status.textContent = text ?? "";
        status.hidden = !text;
        status.classList.toggle("is-error", error);
    };

    const updateDock = () => {
        const dirty = form.dirtyCount();
        const invalid = form.invalid().length;
        const dock = el("sf-dock");
        const parts = [];

        if (dirty) parts.push(t("{count} unsaved", { count: dirty }));
        // "needs a value" pointed at an empty field, and an address the server refuses
        // has one. What they share is that the save is waiting on them.
        if (invalid) parts.push(t("{count} to fix", { count: invalid }));
        el("sf-find-problem").hidden = invalid === 0;

        el("sf-dock-summary").textContent = parts.join(" · ") || t("Nothing to save");
        dock.classList.toggle("is-clean", dirty === 0);
        // Nothing to say while nothing changed: the dock appears with the first edit.
        dock.hidden = dirty === 0 && invalid === 0;
        el("sf-discard").disabled = dirty === 0;
        el("sf-save").disabled = dirty === 0 || invalid > 0 || sending !== null;
        // With nothing edited there is nothing somebody else could have changed under it.
        if (dirty === 0) under.taken();
        refreshPillCounts();
    };

    // Each pill says how many of its settings are set, so the page answers "what have I
    // touched" before a single card is opened.
    const refreshPillCounts = () => {
        const counts = new Map(form.categories().map((c) => [c.name, c]));
        for (const pill of el("sf-pills").children) {
            const badge = pill.querySelector(".sf-set");
            const set = counts.get(pill.dataset.category)?.set ?? 0;
            badge.textContent = set ? t("{count} set", { count: set }) : "";
            badge.hidden = set === 0;
        }
    };

    // Set by buildNavigation, so the dock's "Show me" can put the page where the
    // setting is using the same controls a click on a pill would.
    let goTo = null;

    const buildNavigation = () => {
        const pills = el("sf-pills");
        const chips = el("sf-chips");
        const find = el("sf-find");
        const filter = el("sf-filter");
        pills.textContent = "";

        const categories = form.categories();
        // The category the pills point at, kept while a search or a filter takes over so
        // clearing either comes back to it rather than to the first one.
        let current = null;

        const pressFilter = (state) => {
            for (const button of filter.children) button.setAttribute("aria-pressed", String(button.dataset.filter === state));
        };

        // The dashboard keeps the page's DOM between showings, so the search box and the
        // filter still hold what they held last time while the form starts over. Both
        // are cleared together, here and on a pill.
        const clearNarrowing = () => {
            find.value = "";
            form.search("");
            pressFilter("all");
            form.filter(null);
        };

        const showChips = (category) => {
            chips.textContent = "";
            const groups = form.groups(category);
            if (groups.length < 2) return;

            for (const group of groups) {
                const chip = document.createElement("button");
                chip.type = "button";
                chip.className = "sf-chip";
                chip.textContent = t(group.name);
                chip.addEventListener("click", () => {
                    form.cardFor(category, group.name)?.scrollIntoView({ behavior: "smooth", block: "start" });
                }, { signal: showing.signal });
                chips.appendChild(chip);
            }
        };

        goTo = (category) => {
            find.value = "";
            form.search("");
            pressFilter("all");
            form.filter(null);
            select(category);
        };

        const select = (category) => {
            current = category;
            for (const pill of pills.children) {
                pill.setAttribute("aria-current", String(pill.dataset.category === category));
            }
            form.showCategory(category);
            showChips(category);
        };

        for (const category of categories) {
            const pill = document.createElement("button");
            pill.type = "button";
            pill.className = "sf-pill";
            pill.setAttribute("role", "tab");
            pill.dataset.category = category.name;

            const icon = iconFor(category.name);
            if (icon) pill.appendChild(icon);
            pill.appendChild(document.createTextNode(t(category.name)));

            const count = document.createElement("span");
            count.className = "sf-n";
            count.textContent = String(category.count);
            pill.appendChild(count);

            const set = document.createElement("span");
            set.className = "sf-set";
            set.hidden = true;
            pill.appendChild(set);

            pill.addEventListener("click", () => {
                clearNarrowing();
                select(category.name);
            }, { signal: showing.signal });
            pills.appendChild(pill);
        }

        clearNarrowing();
        if (categories.length) select(categories[0].name);

        // A search or a state filter looks across every category, so the pills stand
        // down while either is on and come back when both are cleared.
        const narrowed = () => Boolean(find.value.trim())
            || filter.querySelector("[aria-pressed='true']")?.dataset.filter !== "all";
        const standDown = () => {
            if (narrowed()) {
                for (const pill of pills.children) pill.setAttribute("aria-current", "false");
                chips.textContent = "";
            } else {
                select(current ?? categories[0]?.name ?? null);
            }
        };

        listen("sf-find", "input", (event) => {
            form.search(event.target.value);
            standDown();
        });

        listen("sf-filter", "click", (event) => {
            const button = event.target.closest("button[data-filter]");
            if (!button) return;
            pressFilter(button.dataset.filter);
            form.filter(button.dataset.filter === "all" ? null : button.dataset.filter);
            standDown();
        });
    };

    const wireDock = (shared) => {
        const only = (settings, keep) => Object.fromEntries(Object.entries(settings).filter(([key]) => keep(key)));

        listen("sf-discard", "click", () => form.reset());
        listen("sf-save", "click", async () => {
            if (form.invalid().length) return;

            // Only what was changed here goes over what the server holds: every other setting is
            // sent as it holds it.
            const edited = new Set(form.edited());
            const settings = only(form.toSettings(), (key) => edited.has(key));

            sending = { form, rows: form.saving() };
            el("sf-save").disabled = true;
            try {
                await shared.saveConfigWith((current) => ({
                    ...current,
                    settings: { ...only(current.settings ?? {}, (key) => !edited.has(key)), ...settings },
                }), under);
            } finally {
                sending = null;
                // The tab left meanwhile has no form to draw the dock from.
                if (form) updateDock();
            }
        });
    };

    const load = async (shared) => {
        setStatus(t("Loading the settings…"));

        const [fields, cultures, version, devices] = await Promise.all([
            shared.readKept("streamyfin/v1/settings/form"),
            keptCultures(shared),
            keptVersion(shared),
            shared.readDevices(),
        ]);
        // shared.js logs and swallows a failed fetch of either. Drawing without the config
        // would show every setting as free and let a save post a configuration missing
        // its other sections; without the defaults, every free setting would claim the
        // app decides. The page refuses instead.
        const config = shared.getConfig();
        const defaults = shared.getDefaultConfig();
        if (!config || !defaults) throw new Error(t("The configuration or the defaults did not load"));

        under ??= shared.flag();
        const app = el("sf-app");
        app.dataset.sfTheme = renderer.themeFromBackground(
            window.getComputedStyle(document.documentElement).backgroundColor);

        const seen = shared.devicesOf(devices);
        shared.drawSeen(el("sf-seen"), seen);

        form = renderer.createForm(el("sf-editor"), {
            fields,
            values: config.settings ?? {},
            // The plugin's declared defaults, which are the app's own. A free setting
            // shows this value, since it is what a user gets when the server says nothing.
            defaults: defaults.settings ?? {},
            cultures,
            terse: !shared.showsDescriptions(),
            keys: shared.showsKeys(),
            probe: shared.probeIntegration,
            reads: (field, state) => shared.appReads(field, state, seen),
        });

        el("sf-meta").textContent = [version, t("{count} settings", { count: fields.length })].filter(Boolean).join(" · ");

        buildNavigation();
        shared.drawLegend(el("sf-legend"));
        shared.wireDisplaySwitches(view, showing.signal, ({ descriptions, keys }) => {
            form?.setTerse(!descriptions);
            form?.setKeys(keys);
        });
        wireDock(shared);
        shared.wireFindProblem(el("sf-find-problem"), () => form, showing.signal, (found) => {
            goTo?.(found.category);
            form.reveal(found.key);
        });
        form.onChange(updateDock);
        updateDock();
        // What the server holds changed, by this tab's save or another's, here or elsewhere.
        shared.setOnConfigUpdatedListener("application", (config, raw, cause) => {
            if (!form) return;
            const own = cause === under;
            const both = form.rebase(config?.settings, own && sending?.form === form ? sending.rows : undefined);
            if (!own && both.length) under.raise();
        });
        setStatus(null);
        shared.warmKept();
    };

    view.addEventListener("viewshow", () => {
        showing?.abort();
        showing = new AbortController();

        const failed = (error) => {
            console.error(error);
            setStatus(t("The settings could not be loaded: {reason}", { reason: whyNotLoaded(error) }), true);
        };

        import(window.ApiClient.getUrl("web/configurationpage?name=shared.js")).then(async (shared) => {
            await shared.followLanguage?.();
            shared.setPage("Application");
            shared.translateView?.(view);
            renderer = await import(window.ApiClient.getUrl("web/configurationpage?name=settings-form.js"));

            // The tab was left while the modules were still on their way: nothing to draw.
            if (showing.signal.aborted) return;

            try {
                await load(shared);
            } catch (error) {
                failed(error);
            }
        }).catch(failed);
    });

    view.addEventListener("viewhide", () => {
        showing?.abort();
        form?.destroy();
        form = null;
        el("sf-dock").hidden = true;
        el("sf-seen").hidden = true;
    });
}
