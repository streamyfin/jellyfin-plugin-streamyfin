// The Targeting page: what a group, or one user, gets instead of what everyone gets.
// P1.2 to P1.4 built the whole engine, groups with a priority, memberships, per user
// overrides and the resolution between them, and left it with no screen at all.
//
// It draws with the same renderer as the Application tab, in its overrides mode: a level
// lists only the settings it changes, each saying what it falls through to, and the way
// to stop overriding one is to drop it rather than to set it free. P3.3 rendered this
// through json-editor, whose property picker never actually added a setting, so an
// override could be read and changed but never created. That is what this replaces.

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

const url = (path) => window.ApiClient.getUrl(`streamyfin/v1/${path}`);

// What one event row says for its level: its state, and a wait the level stored before,
// kept as it was since the tab offers none. An empty row says nothing.
export const eventSaid = (row) => {
    const enabled = row.querySelector(".sf-event-state").value;
    const wait = row.dataset.keptWait ?? "";
    const one = {};

    if (enabled) one.enabled = enabled === "on";
    if (wait !== "") one.recentEventThreshold = Number(wait);
    return one;
};

// How many events a level turns on or off, as its rows show. A wait it kept has no row of
// its own to show, so it does not count.
export const setCount = (said) => Object.values(said).filter((one) => one?.enabled !== undefined).length;

// What the server said when it refused a save. ApiClient rejects with the response itself,
// whose body is the route's sentence written as a JSON string, so the page used to show its
// fallback for every refusal: a name in use, a value out of bounds. Anything that is not a
// sentence still reads as the fallback.
export const refusal = async (error) => {
    const fallback = error?.message ?? t("Streamyfin could not save that. The server log has the reason.");
    const response = typeof error?.text === "function" ? error : error?.response;
    const body = await response?.text?.().catch(() => null);

    let said = null;
    try { said = JSON.parse(body ?? ""); } catch { /* not a sentence */ }

    return typeof said === "string" && said.trim() ? said.trim() : fallback;
};

const send = (type, path, body) =>
    window.ApiClient.ajax({
        type,
        url: url(path),
        data: body === undefined ? undefined : JSON.stringify(body),
        contentType: "application/json"
    });

// Why the tab did not load, in words an administrator can act on: it used to send them to the
// server's log, which has nothing about a request that was refused or never left (#322). In
// this file, and the same in the Application tab's, since shared.js may be what did not load.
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

// Deleting a group takes everyone's membership of it with it, so it asks first. Older
// dashboards reject a cancelled confirmation rather than resolving false, and a rejection
// here would be reported as a failed delete, so both shapes answer false.
export default function (view) {
    let renderer = null;
    let shared = null;
    let ownChoices = null;
    let form = null;
    let fields = [];
    let users = [];
    let groups = [];
    // The events this server has, and what this level says about them. Kept beside the
    // settings rather than in the form: the settings are served to the app and these are
    // the server's own business, and they are two columns on the level for that reason.
    let events = [];
    let saidBefore = {};
    // What the server saw of the app, account by account. Null when it did not say.
    let devices = null;
    // The level being edited: a group, or one user. Never null once the page has loaded,
    // since a server with no group opens on a new one.
    let level = null;
    let showing = null;

    const el = (id) => view.querySelector(`#${id}`);
    const listen = (id, type, handler) => el(id).addEventListener(type, handler, { signal: showing.signal });

    const setStatus = (text, error = false) => {
        const status = el("sf-status");
        status.textContent = text ?? "";
        status.hidden = !text;
        status.classList.toggle("is-error", error);
        el("sf-level").hidden = Boolean(text);
    };

    const isNewGroup = () => level.kind === "group" && !level.group.id;

    // What this level falls through to. A group falls through to the server, a user to
    // every group they belong to as well, which is the order the server resolves in.
    const inheritedFor = () => {
        const app = shared.getDefaultConfig()?.settings ?? {};
        const server = shared.getConfig()?.settings ?? {};

        if (level.kind === "group") {
            return renderer.inherited(app, server);
        }

        const theirs = renderer.groupsFor(groups, level.userId).map((group) => group.settings ?? {});
        return renderer.inherited(app, server, ...theirs);
    };

    const memberIds = () => [...el("sf-members").querySelectorAll("input:checked")].map((input) => input.value);

    // The devices of the people at this level, counted as the members are ticked.
    const countDevices = () => {
        const seen = shared.devicesOf(devices, level.kind === "user" ? [level.userId] : memberIds());
        shared.drawSeen(el("sf-seen"), seen, level.kind);
        return (field, state) => shared.appReads(field, state, seen);
    };

    // Who at this level does not administer the server. An event that names somebody else
    // is for administrators by default, and handing one to anybody else tells them about
    // other people, so the page says whose names those are before it does it.
    const notAdministrators = () => {
        const named = (id) => users.find((candidate) => candidate.Id === id);

        const here = level.kind === "user"
            ? [named(level.userId)]
            : memberIds().map(named);

        return here.filter((user) => user && !user.Policy?.IsAdministrator).map((user) => user.Name);
    };

    // What this level says about the events, read off the rows. An event left following
    // the level above is left out entirely, which is what saying nothing means.
    const saidNow = () => {
        const said = {};

        for (const row of el("sf-events").children) {
            const one = eventSaid(row);
            if (Object.keys(one).length > 0) said[row.dataset.event] = one;
        }

        return said;
    };

    const changedSaid = () => {
        const now = saidNow();
        const keys = new Set([...Object.keys(now), ...Object.keys(saidBefore)]);
        let changed = 0;

        for (const key of keys) {
            if (JSON.stringify(now[key] ?? null) !== JSON.stringify(saidBefore[key] ?? null)) changed += 1;
        }

        el("sf-events-count").textContent = changed === 0
            ? (setCount(now) ? t("{count} set", { count: setCount(now) }) : t("nothing set"))
            : t("{count} changed", { count: changed });

        return changed;
    };

    const renderEvents = (said) => {
        const host = el("sf-events");
        host.textContent = "";

        for (const one of events) {
            const row = document.createElement("div");
            const text = document.createElement("div");
            const title = document.createElement("div");
            const controls = document.createElement("div");
            const state = document.createElement("select");
            const theirs = said?.[one.key] ?? {};
            // A level's wait is read by nothing: an event waits what the server says. One stored
            // before is kept as it was, so saving something else on this level does not drop it.
            if (theirs.recentEventThreshold !== undefined && theirs.recentEventThreshold !== null) {
                row.dataset.keptWait = String(theirs.recentEventThreshold);
            }

            row.className = "sf-event";
            row.dataset.event = one.key;

            title.className = "sf-event-title";
            title.appendChild(document.createTextNode(t(one.title)));

            if (one.aboutSomebodyElse) {
                const mark = document.createElement("span");
                mark.className = "sf-names";
                mark.textContent = t("names somebody else");
                title.appendChild(mark);
            }

            text.className = "sf-event-text";
            text.appendChild(title);

            if (one.description) {
                const said_ = document.createElement("div");
                said_.className = "sf-desc";
                said_.textContent = t(one.description);
                text.appendChild(said_);
            }

            state.className = "sf-select sf-event-state";
            state.setAttribute("aria-label", t("Who gets {event}", { event: t(one.title) }));
            for (const [value, label] of [["", t("Follows the level above")], ["on", t("Send it to them")], ["off", t("Do not send it")]]) {
                const option = document.createElement("option");
                option.value = value;
                option.textContent = label;
                state.appendChild(option);
            }
            state.value = theirs.enabled === undefined ? "" : (theirs.enabled ? "on" : "off");

            const mark = () => row.classList.toggle("is-set", Boolean(state.value));

            state.addEventListener("change", async () => {
                // Asked once, when it is turned on, and only for the events that carry
                // somebody else's name. Declining puts the row back rather than saving
                // something the administrator did not mean.
                if (state.value === "on" && one.aboutSomebodyElse) {
                    const named = notAdministrators();

                    const question = named.length === 1
                        ? t("\"{event}\" names other people. Send it to {name}, who does not administer this server?",
                            { event: t(one.title), name: named[0] })
                        : t("\"{event}\" names other people. Send it to {count} accounts that do not administer this server?",
                            { event: t(one.title), count: named.length });

                    if (named.length > 0 && !await shared.confirmed(question)) {
                        state.value = theirs.enabled === undefined ? "" : (theirs.enabled ? "on" : "off");
                    }
                }

                mark();
                updateDock();
            }, { signal: showing.signal });

            controls.className = "sf-event-controls";
            controls.append(state);
            row.append(text, controls);
            mark();
            host.appendChild(row);
        }

        changedSaid();
    };

    const renderMembers = (selected) => {
        const host = el("sf-members");
        host.textContent = "";

        for (const user of users) {
            const label = document.createElement("label");
            const input = document.createElement("input");

            label.className = "sf-member";
            input.type = "checkbox";
            input.value = user.Id;
            input.checked = selected.includes(user.Id);
            label.classList.toggle("is-in", input.checked);
            input.addEventListener("change", () => {
                label.classList.toggle("is-in", input.checked);
                countMembers();
                form.setReads(countDevices());
                updateDock();
            }, { signal: showing.signal });

            label.append(input, document.createTextNode(user.Name));
            host.appendChild(label);
        }

        countMembers();
    };

    const countMembers = () => {
        const n = memberIds().length;
        el("sf-members-count").textContent = n === 0
            ? t("No members yet")
            : n === 1 ? t("1 member of {total}", { total: users.length }) : t("{count} members of {total}", { count: n, total: users.length });
    };

    const filterMembers = (text) => {
        const q = text.trim().toLowerCase();
        for (const label of el("sf-members").children) {
            label.hidden = Boolean(q) && !label.textContent.toLowerCase().includes(q);
        }
    };

    const renderScope = () => {
        const host = el("sf-groups");
        host.textContent = "";

        for (const group of groups) {
            const button = document.createElement("button");
            const count = document.createElement("span");

            button.type = "button";
            button.className = "sf-lv";
            button.setAttribute("role", "tab");
            button.dataset.groupId = group.id;
            button.appendChild(document.createTextNode(group.name));

            count.className = "sf-n";
            count.textContent = String(Object.keys(group.settings ?? {}).length);
            button.appendChild(count);

            button.addEventListener("click", () => openGroup(group), { signal: showing.signal });
            host.appendChild(button);
        }

        markCurrent();
    };

    const markCurrent = () => {
        const groupId = level?.kind === "group" ? level.group.id : null;
        for (const button of el("sf-groups").children) {
            button.setAttribute("aria-current", String(button.dataset.groupId === groupId));
        }
        el("sf-user").parentElement.classList.toggle("is-current", level?.kind === "user");
    };

    const renderAdder = () => {
        const picker = el("sf-add");
        const candidates = form.candidates();
        picker.textContent = "";

        for (const candidate of candidates) {
            const option = document.createElement("option");
            option.value = candidate.key;
            option.textContent = `${candidate.title} · ${t(candidate.category)}`;
            picker.appendChild(option);
        }

        picker.disabled = candidates.length === 0;
        el("sf-add-go").disabled = candidates.length === 0;
        el("sf-blank").hidden = form.overridden().length > 0;
        el("sf-overrides-count").textContent = t("{count} of {total}", { count: form.overridden().length, total: fields.length });
    };

    const updateDock = () => {
        const dirty = form.dirtyCount() + changedFields() + changedSaid();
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
        // A new group is always worth saving, even before anything is typed into it.
        dock.hidden = dirty === 0 && invalid === 0 && !isNewGroup();
        el("sf-discard").disabled = dirty === 0;
        el("sf-save").disabled = invalid > 0 || (dirty === 0 && !isNewGroup());
        renderAdder();
    };

    // The group's own fields are outside the form, so the dock counts them itself.
    const changedFields = () => {
        if (level.kind !== "group") return 0;

        const group = level.group;
        const members = memberIds();
        const before = group.userIds ?? [];
        let changed = 0;

        if (el("sf-group-name").value.trim() !== (group.name ?? "")) changed += 1;
        if (Number.parseInt(el("sf-group-priority").value, 10) !== (group.priority ?? 0)) changed += 1;
        if (members.length !== before.length || members.some((id) => !before.includes(id))) changed += 1;

        return changed;
    };

    const wireFindProblem = () =>
        shared.wireFindProblem(el("sf-find-problem"), () => form, showing.signal, (found) => {
            // One card here, so nothing to open: clear what is narrowing the list and
            // put the row on screen.
            el("sf-find").value = "";
            form.search("");
            form.reveal(found.key);
        });

    const draw = (values) => {
        form?.destroy();
        form = renderer.createForm(el("sf-editor"), {
            fields,
            values,
            defaults: inheritedFor(),
            cultures: level.cultures ?? [],
            terse: !shared.showsDescriptions(),
            keys: shared.showsKeys(),
            mode: "overrides",
            // A level overriding an address gets the same refusal the Application tab
            // gets, so it gets the same way to check one. A per group address is the
            // most likely to be internal, which is exactly what a browser cannot reach.
            probe: shared.probeIntegration,
            reads: countDevices(),
        });
        form.onChange(updateDock);
        el("sf-find").value = "";
        updateDock();
    };

    // The events by key, as the page names them.
    const eventLabels = () => Object.fromEntries(events.map((one) => [one.key, one.title]));

    const openGroup = (group) => {
        level = { kind: "group", group, cultures: level?.cultures };
        el("sf-level-title").textContent = group.id ? group.name : t("New group");
        el("sf-own-choices").hidden = true;
        el("sf-group-fields").hidden = false;
        el("sf-level-help").hidden = false;
        el("sf-people").hidden = false;
        el("sf-delete").hidden = !group.id;
        el("sf-delete").textContent = t("Delete this group");
        el("sf-group-name").value = group.name ?? "";
        el("sf-group-priority").value = group.priority ?? 0;
        renderMembers(group.userIds ?? []);
        el("sf-people").open = !group.id;
        el("sf-member-find").value = "";
        filterMembers("");
        saidBefore = group.notifications ?? {};
        renderEvents(saidBefore);
        draw(group.settings ?? {});
        markCurrent();
    };

    const openUser = async (userId) => {
        const stored = await shared.readJson(`streamyfin/v1/users/${userId}/settings`);
        const user = users.find((candidate) => candidate.Id === userId);

        level = { kind: "user", userId, cultures: level?.cultures };
        el("sf-level-title").textContent = user?.Name ?? t("This user");
        el("sf-group-fields").hidden = true;
        el("sf-level-help").hidden = true;
        el("sf-people").hidden = true;
        el("sf-delete").hidden = false;
        el("sf-delete").textContent = t("Clear this user's settings");
        saidBefore = stored?.notifications ?? {};
        // What the person chose for themselves, which an administrator cannot change but needs
        // to see when somebody says a notification never came.
        const line = ownChoices?.describeOwnChoices(stored?.ownChoices, eventLabels()) ?? null;
        el("sf-own-choices").textContent = line ?? "";
        el("sf-own-choices").hidden = !line;
        renderEvents(saidBefore);
        draw(stored?.settings ?? {});
        markCurrent();
    };

    const save = async () => {
        const settings = form.toSettings();
        const notifications = saidNow();

        if (level.kind === "user") {
            await send("PUT", `users/${level.userId}/settings`, { settings, notifications });
            return;
        }

        const name = el("sf-group-name").value.trim();
        if (!name) throw new Error(t("A group needs a name before it can be saved."));

        const priority = Number.parseInt(el("sf-group-priority").value, 10) || 0;
        const userIds = memberIds();

        if (level.group.id) {
            await send("PUT", `groups/${level.group.id}`, { name, priority, settings, notifications });
            await send("PUT", `groups/${level.group.id}/members`, { userIds });
        } else {
            await send("POST", "groups", { name, priority, settings, notifications, userIds });
        }
    };

    const remove = async () => {
        if (level.kind === "user") {
            if (!await shared.confirmed(t("Clear every setting aimed at this user?"))) return false;
            await send("DELETE", `users/${level.userId}/settings`);
            return true;
        }

        if (!await shared.confirmed(t("Delete the group \"{name}\" and everyone's membership of it?", { name: level.group.name }))) return false;
        await send("DELETE", `groups/${level.group.id}`);
        return true;
    };

    // A write is followed by a reload rather than by patching the list in place: the
    // server decides the id of a new group and the order the list comes back in. An
    // action that answers false was declined at its confirmation, so nothing moves.
    const commit = (action) => async () => {
        window.Dashboard?.showLoadingMsg();

        try {
            if (await action() === false) return;

            const was = level.kind === "user" ? level.userId : el("sf-group-name").value.trim();
            groups = await shared.readJson("streamyfin/v1/groups");
            renderScope();

            if (level.kind === "user") {
                await openUser(was);
            } else {
                openGroup(groups.find((group) => group.name === was) ?? groups[0] ?? blankGroup());
            }
        } catch (error) {
            console.error(error);
            window.Dashboard?.alert(await refusal(error));
        } finally {
            window.Dashboard?.hideLoadingMsg();
        }
    };

    const blankGroup = () => ({ name: "", priority: 0, settings: {}, userIds: [] });

    const load = async (loaded) => {
        setStatus(t("Loading the groups…"));
        shared.drawLegend(el("sf-legend"), { kind: "level" });

        const [form_, allGroups, allEvents, cultures, seenDevices] = await Promise.all([
            shared.readKept("streamyfin/v1/settings/form"),
            shared.readJson("streamyfin/v1/groups"),
            shared.readKept("streamyfin/v1/notifications/events"),
            window.ApiClient.getCultures().catch(() => []),
            shared.readDevices(),
        ]);

        // Drawing without the server's own settings would claim every level inherits the
        // app's default, which is what the whole page is about. shared.js logs and
        // swallows a failed fetch, so the page checks rather than guessing.
        if (!shared.getConfig() || !shared.getDefaultConfig()) {
            throw new Error(t("The server configuration did not load"));
        }

        fields = form_;
        groups = allGroups;
        events = allEvents;
        devices = seenDevices;
        users = await window.ApiClient.getUsers();
        level = { cultures };

        const picker = el("sf-user");
        picker.textContent = "";
        for (const user of users) {
            const option = document.createElement("option");
            option.value = user.Id;
            option.textContent = user.Name;
            picker.appendChild(option);
        }

        el("sf-meta").textContent = [
            groups.length === 1 ? t("1 group") : t("{count} groups", { count: groups.length }),
            t("{count} users", { count: users.length }),
        ].join(" · ");
        renderer.applyTheme(el("sf-app"));

        renderScope();
        setStatus(null);
        shared.warmKept();
        openGroup(groups[0] ?? blankGroup());

        listen("sf-new", "click", () => openGroup(blankGroup()));
        listen("sf-user", "change", (event) => openUser(event.target.value).catch((error) => console.error(error)));
        listen("sf-add-go", "click", () => {
            const key = el("sf-add").value;
            if (key) form.set(key, "suggested");
        });
        listen("sf-find", "input", (event) => form.search(event.target.value));
        shared.wireDisplaySwitches(view, showing.signal, ({ descriptions, keys }) => {
            form?.setTerse(!descriptions);
            form?.setKeys(keys);
        });
        wireFindProblem();
        listen("sf-member-find", "input", (event) => filterMembers(event.target.value));
        listen("sf-save", "click", commit(save));
        listen("sf-delete", "click", commit(remove));
        listen("sf-discard", "click", () => {
            form.reset();
            renderEvents(saidBefore);
            if (level.kind === "group") {
                el("sf-group-name").value = level.group.name ?? "";
                el("sf-group-priority").value = level.group.priority ?? 0;
                renderMembers(level.group.userIds ?? []);
                form.setReads(countDevices());
            }
            updateDock();
        });
    };

    view.addEventListener("viewshow", () => {
        showing?.abort();
        // This showing's own controller. `showing` is replaced by the next one, so a run
        // that is still awaiting its imports has to ask the controller it started with
        // whether it was abandoned, not whichever one is current by then.
        const mine = new AbortController();
        showing = mine;

        const failed = (error) => {
            console.error(error);
            setStatus(t("The targeting screen could not be loaded: {reason}", { reason: whyNotLoaded(error) }), true);
        };

        import(window.ApiClient.getUrl("web/configurationpage?name=shared.js")).then(async (loaded) => {
            renderer = await import(window.ApiClient.getUrl("web/configurationpage?name=settings-form.js"));
            ownChoices = await import(window.ApiClient.getUrl("web/configurationpage?name=own-choices.js"));

            if (mine.signal.aborted) return;

            shared = loaded;
            await shared.followLanguage?.();
            shared.setPage("Targeting");
            shared.translateView?.(view);

            try {
                await load(loaded);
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
    });
}
