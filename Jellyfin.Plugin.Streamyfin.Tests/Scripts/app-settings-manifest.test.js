// How AppSettingsManifest.json is written from the app. The manifest is only as good as
// what the script reads into it: the first one, written by a script nobody kept, recorded
// downloadQuality as having no default and subtitleMode as 0, and SettingsParityTests
// believed both.

import { afterEach, describe, expect, test } from "bun:test";

const { execFileSync } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");

const {
    buildManifest, Disagreement, readApp, readRetired, readSettings, readVersions, readWireNames, report, serialize,
    Unreadable,
} = require("../../scripts/app-settings-manifest");

const made = [];

// A checkout: the two files the script reads, plus whatever other files a test gives it.
// A file given as null is left out, and so is settings.ts when `settings` is null.
function checkout(settings, files = {}) {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "app-settings-manifest-"));
    made.push(root);
    const all = {
        "utils/atoms/settings.ts": settings,
        "utils/atoms/settingsOverrides.ts": overrides,
        "node_modules/fake-sdk/package.json": JSON.stringify({ name: "fake-sdk", main: "index.js" }),
        "node_modules/fake-sdk/index.js": 'exports.PlaybackMode = { Default: "Default", Always: "Always" };',
        ...files,
    };
    for (const [file, text] of Object.entries(all)) {
        if (text === null) continue;
        fs.mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
        fs.writeFileSync(path.join(root, file), text);
    }
    return root;
}

afterEach(() => {
    for (const root of made.splice(0)) fs.rmSync(root, { recursive: true, force: true });
});

const settings = (shape, defaults, rest = "") => `
import { Platform } from "react-native";
import { PlaybackMode } from "fake-sdk";
import { BITRATES } from "@/components/BitrateSelector";
import * as ScreenOrientation from "@/packages/expo-screen-orientation";
${rest}
export type Settings = {
${shape}
};
export const defaultValues: Settings = {
${defaults}
};
`;

// Sorted, like the app's: the first entry has to be worked out, not read off.
const BITRATE_SELECTOR = `
export const BITRATES = [
  { key: "2 Mb/s", value: 2000000 },
  { key: "Max", value: undefined },
].sort((a, b) => (b.value || Number.POSITIVE_INFINITY) - (a.value || Number.POSITIVE_INFINITY));
`;

const normalize = (body) => `const normalizePluginValue = (settingsKey, value) => {\n${body}\n  return value;\n};`;

// The settings alone, before the other names are looked for.
const read = (root) => readSettings(fs.readFileSync(path.join(root, "utils/atoms/settings.ts"), "utf8"), root);
const one = (root, key) => read(root).find((entry) => entry.key === key);

// The shape of the app's own readIntegrationBlocks when this was written.
const LEGACY = [
    ["jellyseerrServerUrl", "seerrServerUrl"],
    ["autoLoginJellyseerr", "autoLoginSeerr"],
];
const readIntegrationBlocks = (plugin) => {
    const { seerr: block, ...read } = plugin;
    const inBlock = block && typeof block === "object" ? block : {};
    for (const [from, to] of [["serverUrl", "seerrServerUrl"], ["autoLogin", "autoLoginSeerr"]]) {
        if (inBlock[from] !== undefined) read[to] = inBlock[from];
    }
    for (const [legacy, current] of LEGACY) {
        if (read[current] === undefined && read[legacy] !== undefined) read[current] = read[legacy];
        delete read[legacy];
    }
    return read;
};
const overrides = `export const LEGACY_SEERR_SETTINGS = ${JSON.stringify(LEGACY)} as const;\n`
    + "const LEGACY = LEGACY_SEERR_SETTINGS;\n"
    + `export const readIntegrationBlocks = ${readIntegrationBlocks.toString()};\n`;

describe("a default", () => {
    test("a literal is read as it is", () => {
        const root = checkout(settings("  rewindSkipTime: number;\n  showTitles: boolean;", "  rewindSkipTime: 10,\n  showTitles: true,"));

        expect(one(root, "rewindSkipTime")).toMatchObject({ default: 10, hasDefault: true, noDefaultReason: null });
        expect(one(root, "showTitles")).toMatchObject({ default: true, hasDefault: true });
    });

    // null reads as nothing chosen, which is what the plugin may leave alone.
    test("undefined, null and a missing key are no default", () => {
        const root = checkout(settings(
            "  home: Home | null;\n  preferedLanguage?: string;\n  videoPlayer?: number;",
            "  home: null,\n  preferedLanguage: undefined,"));

        for (const key of ["home", "preferedLanguage", "videoPlayer"]) {
            expect(one(root, key)).toMatchObject({ default: null, hasDefault: false, noDefaultReason: "none" });
        }
    });

    test("an enum member is its value, numbered the way TypeScript numbers it", () => {
        const root = checkout(settings(
            "  scale: Scale;\n  timeout: Timeout;",
            "  scale: Scale.Large,\n  timeout: Timeout.Second,",
            'enum Scale { Small = "small", Large = "large" }\nenum Timeout { Off, First = 60, Second }'));

        expect(one(root, "scale").default).toBe("large");
        expect(one(root, "timeout").default).toBe(61);
    });

    // What the first manifest got wrong: a constant it could not read became "none".
    test("a constant of the file is followed into", () => {
        const root = checkout(settings(
            "  downloadQuality?: DownloadOption;",
            "  downloadQuality: DownloadOptions[0],",
            'const DownloadOptions = [{ label: "Original quality", value: "original" }];'));

        expect(one(root, "downloadQuality")).toMatchObject({
            default: { label: "Original quality", value: "original" },
            hasDefault: true,
        });
    });

    // What the first manifest got wrong the other way: 0, where the app holds "Default".
    test("a value from a package is read from the checkout's node_modules", () => {
        const root = checkout(settings("  subtitleMode: PlaybackMode;", "  subtitleMode: PlaybackMode.Default,"));

        expect(one(root, "subtitleMode").default).toBe("Default");
    });

    test("a value from the app's own module is read from its source, and run when it is a pure expression", () => {
        const root = checkout(
            settings("  maxBitrate: number;", "  maxBitrate: BITRATES[1].value,"),
            { "components/BitrateSelector.tsx": BITRATE_SELECTOR });

        expect(one(root, "maxBitrate").default).toBe(2000000);
    });

    // The app's Auto quality keeps its detection time in milliseconds in one module and
    // its setting in minutes, so the default is that constant divided.
    test("arithmetic on numbers is worked out, wherever the numbers come from", () => {
        const root = checkout(
            settings(
                "  autoBitrateTtlMinutes: number;",
                "  autoBitrateTtlMinutes: BITRATE_DETECTION_TTL_MS / 60_000,",
                'import { BITRATE_DETECTION_TTL_MS } from "@/constants/Bitrate";'),
            { "constants/Bitrate.ts": "export const BITRATE_DETECTION_TTL_MS = 60 * 60 * 1000;\n" });

        expect(one(root, "autoBitrateTtlMinutes").default).toBe(60);
    });

    // Read by runPure before arithmetic was worked out side by side, and still.
    test("arithmetic on a built-in is still run", () => {
        const root = checkout(settings(
            "  tau: number;\n  nearMax: number;",
            "  tau: Math.PI * 2,\n  nearMax: Number.MAX_SAFE_INTEGER - 1,"));

        expect(one(root, "tau").default).toBe(Math.PI * 2);
        expect(one(root, "nearMax").default).toBe(Number.MAX_SAFE_INTEGER - 1);
    });

    test("arithmetic on something other than numbers stops the run, naming the setting", () => {
        const root = checkout(settings("  odd: number;", "  odd: Opts * 2,", "const Opts = { a: 1 };"));

        expect(() => read(root)).toThrow(/the default of odd: cannot read "Opts \* 2"/);
    });

    test("a module of the app the script cannot find stops the run", () => {
        const root = checkout(settings("  maxBitrate: Bitrate;", "  maxBitrate: BITRATES[1],"));

        expect(() => read(root)).toThrow(/cannot find @\/components\/BitrateSelector/);
    });

    test("a value that reads Platform has no single value to declare", () => {
        const root = checkout(settings(
            "  demuxerMaxBytes: number; // MB",
            '  demuxerMaxBytes: Platform.isTV && Platform.OS === "android" ? 75 : 150,'));

        expect(one(root, "demuxerMaxBytes")).toMatchObject({
            type: "number",
            default: null,
            hasDefault: false,
            noDefaultReason: "platform",
        });
    });

    test("an expression that reaches for anything but literals stops the run, naming the setting", () => {
        for (const expression of ["minutes(15)", "Date.now()"]) {
            const root = checkout(settings("  sleepTimer: number;", `  sleepTimer: ${expression},`));

            expect(() => read(root)).toThrow(Unreadable);
            expect(() => read(root)).toThrow(/sleepTimer/);
        }
    });

    test("a value JSON cannot carry stops the run", () => {
        for (const expression of ["Opts.toString", '-"x"', "[1, 2].map"]) {
            const root = checkout(settings("  odd: unknown;", `  odd: ${expression},`, "const Opts = { a: 1 };"));

            expect(() => read(root)).toThrow(/odd/);
        }
    });
});

describe("a value written down by hand", () => {
    const orientation = (phone, tv) => ({
        "packages/expo-screen-orientation.ts": `enum DummyOrientationLock { DEFAULT = ${phone}, ALL = 1 }`,
        "packages/expo-screen-orientation.tv.ts": `export enum OrientationLock { DEFAULT = ${tv}, ALL = 1 }`,
        "node_modules/expo-screen-orientation/package.json": JSON.stringify({ name: "expo-screen-orientation", main: "build/index.js" }),
        "node_modules/expo-screen-orientation/build/ScreenOrientation.types.js": "exports.OrientationLock = { DEFAULT: 0 };",
    });
    const orientationSettings = settings(
        "  defaultVideoOrientation: number;",
        "  defaultVideoOrientation: ScreenOrientation.OrientationLock.DEFAULT,");

    test("is taken once its sources still say it", () => {
        const root = checkout(orientationSettings, orientation(0, 0));

        expect(one(root, "defaultVideoOrientation").default).toBe(0);
    });

    test("stops the run when one of its sources says something else", () => {
        const root = checkout(orientationSettings, orientation(0, 4));

        expect(() => read(root)).toThrow(/APP_VALUES/);
    });
});

describe("a value the plugin sends in another shape", () => {
    test("the wire form is written next to the stored one, once the app's normalizer gives the default back", () => {
        const root = checkout(
            settings(
                "  subtitleSize: number;\n  defaultBitrate?: Bitrate;",
                "  subtitleSize: 1.1,\n  defaultBitrate: BITRATES[0],",
                normalize('  if (settingsKey === "subtitleSize" && value >= 10) return value / 100;\n'
                    + '  if (settingsKey === "defaultBitrate") return BITRATES.find((b) => b.value === value);')),
            { "components/BitrateSelector.tsx": BITRATE_SELECTOR });

        // 110, not the 110.00000000000001 a plain multiplication gives.
        expect(one(root, "subtitleSize")).toMatchObject({ default: 1.1, wireDefault: 110 });
        expect(one(root, "defaultBitrate")).toMatchObject({ default: { key: "Max" }, wireDefault: null });
        expect(one(root, "defaultBitrate").wireNote).toContain("BITRATES");
    });

    // The app's own case since Auto: the empty value the plugin sends becomes a constant
    // settings.ts imports, which the normalizer is given read from its source.
    test("a name the normalizer imports is read from the app's source", () => {
        const root = checkout(
            settings(
                "  defaultBitrate?: Bitrate;",
                "  defaultBitrate: AUTO_BITRATE,",
                'import { AUTO_BITRATE } from "@/utils/bitrate";\n'
                    + normalize('  if (settingsKey === "defaultBitrate" && value == null) return AUTO_BITRATE;')),
            { "utils/bitrate.ts": 'export const AUTO_BITRATE = { key: "Auto", value: undefined };\n' });

        expect(one(root, "defaultBitrate")).toMatchObject({ default: { key: "Auto" }, wireDefault: null });
        expect(one(root, "defaultBitrate").wireNote).toContain("null is Auto");
    });

    // settings.ts already imports one module of the app whole (ScreenOrientation).
    test("a module the normalizer imports whole is read member by member", () => {
        const root = checkout(
            settings(
                "  defaultBitrate?: Bitrate;",
                "  defaultBitrate: Bitrates.AUTO_BITRATE,",
                'import * as Bitrates from "@/utils/bitrate";\n'
                    + normalize('  if (settingsKey === "defaultBitrate" && value == null) return Bitrates.AUTO_BITRATE;')),
            { "utils/bitrate.ts": 'export const AUTO_BITRATE = { key: "Auto", value: undefined };\n' });

        expect(one(root, "defaultBitrate")).toMatchObject({ default: { key: "Auto" }, wireDefault: null });
    });

    // A package's code is not run here: the name is missing, which says which one.
    test("a package the normalizer imports is not loaded for it", () => {
        const root = checkout(settings(
            "  subtitleSize: number;",
            "  subtitleSize: 1.0,",
            normalize('  if (settingsKey === "subtitleSize") return PlaybackMode.Default;')));

        expect(() => read(root)).toThrow(/PlaybackMode is not defined/);
    });

    test("a name the normalizer imports that cannot be read names the setting being checked", () => {
        const root = checkout(
            settings(
                "  defaultBitrate?: Bitrate;",
                "  defaultBitrate: AUTO_BITRATE,",
                'import { AUTO_BITRATE, PLAYBACK_BITRATES } from "@/utils/bitrate";\n'
                    + normalize('  if (settingsKey === "defaultBitrate") return PLAYBACK_BITRATES[0];')),
            { "utils/bitrate.ts": 'export const AUTO_BITRATE = { key: "Auto", value: undefined };\n' });

        expect(() => read(root)).toThrow(/normalizePluginValue, checking defaultBitrate: .*PLAYBACK_BITRATES/);
    });

    test("a name the normalizer reaches for that settings.ts does not have stops the run, by name", () => {
        const root = checkout(settings(
            "  subtitleSize: number;",
            "  subtitleSize: 1.0,",
            normalize("  if (settingsKey === \"subtitleSize\") return SCALE * value;")));

        expect(() => read(root)).toThrow(/normalizePluginValue could not be run here: SCALE is not defined/);
    });

    test("a normalizer that no longer gives the default back stops the run", () => {
        const root = checkout(settings("  subtitleSize: number;", "  subtitleSize: 1.0,", normalize("")));

        expect(() => read(root)).toThrow(/subtitleSize/);
    });

    // Under 10 the app keeps the number as it is, so 0.05 cannot travel as 5.
    test("a wire form the app would not turn back stops the run", () => {
        const root = checkout(settings(
            "  subtitleSize: number;",
            "  subtitleSize: 0.05,",
            normalize('  if (settingsKey === "subtitleSize" && value >= 10) return value / 100;')));

        expect(() => read(root)).toThrow(/RESHAPED is out of date/);
    });

    // normalizePluginValue rebuilds any { key, value } default from a scalar, so a new one
    // needs its wire form decided rather than assumed.
    test("a new { key, value } default stops the run until its wire form is written down", () => {
        const root = checkout(settings("  maxEpisodes: Count;", '  maxEpisodes: { key: "5", value: 5 },'));

        expect(() => read(root)).toThrow(/RESHAPED/);
    });
});

describe("the names the app also reads a setting under", () => {
    test("the old flat name and the block field are found by running the app's function", () => {
        const names = readWireNames({ LEGACY_SEERR_SETTINGS: LEGACY, readIntegrationBlocks });

        expect(Object.fromEntries(names)).toEqual({
            autoLoginSeerr: ["autoLoginJellyseerr", "seerr.autoLogin"],
            seerrServerUrl: ["jellyseerrServerUrl", "seerr.serverUrl"],
        });
    });

    // The app stops reading the old keys: the block stays, the old names go, and the
    // plugin still declaring them is then what SettingsParityTests fails on.
    test("an app that dropped the old names gives only the block's", () => {
        const blockOnly = (plugin) => {
            const read = readIntegrationBlocks(plugin);
            delete read.seerrServerUrl;
            delete read.autoLoginSeerr;
            const { seerr } = plugin;
            if (seerr) read.seerrServerUrl = seerr.serverUrl;
            return read;
        };

        expect(Object.fromEntries(readWireNames({ readIntegrationBlocks: blockOnly }, ["jellyseerrServerUrl"])))
            .toEqual({ seerrServerUrl: ["seerr.serverUrl"] });
    });

    test("an old name the app's list no longer names is still found while the app reads it", () => {
        const names = readWireNames({ readIntegrationBlocks }, ["jellyseerrServerUrl"]);

        expect(names.get("seerrServerUrl")).toEqual(["jellyseerrServerUrl", "seerr.serverUrl"]);
    });

    test("an app without readIntegrationBlocks stops the run rather than lose every other name", () => {
        expect(() => readWireNames({})).toThrow(/readIntegrationBlocks/);
    });

    test("an old name the app lists that feeds no setting stops the run", () => {
        expect(() => readWireNames({
            LEGACY_SEERR_SETTINGS: [["jellyseerrApiKey", "seerrApiKey"]],
            readIntegrationBlocks,
        })).toThrow(/jellyseerrApiKey/);
    });

    // The script only sees the fields it is asked for by name, so a reader that lists
    // them would otherwise lose some in silence.
    test("a reader that lists the block's fields stops the run", () => {
        const listing = (plugin) => ({ ...plugin.seerr });

        expect(() => readWireNames({ readIntegrationBlocks: listing })).toThrow(/lists the fields/);
    });

    test("they reach the manifest from the checkout's own settingsOverrides.ts", () => {
        const root = checkout(settings("  seerrServerUrl?: string;\n  autoLoginSeerr: boolean;", "  autoLoginSeerr: true,"));

        expect(buildManifest(root).find((entry) => entry.key === "seerrServerUrl").wireNames).toEqual(["jellyseerrServerUrl", "seerr.serverUrl"]);
        expect(buildManifest(root).find((entry) => entry.key === "autoLoginSeerr")).toMatchObject({ default: true, wireNames: ["autoLoginJellyseerr", "seerr.autoLogin"] });
    });

    test("a name feeding a setting the app does not have stops the run", () => {
        const root = checkout(settings("  autoLoginSeerr: boolean;", "  autoLoginSeerr: true,"));

        expect(() => buildManifest(root)).toThrow(/seerrServerUrl/);
    });
});

describe("the values the app offers for a setting it picks from a list", () => {
    // The shape of the app's own i18n.ts: the list sorted by label, which is an order that
    // depends on the language of the machine running it.
    const i18n = (languages) => `
import i18n from "i18next";
import en from "./translations/en.json";
const _APP_LANGUAGES = ${languages}.sort((a, b) => a.label.localeCompare(b.label));
export const APP_LANGUAGES = _APP_LANGUAGES;
`;
    const LANGUAGES = '[{ label: "Français", value: "fr" }, { label: "English", value: "en" }, { label: "Deutsch", value: "de" }]';
    const PHONE = 'import { APP_LANGUAGES } from "@/i18n";\n'
        + "export const Picker = () => APP_LANGUAGES.map((lang) => updateSettings({ preferedLanguage: lang.value }));\n";
    const TV = 'import { APP_LANGUAGES } from "@/i18n";\nconst pick = (value) => updateSettings({ preferedLanguage: value });\n';

    const app = ({ languages = LANGUAGES, phone = PHONE, tv = TV } = {}) => checkout(
        settings(
            "  preferedLanguage?: string;\n  seerrServerUrl?: string;\n  autoLoginSeerr: boolean;",
            "  preferedLanguage: undefined,\n  autoLoginSeerr: true,"),
        {
            "i18n.ts": i18n(languages),
            "components/settings/AppLanguageSelector.tsx": phone,
            "app/(auth)/(tabs)/(more)/settings.tv.tsx": tv,
        });

    test("are read from the list the app's pickers use, labelled as the app labels them, sorted by value", () => {
        const manifest = buildManifest(app());

        expect(manifest.find((entry) => entry.key === "preferedLanguage").options).toEqual([
            { value: "de", label: "Deutsch" },
            { value: "en", label: "English" },
            { value: "fr", label: "Français" },
        ]);
        expect(manifest.filter((entry) => "options" in entry).map((entry) => entry.key)).toEqual(["preferedLanguage"]);
    });

    test("a picker that no longer imports the list stops the run", () => {
        const root = app({ phone: 'import { LANGUAGES } from "@/i18n";\nupdateSettings({ preferedLanguage: value });\n' });

        expect(() => buildManifest(root)).toThrow(/AppLanguageSelector\.tsx no longer imports APP_LANGUAGES/);
    });

    test("a picker that no longer writes the setting stops the run", () => {
        const root = app({ tv: 'import { APP_LANGUAGES } from "@/i18n";\nupdateSettings({ uiLanguage: value });\n' });

        expect(() => buildManifest(root)).toThrow(/settings\.tv\.tsx no longer writes preferedLanguage/);
    });

    test("a list that is not label and value pairs stops the run", () => {
        expect(() => buildManifest(app({ languages: '[{ label: "English" }]' })))
            .toThrow(/APP_LANGUAGES in i18n\.ts\[0\] is not a \{ label, value \} pair/);
    });

    test("a value offered twice stops the run", () => {
        const twice = '[{ label: "English", value: "en" }, { label: "Anglais", value: "en" }]';

        expect(() => buildManifest(app({ languages: twice }))).toThrow(/offers en twice/);
    });

    // The plugin still declares it, and SettingsParityTests fails on that, by name.
    test("an app without the setting has no list to read for it", () => {
        const root = checkout(settings("  seerrServerUrl?: string;\n  autoLoginSeerr: boolean;", "  autoLoginSeerr: true,"));

        expect(buildManifest(root).some((entry) => "options" in entry)).toBe(false);
    });
});

describe("the values the app offers from a record of translation keys", () => {
    // The hero carousel's filter, as the app writes it: each value mapped to the key its
    // label is translated under, and the English read from translations/en.json.
    const HERO = `
const MEDIA_LABEL_KEYS: Record<HomeHeroMediaType, string> = {
  movie: "common.movies",
  tv: "home.hero.tv_shows",
};
const toggle = (next) => updateSettings({ hiddenHomeHeroMediaTypes: next });
`;
    const EN = JSON.stringify({ common: { movies: "Movies" }, home: { hero: { tv_shows: "TV shows" } } });

    const app = ({ hero = HERO, en = EN } = {}) => checkout(
        settings(
            '  hiddenHomeHeroMediaTypes?: ("movie" | "tv")[];\n  seerrServerUrl?: string;\n  autoLoginSeerr: boolean;',
            "  hiddenHomeHeroMediaTypes: [],\n  autoLoginSeerr: true,"),
        { "components/home/HomeHeroCarousel.tsx": hero, "translations/en.json": en });

    test("are labelled with the app's English, sorted by value", () => {
        expect(buildManifest(app()).find((entry) => entry.key === "hiddenHomeHeroMediaTypes").options).toEqual([
            { value: "movie", label: "Movies" },
            { value: "tv", label: "TV shows" },
        ]);
    });

    test("a translation key with no English stops the run", () => {
        const en = JSON.stringify({ common: { movies: "Movies" } });

        expect(() => buildManifest(app({ en }))).toThrow(/en\.json has no string for home\.hero\.tv_shows/);
    });


    test("a carousel that no longer writes the setting stops the run", () => {
        const hero = HERO.replace("hiddenHomeHeroMediaTypes", "hiddenHeroKinds");

        expect(() => buildManifest(app({ hero }))).toThrow(/HomeHeroCarousel\.tsx no longer writes hiddenHomeHeroMediaTypes/);
    });
});

test("the entries come out sorted by key", () => {
    const root = checkout(settings(
        "  zeta: number;\n  alpha: number;\n  seerrServerUrl?: string;\n  autoLoginSeerr: boolean;",
        "  zeta: 1,\n  alpha: 2,"));

    expect(buildManifest(root).map((entry) => entry.key)).toEqual(["alpha", "autoLoginSeerr", "seerrServerUrl", "zeta"]);
});

// The app commits its settings manifest, schema 1. Its first nine fields of each setting
// are this file, so the script takes them from there, checks them against the TypeScript
// while that can still be read, and reads the TypeScript alone only where there is none.
describe("the app's manifest", () => {
    const APP_MANIFEST = "utils/settings/settings-manifest.json";
    const COMMITTED = path.join(__dirname, "..", "..", "Jellyfin.Plugin.Streamyfin", "AppSettingsManifest.json");

    // The app's manifest around entries of this file's shape, with the fields schema 1
    // adds after the nine, which this file leaves out.
    const appManifest = (entries, { schema = 1 } = {}) => JSON.stringify({
        schema,
        sections: [{ id: "video-audio", title: "Video and audio", pages: ["playback"] }],
        pages: [{ id: "playback", section: "video-audio", title: "Playback", groups: [] }],
        settings: entries.map(({ values, ...entry }) => ({
            ...entry,
            value: values ? { kind: "enum", name: null, members: values } : { kind: "text", name: null, members: null },
            declared: true,
            notDeclaredReason: null,
            secret: false,
            title: `The ${entry.key}`,
            description: null,
            page: "playback",
            group: null,
            platforms: null,
            control: null,
            bounds: null,
            step: null,
            unit: null,
            dependsOn: null,
            internal: null,
            scope: "device",
        })),
        retired: [{ key: "maxAutoPlayEpisodeCount", default: 3, reason: "replaced by stillWatchingPreset" }],
    }, null, 2);

    // An app with nothing but its manifest.
    const manifestOnly = (text) => checkout(null, { [APP_MANIFEST]: text, "utils/atoms/settingsOverrides.ts": null });

    const SEERR = "  seerrServerUrl?: string;\n  autoLoginSeerr: boolean;";
    const typescript = () => settings(`  rewindSkipTime: number;\n${SEERR}`, "  rewindSkipTime: 10,\n  autoLoginSeerr: true,");
    // What the TypeScript above reads as, so a manifest can be made to agree with it.
    const readFrom = (text) => buildManifest(checkout(text));

    test("gives this repository's file back, byte for byte", () => {
        const committed = fs.readFileSync(COMMITTED, "utf8");
        const root = manifestOnly(appManifest(JSON.parse(committed)));

        expect(serialize(buildManifest(root))).toBe(committed);
    });

    test("is projected to the nine fields, in their order, whatever order the app writes them in", () => {
        const entry = {
            title: "Server",
            options: [{ value: "a", label: "A" }],
            wireNames: ["seerr.serverUrl"],
            wireNote: null,
            wireDefault: null,
            noDefaultReason: "none",
            hasDefault: false,
            default: null,
            type: "string",
            key: "seerrServerUrl",
            scope: "device",
        };
        const root = manifestOnly(JSON.stringify({ schema: 1, sections: [], pages: [], settings: [entry], retired: [] }));

        expect(Object.keys(buildManifest(root)[0])).toEqual([
            "key", "type", "default", "hasDefault", "noDefaultReason", "wireDefault", "wireNote", "wireNames", "options",
        ]);
    });

    test("without one, the TypeScript is read as before", () => {
        const root = checkout(typescript());

        expect(readApp(root)).toMatchObject({ from: "typescript", checked: false });
        expect(readApp(root).entries).toEqual(buildManifest(root));
        expect(buildManifest(root).find((entry) => entry.key === "rewindSkipTime")).toMatchObject({ default: 10, hasDefault: true });
    });

    // The TypeScript does not say what a screen leaves out of an enum, so there is nothing to replace them with.
    test("without one, the values of the enums stay as they were", () => {
        const root = checkout(typescript());
        const before = readApp(root).entries.map((entry) => (entry.key === "rewindSkipTime" ? { ...entry, default: 5, values: [5, 10] } : entry));
        const gone = { ...before[0], key: "aGoneSetting", values: ["a"] };

        const { entries } = readApp(root, { before: [gone, ...before] });

        expect(entries.find((entry) => entry.key === "rewindSkipTime")).toMatchObject({ default: 10, values: [5, 10] });
        expect(entries.filter((entry) => "values" in entry)).toHaveLength(1);
        expect(entries.map((entry) => entry.key)).not.toContain("aGoneSetting");
    });

    test("is taken once the TypeScript agrees with it", () => {
        const entries = readFrom(typescript());
        const root = checkout(typescript(), { [APP_MANIFEST]: appManifest(entries) });

        expect(readApp(root)).toMatchObject({ from: "manifest", checked: true, note: null });
        expect(buildManifest(root)).toEqual(entries);
    });

    test("stops the run when the TypeScript disagrees with it, saying where", () => {
        const entries = readFrom(typescript())
            .filter((entry) => entry.key !== "autoLoginSeerr")
            .map((entry) => (entry.key === "rewindSkipTime" ? { ...entry, default: 15 } : entry))
            .concat([{ ...readFrom(typescript())[0], key: "zeta" }]);
        const root = checkout(typescript(), { [APP_MANIFEST]: appManifest(entries) });

        expect(() => buildManifest(root)).toThrow(Disagreement);
        expect(() => buildManifest(root)).toThrow(/rewindSkipTime\.default: 15 in the manifest, 10 in the TypeScript/);
        expect(() => buildManifest(root)).toThrow(/zeta: in the manifest only/);
        expect(() => buildManifest(root)).toThrow(/autoLoginSeerr: in the TypeScript only/);
    });

    test("names the field when only another name or a list differs", () => {
        const entries = readFrom(typescript()).map((entry) => (entry.key === "autoLoginSeerr"
            ? { ...entry, wireNames: ["seerr.autoLogin"] }
            : entry));
        const root = checkout(typescript(), { [APP_MANIFEST]: appManifest(entries) });

        expect(() => buildManifest(root)).toThrow(/autoLoginSeerr\.wireNames: \["seerr\.autoLogin"\] in the manifest, \["autoLoginJellyseerr","seerr\.autoLogin"\] in the TypeScript/);
    });

    // The app replaces its settings screens by ones drawn from its manifest. With the manifest
    // there, a screen that goes says nothing about the list, which is still compared.
    describe("and the screens that offer a list", () => {
        const LANGUAGES = '[{ label: "English", value: "en" }, { label: "Deutsch", value: "de" }]';
        const screens = {
            "components/settings/AppLanguageSelector.tsx":
                'import { APP_LANGUAGES } from "@/i18n";\nupdateSettings({ preferedLanguage: APP_LANGUAGES[0].value });\n',
            "app/(auth)/(tabs)/(more)/settings.tv.tsx":
                'import { APP_LANGUAGES } from "@/i18n";\nupdateSettings({ preferedLanguage: APP_LANGUAGES[1].value });\n',
        };
        const source = settings(`  preferedLanguage?: string;\n${SEERR}`, "  preferedLanguage: undefined,\n  autoLoginSeerr: true,");
        const list = { "i18n.ts": `export const APP_LANGUAGES = ${LANGUAGES};\n` };
        const gone = Object.fromEntries(Object.keys(screens).map((screen) => [screen, null]));
        const entries = () => buildManifest(checkout(source, { ...list, ...screens }));

        test("a screen that is gone does not stop the run", () => {
            const committed = { [APP_MANIFEST]: appManifest(entries()) };

            for (const screen of Object.keys(screens)) {
                expect(readApp(checkout(source, { ...list, ...screens, [screen]: null, ...committed })))
                    .toMatchObject({ from: "manifest", checked: true });
            }
            expect(buildManifest(checkout(source, { ...list, ...committed }))).toEqual(entries());
        });

        test("without the manifest, it still does", () => {
            for (const screen of Object.keys(screens)) {
                expect(() => buildManifest(checkout(source, { ...list, ...screens, [screen]: null })))
                    .toThrow(/which CHOICES says offers APP_LANGUAGES for preferedLanguage, is not in the checkout/);
            }
        });

        // This screen holds its own list, so both go together.
        const RECEIVER = "components/settings/CastReceiverSettings.tsx";
        const channel = settings(`  castReceiverChannel?: string;\n${SEERR}`, "  castReceiverChannel: undefined,\n  autoLoginSeerr: true,");
        const screen = (body) => ({ [RECEIVER]: `${body}\nupdateSettings({ castReceiverChannel: "beta" });\n` });
        const en = { "translations/en.json": JSON.stringify({ cast: { stable: "Stable", beta: "Beta" } }) };
        const receiver = screen('const CHANNEL_LABEL_KEYS = { stable: "cast.stable", beta: "cast.beta" };');

        test("a screen that is gone with its own list leaves the manifest's word for it", () => {
            const before = buildManifest(checkout(channel, { ...en, ...receiver }));
            const committed = { ...en, [APP_MANIFEST]: appManifest(before) };

            expect(before.find((entry) => entry.key === "castReceiverChannel").options).toHaveLength(2);
            const reading = readApp(checkout(channel, committed));
            expect(reading).toMatchObject({ from: "manifest", checked: true, entries: before });
            // Nothing was left to compare that list with, and the run says so.
            expect(reading.note).toMatch(/castReceiverChannel/);
            const without = before.map(({ options, ...entry }) => entry);
            expect(() => buildManifest(checkout(channel, { ...committed, [APP_MANIFEST]: appManifest(without) })))
                .toThrow(/castReceiverChannel has no options/);
            // The list gone from a screen that stays is a break to see.
            expect(() => buildManifest(checkout(channel, { ...committed, ...screen("") })))
                .toThrow(/CastReceiverSettings\.tsx has no "CHANNEL_LABEL_KEYS"/);
            expect(() => buildManifest(checkout(channel, en))).toThrow(/is not in the checkout/);
        });

        // A folder that cannot be opened says nothing about the screen in it. Root opens every folder.
        test.skipIf(process.platform === "win32" || process.getuid() === 0)("a screen that cannot be reached is not taken for gone", () => {
            const closed = checkout(channel, { ...en, ...receiver, [APP_MANIFEST]: appManifest(buildManifest(checkout(channel, { ...en, ...receiver }))) });
            const folder = path.join(closed, path.dirname(RECEIVER));
            expect(readApp(closed)).toMatchObject({ from: "manifest", checked: true, note: null });

            fs.chmodSync(folder, 0o000);
            try {
                expect(() => buildManifest(closed)).toThrow(/EACCES/);
            } finally {
                fs.chmodSync(folder, 0o755);
            }
        });

        test("a list the manifest does not agree with stops the run", () => {
            const fewer = entries().map((entry) => (entry.key === "preferedLanguage"
                ? { ...entry, options: entry.options.slice(1) }
                : entry));
            const root = checkout(source, { ...list, ...gone, [APP_MANIFEST]: appManifest(fewer) });

            expect(() => buildManifest(root)).toThrow(Disagreement);
            expect(() => buildManifest(root)).toThrow(/preferedLanguage\.options/);
        });
    });

    test("is taken alone once the TypeScript is gone", () => {
        const entries = readFrom(typescript());
        const root = manifestOnly(appManifest(entries));

        expect(readApp(root)).toMatchObject({ from: "manifest", checked: false });
        expect(readApp(root).note).toMatch(/settings\.ts/);
        expect(buildManifest(root)).toEqual(entries);
    });

    // The app moves type Settings and defaultValues into its registry before this
    // repository drops the TypeScript reading. That move, and nothing else, lets the
    // manifest be taken alone while settings.ts is still there.
    test("is taken alone once settings.ts no longer holds the settings, saying why", () => {
        const entries = readFrom(typescript());
        const shape = `  rewindSkipTime: number;\n${SEERR}`;
        for (const [moved, why] of [
            ["export type Settings = SettingsOf<typeof SETTINGS_REGISTRY>;\n", /type Settings/],
            [settings(shape, "").replace(/export const defaultValues: Settings = \{\s*\};/,
                "export const defaultValues = defaultsOf(SETTINGS_REGISTRY);"), /defaultValues/],
        ]) {
            const root = checkout(moved, { [APP_MANIFEST]: appManifest(entries) });

            expect(readApp(root)).toMatchObject({ from: "manifest", checked: false });
            expect(readApp(root).note).toMatch(why);
            expect(buildManifest(root)).toEqual(entries);
        }
    });

    // A TypeScript reading that breaks by mistake must show, not turn the check off.
    test("stops the run when the TypeScript cannot be read for any other reason", () => {
        const entries = readFrom(typescript());
        const unreadable = settings(`  rewindSkipTime: number;\n${SEERR}`, "  rewindSkipTime: minutes(10),\n  autoLoginSeerr: true,");
        const noBlocks = { "utils/atoms/settingsOverrides.ts": "export const LEGACY_SEERR_SETTINGS = [];\n" };

        expect(() => buildManifest(checkout(unreadable, { [APP_MANIFEST]: appManifest(entries) })))
            .toThrow(/the default of rewindSkipTime/);
        expect(() => buildManifest(checkout(typescript(), { [APP_MANIFEST]: appManifest(entries), ...noBlocks })))
            .toThrow(/readIntegrationBlocks/);
    });

    test("with a schema this script does not know stops the run, and the TypeScript is not read instead", () => {
        const entries = readFrom(typescript());
        for (const schema of [2, null, "1"]) {
            const root = checkout(typescript(), { [APP_MANIFEST]: appManifest(entries, { schema }) });

            expect(() => buildManifest(root)).toThrow(new RegExp(`schema ${JSON.stringify(schema)}`));
        }
        const without = JSON.parse(appManifest(entries));
        delete without.schema;
        expect(() => buildManifest(checkout(typescript(), { [APP_MANIFEST]: JSON.stringify(without) })))
            .toThrow(/schema nothing/);
        expect(() => buildManifest(manifestOnly(appManifest(entries, { schema: 2 })))).toThrow(/schema 2/);
    });

    test("that is not JSON stops the run", () => {
        expect(() => buildManifest(checkout(typescript(), { [APP_MANIFEST]: "{" }))).toThrow(/settings-manifest\.json/);
    });

    test("with an entry missing one of the nine fields, or a key twice, stops the run, naming it", () => {
        const [first] = readFrom(typescript());
        const { hasDefault, ...missing } = first;

        expect(() => buildManifest(manifestOnly(appManifest([missing])))).toThrow(/autoLoginSeerr has no hasDefault/);
        expect(() => buildManifest(manifestOnly(appManifest([first, first])))).toThrow(/autoLoginSeerr twice/);
    });

    test("with a field of the wrong kind stops the run, naming it", () => {
        const [first] = readFrom(typescript());
        for (const [field, value] of [
            ["type", 3], ["hasDefault", "false"], ["noDefaultReason", "never"], ["wireNote", 5],
            ["wireNames", []], ["wireNames", "seerr.autoLogin"], ["wireNames", ["seerr.autoLogin", "seerr.autoLogin"]],
            ["options", [{ label: "A" }]],
        ]) {
            expect(() => buildManifest(manifestOnly(appManifest([{ ...first, [field]: value }]))))
                .toThrow(new RegExp(`autoLoginSeerr\\.${field}`));
        }
    });

    // As the TypeScript reading writes them, which is what SettingsParityTests reads.
    test("writes other names sorted, and options as value and label sorted by value", () => {
        const [first] = readFrom(typescript());
        const entry = {
            ...first,
            wireNames: ["seerr.autoLogin", "autoLoginJellyseerr"],
            options: [{ label: "B", value: "b" }, { label: "A", value: "a" }],
        };
        const [written] = buildManifest(manifestOnly(appManifest([entry])));

        expect(written.wireNames).toEqual(["autoLoginJellyseerr", "seerr.autoLogin"]);
        expect(JSON.stringify(written.options)).toBe('[{"value":"a","label":"A"},{"value":"b","label":"B"}]');
        expect("wireNames" in buildManifest(manifestOnly(appManifest([{ ...first, wireNames: null }])))[0]).toBe(false);
    });

    test("writes what the app offers for an enum, sorted, without the values its screen never offers", () => {
        const [first] = readFrom(typescript());
        const written = (more) =>
            buildManifest(manifestOnly(JSON.stringify({ schema: 1, settings: [{ ...first, ...more }] })))[0].values;
        const value = { kind: "enum", name: null, members: [3, 0, 10, 1] };

        expect(written({ value })).toEqual([0, 1, 3, 10]);
        expect(written({ value, control: { kind: "select", unoffered: { values: [1], reason: "never a choice" } } })).toEqual([0, 3, 10]);
        // Its list says the same, with the labels.
        expect(written({ value: { ...value, members: ["a"] }, options: [{ value: "a", label: "A" }] })).toBeUndefined();
        expect(written({ value: { ...value, kind: "integer" } })).toBeUndefined();
        for (const members of [null, [], ["a", "a"], ["a", 1], [true]]) {
            expect(() => written({ value: { ...value, members } })).toThrow(/autoLoginSeerr\.value\.members/);
        }
        expect(() => written({ value, control: { unoffered: { values: [2] } } })).toThrow(/autoLoginSeerr\.control\.unoffered/);
    });

    test("gives the settings the app retired, sorted, with the default of the apps that read them", () => {
        const retired = (list, settings = []) => readRetired(manifestOnly(JSON.stringify({ schema: 1, settings, retired: list })));
        const one = { key: "b", default: 3, reason: "replaced" };

        expect(retired([one, { reason: "gone", key: "a", default: null, since: "0.56" }]))
            .toEqual([{ key: "a", default: null, reason: "gone" }, one]);
        expect(readRetired(checkout(typescript()))).toBeNull();
        for (const list of [undefined, [one, one], [{ ...one, key: "" }], [{ ...one, reason: "" }], [{ key: "b", reason: "r" }]]) {
            expect(() => retired(list)).toThrow(/settings-manifest\.json.*retired/);
        }
        expect(() => retired([one], [{ key: "b" }])).toThrow(/b is retired and still a setting/);
    });

    test("neither it nor settings.ts in the checkout stops the run, naming both", () => {
        const root = checkout(null, { "utils/atoms/settingsOverrides.ts": null });

        expect(() => buildManifest(root)).toThrow(/settings-manifest\.json.*settings\.ts|settings\.ts.*settings-manifest\.json/);
    });
});

// A page of the plugin says which app reads a setting, and nobody types that version: it is
// the first tag of the app whose Settings has the key.
describe("the version of the app each setting is read from", () => {
    const APP_MANIFEST = "utils/settings/settings-manifest.json";
    const keysAsType = (keys) => `export type Settings = {\n${keys.map((key) => `  ${key}: number;`).join("\n")}\n};\n`;
    const entries = (...keys) => keys.map((key) => (typeof key === "string" ? { key } : key));

    // A clone of the app: one commit and one tag per version, then develop, which only has its app.json.
    function clone(tags, develop = "0.56.0") {
        const root = fs.mkdtempSync(path.join(os.tmpdir(), "app-settings-versions-"));
        made.push(root);
        // Without what git sets for a hook, which would commit these to the repository the hook runs in.
        const env = Object.fromEntries(Object.entries(process.env).filter(([name]) => !name.startsWith("GIT_")));
        const git = (...args) => execFileSync("git", [
            "-C", root, "-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false",
            "-c", "tag.gpgsign=false", "-c", "core.hooksPath=/dev/null", ...args,
        ], { env, stdio: "pipe" });
        const write = (file, text) => {
            fs.mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
            fs.writeFileSync(path.join(root, file), text);
        };
        git("init", "-q");
        for (const [tag, held] of Object.entries(tags)) {
            fs.rmSync(path.join(root, "utils"), { recursive: true, force: true });
            for (const [file, text] of Object.entries(Array.isArray(held) ? { "utils/atoms/settings.ts": keysAsType(held) } : held)) {
                write(file, text);
            }
            git("add", "-A");
            git("commit", "-q", "--allow-empty", "-m", tag);
            git("tag", tag);
        }
        write("app.json", JSON.stringify({ expo: { version: develop } }));
        return root;
    }

    test("is nothing for a key the oldest version already had, and the tag that brought it for a later one", () => {
        const root = clone({ "v0.54.1": ["a"], "v0.55.0": ["a", "b"], "v0.55.2": ["a", "b", "c"] });

        expect(readVersions(root, entries("a", "b", "c"), [])).toEqual({
            floor: "0.54.1", latest: "0.55.2", since: { a: null, b: "0.55.0", c: "0.55.2" }, until: {},
        });
    });

    test("counts a key a tag has under one of its other names", () => {
        const root = clone({ "v0.54.1": ["oldName"], "v0.55.0": ["newName"] });

        expect(readVersions(root, entries({ key: "newName", wireNames: ["block.name", "oldName"] }), []).since)
            .toEqual({ newName: null });
    });

    test("is develop's for a key no tag has, or newer than the last tag when develop still carries that one", () => {
        const tags = { "v0.54.1": ["a"], "v0.55.2": ["a"] };

        expect(readVersions(clone(tags), entries("a", "b"), []).since).toEqual({ a: null, b: "0.56.0" });
        expect(readVersions(clone(tags, "0.55.2"), entries("a", "b"), []).since).toEqual({ a: null, b: ">0.55.2" });
        // A fix tagged from a branch leaves develop behind it.
        expect(readVersions(clone(tags, "0.55.1"), entries("a", "b"), []).since).toEqual({ a: null, b: ">0.55.2" });
    });

    test("starts over for a key that left and came back", () => {
        const root = clone({ "v0.54.1": ["a"], "v0.55.0": ["b"], "v0.55.1": ["a"] });

        expect(readVersions(root, entries("a"), []).since).toEqual({ a: "0.55.1" });
    });

    test("ends, for a retired key, at the first version that no longer reads it", () => {
        const root = clone({ "v0.54.1": ["a", "gone", "kept"], "v0.55.0": ["a", "kept"], "v0.55.2": ["a", "kept"] });

        expect(readVersions(root, entries("a"), entries("gone", "kept", "older")).until)
            .toEqual({ gone: "0.55.0", kept: "0.56.0", older: "0.54.1" });
    });

    test("reads the tags in the order of their versions, and only those that are one from the oldest on", () => {
        const root = clone({
            "v0.54.10": ["a", "b"], "v0.54.1": ["a"], "v0.54.9": ["a"],
            "v0.51.0": [], "v0.56.0-beta.1": [], "nightly": [], "v1": [],
        });

        expect(readVersions(root, entries("a", "b"), [])).toMatchObject({ latest: "0.54.10", since: { a: null, b: "0.54.10" } });
    });

    test("reads a tag that carries the app's manifest from it, whether or not settings.ts still holds the settings", () => {
        const manifest = JSON.stringify({ schema: 1, settings: [{ key: "a" }, { key: "newName", wireNames: ["oldName"] }], retired: [] });
        const root = clone({ "v0.54.1": ["a"], "v0.56.0": { [APP_MANIFEST]: manifest, "utils/atoms/settings.ts": "export {};" } }, "0.57.0");

        expect(readVersions(root, entries("a", "oldName", "newName", "b"), []).since)
            .toEqual({ a: null, oldName: "0.56.0", newName: "0.56.0", b: "0.57.0" });
    });

    test.each([
        ["GIT_DIR", ".git"],
        ["GIT_OBJECT_DIRECTORY", ".git/objects"],
        ["GIT_ALTERNATE_OBJECT_DIRECTORIES", ".git/objects"],
    ])("reads the clone it is given, even from a hook of another repository that sets %s", (name, at) => {
        const [root, other] = [clone({ "v0.54.1": ["a"] }), clone({ "v0.54.1": [], "v0.60.0": [] })];
        const before = process.env[name];
        process.env[name] = path.join(other, at);
        try {
            expect(readVersions(root, entries("a"), [])).toMatchObject({ latest: "0.54.1", since: { a: null } });
        } finally {
            if (before === undefined) delete process.env[name];
            else process.env[name] = before;
        }
    });

    test("a clone without the app's tags stops the run, naming the one that is missing", () => {
        for (const root of [clone({}), clone({ "v0.55.0": ["a"] }), checkout("")]) {
            expect(() => readVersions(root, entries("a"), [])).toThrow(Unreadable);
            expect(() => readVersions(root, entries("a"), [])).toThrow(/v0\.54\.1/);
        }
    });

    test("a tag it cannot read, or an app.json without a version, stops the run", () => {
        expect(() => readVersions(clone({ "v0.54.1": { "README.md": "" } }), entries("a"), [])).toThrow(/v0\.54\.1/);
        expect(() => readVersions(clone({ "v0.54.1": ["a"] }, "next"), entries("a"), [])).toThrow(/app\.json/);
    });
});

describe("what a run says it read", () => {
    const alone = { from: "manifest", checked: false, note: 'settings.ts has no "defaultValues"\n100%' };

    test("names the source, and why the TypeScript was not read", () => {
        expect(report({ from: "typescript", checked: false, note: null }))
            .toEqual([expect.stringMatching(/TypeScript: the checkout has no utils\/settings\/settings-manifest\.json, .* stay as they were/)]);
        expect(report({ from: "manifest", checked: true, note: null })).toEqual([expect.stringMatching(/the TypeScript agrees/)]);
        expect(report({ from: "manifest", checked: true, note: "castReceiverChannel was not compared" }))
            .toEqual([expect.stringMatching(/the TypeScript agrees; castReceiverChannel was not compared$/)]);
        expect(report(alone)).toEqual([expect.stringMatching(/alone: settings\.ts has no "defaultValues"/)]);
    });

    // A check that passes is rarely opened, so the reason goes on the run's summary too.
    test("under GitHub Actions, the manifest taken alone is a warning on the run as well", () => {
        expect(report(alone, { githubActions: true })).toEqual([
            expect.stringMatching(/alone: /),
            "::warning title=The app's TypeScript was not read::settings.ts has no \"defaultValues\"%0A100%25",
        ]);
        expect(report({ from: "manifest", checked: true, note: null }, { githubActions: true })).toHaveLength(1);
        expect(report({ from: "typescript", checked: false, note: null }, { githubActions: true })).toHaveLength(1);
    });
});
