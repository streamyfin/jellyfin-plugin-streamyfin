// The dashboard keeps the views it has already shown, so more than one page can carry
// an element with the same id. Everything here is looked up inside this view.
let page = null;

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

// A text written here and translated where it is shown, since one of two is picked first.
const later = (text) => text;

const homePage = () => page.querySelector('#home-page');
const saveBtn = () => page.querySelector('#save-other-btn');
const backupBtn = () => page.querySelector('#backup-btn');
const restoreBtn = () => page.querySelector('#restore-btn');
const restoreFile = () => page.querySelector('#restore-file');
const said = () => page.querySelector('#backup-said');

// The start page the server holds, the one chosen here and not saved yet, and the one being saved
// while it is on its way: Save is held until the answer, since a second click sent the same one
// again. Kept here rather than in what the tabs share, where any other tab's save sent it too.
let base;
let chosen;
let sending;
// Raised when it was changed elsewhere under the one chosen here, see shared.js.
let under = null;

const draw = () => {
    // Chosen again as the server holds it, it is no change; until the answer, what the server
    // will hold is not known.
    if (sending === undefined && chosen === base) chosen = undefined;
    const dirty = chosen !== undefined;
    if (!dirty) under.taken();

    homePage().value = chosen ?? base ?? '';
    page.querySelector('#sf-dot').hidden = !dirty;
    // The dock only has one thing to save here, so it says so rather than counting.
    page.querySelector('#sf-dock-summary').textContent = dirty ? t('Start page changed') : t('Nothing to save');
    saveBtn().disabled = !dirty || sending !== undefined;
};

// Says it and colours it in one call, so a caller cannot set one without the other.
const say = (text, tone) => {
    said().textContent = text;
    said().classList.toggle('sf-said--ok', tone === 'ok');
    said().classList.toggle('sf-said--no', tone === 'no');
};

// The name says which server and when, since a folder of backups with the same name is
// a folder of files nobody can tell apart.
const fileName = () => {
    const server = (window.ApiClient.serverInfo?.()?.Name ?? 'jellyfin').replace(/[^a-z0-9]+/gi, '-').toLowerCase();
    return `streamyfin-${server}-${new Date().toISOString().slice(0, 10)}.json`;
};

const download = (text, name) => {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([text], { type: 'application/json' }));
    link.download = name;
    // In the document and revoked on a later turn: a detached anchor and a URL revoked
    // on the same tick have both produced a cancelled save.
    link.hidden = true;
    document.body.appendChild(link);
    link.click();
    setTimeout(() => {
        URL.revokeObjectURL(link.href);
        link.remove();
    }, 0);
};

// One sentence rather than a count of four things: what an administrator wants to know
// is whether the server they backed up is the server they have now.
export const restored = (report) => {
    const parts = [];
    const some = (count, one, more) => {
        if (count) parts.push(t(count === 1 ? one : more, { count }));
    };
    if (report.configuration) parts.push(t('the configuration'));
    some(report.groups, later('1 group'), later('{count} groups'));
    some(report.users, later('1 user'), later('{count} users'));
    some(report.preferences, later('the notification choices of 1 person'), later('the notification choices of {count} people'));
    some(report.awaited, later('the 1 title people wait for'), later('the {count} titles people wait for'));

    const sentence = parts.length ? t('Restored {parts}.', { parts: parts.join(', ') }) : t('That file had nothing in it.');
    const missing = [];

    if (report.unknownMembers) {
        missing.push(report.unknownMembers === 1 ? t('1 group member') : t('{count} group members', { count: report.unknownMembers }));
    }

    if (report.unknownUsers) {
        missing.push(report.unknownUsers === 1 ? t('1 user it targets') : t('{count} users it targets', { count: report.unknownUsers }));
    }

    return missing.length
        ? `${sentence} ${t('{missing} are not on this server, and were left out.', {
            missing: missing.length === 2 ? t('{first} and {second}', { first: missing[0], second: missing[1] }) : missing[0],
        })}`
        : sentence;
};

export default function (view, params) {

    // init code here
    view.addEventListener('viewshow', (e) => {
        import(window.ApiClient.getUrl("web/configurationpage?name=shared.js")).then(async (shared) => {
            await shared.followLanguage?.();
            shared.setPage("Other");
            shared.translateView?.(view);

            page = view;

            // The dashboard's theme is a user choice and its stylesheet only sets a
            // background, so the page reads that rather than guessing.
            const renderer = await import(window.ApiClient.getUrl("web/configurationpage?name=settings-form.js"));
            renderer.applyTheme(view.querySelector("#sf-app"));

            homePage().replaceChildren(...shared.StreamyfinTabs().map((tab) => new Option(tab.name, tab.resource)));

            under ??= shared.flag();
            // A configuration the Yaml tab stored can have no section for this tab.
            base = shared.getConfig()?.other?.homePage;
            draw();

            shared.setOnConfigUpdatedListener('other', (config, raw, cause) => {
                const before = base;
                base = config?.other?.homePage;
                if (cause === under) {
                    if (chosen === sending) chosen = undefined;
                } else if (chosen !== undefined && base !== before && base !== chosen) {
                    under.raise();
                }
                draw();
            })

            shared.keyedEventListener(homePage(), 'change', function () {
                chosen = homePage().value;
                draw();
            })

            shared.keyedEventListener(saveBtn(), 'click', function (e) {
                e.preventDefault();
                const homePage = chosen;
                sending = homePage;
                draw();
                shared.saveConfigWith((config) => ({ ...config, other: { ...(config.other ?? {}), homePage } }), under).finally(() => {
                    sending = undefined;
                    draw();
                })
            })

            shared.keyedEventListener(backupBtn(), 'click', async function (e) {
                e.preventDefault();
                say(t('Collecting…'));
                try {
                    const backup = await window.ApiClient.ajax({
                        type: 'GET',
                        url: window.ApiClient.getUrl('streamyfin/v1/backup'),
                        contentType: 'application/json',
                    }).then((response) => response.text());

                    try {
                        download(backup, fileName());
                        say(t('Downloaded.'), 'ok');
                    } catch (error) {
                        // The server answered. Saying it did not would send an
                        // administrator to the wrong place.
                        console.error(error);
                        say(t('The backup could not be saved by this browser.'), 'no');
                    }
                } catch (error) {
                    console.error(error);
                    say(t('The server could not be asked for a backup.'), 'no');
                }
            })

            shared.keyedEventListener(restoreBtn(), 'click', async function (e) {
                e.preventDefault();

                // The one action here that cannot be undone: it replaces the
                // configuration and drops every group and every per user override.
                const sure = await shared.confirmed(t(
                    'Restoring replaces the configuration and every group and per user setting on this server. '
                    + 'What is there now is not kept. Continue?'));
                if (!sure) return;

                restoreFile().value = '';
                restoreFile().click();
            })

            shared.keyedEventListener(restoreFile(), 'change', async function () {
                const file = restoreFile().files?.[0];
                if (!file) return;

                say(t('Restoring…'));
                try {
                    const report = await window.ApiClient.ajax({
                        type: 'POST',
                        url: window.ApiClient.getUrl('streamyfin/v1/backup'),
                        contentType: 'application/json',
                        data: await file.text(),
                    }).then((response) => response.json());

                    // Read before the page is reloaded, since the tabs hold what they
                    // read at load and a reload on the same turn paints nothing.
                    say(`${restored(report)} ${t('Reload the page to see it.')}`, 'ok');
                } catch (rejected) {
                    console.error(rejected);
                    const response = typeof rejected?.text === 'function' ? rejected : rejected?.response;
                    const body = await response?.text?.().catch(() => null);
                    let problem = null;
                    try { problem = JSON.parse(body ?? '').problem; } catch { /* not ours */ }
                    say(problem ?? t('That file could not be restored.'), 'no');
                }
            })
        })
    });
}