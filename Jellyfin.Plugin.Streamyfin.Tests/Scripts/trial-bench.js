// What the tests of the trial share: a stand-in for the `tools` the script touches the world by.
// No Docker, no network and no waiting: commands and requests are answered from tables and kept,
// and sleeping only moves a clock.

import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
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
 * outputs: the start of a command line to { code, stdout, stderr }, or to a function of its arguments.
 */
export const bench = ({ answers = {}, ports = ["127.0.0.1:49201"], outputs = {} } = {}) => {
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
    return answers;
};

/** The answers of a fresh server that is well, with the plugin active. */
export const jellyfin = (overrides = {}) => ({
    "GET /System/Info/Public": [200, { Version: "12.4.0" }],
    "GET /Startup/Configuration": [200, {}],
    "POST /Startup/Configuration": [204],
    "GET /Startup/User": [200, { Name: "root" }],
    "POST /Startup/User": [204],
    "POST /Startup/RemoteAccess": [204],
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
    ...plugin(),
    ...overrides,
});
