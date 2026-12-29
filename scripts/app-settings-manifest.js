// Writes Jellyfin.Plugin.Streamyfin/AppSettingsManifest.json from a checkout of
// the app: every setting it reads, its type, its default, the other names it reads that
// setting under, the values it offers for a setting it picks from a list of its own, and
// those it offers for a setting it types as an enum. And AppRetiredSettings.json beside it:
// the settings the app no longer reads and the plugin still serves to older apps.
// And AppSettingsVersions.json: the first version of the app that reads each of them, from
// the app's tags, so the checkout needs those.
// SettingsParityTests holds the plugin to these files, and docs/rewrite/settings-parity.md
// says why it exists.
//
//     bun scripts/app-settings-manifest.js <path to a streamyfin checkout>
//
// The app commits a settings manifest, utils/settings/settings-manifest.json, whose first
// fields of each setting are this file. Where the checkout has one, it is what is written,
// checked against the app's TypeScript: the two disagreeing stops the run. Once settings.ts
// no longer holds the settings, the app having moved them into its registry, the manifest
// is taken alone. Where there is no manifest, the TypeScript is read alone, as before. It
// does not say which values an enum offers nor which settings were retired, so those stay
// as this repository has them.
//
// Bun rather than node: the app's settingsOverrides.ts is loaded as it is, TypeScript
// and all. Reading the TypeScript needs the checkout's node_modules, for the values the
// app takes from a package.

const { execFileSync } = require('child_process');
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const ts = require('typescript');

const SETTINGS = path.join('utils', 'atoms', 'settings.ts');
const OVERRIDES = path.join('utils', 'atoms', 'settingsOverrides.ts');
const MANIFEST = path.join(__dirname, '..', 'Jellyfin.Plugin.Streamyfin', 'AppSettingsManifest.json');
const RETIRED = path.join(__dirname, '..', 'Jellyfin.Plugin.Streamyfin', 'AppRetiredSettings.json');
const VERSIONS = path.join(__dirname, '..', 'Jellyfin.Plugin.Streamyfin', 'AppSettingsVersions.json');

// Values settings.ts takes from a module of the app that cannot be read as plain data.
// Each is checked against its sources on every run, so an app change stops the run
// instead of leaving a stale value here. Anything else the generator cannot work out
// stops it too: guessing is how the first manifest came to record downloadQuality as
// having no default.
const APP_VALUES = {
    // The app's wrapper picks Expo's enum on a phone and its own on a TV, so the value
    // depends on the platform in the source even though both say 0.
    'ScreenOrientation.OrientationLock.DEFAULT': {
        value: 0,
        verify(appRoot) {
            // The types alone: the package's entry point pulls in React Native.
            const lock = loadPackage('expo-screen-orientation', appRoot, 'build/ScreenOrientation.types.js').OrientationLock;
            if (lock?.DEFAULT !== 0) {
                return 'expo-screen-orientation no longer has OrientationLock.DEFAULT = 0';
            }
            for (const wrapper of ['packages/expo-screen-orientation.ts', 'packages/expo-screen-orientation.tv.ts']) {
                const source = fs.readFileSync(path.join(appRoot, wrapper), 'utf8');
                if (!/OrientationLock\s*\{[^}]*\bDEFAULT\s*=\s*0\b/.test(source)) {
                    return `${wrapper} no longer declares OrientationLock with DEFAULT = 0`;
                }
            }
            return null;
        },
    },
};

// The keys normalizePluginValue reshapes on the way in, so the plugin sends another form
// than the one the app stores. Every run sends that form through the app's own
// normalizePluginValue and stops unless it comes back as the app's default.
const RESHAPED = {
    defaultBitrate: {
        note: 'the plugin sends the bitrate, which the app looks up in PLAYBACK_BITRATES; null is Auto',
        wire: (value) => value.value ?? null,
    },
    subtitleSize: {
        note: 'the app divides a value of 10 or more by 100',
        wire: (value) => Math.round(value * 100),
    },
};

// The settings whose value the app picks from a list of its own, where that list is, and
// the screens that offer it for the setting. The plugin offers the same list, which
// SettingsParityTests holds equal to this. Without a manifest in the app, each screen is
// checked on every run: one that stops importing the list, or stops writing the setting,
// stops the run rather than leave this file describing a list nothing offers any more. The
// app's manifest says itself what each setting offers, so with one only the list is read,
// and not even that once a screen is gone with the list it held.
//
// A list is either { label, value } pairs, or, with `translated`, a record from each value
// to the translation key its label is shown under, read from the app's English strings.
const HERO = path.join('components', 'home', 'HomeHeroCarousel.tsx');
const CAST_RECEIVER = path.join('components', 'settings', 'CastReceiverSettings.tsx');
const CHOICES = {
    preferedLanguage: {
        file: 'i18n.ts',
        name: 'APP_LANGUAGES',
        offeredBy: [
            path.join('components', 'settings', 'AppLanguageSelector.tsx'),
            path.join('app', '(auth)', '(tabs)', '(more)', 'settings.tv.tsx'),
        ],
    },
    hiddenHomeHeroSections: { file: HERO, name: 'SECTION_LABEL_KEYS', translated: true, offeredBy: [HERO] },
    hiddenHomeHeroMediaTypes: { file: HERO, name: 'MEDIA_LABEL_KEYS', translated: true, offeredBy: [HERO] },
    castReceiverChannel: { file: CAST_RECEIVER, name: 'CHANNEL_LABEL_KEYS', translated: true, offeredBy: [CAST_RECEIVER] },
};

/** Whether a screen that held its own list is gone, and the list with it. One that cannot be reached stops the run. */
function goneWithItsScreen(appRoot, { file, offeredBy }) {
    if (!offeredBy.includes(file)) {
        return false;
    }
    // Undefined when nothing is there. Anything else that fails, a closed folder say, throws.
    return fs.statSync(path.join(appRoot, file), { throwIfNoEntry: false }) === undefined;
}

/** The app's English string for a translation key such as "home.next_up". */
const englishStrings = new Map();
function english(appRoot, key) {
    if (!englishStrings.has(appRoot)) {
        englishStrings.set(appRoot, JSON.parse(fs.readFileSync(path.join(appRoot, 'translations', 'en.json'), 'utf8')));
    }
    const strings = englishStrings.get(appRoot);
    const text = key.split('.').reduce((node, part) => (isPlainObject(node) ? node[part] : undefined), strings);
    if (typeof text !== 'string' || text === '') {
        throw new Unreadable(`translations/en.json has no string for ${key}`);
    }
    return text;
}

// A default the app picks by platform has no single value to declare.
const PLATFORM = Symbol('platform');
// No default: the plugin proposes nothing and the app keeps whatever it holds.
const NONE = Symbol('none');

class Unreadable extends Error {}
// settings.ts no longer holds the settings: the app has moved them into its registry, and
// only its manifest says them now.
class Moved extends Unreadable {}

/**
 * One module of the app, read rather than run: its constants, enums and imports.
 */
function readModule(file, source) {
    const parsed = ts.createSourceFile(file, source, ts.ScriptTarget.Latest, true,
        file.endsWith('x') ? ts.ScriptKind.TSX : ts.ScriptKind.TS);
    const module = { file: parsed, path: file, consts: new Map(), enums: new Map(), imports: new Map(), declarations: new Map() };

    for (const statement of parsed.statements) {
        if (ts.isTypeAliasDeclaration(statement)) {
            module.declarations.set(statement.name.text, statement);
        } else if (ts.isEnumDeclaration(statement)) {
            module.enums.set(statement.name.text, enumValues(statement, parsed));
        } else if (ts.isVariableStatement(statement)) {
            for (const declaration of statement.declarationList.declarations) {
                if (ts.isIdentifier(declaration.name) && declaration.initializer) {
                    module.consts.set(declaration.name.text, declaration.initializer);
                    module.declarations.set(declaration.name.text, statement);
                }
            }
        } else if (ts.isImportDeclaration(statement)) {
            recordImports(statement, module.imports);
        }
    }
    return module;
}

/**
 * Every setting in the app's Settings type, with its type and its default.
 *
 * @param {string} source The text of utils/atoms/settings.ts.
 * @param {string} appRoot The checkout, where an imported module is looked up.
 * @returns {Array<object>} The manifest entries, sorted by key, without wire names.
 */
function readSettings(source, appRoot) {
    const module = readModule(path.join(appRoot, SETTINGS), source);
    const { file } = module;

    const shape = module.declarations.get('Settings')?.type;
    if (!shape || !ts.isTypeLiteralNode(shape)) {
        throw new Moved(`${SETTINGS} has no "type Settings = { ... }" to read`);
    }

    const defaults = module.consts.get('defaultValues');
    if (!defaults || !ts.isObjectLiteralExpression(defaults)) {
        throw new Moved(`${SETTINGS} has no "defaultValues" object to read`);
    }

    const written = new Map();
    for (const property of defaults.properties) {
        if (!ts.isPropertyAssignment(property)) {
            throw new Unreadable(`defaultValues: cannot read "${property.getText(file)}"`);
        }
        written.set(propertyName(property.name, file), property.initializer);
    }

    const scope = { module, appRoot, verified: new Set() };
    const values = new Map();

    for (const member of shape.members) {
        if (!ts.isPropertySignature(member) || !member.type) {
            throw new Unreadable(`Settings: cannot read "${member.getText(file)}"`);
        }

        const key = propertyName(member.name, file);
        const initializer = written.get(key);
        let value;
        try {
            value = initializer ? evaluate(initializer, scope) : NONE;
            plainJson(value === PLATFORM || value === NONE ? null : value);
        } catch (error) {
            throw new Unreadable(`the default of ${key}: ${error.message}`);
        }
        values.set(key, { type: member.type.getText(file).replace(/\s+/g, ' '), value });
    }

    const normalize = normalizer(scope, values);
    return [...values]
        .map(([key, { type, value }]) => entry(key, type, value, normalize))
        .sort((a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
}

/** One manifest entry: the default as the app holds it, and the form the plugin sends. */
function entry(key, type, value, normalize) {
    // null reads as "nothing chosen", which is what the first manifest recorded for
    // home and the two language keys, so it is no default rather than a default of null.
    const none = value === NONE || value === null || value === undefined;
    const platform = value === PLATFORM;
    const reshaped = RESHAPED[key];

    if (!reshaped && isKeyValue(value)) {
        throw new Unreadable(
            `${key} defaults to { key, value }, which normalizePluginValue rebuilds from a `
            + 'scalar: add it to RESHAPED with the form the plugin has to send');
    }

    let wireDefault = null;
    if (reshaped && !none && !platform) {
        wireDefault = reshaped.wire(value);
        // The plugin's serializer leaves a null value out, so the app is handed nothing.
        const sent = wireDefault === null ? undefined : wireDefault;
        const back = normalize(key, sent);
        if (JSON.stringify(back) !== JSON.stringify(value)) {
            throw new Unreadable(
                `${key}: the plugin would send ${JSON.stringify(sent) ?? 'nothing'}, which `
                + `normalizePluginValue turns into ${JSON.stringify(back) ?? 'nothing'}, not the `
                + `app's default ${JSON.stringify(value)}: RESHAPED is out of date`);
        }
    }

    return {
        key,
        type,
        default: none || platform ? null : value,
        hasDefault: !none && !platform,
        noDefaultReason: platform ? 'platform' : none ? 'none' : null,
        wireDefault,
        wireNote: reshaped ? reshaped.note : null,
    };
}

/** A `{ key, value }` object, which normalizePluginValue rebuilds from a scalar. */
const isKeyValue = (value) =>
    isPlainObject(value) && hasOwn(value, 'key') && hasOwn(value, 'value');

/** An object literal, as opposed to an array, a class instance or a module. */
const isPlainObject = (value) =>
    typeof value === 'object' && value !== null && !Array.isArray(value)
    && [Object.prototype, null].includes(Object.getPrototypeOf(value));

/** Whether a step is the holder's own, so an inherited method is never read as a value. */
const hasOwn = (holder, step) => Object.prototype.hasOwnProperty.call(Object(holder), step);

/**
 * What a default may be: what JSON carries, an undefined field of an object aside, which
 * JSON leaves out just as the app's own JSON.stringify does.
 */
function plainJson(value, where = 'it') {
    if (value === null || typeof value === 'boolean' || typeof value === 'string') return;
    if (typeof value === 'number') {
        if (!Number.isFinite(value)) throw new Unreadable(`${where} is ${value}, which JSON cannot carry`);
        return;
    }
    if (Array.isArray(value)) {
        value.forEach((item, index) => plainJson(item, `${where}[${index}]`));
        return;
    }
    if (isPlainObject(value)) {
        for (const [field, item] of Object.entries(value)) {
            if (item !== undefined) plainJson(item, `${where}.${field}`);
        }
        return;
    }
    throw new Unreadable(`${where} is a ${typeof value}, not a value JSON can carry`);
}

/**
 * The app's normalizePluginValue, run here: its source from settings.ts, given the
 * defaults just read, the names settings.ts imports from the app's own modules, and
 * nothing else.
 */
function normalizer(scope, values) {
    const { module } = scope;
    const declaration = module.declarations.get('normalizePluginValue');
    if (!declaration) {
        return () => {
            throw new Unreadable(`${SETTINGS} has no normalizePluginValue to check RESHAPED against`);
        };
    }

    const source = ['isFiniteNumber', 'normalizePluginValue']
        .map((name) => module.declarations.get(name))
        .filter(Boolean)
        .map((statement) => statement.getText(module.file).replace(/^export\s+/, ''))
        .join('\n');
    const javascript = ts.transpileModule(source, {
        compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.None },
    }).outputText;

    // Only these names exist for it, so anything else it reaches for fails here, by name,
    // rather than quietly reading something else. An imported name is read from its
    // source the first time it is asked for, the way a default is: the function only
    // touches the few its RESHAPED keys go through, and most of the rest could not be read.
    const context = {
        defaultValues: Object.fromEntries([...values].map(([name, { value: held }]) =>
            [name, held === NONE || held === PLATFORM ? undefined : held])),
        t: (text) => text,
    };
    // From the app's own modules only: a package's code is not run here, so the name is
    // missing instead, and the error says which one.
    for (const [name, { module: from, namespace }] of module.imports) {
        if (Object.hasOwn(context, name) || !(from.startsWith('@/') || from.startsWith('.'))) continue;
        let read;
        Object.defineProperty(context, name, {
            enumerable: true,
            get: () => (read ??= { value: namespace ? members(name, scope) : imported(name, [], scope) }).value,
        });
    }

    let run;
    return (key, value) => {
        try {
            run ??= vm.runInNewContext(`${javascript}\nnormalizePluginValue;`, context);
            return run(key, value);
        } catch (error) {
            if (error instanceof Unreadable) {
                throw new Unreadable(`normalizePluginValue, checking ${key}: ${error.message}`);
            }
            throw new Unreadable(`normalizePluginValue could not be run here: ${error.message}`);
        }
    };
}

/** A module imported whole, each member read from its source the first time it is asked for. */
function members(name, scope) {
    const read = new Map();
    return new Proxy({}, {
        get: (_, member) => {
            if (typeof member !== 'string') return undefined;
            if (!read.has(member)) read.set(member, imported(name, [member], scope));
            return read.get(member);
        },
    });
}

/**
 * What one expression of a module comes to, as JSON would carry it.
 *
 * Literals, arrays and objects of them, the module's own constants and enums, a value
 * imported from another module of the app or from a package, and APP_VALUES. Anything
 * else throws, and so does anything that reads Platform, which is reported as PLATFORM
 * instead of a value.
 */
function evaluate(node, scope) {
    const { file } = scope.module;

    const known = APP_VALUES[node.getText(file)];
    if (known) {
        if (!scope.verified.has(known)) {
            const changed = known.verify(scope.appRoot);
            if (changed) {
                throw new Unreadable(`APP_VALUES has "${node.getText(file)}" as ${known.value}, but ${changed}`);
            }
            scope.verified.add(known);
        }
        return known.value;
    }

    if (mentions(node, 'Platform')) {
        return PLATFORM;
    }

    switch (node.kind) {
        case ts.SyntaxKind.TrueKeyword:
            return true;
        case ts.SyntaxKind.FalseKeyword:
            return false;
        case ts.SyntaxKind.NullKeyword:
            return null;
        case ts.SyntaxKind.NumericLiteral:
            return Number(node.text);
        case ts.SyntaxKind.StringLiteral:
        case ts.SyntaxKind.NoSubstitutionTemplateLiteral:
            return node.text;
        default:
            break;
    }

    if (ts.isPrefixUnaryExpression(node) && node.operator === ts.SyntaxKind.MinusToken) {
        const operand = evaluate(node.operand, scope);
        if (typeof operand !== 'number') {
            throw new Unreadable(`cannot read "${node.getText(file)}"`);
        }
        return -operand;
    }
    // Each side is read on its own, so a constant from another module can take part.
    // Anything else, a side that is no number or one this cannot read such as Math.PI,
    // goes to runPure as before, which runs what names only built-ins and refuses the rest.
    if (ts.isBinaryExpression(node) && Object.hasOwn(ARITHMETIC, node.operatorToken.kind)) {
        const sides = readSides(node, scope);
        if (sides) {
            return ARITHMETIC[node.operatorToken.kind](...sides);
        }
    }
    if (ts.isParenthesizedExpression(node) || ts.isAsExpression(node)
        || ts.isSatisfiesExpression(node) || ts.isNonNullExpression(node)) {
        return evaluate(node.expression, scope);
    }
    if (ts.isArrayLiteralExpression(node)) {
        return node.elements.map((element) => json(evaluate(element, scope)));
    }
    if (ts.isObjectLiteralExpression(node)) {
        const object = {};
        for (const property of node.properties) {
            if (ts.isPropertyAssignment(property)) {
                object[propertyName(property.name, file)] = json(evaluate(property.initializer, scope));
            } else if (ts.isShorthandPropertyAssignment(property)) {
                object[property.name.text] = json(evaluate(property.name, scope));
            } else {
                throw new Unreadable(`cannot read "${property.getText(file)}"`);
            }
        }
        return object;
    }
    if (ts.isIdentifier(node)) {
        if (node.text === 'undefined') {
            return NONE;
        }
        if (scope.module.consts.has(node.text)) {
            return evaluate(scope.module.consts.get(node.text), scope);
        }
        if (scope.module.enums.has(node.text)) {
            return Object.fromEntries(scope.module.enums.get(node.text));
        }
        return imported(node.text, [], scope);
    }
    if (ts.isPropertyAccessExpression(node) && ts.isIdentifier(node.expression)
        && scope.module.enums.has(node.expression.text)) {
        const members = scope.module.enums.get(node.expression.text);
        if (!members.has(node.name.text)) {
            throw new Unreadable(`${node.expression.text} has no member ${node.name.text}`);
        }
        return members.get(node.name.text);
    }
    if (ts.isPropertyAccessExpression(node) || ts.isElementAccessExpression(node)) {
        const chain = accessChain(node);
        if (chain && !scope.module.consts.has(chain.root) && scope.module.imports.has(chain.root)) {
            return imported(chain.root, chain.path, scope);
        }

        const holder = evaluate(node.expression, scope);
        const step = ts.isPropertyAccessExpression(node)
            ? node.name.text
            : evaluate(node.argumentExpression, scope);
        if (typeof holder !== 'object' || holder === null || !hasOwn(holder, step)) {
            throw new Unreadable(`cannot read "${node.getText(file)}"`);
        }
        return holder[step];
    }

    return runPure(node, scope);
}

/** Both sides of an arithmetic expression when each reads as a number, or null. */
function readSides(node, scope) {
    try {
        const sides = [evaluate(node.left, scope), evaluate(node.right, scope)];
        return sides.every((side) => typeof side === 'number') ? sides : null;
    } catch (error) {
        if (error instanceof Unreadable) return null;
        throw error;
    }
}

const ARITHMETIC = {
    [ts.SyntaxKind.PlusToken]: (a, b) => a + b,
    [ts.SyntaxKind.MinusToken]: (a, b) => a - b,
    [ts.SyntaxKind.AsteriskToken]: (a, b) => a * b,
    [ts.SyntaxKind.SlashToken]: (a, b) => a / b,
    [ts.SyntaxKind.PercentToken]: (a, b) => a % b,
    [ts.SyntaxKind.AsteriskAsteriskToken]: (a, b) => a ** b,
};

// What an expression built only from literals may call on. A call like BITRATES's
// `[...].sort(...)` is run rather than read; anything reaching further is refused.
const PURE_GLOBALS = { Number, Math, String, Boolean, Array, Object, JSON };

/**
 * An expression that names nothing but its own parameters and PURE_GLOBALS, run in a
 * context holding those alone, with a time limit. Anything naming more cannot be read.
 */
function runPure(node, scope) {
    const text = node.getText(scope.module.file);
    const free = [...freeIdentifiers(node)].filter((name) => !Object.hasOwn(PURE_GLOBALS, name)
        && !['undefined', 'Infinity', 'NaN'].includes(name));
    if (free.length > 0) {
        throw new Unreadable(`cannot read "${text}"`);
    }

    const javascript = ts.transpileModule(`(${text})`, {
        compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.None },
    }).outputText;
    let result;
    try {
        result = vm.runInNewContext(javascript, { ...PURE_GLOBALS }, { timeout: 1000 });
    } catch (error) {
        throw new Unreadable(`running "${text}" failed: ${error.message}`);
    }
    // A copy made here, so what comes back is an ordinary value of this script, and
    // anything JSON cannot carry fails now.
    try {
        return structuredClone(result);
    } catch {
        throw new Unreadable(`"${text}" does not come to a value JSON can carry`);
    }
}

/** The names an expression reads that it does not bind itself. */
function freeIdentifiers(node) {
    const bound = new Set();
    const used = new Set();
    const bind = (name) => {
        if (ts.isIdentifier(name)) {
            bound.add(name.text);
        } else {
            ts.forEachChild(name, (child) => ts.isBindingElement(child) && bind(child.name));
        }
    };
    const visit = (child) => {
        if (ts.isParameter(child) || ts.isVariableDeclaration(child)) {
            bind(child.name);
        }
        if (ts.isIdentifier(child)) {
            const { parent } = child;
            const isName = (ts.isPropertyAccessExpression(parent) && parent.name === child)
                || (ts.isPropertyAssignment(parent) && parent.name === child)
                || ((ts.isParameter(parent) || ts.isVariableDeclaration(parent) || ts.isBindingElement(parent))
                    && (parent.name === child || parent.propertyName === child));
            if (!isName) {
                used.add(child.text);
            }
        }
        ts.forEachChild(child, visit);
    };
    visit(node);
    return new Set([...used].filter((name) => !bound.has(name)));
}

/** A value placed inside an array or an object, where a missing one is a hole, not "no default". */
const json = (value) => {
    if (value === PLATFORM) {
        throw new Unreadable('a value that depends on the platform, inside another value');
    }
    return value === NONE ? undefined : value;
};

/**
 * A value one module imports: read from the source when it comes from the app, loaded
 * when it comes from a package.
 */
function imported(name, steps, scope) {
    const source = scope.module.imports.get(name);
    if (!source) {
        throw new Unreadable(`"${name}" is neither declared in ${path.basename(scope.module.path)} nor imported`);
    }
    const shown = [name, ...steps].join('.');

    let value;
    let rest = [...steps];
    if (source.module.startsWith('@/') || source.module.startsWith('.')) {
        const other = appModule(source.module, scope);
        const exported = source.namespace ? rest.shift() : source.name;
        const inner = { ...scope, module: other };
        if (other.consts.has(exported)) {
            value = evaluate(other.consts.get(exported), inner);
        } else if (other.enums.has(exported)) {
            value = Object.fromEntries(other.enums.get(exported));
        } else {
            throw new Unreadable(`${source.module} has no "${exported}" this script can read, for ${shown}`);
        }
        if (value === PLATFORM) {
            throw new Unreadable(`${shown} depends on the platform in ${source.module}: read it there and add it to APP_VALUES`);
        }
    } else {
        value = loadPackage(source.module, scope.appRoot);
        if (!source.namespace) {
            rest.unshift(source.name);
        }
    }

    for (const step of rest) {
        if (value === null || value === undefined || !hasOwn(value, step)) {
            throw new Unreadable(`${source.module} has no ${shown}`);
        }
        value = value[step];
    }
    return value;
}

/** A module of the app, found the way the app's own `@/` and relative imports resolve. */
function appModule(specifier, scope) {
    const base = specifier.startsWith('@/')
        ? path.join(scope.appRoot, specifier.slice(2))
        : path.resolve(path.dirname(scope.module.path), specifier);
    for (const candidate of [`${base}.ts`, `${base}.tsx`, path.join(base, 'index.ts'), path.join(base, 'index.tsx')]) {
        if (fs.existsSync(candidate)) {
            return readModule(candidate, fs.readFileSync(candidate, 'utf8'));
        }
    }
    throw new Unreadable(`cannot find ${specifier} in the checkout`);
}

/** A package from the checkout's node_modules, or one file of it when its entry point pulls in React Native. */
function loadPackage(name, appRoot, file) {
    try {
        if (file) {
            const manifest = require.resolve(`${name}/package.json`, { paths: [appRoot] });
            return require(path.join(path.dirname(manifest), file));
        }
        return require(require.resolve(name, { paths: [appRoot] }));
    } catch (error) {
        throw new Unreadable(`cannot load ${name} from the checkout: ${error.message}`);
    }
}

/**
 * `A.b.c` or `A.b[0]` as its root identifier and the steps after it, or null when the
 * chain goes through anything else.
 */
function accessChain(node) {
    const steps = [];
    let current = node;
    while (ts.isPropertyAccessExpression(current) || ts.isElementAccessExpression(current)) {
        if (ts.isPropertyAccessExpression(current)) {
            steps.unshift(current.name.text);
        } else if (ts.isNumericLiteral(current.argumentExpression) || ts.isStringLiteral(current.argumentExpression)) {
            steps.unshift(current.argumentExpression.text);
        } else {
            return null;
        }
        current = current.expression;
    }
    return ts.isIdentifier(current) ? { root: current.text, path: steps } : null;
}

/** The values one import declaration brings in, by local name. Type-only imports bring none. */
function recordImports(statement, imports) {
    const clause = statement.importClause;
    if (!clause || clause.isTypeOnly) {
        return;
    }
    const module = statement.moduleSpecifier.text;
    if (clause.name) {
        imports.set(clause.name.text, { module, name: 'default' });
    }
    if (clause.namedBindings && ts.isNamespaceImport(clause.namedBindings)) {
        imports.set(clause.namedBindings.name.text, { module, namespace: true });
    } else if (clause.namedBindings) {
        for (const element of clause.namedBindings.elements) {
            if (!element.isTypeOnly) {
                imports.set(element.name.text, { module, name: (element.propertyName ?? element.name).text });
            }
        }
    }
}

/**
 * An enum's members and values, in TypeScript's own numbering: a member without an
 * initializer is one more than the member before it, and the first is 0.
 */
function enumValues(declaration, file) {
    const members = new Map();
    let next = 0;
    for (const member of declaration.members) {
        let value;
        if (!member.initializer) {
            value = next;
        } else if (ts.isStringLiteral(member.initializer)) {
            value = member.initializer.text;
        } else if (ts.isNumericLiteral(member.initializer)) {
            value = Number(member.initializer.text);
        } else if (ts.isPrefixUnaryExpression(member.initializer)
            && member.initializer.operator === ts.SyntaxKind.MinusToken
            && ts.isNumericLiteral(member.initializer.operand)) {
            value = -Number(member.initializer.operand.text);
        } else {
            throw new Unreadable(`cannot read the enum member "${member.getText(file)}"`);
        }
        members.set(propertyName(member.name, file), value);
        next = typeof value === 'number' ? value + 1 : NaN;
    }
    return members;
}

/** The text of a property or member name, which may be written quoted. */
function propertyName(name, file) {
    if (ts.isIdentifier(name) || ts.isStringLiteral(name) || ts.isNumericLiteral(name)) {
        return name.text;
    }
    throw new Unreadable(`cannot read the name "${name.getText(file)}"`);
}

/** Whether an expression names an identifier anywhere inside it. */
function mentions(node, identifier) {
    let found = false;
    const visit = (child) => {
        if (found) return;
        if (ts.isIdentifier(child) && child.text === identifier) {
            found = true;
            return;
        }
        ts.forEachChild(child, visit);
    };
    visit(node);
    return found;
}

/**
 * The names other than its own that the app reads each setting under, found by running
 * the app's own readIntegrationBlocks rather than by reading it.
 *
 * Two kinds today, both for Seerr: the flat keys still spelt jellyseerr, which every
 * earlier app reads and the plugin still sends, and the seerr block. The old names tried
 * are the ones the app lists in LEGACY_SEERR_SETTINGS and the ones the manifest had
 * before, so a renamed export does not drop them in silence. A name the app no longer
 * reads is not found, leaves the manifest, and SettingsParityTests then fails on the
 * plugin still declaring it.
 *
 * @param {object} overrides The app's utils/atoms/settingsOverrides.ts, loaded.
 * @param {string[]} before The flat names the manifest listed until now.
 * @returns {Map<string, string[]>} Setting key to its other names, sorted.
 */
function readWireNames(overrides, before = []) {
    const { LEGACY_SEERR_SETTINGS: legacy, readIntegrationBlocks: read } = overrides;
    if (typeof read !== 'function') {
        throw new Unreadable(
            `${OVERRIDES} has no readIntegrationBlocks. If the app has stopped reading the `
            + 'seerr block, this script has to be changed to say so; it does not assume it');
    }

    const names = new Map();
    const add = (key, name) => names.set(key, [...new Set([...(names.get(key) ?? []), name])].sort());

    const listed = (legacy ?? []).map(([old]) => old);
    for (const old of new Set([...listed, ...before])) {
        // Handed on under its own name is not read: the name feeds nothing.
        const probe = `probe:${old}`;
        const keys = Object.entries(read({ [old]: { value: probe } }) ?? {})
            .filter(([key, setting]) => key !== old && setting?.value === probe)
            .map(([key]) => key);
        if (keys.length > 1 || (keys.length === 0 && listed.includes(old))) {
            throw new Unreadable(`readIntegrationBlocks fills ${keys.length} settings from ${old}, not one`);
        }
        if (keys.length === 1) {
            add(keys[0], old);
        }
    }

    // The block answers whichever field the app asks it for, with the field's own name,
    // so what comes back says which setting each field fills. Asking for its list of
    // fields instead has no answer here, and stops the run.
    const block = new Proxy({}, {
        get: (_, field) => (typeof field === 'string' ? { value: `seerr.${field}` } : undefined),
        has: (_, field) => typeof field === 'string',
        getOwnPropertyDescriptor: (_, field) => (typeof field === 'string'
            ? { value: { value: `seerr.${field}` }, enumerable: true, configurable: true, writable: true }
            : undefined),
        ownKeys: () => {
            throw new Unreadable(
                'readIntegrationBlocks lists the fields of the seerr block, and this script can '
                + 'only see the fields it asks for by name: read the function and extend the probe');
        },
    });
    let fromBlock = 0;
    for (const [key, setting] of Object.entries(read({ seerr: block }) ?? {})) {
        if (typeof setting?.value === 'string' && setting.value.startsWith('seerr.')) {
            add(key, setting.value);
            fromBlock += 1;
        }
    }
    if (fromBlock === 0) {
        throw new Unreadable('readIntegrationBlocks no longer reads a seerr block the way this script asks it to');
    }

    return names;
}

/**
 * The values the app offers for each setting it picks from a list, read from the list's
 * source the way a default is.
 *
 * Sorted by value. The app sorts its list by label in the collation of the device's own
 * language, so there is no one order to record, and a manifest written on a machine set
 * to another language would otherwise differ from this one by its order alone.
 *
 * @param {string} appRoot The checkout.
 * @param {Set<string>} keys The settings the app has. One in CHOICES the app no longer
 *     has is skipped: the plugin still declares it, and SettingsParityTests fails on that.
 * @param {Array<object>|null} manifest The entries of the app's manifest. With them the
 *     screens are not checked, and a screen gone with its own list leaves nothing to read.
 * @returns {Map<string, Array<{value: string, label: string}>>} Setting key to its values.
 */
function readChoices(appRoot, keys, manifest) {
    const choices = new Map();

    for (const [key, choice] of Object.entries(CHOICES)) {
        const { file, name, offeredBy, translated } = choice;
        if (!keys.has(key)) {
            continue;
        }

        const specifier = `@/${file.replace(/\.tsx?$/, '')}`;
        for (const screen of manifest ? [] : offeredBy) {
            const where = path.join(appRoot, screen);
            if (!fs.existsSync(where)) {
                throw new Unreadable(`${screen}, which CHOICES says offers ${name} for ${key}, is not in the checkout`);
            }
            const source = fs.readFileSync(where, 'utf8');
            const brought = readModule(where, source).imports.get(name);
            // A screen that defines the list itself has nothing to import it from.
            if (screen !== file && (brought?.module !== specifier || brought.name !== name)) {
                throw new Unreadable(`${screen} no longer imports ${name} from ${specifier}, so it may not offer it for ${key}`);
            }
            if (!new RegExp(`\\b${key}\\s*:`).test(source)) {
                throw new Unreadable(`${screen} no longer writes ${key}, so it may not offer ${name} for it`);
            }
        }

        const where = path.join(appRoot, file);
        if (manifest && goneWithItsScreen(appRoot, choice)) {
            const said = manifest.find((one) => one.key === key)?.options;
            if (!said) {
                throw new Unreadable(`${APP_MANIFEST}: ${key} has no options, and ${file}, which held its list, is gone`);
            }
            choices.set(key, said);
            continue;
        }
        const module = readModule(where, fs.readFileSync(where, 'utf8'));
        if (!module.consts.has(name)) {
            throw new Unreadable(`${file} has no "${name}" to read the values of ${key} from`);
        }
        let list;
        try {
            list = evaluate(module.consts.get(name), { module, appRoot, verified: new Set() });
        } catch (error) {
            throw error instanceof Unreadable ? new Unreadable(`${name} in ${file}: ${error.message}`) : error;
        }
        if (translated) {
            if (!isPlainObject(list)) {
                throw new Unreadable(`${name} in ${file} is not a record of translation keys`);
            }
            list = Object.entries(list).map(([value, label]) => ({ value, label: english(appRoot, String(label)) }));
        }
        choices.set(key, choiceList(list, `${name} in ${file}`));
    }

    return choices;
}

/** A list of `{ label, value }` pairs of strings, each value once, sorted by value. */
function choiceList(list, where) {
    if (!Array.isArray(list) || list.length === 0) {
        throw new Unreadable(`${where} is not a list of choices`);
    }

    const seen = new Set();
    return list
        .map((item, index) => {
            if (!isPlainObject(item) || typeof item.value !== 'string' || item.value === ''
                || typeof item.label !== 'string' || item.label === '') {
                throw new Unreadable(`${where}[${index}] is not a { label, value } pair of strings`);
            }
            if (seen.has(item.value)) {
                throw new Unreadable(`${where} offers ${item.value} twice`);
            }
            seen.add(item.value);
            return { value: item.value, label: item.label };
        })
        .sort((a, b) => (a.value < b.value ? -1 : a.value > b.value ? 1 : 0));
}

/**
 * The manifest as the app's TypeScript gives it: the reading this script did before the
 * app committed a manifest of its own.
 *
 * @param {string} appRoot The checkout.
 * @param {object} [options] `before`: the manifest until now, whose old names are tried.
 *     `manifest`: the entries of the app's manifest, when it has one.
 * @returns {Array<object>} The entries, in the order they are written.
 */
function readTypeScript(appRoot, { before = [], manifest = null } = {}) {
    const entries = readSettings(fs.readFileSync(path.join(appRoot, SETTINGS), 'utf8'), appRoot);
    const oldNames = before.flatMap((one) => one.wireNames ?? []).filter((name) => !name.includes('.'));
    const wireNames = readWireNames(require(path.join(appRoot, OVERRIDES)), oldNames);

    const keys = new Set(entries.map((one) => one.key));
    for (const key of wireNames.keys()) {
        if (!keys.has(key)) {
            throw new Unreadable(`readIntegrationBlocks fills ${key}, which Settings does not have`);
        }
    }
    const choices = readChoices(appRoot, keys, manifest);

    return entries.map((one) => ({
        ...one,
        ...(wireNames.has(one.key) ? { wireNames: wireNames.get(one.key) } : {}),
        ...(choices.has(one.key) ? { options: choices.get(one.key) } : {}),
    }));
}

// The settings manifest the app commits. Each of its settings starts with the fields this
// repository's file holds, the same names and meaning, and goes on with fields for the
// app's own screens, which this file leaves out. A new schema comes here first.
const APP_MANIFEST = path.join('utils', 'settings', 'settings-manifest.json');
const APP_MANIFEST_SCHEMA = 1;
const FIELDS = ['key', 'type', 'default', 'hasDefault', 'noDefaultReason', 'wireDefault', 'wireNote'];
// Written only on the settings that have them.
const FIELDS_WHERE_THEY_EXIST = ['wireNames', 'options'];

class Disagreement extends Error {}

const byKey = (a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0);

/** The app's own manifest, or null when the checkout has none. */
function loadAppManifest(appRoot) {
    const where = path.join(appRoot, APP_MANIFEST);
    if (!fs.existsSync(where)) {
        return null;
    }

    let manifest;
    try {
        manifest = JSON.parse(fs.readFileSync(where, 'utf8'));
    } catch (error) {
        throw new Unreadable(`${APP_MANIFEST} is not JSON: ${error.message}`);
    }
    // An unknown schema stops the run rather than fall back on the TypeScript, which the
    // app may have stopped keeping in step.
    const schema = isPlainObject(manifest) ? manifest.schema : undefined;
    if (schema !== APP_MANIFEST_SCHEMA) {
        throw new Unreadable(
            `${APP_MANIFEST} is schema ${JSON.stringify(schema) ?? 'nothing'}, and this script reads schema `
            + `${APP_MANIFEST_SCHEMA}: teach it the new schema first`);
    }
    if (!Array.isArray(manifest.settings)) {
        throw new Unreadable(`${APP_MANIFEST} has no list of settings`);
    }
    return manifest;
}

/**
 * The settings the app no longer reads and the plugin still serves to older apps, sorted by
 * key: each with the default those apps use and why the app dropped it.
 *
 * @param {string} appRoot The checkout.
 * @returns {Array<object>|null} The settings, or null when the checkout has no manifest.
 */
function readRetired(appRoot) {
    const manifest = loadAppManifest(appRoot);
    if (!manifest) {
        return null;
    }

    const { retired, settings } = manifest;
    const isText = (value) => typeof value === 'string' && value !== '';
    if (!Array.isArray(retired) || new Set(retired.map((one) => one?.key)).size !== retired.length
        || !retired.every((one) => isPlainObject(one) && isText(one.key) && isText(one.reason) && hasOwn(one, 'default'))) {
        throw new Unreadable(`${APP_MANIFEST}: retired is not a list of { key, default, reason }, each key once`);
    }
    const back = retired.find((one) => settings.some((setting) => setting?.key === one.key));
    if (back) {
        throw new Unreadable(`${APP_MANIFEST}: ${back.key} is retired and still a setting`);
    }
    return retired.map((one) => ({ key: one.key, default: one.default, reason: one.reason })).sort(byKey);
}

/**
 * This repository's file as the app's manifest gives it: each setting's first fields, in
 * their order, sorted by key.
 *
 * @param {string} appRoot The checkout.
 * @returns {Array<object>|null} The entries, or null when the checkout has no manifest.
 */
function readAppManifest(appRoot) {
    const manifest = loadAppManifest(appRoot);
    if (!manifest) {
        return null;
    }

    const seen = new Set();
    return manifest.settings
        .map((setting, index) => {
            if (!isPlainObject(setting) || typeof setting.key !== 'string' || setting.key === '') {
                throw new Unreadable(`${APP_MANIFEST}: settings[${index}] has no key`);
            }
            const { key } = setting;
            if (seen.has(key)) {
                throw new Unreadable(`${APP_MANIFEST} lists ${key} twice`);
            }
            seen.add(key);

            const entry = {};
            for (const field of FIELDS) {
                if (!hasOwn(setting, field)) {
                    throw new Unreadable(`${APP_MANIFEST}: ${key} has no ${field}`);
                }
                if (!FIELD_KINDS[field](setting[field])) {
                    throw new Unreadable(`${APP_MANIFEST}: ${key}.${field} is ${JSON.stringify(setting[field])}`);
                }
                entry[field] = setting[field];
            }
            // Written as the TypeScript reading writes them, which is what SettingsParityTests reads.
            if (setting.wireNames !== undefined && setting.wireNames !== null) {
                entry.wireNames = wireNameList(setting.wireNames, `${APP_MANIFEST}: ${key}.wireNames`);
            }
            if (setting.options !== undefined && setting.options !== null) {
                entry.options = choiceList(setting.options, `${APP_MANIFEST}: ${key}.options`);
            } else if (setting.value?.kind === 'enum') {
                entry.values = offeredValues(setting, `${APP_MANIFEST}: ${key}`);
            }
            return entry;
        })
        .sort(byKey);
}

// What each of the first fields may hold. `default` and `wireDefault` may hold any value.
const FIELD_KINDS = {
    key: (value) => typeof value === 'string',
    type: (value) => typeof value === 'string' && value !== '',
    default: () => true,
    hasDefault: (value) => typeof value === 'boolean',
    noDefaultReason: (value) => [null, 'none', 'platform'].includes(value),
    wireDefault: () => true,
    wireNote: (value) => value === null || typeof value === 'string',
};

/**
 * What the app offers for a setting it types as an enum, sorted: its values, without the ones
 * its own screen never offers. Only the app's manifest has them, so the two readings are not
 * compared on it.
 */
function offeredValues({ value: { members }, control }, where) {
    const oneType = Array.isArray(members)
        && ['string', 'number'].some((type) => members.every((member) => typeof member === type));
    if (!oneType || members.length === 0 || new Set(members).size !== members.length) {
        throw new Unreadable(`${where}.value.members is ${JSON.stringify(members)}, not strings or numbers, each once`);
    }
    const never = control?.unoffered?.values ?? [];
    if (!Array.isArray(never) || never.some((member) => !members.includes(member))) {
        throw new Unreadable(`${where}.control.unoffered is not a list of its values`);
    }
    return members.filter((member) => !never.includes(member)).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
}

/** The entries with the enum values they had before, for a checkout whose manifest cannot give them. */
function keepValues(entries, before) {
    const values = new Map(before.filter((one) => one.values).map((one) => [one.key, one.values]));
    return entries.map((entry) => (values.has(entry.key) && !entry.options ? { ...entry, values: values.get(entry.key) } : entry));
}

/** A setting's other names: strings, each once, sorted. */
function wireNameList(names, where) {
    if (!Array.isArray(names) || names.length === 0
        || names.some((name) => typeof name !== 'string' || name === '')
        || new Set(names).size !== names.length) {
        throw new Unreadable(`${where} is not a list of names, each once`);
    }
    return [...names].sort();
}

/** Where two readings of the app part, one line per setting or field. */
function disagreements(fromManifest, fromTypeScript) {
    const manifest = new Map(fromManifest.map((one) => [one.key, one]));
    const typescript = new Map(fromTypeScript.map((one) => [one.key, one]));
    const keys = [...new Set([...manifest.keys(), ...typescript.keys()])].sort();

    const lines = [];
    for (const key of keys) {
        if (!typescript.has(key)) {
            lines.push(`${key}: in the manifest only`);
        } else if (!manifest.has(key)) {
            lines.push(`${key}: in the TypeScript only`);
        } else {
            for (const field of [...FIELDS, ...FIELDS_WHERE_THEY_EXIST]) {
                const said = JSON.stringify(manifest.get(key)[field]) ?? 'nothing';
                const read = JSON.stringify(typescript.get(key)[field]) ?? 'nothing';
                if (said !== read) {
                    lines.push(`${key}.${field}: ${said} in the manifest, ${read} in the TypeScript`);
                }
            }
        }
    }
    return lines;
}

/**
 * What one checkout of the app says, and where it was read.
 *
 * The app's manifest when it has one, checked against its TypeScript until settings.ts no
 * longer holds the settings. The TypeScript alone when there is no manifest, as before.
 *
 * @param {string} appRoot The checkout.
 * @param {object} [options] `before`: the manifest until now, whose old names are tried.
 * @returns {{entries: Array<object>, from: 'manifest'|'typescript', checked: boolean, note: string|null}}
 *     `checked` when both were read and agree; `note` says why the TypeScript was not read, or
 *     which lists it no longer has.
 */
function readApp(appRoot, { before = [] } = {}) {
    const fromManifest = readAppManifest(appRoot);
    const hasTypeScript = fs.existsSync(path.join(appRoot, SETTINGS));

    if (!fromManifest) {
        if (!hasTypeScript) {
            throw new Unreadable(`the checkout has neither ${APP_MANIFEST} nor ${SETTINGS}: is it the app?`);
        }
        const entries = keepValues(readTypeScript(appRoot, { before }), before);
        return { entries, from: 'typescript', checked: false, note: null };
    }

    const alone = (note) => ({ entries: fromManifest, from: 'manifest', checked: false, note });
    if (!hasTypeScript) {
        return alone(`${SETTINGS} is not in the checkout`);
    }
    let fromTypeScript;
    try {
        fromTypeScript = readTypeScript(appRoot, { before, manifest: fromManifest });
    } catch (error) {
        // The app moves its settings into the registry before this script drops the
        // TypeScript reading. That move ends the reading; anything else that stops it is a
        // break to see, so it stops the run as it did before the manifest.
        if (!(error instanceof Moved)) throw error;
        return alone(`the TypeScript no longer holds the settings: ${error.message}`);
    }

    const parted = disagreements(fromManifest, fromTypeScript);
    if (parted.length > 0) {
        throw new Disagreement(
            `${APP_MANIFEST} and the app's TypeScript disagree, so neither is taken:\n`
            + parted.map((line) => `  ${line}`).join('\n'));
    }
    const gone = Object.keys(CHOICES)
        .filter((key) => fromManifest.some((one) => one.key === key) && goneWithItsScreen(appRoot, CHOICES[key]));
    const note = gone.length > 0 ? `the list of ${gone.join(', ')} was not compared, its screen is gone` : null;
    return { entries: fromManifest, from: 'manifest', checked: true, note };
}

/**
 * The manifest for one checkout of the app.
 *
 * @param {string} appRoot The checkout.
 * @param {object} [options] `before`: the manifest until now, whose old names are tried.
 * @returns {Array<object>} The entries, in the order they are written.
 */
const buildManifest = (appRoot, options) => readApp(appRoot, options).entries;

// The oldest version told apart. Before it, some versions of the app have no tag.
const FLOOR = '0.54.1';

const isVersion = (text) => /^\d+\.\d+\.\d+$/.test(text);

/** Two x.y.z versions, compared as numbers. */
function compareVersions(a, b) {
    const [left, right] = [a, b].map((version) => version.split('.').map(Number));
    const at = left.findIndex((part, index) => part !== right[index]);
    return at < 0 ? 0 : left[at] - right[at];
}

/** What git answers in the checkout, or null when it refuses. */
function git(appRoot, ...args) {
    // Git sets these for a hook, and they would win over -C: the answer would be another repository's.
    const {
        GIT_DIR, GIT_WORK_TREE, GIT_INDEX_FILE, GIT_COMMON_DIR, GIT_OBJECT_DIRECTORY, GIT_ALTERNATE_OBJECT_DIRECTORIES,
        ...env
    } = process.env;
    try {
        return execFileSync('git', ['-C', appRoot, ...args], { encoding: 'utf8', env, maxBuffer: 1 << 26, stdio: ['ignore', 'pipe', 'ignore'] });
    } catch {
        return null;
    }
}

/** One file of the app at a tag, or null when it is not there. Git wants forward slashes, on Windows too. */
const fileAt = (appRoot, tag, file) => git(appRoot, 'show', `${tag}:${file.replaceAll(path.sep, '/')}`);

/** Every name one tag of the app reads a setting under: from its manifest, or its TypeScript before there was one. */
function namesAt(appRoot, tag) {
    const manifest = fileAt(appRoot, tag, APP_MANIFEST);
    if (manifest !== null) {
        const { settings } = JSON.parse(manifest);
        return new Set(settings.flatMap(({ key, wireNames }) => [key, ...(wireNames ?? [])]));
    }

    const source = fileAt(appRoot, tag, SETTINGS);
    const module = source === null ? null : readModule(SETTINGS, source);
    const shape = module?.declarations.get('Settings')?.type;
    if (!shape || !ts.isTypeLiteralNode(shape)) {
        throw new Unreadable(`${tag} has neither ${APP_MANIFEST} nor a "type Settings = { ... }" in ${SETTINGS}`);
    }
    return new Set(shape.members.map((member) => propertyName(member.name, module.file)));
}

/**
 * Which versions of the app read each setting, from its tags.
 *
 * @param {string} appRoot The checkout, with its tags.
 * @param {Array<object>} entries The settings develop reads, with their other names.
 * @param {Array<object>} retired The settings develop no longer reads.
 * @returns {{floor: string, latest: string, since: object, until: object}} `since`: the first
 *     version that reads each setting, null when the floor already did. `until`: the first that
 *     no longer reads a retired one. `latest` is the last tag, and ">latest" stands for a
 *     develop that carries no version of its own yet.
 */
function readVersions(appRoot, entries, retired) {
    const tagged = (git(appRoot, 'tag', '--list', 'v*') ?? '').split('\n')
        .map((tag) => tag.trim().slice(1))
        .filter((version) => isVersion(version) && compareVersions(version, FLOOR) >= 0)
        .sort(compareVersions);
    // Without them every setting would come out as new, and nothing would say it is wrong.
    if (tagged[0] !== FLOOR) {
        throw new Unreadable(`the checkout has no tag v${FLOOR}, so the versions cannot be read: fetch the app's tags`);
    }

    const latest = tagged.at(-1);
    const develop = JSON.parse(fs.readFileSync(path.join(appRoot, 'app.json'), 'utf8')).expo?.version;
    if (typeof develop !== 'string' || !isVersion(develop)) {
        throw new Unreadable(`app.json has ${JSON.stringify(develop) ?? 'nothing'} for a version, not x.y.z`);
    }

    const versions = [...tagged, compareVersions(develop, latest) > 0 ? develop : `>${latest}`];
    const names = tagged.map((version) => namesAt(appRoot, `v${version}`));
    const reads = ({ key, wireNames = [] }) => names.map((held) => [key, ...wireNames].some((name) => held.has(name)));

    return {
        floor: FLOOR,
        latest,
        since: Object.fromEntries(entries.map((entry) => {
            const lacking = reads(entry).lastIndexOf(false);
            return [entry.key, lacking < 0 ? null : versions[lacking + 1]];
        })),
        until: Object.fromEntries(retired.map((entry) => [entry.key, versions[reads(entry).lastIndexOf(true) + 1]])),
    };
}

/** The file as it is written: two spaces, and a final newline. */
const serialize = (entries) => `${JSON.stringify(entries, null, 2)}\n`;

/**
 * What a run says it read. Under GitHub Actions, the manifest taken alone is also a
 * warning on the run, since a check that passes is rarely opened.
 */
function report({ from, checked, note }, { githubActions = false } = {}) {
    if (from === 'typescript') {
        return [`Read from the app's TypeScript: the checkout has no ${APP_MANIFEST}, so the values of the enums and the retired settings stay as they were`];
    }
    if (checked) {
        return [`Read from ${APP_MANIFEST}, schema ${APP_MANIFEST_SCHEMA}, and the TypeScript agrees${note ? `; ${note}` : ''}`];
    }
    const lines = [`Read from ${APP_MANIFEST}, schema ${APP_MANIFEST_SCHEMA}, alone: ${note}`];
    if (githubActions) {
        // A workflow command's message escapes these three, or a newline ends it.
        const message = note.replace(/%/g, '%25').replace(/\r/g, '%0D').replace(/\n/g, '%0A');
        lines.push(`::warning title=The app's TypeScript was not read::${message}`);
    }
    return lines;
}

if (require.main === module) {
    const appRoot = process.argv[2];
    if (!appRoot) {
        console.error('Usage: bun scripts/app-settings-manifest.js <path to a streamyfin checkout>');
        process.exit(2);
    }

    const before = fs.existsSync(MANIFEST) ? JSON.parse(fs.readFileSync(MANIFEST, 'utf8')) : [];
    const reading = readApp(path.resolve(appRoot), { before });
    const { entries } = reading;
    const retired = readRetired(path.resolve(appRoot));
    const versions = readVersions(path.resolve(appRoot), entries, retired ?? JSON.parse(fs.readFileSync(RETIRED, 'utf8')));
    fs.writeFileSync(MANIFEST, serialize(entries));
    fs.writeFileSync(VERSIONS, serialize(versions));
    if (retired) {
        fs.writeFileSync(RETIRED, serialize(retired));
    }
    for (const line of report(reading, { githubActions: process.env.GITHUB_ACTIONS === 'true' })) {
        console.log(line);
    }

    const was = new Map(before.map((one) => [one.key, JSON.stringify(one)]));
    const now = new Map(entries.map((one) => [one.key, JSON.stringify(one)]));
    for (const [key] of now) if (!was.has(key)) console.log(`+ ${key}`);
    for (const [key] of was) if (!now.has(key)) console.log(`- ${key}`);
    for (const [key, text] of now) if (was.has(key) && was.get(key) !== text) console.log(`~ ${key}`);
    console.log(`${entries.length} settings written to ${path.relative(process.cwd(), MANIFEST)}`);
    if (retired) {
        console.log(`${retired.length} retired settings written to ${path.relative(process.cwd(), RETIRED)}`);
    }
    console.log(`their versions, up to ${versions.latest}, written to ${path.relative(process.cwd(), VERSIONS)}`);
}

module.exports = {
    buildManifest, Disagreement, readApp, readRetired, readSettings, readVersions, readWireNames, report, serialize,
    Unreadable,
};
