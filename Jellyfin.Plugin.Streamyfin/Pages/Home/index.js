// The Home tab: the rows of the app's home screen, edited as a list rather than as YAML.
//
// P3.2. The sections are not settings: their order matters, each one is filled by a
// different query, and adding one used to mean writing a block of YAML with the right
// four fields in the right place. What can be decided without a browser lives in
// home-editor.js and is tested there; this draws it.

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

export default function (view, params) {
    let drawn = false;
    let loading = false;
    let legendWired = false;

    view.addEventListener("viewshow", () => {
        import(window.ApiClient.getUrl("web/configurationpage?name=shared.js")).then(async (shared) => {
            await shared.followLanguage?.();
            shared.setPage("Home");
            shared.translateView?.(view);

            const find = (id) => view.querySelector(`#${id}`);
            const status = find("sf-status");
            const editor = find("sf-editor");
            const dock = find("sf-dock");
            const dot = find("sf-dot");
            const summary = find("sf-dock-summary");
            const saveBtn = find("sf-save");
            const discardBtn = find("sf-discard");
            const addBtn = find("sf-add");
            const kindPicker = find("sf-new-kind");
            const previewBox = find("sf-preview");
            const moved = find("sf-moved");
            const examplePicker = find("sf-example");
            const exampleAbout = find("sf-example-about");
            const loadExample = find("sf-load-example");

            const renderer = await import(window.ApiClient.getUrl("web/configurationpage?name=settings-form.js"));
            renderer.applyTheme(find("sf-app"));

            // The boxes' legend and its switch, shared with the other tabs, where shared.js
            // has them; without them the banner and the switch stay out of sight.
            if (shared.drawLegend && shared.wireDisplaySwitches) {
                if (!legendWired) {
                    shared.drawLegend(find("sf-legend"), { kind: "boxes" });
                    shared.wireDisplaySwitches(view, undefined, () => {});
                    legendWired = true;
                } else {
                    shared.paintDisplaySwitches(view, () => {});
                }
            } else {
                find("sf-legend-banner").hidden = true;
                find("sf-legend-toggle").hidden = true;
            }

            // The dashboard keeps this page between tab switches and fires viewshow on
            // each one. Drawn once, and only once it is: a load that failed has to be
            // allowed to try again on the next showing rather than leaving a page that
            // says nothing until the browser is reloaded.
            if (drawn || loading) {
                return;
            }
            loading = true;

            const home = await import(window.ApiClient.getUrl("web/configurationpage?name=home-editor.js"));

            // The four answers this tab needs, asked together rather than one after the
            // other, and kept between visits. The schema is the one shared.js already read.
            const [schemaAnswer, librariesAnswer, examplesAnswer, devicesAnswer] = await Promise.allSettled([
                shared.getJsonSchema() ?? shared.readKept("streamyfin/config/schema"),
                shared.readKept("Library/VirtualFolders"),
                shared.readKept(`web/configurationpage?name=${home.EXAMPLES_PAGE}`),
                shared.readDevices(),
            ]);

            if (schemaAnswer.status === "rejected" || !schemaAnswer.value) {
                console.error(schemaAnswer.reason);
                status.textContent = renderer.askingFailed(schemaAnswer.reason);
                status.classList.add("is-error");
                loading = false;
                return;
            }
            const schema = schemaAnswer.value;

            // The server's libraries, read from Jellyfin itself, so a library is picked by
            // name. A page that cannot read them still edits, with the id typed.
            if (librariesAnswer.status === "rejected") console.error(librariesAnswer.reason);
            const libraries = librariesAnswer.status === "fulfilled" ? home.libraryChoices(librariesAnswer.value) : [];

            // The examples are a convenience: a page that cannot read them still edits.
            if (examplesAnswer.status === "rejected") console.error(examplesAnswer.reason);
            const examples = examplesAnswer.status === "fulfilled" && Array.isArray(examplesAnswer.value) ? examplesAnswer.value : [];

            // Which app reads a section, or one field of it, as under a setting.
            const seen = shared.devicesOf(devicesAnswer.value);
            const readsFor = (kind, field) => {
                const { line, say } = renderer.readsLine();
                return { line, say: (set) => say(shared.appReads(home.readBy(kind, field), set ? "suggested" : "free", seen)) };
            };

            const el = (tag, className, text) => {
                const node = document.createElement(tag);
                if (className) node.className = className;
                if (text !== undefined) node.textContent = text;
                return node;
            };

            const stored = () => shared.getConfig()?.settings?.home?.value?.sections ?? [];

            // What the app draws is the stored list put in order, so the tab starts from
            // the same order rather than from the order the file happens to be written in.
            const asDrawn = () => home.renumber(home.inOrder(structuredClone(stored())));

            // The layout the server holds, which a discard goes back to.
            let baseline = asDrawn();
            let sections = structuredClone(baseline);
            let dirty = false;
            // The layout being saved, while it is on its way: Save is held until the answer, since
            // a second click sent the same layout again.
            let sending = null;
            // Raised when the layout being edited here was changed elsewhere, see shared.js.
            const under = shared.flag();

            const said = () => {
                const count = sections.length;
                return count === 1 ? t("1 section") : t("{count} sections", { count });
            };

            // The phone on the right: each row as the app draws it, cards shaped as its
            // orientation says, in the order the list is in.
            const drawPreview = () => {
                const rows = home.preview(sections);
                if (!rows.length) {
                    previewBox.replaceChildren(el("p", "sf-preview-empty", t("Nothing set here: the app draws its own home screen.")));
                    return;
                }
                previewBox.replaceChildren(...rows.map((one) => {
                    const line = el("div", "sf-prow");
                    line.appendChild(el("div", "sf-prow-title", one.title));
                    const cards = el("div", "sf-prow-cards");
                    const shape = one.orientation === "horizontal" ? "is-wide" : "is-portrait";
                    for (let index = 0; index < (shape === "is-wide" ? 3 : 5); index += 1) {
                        cards.appendChild(el("span", `sf-pcard ${shape}`));
                    }
                    line.appendChild(cards);
                    line.appendChild(el("div", "sf-prow-what", one.filledBy));
                    return line;
                }));
            };

            // The preview is drawn by redraw() after a change to the list, and by edited()
            // after a change inside one card, so it is drawn once either way.
            const touched = () => {
                dirty = true;
                dot.hidden = false;
                summary.textContent = t("{sections}, not saved", { sections: said() });
                saveBtn.disabled = sending !== null;
                discardBtn.disabled = false;
            };

            const edited = () => {
                touched();
                drawPreview();
            };

            const settled = () => {
                dirty = false;
                dot.hidden = true;
                summary.textContent = said();
                saveBtn.disabled = true;
                discardBtn.disabled = true;
                under.taken();
            };

            const payloadOf = (section) => {
                const kind = home.kindOf(section);
                if (!kind) return { kind: null, payload: {} };
                section[kind] = section[kind] ?? {};
                return { kind, payload: section[kind] };
            };

            // The section being dragged, by index. Set by its handle and nothing else, so a
            // file, or text dragged into a field, is left to the browser rather than read as
            // a section. Cleared on the drop as well: redrawing removes the handle, and a
            // handle that left the page does not always hear its dragend.
            let dragging = null;

            // A move made with the arrows is said, as a drag's is, and the arrow that made
            // it keeps the focus once the list is drawn again.
            const placed = (to, title, arrow) => {
                moved.textContent = t("{section} moved to place {place} of {total}.", { section: title, place: to + 1, total: sections.length });
                if (!arrow) return;
                const card = editor.querySelectorAll(".sf-card")[to];
                const again = card?.querySelector(`[data-move="${arrow}"]`);
                const other = card?.querySelector(`[data-move="${arrow === "up" ? "down" : "up"}"]`);
                (again && !again.disabled ? again : other)?.focus();
            };

            const control = (field, value, onChange) => {
                switch (field.control) {
                    case "Toggle": {
                        const box = el("input", "sf-check");
                        box.type = "checkbox";
                        box.checked = value === true;
                        box.addEventListener("change", () => onChange(box.checked));
                        return box;
                    }
                    case "Number": {
                        const number = el("input", "sf-number");
                        number.type = "number";
                        number.value = value === null || value === undefined ? "" : String(value);
                        number.addEventListener("change", () => onChange(number.value === "" ? null : Number(number.value)));
                        return number;
                    }
                    case "Text": {
                        const text = el("input", "sf-text");
                        text.type = "text";
                        text.value = value ?? "";
                        text.addEventListener("change", () => onChange(text.value.trim() === "" ? null : text.value.trim()));
                        return text;
                    }
                    case "List": {
                        const list = el("textarea", "sf-list");
                        list.rows = 2;
                        list.placeholder = t("One per line");
                        list.value = (value ?? []).join("\n");
                        list.addEventListener("change", () => {
                            const lines = list.value.split("\n").map((line) => line.trim()).filter(Boolean);
                            onChange(lines.length ? lines : null);
                        });
                        return list;
                    }
                    // Thirty seven item kinds is a wall, so the choices stay folded until
                    // they are the question, and the summary says what is picked.
                    case "Choices": {
                        const chosen = new Set(value ?? []);
                        const box = el("details", "sf-people");
                        const head = el("summary", null, chosen.size ? [...chosen].join(", ") : t("Nothing chosen"));
                        const list = el("div", "sf-checks");

                        for (const option of field.options) {
                            const line = el("label", "sf-checkline");
                            const tick = el("input", "sf-check");
                            tick.type = "checkbox";
                            tick.value = option;
                            tick.checked = chosen.has(option);
                            tick.addEventListener("change", () => {
                                if (tick.checked) chosen.add(option); else chosen.delete(option);
                                head.textContent = chosen.size ? [...chosen].join(", ") : t("Nothing chosen");
                                onChange(chosen.size ? [...chosen] : null);
                            });
                            line.append(tick, el("span", null, option));
                            list.appendChild(line);
                        }

                        box.append(head, list);
                        return box;
                    }
                    // A library by name. One that is no longer on the server is kept, and
                    // shown as its id, rather than dropped the next time this is saved.
                    case "Library": {
                        const select = el("select", "sf-select");
                        const none = el("option", null, field.empty);
                        none.value = "";
                        select.appendChild(none);
                        for (const option of field.options) {
                            const node = el("option", null, option.label);
                            node.value = option.value;
                            select.appendChild(node);
                        }
                        if (value && !field.options.some((option) => option.value === value)) {
                            const other = el("option", null, t("Other ({value})", { value }));
                            other.value = value;
                            select.appendChild(other);
                        }
                        select.value = value ?? "";
                        select.addEventListener("change", () => onChange(select.value === "" ? null : select.value));
                        return select;
                    }
                    case "Select": {
                        const select = el("select", "sf-select");
                        const blankOption = el("option", null, t("Nothing chosen"));
                        blankOption.value = "";
                        select.appendChild(blankOption);
                        for (const option of field.options) {
                            const node = el("option", null, option);
                            node.value = option;
                            select.appendChild(node);
                        }
                        select.value = value ?? "";
                        select.addEventListener("change", () => onChange(select.value === "" ? null : select.value));
                        return select;
                    }
                    default:
                        return el("span", "sf-note", t("Written in the Yaml tab"));
                }
            };

            const row = (title, node, description) => {
                const line = el("div", "sf-row");
                const head = el("div", "sf-head");
                if (node.classList.contains("sf-check")) head.appendChild(node);
                head.appendChild(el("span", "sf-name", title));
                if (!node.classList.contains("sf-check") && !node.classList.contains("sf-list") && node.tagName !== "DETAILS") {
                    head.appendChild(node);
                }
                line.appendChild(head);
                if (description) line.appendChild(el("p", "sf-desc", description));
                if (node.classList.contains("sf-list") || node.tagName === "DETAILS") line.appendChild(node);
                return line;
            };

            const card = (section, index) => {
                const { kind, payload } = payloadOf(section);
                const box = el("section", "sf-card sf-card--wide");
                const header = el("header");

                const title = el("input", "sf-text");
                title.type = "text";
                title.value = section.title ?? "";
                title.setAttribute("aria-label", t("Section title"));
                title.addEventListener("change", () => {
                    section.title = title.value;
                    // The arrows name the section they move, so they follow its title.
                    for (const button of [up, down]) button.setAttribute("aria-label", named(button.title));
                    edited();
                });
                header.appendChild(title);

                const pill = el("span", "sf-count", home.summarise(section));
                header.appendChild(pill);

                // Drag by the handle, which is the only thing that drags, so the title and
                // the fields keep selecting text. The arrows stay for the keyboard.
                const grip = el("span", "sf-grip", "⋮⋮");
                grip.title = t("Drag to move");
                grip.draggable = true;
                grip.setAttribute("aria-hidden", "true");
                grip.addEventListener("dragstart", (event) => {
                    dragging = index;
                    // A type of its own rather than text, which a field would take on a drop.
                    // Firefox starts no drag without some data set.
                    event.dataTransfer.setData("application/x-streamyfin-section", String(index));
                    event.dataTransfer.effectAllowed = "move";
                    event.dataTransfer.setDragImage(box, 24, 24);
                    // After the browser has taken its picture of the card, or the picture
                    // that follows the pointer is faded as well.
                    requestAnimationFrame(() => box.classList.add("is-dragging"));
                });
                grip.addEventListener("dragend", () => {
                    dragging = null;
                    box.classList.remove("is-dragging");
                });
                box.addEventListener("dragover", (event) => {
                    if (dragging === null) return;
                    event.preventDefault();
                    box.classList.add("is-drop-target");
                });
                box.addEventListener("dragleave", () => box.classList.remove("is-drop-target"));
                box.addEventListener("drop", (event) => {
                    if (dragging === null) return;
                    event.preventDefault();
                    box.classList.remove("is-drop-target");
                    const from = dragging;
                    dragging = null;
                    if (from === index) return;
                    const moving = sections[from]?.title || t("The section");
                    sections = home.moveTo(sections, from, index);
                    touched();
                    redraw();
                    placed(index, moving);
                });
                header.insertBefore(grip, title);

                const named = (label) => `${label}: ${section.title || t("this section")}`;
                const arrow = (direction, label, by) => {
                    const button = el("button", "sf-btn", direction === "up" ? "↑" : "↓");
                    button.type = "button";
                    button.title = label;
                    button.setAttribute("aria-label", named(label));
                    button.dataset.move = direction;
                    button.disabled = direction === "up" ? index === 0 : index === sections.length - 1;
                    button.addEventListener("click", () => {
                        const moving = section.title || t("The section");
                        sections = home.move(sections, index, by);
                        touched();
                        redraw();
                        placed(index + by, moving, direction);
                    });
                    return button;
                };
                const up = arrow("up", t("Move up"), -1);
                const down = arrow("down", t("Move down"), 1);

                const drop = el("button", "sf-drop", "×");
                drop.type = "button";
                drop.title = t("Remove this section");
                drop.addEventListener("click", async () => {
                    const sure = await shared.confirmed(section.title
                        ? t("Remove “{section}” from the home screen?", { section: section.title })
                        : t("Remove this section from the home screen?"));
                    if (!sure) return;
                    sections = home.remove(sections, index);
                    touched();
                    redraw();
                });

                header.append(up, down, drop);
                box.appendChild(header);

                const body = el("div", "sf-body");

                const orientation = el("select", "sf-select");
                for (const option of home.orientations(schema)) {
                    const node = el("option", null, home.orientationLabel(option));
                    node.value = option;
                    orientation.appendChild(node);
                }
                orientation.value = section.orientation ?? home.DEFAULT_ORIENTATION;
                orientation.addEventListener("change", () => {
                    section.orientation = orientation.value;
                    edited();
                });
                body.appendChild(row(t("Shape of the cards"), orientation, t("The row scrolls sideways either way")));
                // A kind written in YAML that the dashboard does not know has no words to show.
                if (home.KIND_HELP[kind]) body.appendChild(el("p", "sf-desc sf-kind-help", `${home.kindLabel(kind)} · ${home.kindHelp(kind)}`));
                const kindReads = readsFor(kind);
                kindReads.say(true);
                body.appendChild(kindReads.line);

                for (const field of home.fieldsFor(schema, kind, libraries)) {
                    const reads = readsFor(kind, field.key);
                    reads.say(payload[field.key] !== undefined && payload[field.key] !== null);
                    const node = control(field, payload[field.key], (value) => {
                        if (value === null || value === undefined) delete payload[field.key];
                        else payload[field.key] = value;
                        pill.textContent = home.summarise(section);
                        reads.say(value !== null && value !== undefined);
                        edited();
                    });
                    const line = row(field.title, node, field.description);
                    line.appendChild(reads.line);
                    body.appendChild(line);
                }

                box.appendChild(body);
                return box;
            };

            const redraw = () => {
                const grid = el("div", "sf-grid sf-grid--one");
                sections.forEach((section, index) => grid.appendChild(card(section, index)));
                if (!sections.length) {
                    grid.appendChild(el("p", "sf-status", t("No sections yet. The app falls back to its own home screen.")));
                }
                editor.replaceChildren(grid);
                drawPreview();
            };

            for (const kind of home.KINDS) {
                const option = el("option", null, home.kindLabel(kind));
                option.value = kind;
                option.title = home.kindHelp(kind);
                kindPicker.appendChild(option);
            }

            for (const [at, example] of examples.entries()) {
                const option = el("option", null, home.exampleInWords(example).name);
                option.value = String(at);
                examplePicker.appendChild(option);
            }
            examplePicker.closest(".sf-examples").hidden = examples.length === 0;
            const sayExample = () => {
                exampleAbout.textContent = home.exampleInWords(examples[Number(examplePicker.value)]).description;
            };
            sayExample();
            examplePicker.addEventListener("change", sayExample);

            loadExample.addEventListener("click", async () => {
                const example = examples[Number(examplePicker.value)];
                if (!example) return;
                if (sections.length && !await shared.confirmed(sections.length === 1
                    ? t("Replace the section with “{example}”? Nothing is saved until you save.", { example: home.exampleInWords(example).name })
                    : t("Replace the {count} sections with “{example}”? Nothing is saved until you save.",
                        { count: sections.length, example: home.exampleInWords(example).name }))) return;
                sections = home.fromExample(example);
                touched();
                redraw();
            });

            addBtn.addEventListener("click", () => {
                sections = home.add(sections, kindPicker.value);
                touched();
                redraw();
            });

            discardBtn.addEventListener("click", () => {
                sections = structuredClone(baseline);
                settled();
                redraw();
            });

            saveBtn.addEventListener("click", () => {
                // What is sent, since a change made while it is on its way was not. On a
                // refusal, what is on screen is still what the administrator wrote, so it
                // stays for them to correct.
                const layout = structuredClone(sections);
                sending = layout;
                saveBtn.disabled = true;

                shared.saveConfigWith((config) => {
                    const settings = config.settings ?? {};
                    return {
                        ...config,
                        settings: {
                            ...settings,
                            home: { ...(settings.home ?? { locked: false }), value: { sections: layout } },
                        },
                    };
                }, under).finally(() => {
                    sending = null;
                    // Stored, the listener below settled it.
                    if (dirty) touched();
                });
            });

            status.remove();
            dock.hidden = false;
            settled();
            redraw();
            drawn = true;

            // Drawn once and kept, so what the server holds comes here each time the page learns
            // it: from this tab's own save, from another tab's, or read again.
            shared.setOnConfigUpdatedListener("home", (config, raw, cause) => {
                const before = baseline;
                baseline = asDrawn();

                // Compared by what it holds: a field emptied and filled again puts its key last.
                const own = cause === under;
                const stays = own ? !shared.same(sections, sending) : dirty;
                if (stays && !shared.same(sections, baseline)) {
                    // A layout put back while it was on its way is a change to what is stored now.
                    if (own) touched();
                    else if (!shared.same(baseline, before)) under.raise();
                    return;
                }

                const shown = shared.same(sections, baseline);
                if (!shown) sections = structuredClone(baseline);
                settled();
                if (!shown) redraw();
            });
            shared.warmKept();
            loading = false;
        });
    });
}
