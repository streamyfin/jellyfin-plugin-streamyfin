// What the tests of the trial share: a stand-in for the `tools` the script touches the world by.
// No Docker, no network and no waiting: commands and requests are answered from tables and kept,
// and sleeping only moves a clock.

import { createHash } from "node:crypto";
import { mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";

const folders = [];

/** A new empty folder, gone after `clean`. */
export const folder = (name = "trial-") => {
    const made = mkdtempSync(join(tmpdir(), name));
    folders.push(made);
    return made;
};

/** What a job downloads: the unpacked build, here one empty assembly. */
export const build = () => {
    const made = folder("build-");
    writeFileSync(join(made, "Jellyfin.Plugin.Streamyfin.dll"), "");
    return made;
};

export const sha256 = (text) => createHash("sha256").update(text).digest("hex");
export const md5 = (text) => createHash("md5").update(text).digest("hex");

export const clean = () => {
    for (const one of folders.splice(0)) rmSync(one, { recursive: true, force: true });
};

const ABI = { jf11: "10.11.9.0", jf12: "12.0.0.0" };
const token = (headers) => /Token="([^"]*)"/.exec(headers.Authorization ?? "")?.[1] ?? null;

// The longest entry a command line starts with.
const answerTo = (table, line) => Object.keys(table)
    .filter((start) => line.startsWith(start))
    .sort((one, other) => other.length - one.length)[0];

// The entry whose open parts, written {like this}, a request fits.
const shaped = (table, request) => Object.keys(table)
    .find((key) => key.includes("{") && new RegExp(`^${key.replace(/\{\w+\}/g, "[^/]+")}$`).test(request));

/**
 * answers: "METHOD /path" to [status, json], or to a function of { who, body, path } that gives one.
 * A path can leave a part open, as {id}. A path with no answer refuses the connection. A string is sent as it is, anything else as JSON.
 * ports: what `docker port` prints, one for each start.
 * files: what `docker cp` finds in the server, by path; any other path under /config is not there.
 * outputs: the start of a command line to { code, stdout, stderr }, or to a function of its arguments.
 */
export const bench = ({ answers = {}, ports = ["127.0.0.1:49201"], outputs = {}, files } = {}) => {
    let clock = 0;
    let made = 0;
    let starts = 0;

    const usual = {
        "docker volume create": () => ({ stdout: `volume-${++made}\n` }),
        "docker create": () => ({ stdout: `container-${++made}\n` }),
        "docker start": () => {
            starts++;
            return {};
        },
        "docker cp": ([, from, to]) => {
            const path = from.split(":")[1];
            if (files === undefined || path === undefined) return {};
            const held = typeof files === "function" ? files(path) : files[path];
            if (held === undefined) return { code: 1, stderr: `Could not find the file ${path}` };
            writeFileSync(to, held);
            return {};
        },
        "docker port": () => ({ stdout: `${ports[Math.min(starts, ports.length) - 1]}\n` }),
        "docker logs": { stdout: "[21:14:03] [INF] [1] Emby.Server.Implementations.Plugins.PluginManager: Loaded plugin: Streamyfin 0.71.0.0\n" },
        "docker version": { stdout: "28.0.4\n" },
        "dotnet msbuild": (args) => {
            const target = args.find((arg) => arg.startsWith("-p:JellyfinTarget=")).split("=")[1];
            return { stdout: `${args.includes("-getProperty:JellyfinAbi") ? ABI[target] : "0.71.0.0"}\n` };
        },
    };

    const tools = {
        ran: [],
        asked: [],
        said: [],
        hidden: [],
        summarised: [],
        async run(command, args) {
            tools.ran.push([command, ...args]);
            const line = [command, ...args].join(" ");
            const table = answerTo(outputs, line) === undefined ? usual : outputs;
            const answer = table[answerTo(table, line)];
            return { code: 0, stdout: "", stderr: "", ...(typeof answer === "function" ? answer(args) : answer) };
        },
        async fetch(url, { method = "GET", headers = {}, body } = {}) {
            const { pathname, search } = new URL(url);
            const asked = {
                method,
                path: pathname + search,
                who: token(headers),
                body: body === undefined ? undefined : JSON.parse(body),
                headers,
            };
            tools.asked.push(asked);
            const answer = answers[`${method} ${pathname}${search}`] ?? answers[`${method} ${pathname}`] ?? answers[shaped(answers, `${method} ${pathname}`)];
            if (answer === undefined) throw new TypeError(`connection refused: ${method} ${pathname}`);
            const [status, json] = typeof answer === "function" ? await answer(asked) : answer;
            const text = json === undefined ? "" : typeof json === "string" ? json : JSON.stringify(json);
            return {
                ok: status >= 200 && status < 300,
                status,
                text: async () => text,
                arrayBuffer: async () => new TextEncoder().encode(text).buffer,
            };
        },
        async sleep(ms) {
            clock += ms;
        },
        now: () => clock,
        temp: () => folder(),
        secret: () => `secret-${++made}`,
        say: (line) => {
            tools.said.push(line);
        },
        summary: (markdown) => {
            tools.summarised.push(markdown);
        },
        hide: (value) => {
            tools.hidden.push(value);
        },
    };
    return tools;
};

/** A log with one of each: the plugin's own entries, Jellyfin's, and an error that names it only in its trace. */
export const SAMPLE = [
    "Jellyfin starting, a line with no date",
    "[21:14:03] [INF] [1] Emby.Server.Implementations.Plugins.PluginManager: Loaded plugin: Streamyfin 0.71.0.0",
    "[21:14:04] [WRN] [12] Microsoft.AspNetCore.DataProtection.KeyManagement.XmlKeyManager: No XML encryptor configured.",
    "[21:14:05] [ERR] [9] Jellyfin.Api.Middleware.ExceptionMiddleware: Error processing request. URL GET /Users/Me.",
    "System.MissingMethodException: Method not found: 'Void X()'.",
    "   at Jellyfin.Plugin.Streamyfin.Compat.Dtos.Of(IDtoService dtoService)",
    "[21:14:06] [ERR] [9] Emby.Server.Implementations.Updates.InstallationManager: An error occurred while accessing the plugin manifest: https://repo.jellyfin.org/files/plugin/manifest.json",
    "[21:14:07] [WRN] [9] Jellyfin.Plugin.Streamyfin.Api.StreamyfinController: Refused a device registration for 1f that carries no push token",
].join("\n");

const TABLE = JSON.parse(readFileSync(resolve(import.meta.dir, "../../scripts/trial/routes.json"), "utf8"));
const CALLER = { "null": "anonymous", "admin-token": "admin", "alex-token": "user", "kid-token": "limited", "dana-token": "disabled", "key-token": "key" };

// The plugin as the table says it answers. The one group there is, the first made under its name,
// is what tells the second try at that name apart.
const plugin = () => {
    let made = false;
    const answers = {};
    for (const { route } of TABLE) {
        const rows = TABLE.filter((row) => row.route === route);
        answers[`${route.replace(" ", " /streamyfin/")}`] = ({ who, body }) => {
            if (route === "POST v1/groups" && body.name === "trial fixture" && !made) {
                made = true;
                return [200, { id: "group-id", name: body.name }];
            }
            const refused = body?.name === "trial fixture" || body?.token?.length > 1000;
            const row = rows.find((one) => rows.length === 1 || (one.case !== undefined) === refused);
            return [row.expect[CALLER[who]], route.endsWith("config/yaml") ? { value: "settings: {}\n" } : {}];
        };
    }
    return { answers, fresh: () => { made = false; } };
};

/** The answers of a fresh server that is well, with the plugin active. */
export const jellyfin = (overrides = {}, answered = plugin()) => ({
    "GET /System/Info/Public": [200, { Version: "12.4.0" }],
    "GET /Startup/Configuration": [200, {}],
    "POST /Startup/Configuration": [204],
    "POST /Startup/User": [204],
    "POST /Startup/RemoteAccess": [204],
    // The first thing asked of a new server, which has nothing of the one before.
    "GET /Startup/User": () => {
        answered.fresh();
        return [200, { Name: "root" }];
    },
    "POST /Startup/Complete": [204],
    "POST /Users/AuthenticateByName": ({ body }) => [200, { AccessToken: `${body.Username}-token`, User: { Id: `${body.Username}-id` } }],
    "GET /Plugins": [200, [{ Name: "Streamyfin", Version: "0.71.0.0", Status: "Active" }]],
    "POST /Library/VirtualFolders": [204],
    "POST /Library/Refresh": [204],
    "GET /Library/VirtualFolders": [200, ["Movies", "Private", "Shows", "Music"].map((Name) => ({ Name, ItemId: `${Name.toLowerCase()}-id` }))],
    "POST /Users/New": ({ body }) => [200, { Id: `${body.Name}-id` }],
    "GET /Users/{id}": [200, { Policy: { EnableAllFolders: true, EnabledFolders: [], IsDisabled: false } }],
    "POST /Users/{id}/Policy": [204],
    "POST /Auth/Keys": [204],
    "GET /Auth/Keys": [200, { Items: [{ AppName: "other", AccessToken: "other-token" }, { AppName: "trial", AccessToken: "key-token" }] }],
    ...answered.answers,
    ...overrides,
});

/** What the trial is served once it has written: the four settings it touched, and nothing of the forty others. */
export const SEEN = {
    resolved: {
        admin: { forwardSkipTime: { value: 45, locked: true } },
        user: { forwardSkipTime: { value: 45, locked: true }, rewindSkipTime: { value: 20, locked: false } },
        limited: { forwardSkipTime: { value: 45, locked: true }, rewindSkipTime: { value: 25, locked: false } },
    },
    group: { name: "trial data", priority: 5, rewindSkipTime: { value: 20 }, userIds: ["U"] },
    override: { rewindSkipTime: { value: 25 } },
    choices: { itemAdded: false, pausedUntil: "2026-12-24T10:00:00Z" },
    awaited: [{ mediaType: "movie", tmdbId: 603, title: "The Matrix", year: 1999 }],
};

/** A server that takes every write, by the routes of today and by those 0.68.1.0 had. */
export const storing = (overrides = {}) => ({
    "POST /streamyfin/config/yaml": [200, { Error: false }],
    "POST /streamyfin/device": [200, {}],
    "POST /streamyfin/v1/config/yaml": [200, { error: false, message: "" }],
    "POST /streamyfin/v1/groups": [200, { id: "G" }],
    "PUT /streamyfin/v1/users/{userId}/settings": [204],
    "POST /streamyfin/v1/devices": [200, {}],
    "PUT /streamyfin/v1/notifications/mine": [200, {}],
    "POST /streamyfin/v1/notifications/mine/pause": [200, {}],
    "POST /streamyfin/v1/notifications/mine/awaited": [200, []],
    ...overrides,
});

// rewindSkipTime is among them for the administrator, to whom nothing gave a value of it.
const others = {
    ...Object.fromEntries(Array.from({ length: 40 }, (_, i) => [`other${i}`, { value: i, locked: false }])),
    rewindSkipTime: { value: 10, locked: false },
};
const NAMED = { ta: "admin", tu: "user", tl: "limited", "admin-token": "admin", "alex-token": "user", "kid-token": "limited" };

/** A server that answers the five reads with `seen`, among everything else it holds. `wrapped` puts the settings under `settings`. */
export const served = ({ wrapped = false, seen = () => SEEN } = {}) => ({
    "GET /streamyfin/v1/config/resolved": ({ who }) => {
        // A setting nobody locked may come without `locked`.
        const settings = Object.fromEntries(Object.entries(seen().resolved[NAMED[who] ?? "admin"])
            .map(([name, { value, locked }]) => [name, locked ? { value, locked } : { value }]));
        return [200, wrapped ? { settings: { ...others, ...settings } } : { ...others, ...settings }];
    },
    "GET /streamyfin/v1/groups": () => {
        const { rewindSkipTime, ...group } = seen().group;
        return [200, [{ id: "O", name: "another", priority: 1, settings: {}, userIds: [] }, { id: "G", ...group, settings: { ...others, rewindSkipTime } }]];
    },
    "GET /streamyfin/v1/users/{userId}/settings": () => [200, { settings: { ...others, ...seen().override }, notifications: null }],
    "GET /streamyfin/v1/notifications/mine": () => [200, {
        pause: { until: seen().choices.pausedUntil },
        events: [{ key: "sessionStarted", family: "x", enabled: true }, { key: "itemAdded", family: "x", enabled: seen().choices.itemAdded }],
    }],
    "GET /streamyfin/v1/notifications/mine/awaited": () => [200, seen().awaited.map((one) => ({ ...one, tvdbId: null, addedAt: "2026-12-23T10:00:00Z", arrived: false }))],
});

const LISTED = "/streamyfin/jellyfin-plugin-streamyfin/releases/download";
const release = (version, target, targetAbi) => ({
    version, targetAbi, checksum: md5(`zip of ${version} ${target}`),
    sourceUrl: `https://github.com${LISTED}/${version}/streamyfin-${version}${target ? `-${target}` : ""}.zip`,
});
const CATALOGUE = [release("0.71.0.0", "jf12", "12.0.0.0"), release("0.71.0.0", "jf11", "10.11.9.0"), release("0.68.1.0", "", "10.11.11.0")];

// What a server that stores and serves answers, to those the table says it answers at all.
const allowed = (table, answers) => Object.fromEntries(Object.entries(answers).map(([route, answer]) => [route, (asked) => {
    const told = table[route]?.(asked);
    if (told && told[0] >= 300) return told;
    return typeof answer === "function" ? answer(asked) : answer;
}]));

const changed = (seen, changes = {}) => {
    const copy = structuredClone(seen);
    for (const [path, value] of Object.entries(changes)) {
        const names = path.split(".");
        const last = names.pop();
        names.reduce((object, name) => object[name], copy)[last] = value;
    }
    return copy;
};

/**
 * What bench needs for a server that keeps its data from one start to the next, and the catalogue
 * beside it. The version it reports is the one last put in it.
 * before, after: what it serves otherwise than SEEN, by path, up to the first stop and from then on.
 * devicesAfter: the devices it holds from then on. stateAfter: the plugin's status from then on.
 * failing: the image the plugin does not run on.
 */
export const keeping = ({
    before = {}, after = {}, devicesAfter, stateAfter = "Active", failing,
    held = [{ DeviceId: "00000000-0000-4000-8000-00000000DA7A", Token: "ExponentPushToken[trial-data]", UserId: "alex-id" }],
} = {}) => {
    let version = null;
    let image = null;
    let restarted = false;
    let reads = 0;
    const fresh = () => {
        restarted = false;
        reads = 0;
    };
    const answered = plugin();
    const table = answered.answers;
    const answers = {
        ...jellyfin({}, answered),
        "GET /streamyfin/jellyfin-plugin-streamyfin/main/manifest.json": [200, [{ name: "Streamyfin", versions: CATALOGUE }]],
        ...Object.fromEntries(CATALOGUE.map((one) => [`GET ${new URL(one.sourceUrl).pathname}`, [200, `zip of ${one.version} ${/-(jf1\d)\.zip$/.exec(one.sourceUrl)?.[1] ?? ""}`]])),
        ...allowed(table, { ...storing(), ...served({ seen: () => changed(SEEN, restarted ? { ...before, ...after } : before) }) }),
        "GET /Plugins": () => [200, [{ Name: "Streamyfin", Version: version, Status: image === failing ? "Malfunctioned" : restarted ? stateAfter : "Active" }]],
    };
    const outputs = {
        "docker volume create": () => {
            fresh();
            return { stdout: `volume-${crypto.randomUUID()}\n` };
        },
        "docker create": (args) => {
            image = args.at(-1);
            return { stdout: `container-${crypto.randomUUID()}\n` };
        },
        "docker stop": () => {
            restarted = true;
            return {};
        },
        "docker cp": ([, from]) => {
            if (from.endsWith("/plugins")) version = readdirSync(from)[0].replace("Streamyfin_", "");
            return {};
        },
        "sqlite3 -readonly": () => ({ stdout: JSON.stringify(reads++ === 0 ? held : devicesAfter ?? held) }),
    };
    return { answers, outputs };
};

const OLD_XML = "/config/plugins/configurations/Jellyfin.Plugin.Streamyfin.xml";
const OLD_DATABASE = "/config/data/streamyfin_plugin.db";
export const OLD = "settings:\n  forwardSkipTime:\n    locked: false\n    value: 30\n  rewindSkipTime:\n    locked: false\n    value: 10\n";

/**
 * The same, with 0.68.1.0 in it first and the routes that version had.
 * xmlAfter, oldDatabaseAfter: what its two files hold once it has been replaced. devicesAfter: the
 * devices in the new database. after: what a route serves someone then, by route and by who.
 * failing: as for keeping.
 */
export const keepingOld = ({ xmlAfter = "<xml/>", oldDatabaseAfter = "old", devicesAfter, after = {}, failing } = {}) => {
    const locked = { value: 45, locked: true };
    const held = [{ DeviceId: "00000000-0000-4000-8000-0000000A5A5A", Token: "ExponentPushToken[trial-old]", UserId: "alex-id" }];
    let replaced = false;
    const given = keeping({ failing });
    // Anybody the table turns away is turned away, once 0.68.1.0 is gone.
    const asToday = (route, answer) => (asked) => {
        const told = given.answers[route](asked);
        return replaced && told[0] >= 300 ? told : answer(asked);
    };
    const config = (route) => ({ who }) => [200, { settings: { ...others, forwardSkipTime: (replaced && after[route]?.[NAMED[who]]) || locked } }];
    const place = given.outputs["docker cp"];

    return {
        answers: {
            ...given.answers,
            "GET /streamyfin/config/yaml": asToday("GET /streamyfin/config/yaml", () => [200, { Value: OLD }]),
            "GET /streamyfin/config": asToday("GET /streamyfin/config", config("config")),
            "GET /streamyfin/v1/config": asToday("GET /streamyfin/v1/config", config("v1/config")),
        },
        outputs: {
            ...given.outputs,
            "docker cp": (args) => {
                const [, from, to] = args;
                if (from.endsWith("/plugins")) replaced = !readdirSync(from)[0].endsWith("_0.68.1.0");
                if (from.endsWith(OLD_XML)) writeFileSync(to, replaced ? xmlAfter : "<xml/>");
                if (from.endsWith(OLD_DATABASE)) writeFileSync(to, replaced ? oldDatabaseAfter : "old");
                return place(args);
            },
            "sqlite3 -readonly": () => ({ stdout: JSON.stringify(devicesAfter ?? held) }),
        },
    };
};
