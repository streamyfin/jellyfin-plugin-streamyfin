// The Notifications tab, drawn from what the server says the events are.
//
// The four events used to be written twice: as properties on the configuration and as
// four blocks of markup here, so adding one meant editing both and the page could
// disagree with the server about what a field was called. The server describes them at
// v1/notifications/form, the same way it describes the settings, and this draws whatever
// it is handed. Adding an event is a property and its attributes, server side.
//
// The dashboard keeps the views it has already shown, so more than one page can carry an
// element with the same id. Everything here is looked up inside this view.

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

const el = (tag, className, text) => {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
};

// A key is "<event>.<field>", which is how the payload is shaped, or the wording, which is a list
// of its own.
const WORDING = "wording";
const split = (key) => {
    const cut = key.indexOf(".");
    return { event: key.slice(0, cut), field: key.slice(cut + 1) };
};

const valueOf = (notifications, key) => {
    if (key === WORDING) return notifications?.wording;
    const { event, field } = split(key);
    return notifications?.[event]?.[field];
};

const write = (notifications, key, value) => {
    if (key === WORDING) return { ...(notifications ?? {}), wording: value };
    const { event, field } = split(key);
    return {
        ...(notifications ?? {}),
        [event]: { ...(notifications?.[event] ?? {}), [field]: value },
    };
};

export const control = (field) => {
    switch (field.control) {
        case "Toggle": {
            const box = el("input", "sf-check");
            box.type = "checkbox";
            return box;
        }
        case "Number": {
            const number = el("input", "sf-number");
            number.type = "number";
            if (field.minimum !== null && field.minimum !== undefined) number.min = String(field.minimum);
            if (field.maximum !== null && field.maximum !== undefined) number.max = String(field.maximum);
            // Left empty, the field is what the server does by itself, so it says what that is.
            if (field.serverDefault !== null && field.serverDefault !== undefined) number.placeholder = t("{value} by default", { value: field.serverDefault });
            return number;
        }
        case "Text": {
            const text = el("input", "sf-text");
            text.type = "text";
            return text;
        }
        // A list the server could enumerate arrives with its choices, and boxes say what
        // there is to choose. One it could not stays a line per entry.
        case "List": {
            if (field.options?.length) return el("div", "sf-checks");
            const list = el("textarea", "sf-list");
            list.rows = 3;
            list.placeholder = t("One per line");
            return list;
        }
        default:
            return null;
    }
};

// A number field carries its floor, so the browser knows the value is out of range
// before the server does. An invalid one is not written: the page says so on the row and
// keeps what was there, rather than sending a wait of minus one to the scheduler.
const valid = (node) => typeof node.checkValidity !== "function" || node.checkValidity();


// The Wording card. `read` gives the wording as the tab holds it, `store` hands over what the card
// makes of it, and `refresh` draws it again when it is no longer what the card shows.
const wordingCard = async (sentences, { read, store }) => {
    const editor = await import(window.ApiClient.getUrl("web/configurationpage?name=wording-editor.js"));
    const shared = await import(window.ApiClient.getUrl("web/configurationpage?name=shared.js"));

    const card = el("section", "sf-card sf-card--wording");
    const header = el("header");
    const count = el("span", "sf-count");
    const body = el("div", "sf-body");
    const rows = el("div", "sf-wordings");
    const adder = el("div", "sf-adder");
    const picker = el("select", "sf-select");
    const addButton = el("button", "sf-btn", t("Write it differently"));

    header.appendChild(el("h2", null, t("Wording")));
    header.appendChild(count);
    card.append(header, body);

    body.appendChild(el("p", "sf-desc",
        t("Say any of these differently, in one language or in all of them. Keep the placeholders the sentence has: this plugin waits and groups its events, so there is nothing else to fill them with.")));
    body.append(rows, adder);

    addButton.type = "button";
    for (const sentence of sentences) {
        const option = el("option", null, `${sentence.key} — ${sentence.text}`);
        option.value = sentence.key;
        picker.appendChild(option);
    }
    adder.append(picker, addButton);

    let list = editor.rowsOf(read());

    const edited = () => store(editor.toConfig(list));

    // What typing can change: the count, and what is wrong with each row. The rows stay as they are,
    // since drawing one again takes the cursor out of the field being typed into.
    const check = () => {
        const found = editor.problems(list, sentences);
        count.textContent = editor.summarise(list);

        rows.querySelectorAll(".sf-wording").forEach((row, at) => {
            const problem = found.get(at);
            row.classList.toggle("is-invalid", problem !== undefined);
            row.querySelector(".sf-problem")?.remove();
            if (problem) row.appendChild(el("p", "sf-desc sf-problem", problem));
        });
    };

    const draw = () => {
        rows.textContent = "";

        list.forEach((one, at) => {
            const sentence = editor.sentenceOf(sentences, one.key);
            const row = el("div", "sf-row sf-wording");
            const head = el("div", "sf-head");
            const name = el("span", "sf-name", sentence?.key ?? one.key);
            const locale = el("input", "sf-text sf-wording-locale");
            const text = el("input", "sf-text sf-wording-text");
            const drop = el("button", "sf-danger sf-wording-drop", t("Remove"));

            // Kept with the keys hidden: the card asks to keep the placeholders.
            name.appendChild(el("i", "sf-key sf-keep", t("{count} placeholder(s)", { count: sentence?.placeholders ?? 0 })));
            head.appendChild(name);

            locale.type = "text";
            locale.value = one.locale ?? "";
            locale.placeholder = t("every language");
            locale.setAttribute("aria-label", t("Language for {sentence}", { sentence: one.key }));
            locale.addEventListener("input", () => {
                list = editor.change(list, at, { locale: locale.value });
                edited();
                check();
            });

            text.type = "text";
            text.value = one.text ?? "";
            text.setAttribute("aria-label", t("Wording for {sentence}", { sentence: one.key }));
            text.addEventListener("input", () => {
                list = editor.change(list, at, { text: text.value });
                edited();
                check();
            });

            drop.type = "button";
            drop.addEventListener("click", () => {
                list = editor.remove(list, at);
                edited();
                draw();
            });

            head.append(locale, text, drop);
            row.appendChild(head);

            if (sentence?.describes) row.appendChild(el("p", "sf-desc", t(sentence.describes)));
            // The sentence being rewritten, not help about it, so it stays with the help off.
            if (sentence) row.appendChild(el("p", "sf-desc sf-keep", t("Today: {sentence}", { sentence: sentence.text })));

            rows.appendChild(row);
        });

        if (list.length === 0) {
            rows.appendChild(el("p", "sf-desc sf-empty", t("Nothing here: every notification is written the way the plugin writes it.")));
        }

        check();
    };

    addButton.addEventListener("click", () => {
        list = editor.add(list, sentences, picker.value);
        edited();
        draw();
    });

    draw();
    return {
        card,
        // Compared by what would be stored: a row emptied to be written again is still a row here.
        refresh: () => {
            const wording = read();
            if (shared.same(wording ?? [], editor.toConfig(list))) return;
            list = editor.rowsOf(wording);
            draw();
        },
    };
};

const readControl = (field, node) => {
    switch (field.control) {
        case "Toggle": return node.checked;
        case "Number": return node.value === "" ? null : Number(node.value);
        case "Text": return node.value;
        case "List":
            return field.options?.length
                ? [...node.querySelectorAll("input:checked")].map((box) => box.value)
                : node.value.split("\n").map((line) => line.trim()).filter(Boolean);
        default: return null;
    }
};

const writeControl = (field, node, value) => {
    switch (field.control) {
        case "Toggle":
            node.checked = value === true;
            break;
        case "Number":
            node.value = value === null || value === undefined ? "" : String(value);
            break;
        case "Text":
            node.value = value ?? "";
            break;
        case "List": {
            const chosen = new Set(value ?? []);
            if (field.options?.length) {
                node.replaceChildren(...field.options.map((option) => {
                    const line = el("label", "sf-checkline");
                    const box = el("input", "sf-check");
                    box.type = "checkbox";
                    box.value = option.value;
                    box.checked = chosen.has(option.value);
                    line.append(box, el("span", null, option.label));
                    return line;
                }));
            } else {
                node.value = (value ?? []).join("\n");
            }
            break;
        }
        default:
            break;
    }
};

// A value as its control shows it, for comparing two: one the configuration leaves out is the box
// unticked, or the list with nothing in it.
const asShown = (kind, value) => {
    if (kind === "Toggle") return value === true;
    return value ?? (kind === "List" ? [] : null);
};

export default function (view, params) {
    // The dashboard keeps this page between tab switches and fires viewshow again on
    // each one. Drawn once: a second run would find the status line it had already
    // removed and throw on the way past.
    let drawn = false;
    // Wired once: the first draw runs again when it failed, and a second set of
    // listeners would flip each switch twice per click.
    let switchesWired = false;

    // The Descriptions and Keys switches, shared with the other tabs that list settings.
    const applyDisplay = ({ descriptions, keys }) => {
        const editor = view.querySelector("#sf-editor");
        editor.classList.toggle("is-terse", !descriptions);
        editor.classList.toggle("is-keyless", !keys);
    };

    view.addEventListener("viewshow", () => {
        import(window.ApiClient.getUrl("web/configurationpage?name=shared.js")).then(async (shared) => {
            await shared.followLanguage?.();
            shared.setPage("Notifications");
            shared.translateView?.(view);

            if (drawn) {
                shared.paintDisplaySwitches(view, applyDisplay);
                return;
            }

            const find = (id) => view.querySelector(`#${id}`);
            const status = find("sf-status");
            const editor = find("sf-editor");
            const dock = find("sf-dock");
            const dot = find("sf-dot");
            const summary = find("sf-dock-summary");
            const saveBtn = find("save-notification-btn");

            // The dashboard's theme is a user choice and its stylesheet only sets a
            // background, so the page reads that rather than guessing.
            const renderer = await import(window.ApiClient.getUrl("web/configurationpage?name=settings-form.js"));
            renderer.applyTheme(find("sf-app"));

            find("notification-endpoint").innerText = shared.NOTIFICATION_URL;
            shared.drawLegend(find("sf-legend"), { kind: "boxes" });
            if (switchesWired) shared.paintDisplaySwitches(view, applyDisplay);
            else shared.wireDisplaySwitches(view, undefined, applyDisplay);
            switchesWired = true;

            // What the server holds of this tab, what was changed here and not saved yet, by key,
            // and what is being saved while it is on its way: Save is held until the answer, since
            // a second click sent the same again. Kept here rather than in what the tabs share,
            // where any other tab's save sent it too.
            let base = shared.getConfig()?.notifications;
            const edits = new Map();
            let sending = null;
            // Raised when a field being edited here was changed elsewhere, see shared.js.
            const under = shared.flag();

            const rows = new Map();
            const held = (key) => (edits.has(key) ? edits.get(key) : valueOf(base, key));
            const alike = (key, a, b) => {
                const kind = key === WORDING ? "List" : rows.get(key)?.field.control;
                return shared.same(asShown(kind, a), asShown(kind, b));
            };

            const refreshDock = () => {
                // Put back as the server holds it, a field is no change; until the answer, what
                // the server will hold is not known.
                if (!sending) {
                    for (const [key, value] of edits) if (alike(key, value, valueOf(base, key))) edits.delete(key);
                }
                if (edits.size === 0) under.taken();

                dot.hidden = edits.size === 0;
                summary.textContent = [t("Nothing to save"), t("1 change to save")][edits.size] ?? t("{count} changes to save", { count: edits.size });
                saveBtn.disabled = edits.size === 0 || sending !== null;
            };
            const change = (key, value) => {
                edits.set(key, value);
                refreshDock();
            };

            // Asked now, read once the form is drawn: the two do not wait on each other.
            const sentencesRequest = window.ApiClient.ajax({
                type: "GET",
                url: window.ApiClient.getUrl("streamyfin/v1/notifications/sentences"),
                contentType: "application/json",
            }).then((response) => response.json());
            sentencesRequest.catch(() => {});

            let fields;
            try {
                fields = (await shared.readKept("streamyfin/v1/notifications/form")).map(renderer.inWords);
            } catch (error) {
                console.error(error);
                status.textContent = renderer.askingFailed(error);
                status.classList.add("is-error");
                return;
            }

            // Read again: one that came during the wait had no listener here yet.
            base = shared.getConfig()?.notifications;

            const grid = el("div", "sf-grid");
            let card = null;
            let category = null;

            for (const field of fields) {
                if (field.category !== category) {
                    category = field.category;
                    card = el("section", "sf-card");
                    const header = el("header");
                    header.appendChild(el("h2", null, t(category)));
                    card.append(header, el("div", "sf-body"));
                    grid.appendChild(card);
                }

                const node = control(field);
                if (!node) continue;
                node.setAttribute("data-control", field.control);
                node.setAttribute("aria-label", field.title ?? field.key);

                const row = el("div", "sf-row");
                row.dataset.key = field.key;

                const head = el("div", "sf-head");
                const lead = el("div", "sf-lead");
                if (field.control === "Toggle") lead.appendChild(node);
                const name = el("span", "sf-name", field.title ?? field.key);
                name.appendChild(el("i", "sf-key", field.key));
                lead.appendChild(name);
                head.appendChild(lead);
                if (field.control === "Number" || field.control === "Text") head.appendChild(node);
                row.appendChild(head);

                if (field.description) row.appendChild(el("p", "sf-desc", field.description));
                if (field.control === "List") row.appendChild(node);

                card.querySelector(".sf-body").appendChild(row);
                rows.set(field.key, { field, node, el: row });
            }

            // A field only matters while its event is on, and says so instead of
            // accepting a value that changes nothing.
            const applyDependencies = () => {
                for (const row of rows.values()) {
                    if (!row.field.dependsOn) continue;
                    const parent = rows.get(row.field.dependsOn);
                    row.el.classList.toggle("is-inert", parent ? parent.node.checked !== true : false);
                }
            };

            let wording = null;
            for (const row of rows.values()) writeControl(row.field, row.node, held(row.field.key));
            applyDependencies();
            drawn = true;

            shared.setOnConfigUpdatedListener("notifications", (config, raw, cause) => {
                const before = base;
                const shown = new Map([...rows.keys()].map((key) => [key, held(key)]));
                base = config?.notifications;

                for (const [key, value] of edits) {
                    const now = valueOf(base, key);
                    if (cause === under) {
                        if (sending?.has(key) && alike(key, value, sending.get(key))) edits.delete(key);
                    } else if (!alike(key, now, valueOf(before, key)) && !alike(key, now, value)) {
                        under.raise();
                    }
                }
                refreshDock();

                // Only what shows something else now: a field being typed in has told nobody yet.
                for (const [key, row] of rows) {
                    if (alike(key, held(key), shown.get(key))) continue;
                    writeControl(row.field, row.node, held(key));
                    row.el.classList.remove("is-invalid");
                }
                applyDependencies();
                wording?.refresh();
            });

            grid.addEventListener("change", (event) => {
                const row = [...rows.values()].find(
                    (candidate) => candidate.node === event.target || candidate.node.contains(event.target));
                if (!row) return;

                const ok = valid(row.node);
                row.el.classList.toggle("is-invalid", !ok);
                if (!ok) {
                    return;
                }

                change(row.field.key, readControl(row.field, row.node));
                applyDependencies();
            });

            // The Wording card: every sentence the plugin writes, and what to say instead.
            // Drawn from the server's list so a sentence added to an event appears here
            // without being written down twice. Issue #34.
            try {
                const sentences = await sentencesRequest;

                wording = await wordingCard(sentences, {
                    read: () => held(WORDING),
                    store: (list) => change(WORDING, list),
                });
                grid.appendChild(wording.card);
            } catch (error) {
                // A server too old to list them keeps the rest of the page.
                console.error(error);
            }

            status.remove();
            editor.appendChild(grid);
            dock.hidden = false;
            shared.warmKept();

            shared.keyedEventListener(saveBtn, "click", (event) => {
                event.preventDefault();
                sending = new Map(edits);
                refreshDock();
                shared.saveConfigWith((config) => ({
                    ...config,
                    notifications: [...sending].reduce((all, [key, value]) => write(all, key, value), config.notifications),
                }), under).finally(() => {
                    sending = null;
                    refreshDock();
                });
            });
        });
    });
}
