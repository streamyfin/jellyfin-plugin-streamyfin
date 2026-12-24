// The dashboard keeps the views it has already shown, so more than one page can carry
// an element with the same id. Everything here is looked up inside this view.
let page = null;

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

// The three workers the bundle asks for, by the label it asks with. Each one is a page
// resource the plugin already serves.
const WORKERS = {
    editorWorkerService: "editor.worker.js",
    json: "json.worker.js",
    yaml: "yaml.worker.js",
};

// Where the value of a parentId or id key stands on a line, from its first character to its
// last, when the cursor is in it; null when it is not. The line is read key by key from its
// start, since a name may hold a colon, a comma, a hash or a whole key of its own.
const idValueAt = (line, cursor) => {
    let at = 0;
    const read = (pattern) => {
        const sticky = new RegExp(pattern, "iy");
        sticky.lastIndex = at;
        const found = sticky.exec(line);
        if (found) at = sticky.lastIndex;
        return found;
    };

    read(/\s*(?:-\s+)*/);
    let inBraces = false;
    for (;;) {
        if (read(/\s*[{[][\s{[]*/)) inBraces = true;
        const key = read(/\s*([\w-]+)\s*:/)?.[1];
        const colon = at;
        read(/\s*/);
        if (key && /[{[]/.test(line[at] ?? "")) continue;
        // An entry of a list, between brackets, has no key.
        if (!key && !inBraces) return null;

        const quote = read(/["']/)?.[0];
        let start = at;
        let end;
        if (quote) {
            // YAML doubles a single quote, and escapes a double one.
            read(quote === "'" ? /(?:''|[^'])*/ : /(?:\\.|[^"\\])*/);
            end = at;
            read(/["']/);
        } else {
            // A # opens a comment after a space. A comma, a brace or a bracket ends a value between
            // braces, and at the end of a line it is taken for that of braces opened above.
            if (line[at] !== "#") read(inBraces ? /(?:(?!\s#)[^,{}[\]])*\s?/ : /(?:(?!\s#).)*\s?/);
            const value = line.slice(start, at).replace(inBraces ? /\s+$/ : /(?:\s+[}\]]+)?,?\s*$/, "");
            // The space after a value may be the middle of a name being typed.
            end = Math.max(start + value.length, Math.min(cursor, at));
            if (cursor >= colon) start = Math.min(start, cursor);
        }
        if (/^(?:parentId|id)$/i.test(key) && cursor >= start && cursor <= end) return { start, end };
        if (!inBraces || !read(/(?:\s*[}\]])*\s*,/)) return null;
    }
};

const yamlEditor = () => page.querySelector('#yaml-editor');
const exampleBtn = () => page.querySelector('#example-btn');
const saveBtn = () => page.querySelector('#save-btn');

// The text in the editor, that of what the server holds as the editor gives it back, and the one
// being saved while it is on its way: Save is held until the answer.
let shownText;
let drawnText;
let sending;
// The editor on screen, which another showing of the tab may have opened since the save.
let editor;
// Raised when the configuration changed under a text being edited here, see shared.js.
let under = null;

// The editor is one field, so the dock says whether it differs from what the server holds rather
// than counting rows the way the settings form does.
const refreshDock = (text = shownText) => {
    shownText = text;
    const edited = text !== drawnText;
    if (!edited) under.taken();
    page.querySelector('#sf-dot').hidden = !edited;
    page.querySelector('#sf-dock-summary').textContent = edited ? t('Edited, not saved') : t('Nothing to save');
    saveBtn().disabled = !edited || sending !== undefined;
};

// Read only until the server answers: a stored document comes back as what the server holds, and
// would replace anything typed meanwhile, or be undone by it in an editor opened since.
const send = (text) => {
    sending = text;
    editor?.updateOptions({ readOnly: sending !== undefined });
};

export default function (view, params) {

    // init code here
    view.addEventListener('viewshow', (e) => {
        import(window.ApiClient.getUrl("web/configurationpage?name=shared.js")).then(async (shared) => {
            await shared.followLanguage?.();
            shared.setPage("Yaml");
            shared.translateView?.(view);
            page = view;
            under ??= shared.flag();
            return shared;
        }).then(async (shared) => {
            // The dashboard's theme is a user choice and its stylesheet only sets a
            // background, so the page reads that rather than guessing. Done before monaco
            // loads, since the editor asks the page which theme it is in.
            const renderer = await import(window.ApiClient.getUrl("web/configurationpage?name=settings-form.js"));
            renderer.applyTheme(view.querySelector("#sf-app"), (theme) => {
                if (globalThis.monaco) monaco.editor.setTheme(theme === "light" ? "vs" : "vs-dark");
            });

            // Import monaco after shared resources and wait until its done before continuing
            if (!window.monaco) {
                Dashboard.showLoadingMsg();
                await import(window.ApiClient.getUrl('web/configurationpage?name=monaco-editor.bundle.js'))
            }

            // Monaco builds its worker URLs from the path its own bundle thinks it was
            // served from, and in a dashboard that is not where they are: on a Jellyfin
            // 10.11 they came out under http://www.gstatic.com/eureka/clank/152/, the
            // Chromecast sender the web client loads, and on a 13 under another plugin's
            // page. The worker 404s, Monaco falls back to running the language service on
            // the main thread, and the editor validates and completes less than it looks
            // like it does. Said after the import, because the bundle assigns this itself
            // on the way in and would overwrite anything set before it.
            globalThis.MonacoEnvironment = {
                ...(globalThis.MonacoEnvironment ?? {}),
                getWorkerUrl: (moduleId, label) => window.ApiClient.getUrl(
                    `web/configurationpage?name=${WORKERS[label] ?? WORKERS.editorWorkerService}`),
            };

            const Page = {
                editor: null,
                yaml: null,
                parentIdProvider: null,
                parentIdSuggestions: null,
                // Fetch libraries and collections from Jellyfin and map to Monaco suggestions
                loadParentIdSuggestions: async function () {
                    try {
                        const userId = await window.ApiClient.getCurrentUserId?.() ?? null;

                        // Build URLs using ApiClient to preserve base path and auth
                        // Prefer user views over raw media folders for broader compatibility
                        const libsUrl = userId
                            ? window.ApiClient.getUrl(`Users/${userId}/Views`)
                            : window.ApiClient.getUrl('Library/MediaFolders');
                        const collectionsUrl = userId
                            ? window.ApiClient.getUrl(`Users/${userId}/Items`, {
                                IncludeItemTypes: 'BoxSet',
                                Recursive: true,
                                SortBy: 'SortName',
                                SortOrder: 'Ascending'
                              })
                            : null;

                        // Fetch in parallel using ApiClient.ajax to include auth. It gives the raw
                        // response, with no Items, unless the request says it wants JSON. One that
                        // fails leaves the other's answer to be offered.
                        const [libsRes, colRes] = await Promise.all([libsUrl, collectionsUrl].map((url) => url
                            && window.ApiClient.ajax({ type: 'GET', url, dataType: 'json' }).catch((e) => {
                                console.warn('Failed to load parentId suggestions', e);
                                return null;
                            })));

                        const libsJson = libsRes ? libsRes : { Items: [] };
                        const colsJson = colRes ? colRes : { Items: [] };

                        // Normalize arrays (Jellyfin usually returns { Items: [...] })
                        const libraries = Array.isArray(libsJson?.Items) ? libsJson.Items : (Array.isArray(libsJson) ? libsJson : []);
                        const collections = Array.isArray(colsJson?.Items) ? colsJson.Items : (Array.isArray(colsJson) ? colsJson : []);

                        const libSuggestions = libraries
                            .filter(i => i?.Id && i?.Name)
                            .map(i => ({
                                label: { label: i.Name, description: t('Library') },
                                filterText: `${i.Name} ${i.Id}`,
                                kind: monaco.languages.CompletionItemKind.Value,
                                insertText: i.Id,
                                documentation: i.Path ? t('Path: {path}', { path: i.Path }) : undefined
                            }));

                        const colSuggestions = collections
                            .filter(i => i?.Id && i?.Name)
                            .map(i => ({
                                label: { label: i.Name, description: t('Collection, for an items section only') },
                                filterText: `${i.Name} ${i.Id}`,
                                kind: monaco.languages.CompletionItemKind.Value,
                                insertText: i.Id,
                                documentation: i.Overview || undefined
                            }));

                        Page.parentIdSuggestions = [...libSuggestions, ...colSuggestions];
                    } catch (e) {
                        console.warn('Failed to load parentId suggestions', e);
                        Page.parentIdSuggestions = [];
                    }
                },
                // Register a YAML completion provider that triggers when value for key 'parentId' is being edited
                registerParentIdProvider: function () {
                    if (Page.parentIdProvider) return; // avoid duplicates

                    Page.parentIdProvider = monaco.languages.registerCompletionItemProvider('yaml', {
                        triggerCharacters: [':', ' ', '-', '\n', '"', "'"],
                        provideCompletionItems: async (model, position) => {
                            try {
                                const line = model.getLineContent(position.lineNumber);
                                const value = idValueAt(line, position.column - 1);
                                if (!value) {
                                    return { suggestions: [] };
                                }

                                if (!Array.isArray(Page.parentIdSuggestions)) {
                                    await Page.loadParentIdSuggestions();
                                }

                                // Replace the whole value, what follows the cursor included. Monaco
                                // columns are 1-based.
                                const range = new monaco.Range(
                                    position.lineNumber,
                                    value.start + 1,
                                    position.lineNumber,
                                    value.end + 1
                                );

                                // Typing the colon opens the list, and YAML wants a space after it, as
                                // it does before a comment.
                                const lead = line[value.start - 1] === ':' ? ' ' : '';
                                const trail = line[value.end] === '#' ? ' ' : '';
                                const suggestions = Page.parentIdSuggestions.map(s => ({ ...s, insertText: lead + s.insertText + trail, range }));
                                return { suggestions };
                            } catch (err) {
                                console.warn('parentId provider error', err);
                                return { suggestions: [] };
                            }
                        }
                    });
                },
                saveConfig: function (e) {
                    e.preventDefault();
                    send(Page.editor.getModel().getValue());
                    refreshDock(sending);
                    shared.saveYamlConfig(sending, under).finally(() => {
                        send(undefined);
                        refreshDock();
                    })
                },
                loadConfig: function (config) {
                    Dashboard.hideLoadingMsg();
                    const yamlModelUri = monaco.Uri.parse('streamyfin.yaml');

                    Page.editor = monaco.editor.create(yamlEditor(), {
                        automaticLayout: true,
                        language: 'yaml',
                        readOnly: sending !== undefined,
                        suggest: {
                            showWords: false
                        },
                        model: monaco.editor.createModel(shared.tools.jsYaml.dump(config), 'yaml', yamlModelUri),
                    });

                    editor = Page.editor;
                    drawnText = Page.editor.getModel().getValue();
                    refreshDock(drawnText);

                    Page.editor.onDidChangeModelContent(function (e) {
                        refreshDock(Page.editor.getModel().getValue());

                        if (e.eol === '\n' && e.changes[0].text.endsWith(" ")) {
                            // need timeout so it triggers after auto formatting
                            setTimeout(() => {
                                Page.editor.trigger('', 'editor.action.triggerSuggest', {});
                            }, "100");
                        }
                    });

                },
                resetConfig: function () {
                    const example = shared.getDefaultConfig();
                    Page.editor.getModel().setValue(shared.tools.jsYaml.dump(example));
                },
                init: function () {
                    console.log("init");

                    // Yaml Editor. The dashboard's theme is a user choice, so the editor
                    // follows the page rather than staying dark on a light dashboard.
                    const theme = page.querySelector("#sf-app")?.dataset.sfTheme ?? "dark";
                    monaco.editor.setTheme(theme === "light" ? 'vs' : 'vs-dark');
                    
                    
                    Page.yaml = monacoYaml.configureMonacoYaml(monaco, {
                        enableSchemaRequest: true,
                        hover: true,
                        completion: true,
                        validate: true,
                        format: true,
                        titleHidden: true,
                        schemas: [
                            {
                                uri: shared.SCHEMA_URL,
                                fileMatch: ["**/*"]
                            },
                        ],
                    });

                    // In place of the ones of an earlier showing, whose editor is gone.
                    saveBtn().onclick = Page.saveConfig;
                    exampleBtn().onclick = Page.resetConfig;

                    // Register dynamic intellisense for parentId values
                    Page.registerParentIdProvider();

                    if (shared.getConfig() && Page.editor == null) {
                        Page.loadConfig(shared.getConfig());
                    }

                    shared.setOnConfigUpdatedListener('yaml-editor', (config, raw, cause) => {
                        // only set if editor isn't instantiated 
                        if (Page.editor == null) {
                            console.log("loading")
                            Page.loadConfig(config)
                            return;
                        }

                        const model = Page.editor.getModel();
                        const before = drawnText;
                        const text = model.getValue();
                        const own = cause === under;
                        drawnText = shared.tools.jsYaml.dump(config);

                        // A text edited here stays, whatever the configuration became: only the
                        // one that was just stored gives way to what the server made of it.
                        if (text !== before && !(own && text === sending)) {
                            if (!own && drawnText !== before && drawnText !== text) under.raise();
                        } else if (text !== drawnText) {
                            model.setValue(drawnText);
                            drawnText = model.getValue();
                        }
                        refreshDock(model.getValue());
                    })
                }
            };

            if (!Page.editor && monaco?.editor?.getModels?.()?.length === 0) {
                Page.init();
            } else {
                console.log("Monaco editor model already exists")
            }

            view.addEventListener('viewhide', function (e) {
                console.log("Hiding")
                Page?.editor?.dispose()
                Page?.yaml?.dispose()
                Page?.parentIdProvider?.dispose?.()
                Page.editor = undefined;
                editor = undefined;
                Page.yaml = undefined;
                Page.parentIdProvider = undefined;
                monaco?.editor?.getModels?.()?.forEach(model => model.dispose())
                monaco?.editor?.getEditors?.()?.forEach(editor => editor.dispose());
            });
        })
    });
}