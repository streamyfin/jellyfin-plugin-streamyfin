// Keeps Resources/Pages.resx, the English texts Crowdin translates for the admin pages, in step
// with the pages: every t("…") and later("…") of their scripts, the texts of their HTML and the
// home screens the Home tab offers to start from.
//
//   bun scripts/page-texts.js           says what differs, and exits 1 when something does
//   bun scripts/page-texts.js --write   rewrites the file
//
// What the server describes to the pages, the settings and the events, is Settings.resx, which
// PageTextsTests keeps.

import fs from "node:fs";
import path from "node:path";
import ts from "typescript";

const ROOT = path.join(import.meta.dir, "..");
const PAGES = path.join(ROOT, "Jellyfin.Plugin.Streamyfin/Pages");
export const RESX = path.join(ROOT, "Jellyfin.Plugin.Streamyfin/Resources/Pages.resx");

// Where a file's texts are read, for the translators.
const TABS = {
    "Application/": "Application tab",
    "Home/": "Home tab",
    "Targeting/": "Targeting tab",
    "Notifications/": "Notifications tab",
    "Other/": "Other tab",
    "YamlEditor/": "Yaml Editor tab",
    "shared.js": "every tab",
    "settings-form.js": "the settings, on the Application and Targeting tabs",
    "home-editor.js": "Home tab",
    "home-examples.json": "Home tab, an example of a home screen",
    "own-choices.js": "Targeting tab, what a person chose for themselves",
    "wording-editor.js": "Notifications tab, Wording card",
};
const placeOf = (file) => TABS[Object.keys(TABS).find((start) => file.startsWith(start))];

const TAGS = {
    button: "button", h1: "heading", h2: "heading", option: "choice in a list", a: "link", p: "help text",
    label: "label", summary: "label", header: "heading",
};

const ATTRIBUTES = {
    "aria-label": "read by screen readers",
    placeholder: "example in an empty field",
    title: "tooltip",
};

// What a word alone does not say.
const NOTES = {
    Keys: "The names of the settings in the Yaml file, not the keys of a keyboard",
    Free: "The state of a setting left to each user, not a price",
    Set: "A setting the administrator gave a value to",
    All: "Every setting",
    Show: "Before a choice among all, set or locked, and on the button that shows a hidden password",
    Suggested: "The state of a setting whose value each user starts from and can change",
    Locked: "The state of a setting users cannot change",
    Targeting: "The tab that gives settings to a group of users or to one user",
    Wording: "The card where the administrator writes the notifications differently",
    Application: "The tab with the settings of the Streamyfin app",
    "+ Group": "Adds a group",
    "Not listed": "The setting is not in this group's list",
    "On": "A ticked box",
    "Off": "A box that is not ticked",
    "on": "A value, as in Reset to on",
    "off": "A value, as in Reset to off",
    "No app reads it yet.": "Under a setting that no version of the app reads",
    "It changes nothing for now.": "Under a setting that none of the server's devices reads",
    "Devices that run it: {count} of {total}.": "After \"Read by the app 0.56 and later.\": how many devices run such a version",
    "{first} and {second}": "Two things a file held, such as 2 group members and 1 user it targets",
};

// What a text of a script is, as far as the line around it says.
const roleOf = (call) => {
    for (let node = call; node.parent && !ts.isBlock(node.parent); node = node.parent) {
        const { parent } = node;
        if (ts.isBinaryExpression(parent) && parent.operatorToken.kind === ts.SyntaxKind.EqualsToken) {
            const role = ATTRIBUTES[parent.left.name?.text];
            if (role) return role;
        }
        if (!ts.isCallExpression(parent)) continue;
        const called = parent.expression.getText();
        const first = parent.arguments[0];
        if (called.endsWith("setAttribute") && first?.text === "aria-label") return ATTRIBUTES["aria-label"];
        if (/(?:alert|confirmed)$/.test(called)) return "message box";
        if (called === "el") return TAGS[first?.text];
    }
    return undefined;
};

// The literal a call is given: one string, or several joined with +.
const literal = (node) => {
    if (!node) return undefined;
    if (ts.isStringLiteralLike(node)) return node.text;
    if (!ts.isBinaryExpression(node) || node.operatorToken.kind !== ts.SyntaxKind.PlusToken) return undefined;
    const [left, right] = [literal(node.left), literal(node.right)];
    return left === undefined || right === undefined ? undefined : left + right;
};

const files = () => fs.readdirSync(PAGES, { recursive: true }).filter((file) => !file.startsWith("Libraries")).sort();
const scripts = () => files().filter((file) => file.endsWith(".js"));
const parsed = (file) => ts.createSourceFile(file, fs.readFileSync(path.join(PAGES, file), "utf8"), ts.ScriptTarget.Latest, true);

const inScript = (file, add) => {
    const source = parsed(file);
    const visit = (node) => {
        if (ts.isCallExpression(node) && ["t", "later"].includes(node.expression.text)) {
            const text = literal(node.arguments[0]);
            if (text !== undefined) add(text, roleOf(node));
        }
        ts.forEachChild(node, visit);
    };
    visit(source);
};

// The words an expression shows without translating them. A comparison, a condition and what a
// call is given are not shown.
const wordsIn = (node) => {
    if (ts.isCallExpression(node)) {
        return ["t", "later"].includes(node.expression.text) ? [] : wordsIn(node.expression);
    }
    if (ts.isConditionalExpression(node)) return [...wordsIn(node.whenTrue), ...wordsIn(node.whenFalse)];
    if (ts.isElementAccessExpression(node)) return wordsIn(node.expression);
    if (ts.isBinaryExpression(node) && ![ts.SyntaxKind.PlusToken, ts.SyntaxKind.BarBarToken, ts.SyntaxKind.QuestionQuestionToken]
        .includes(node.operatorToken.kind)) return [];
    const own = ts.isStringLiteralLike(node) || ts.isTemplateHead(node) || ts.isTemplateMiddleOrTemplateTail(node) ? [node.text] : [];
    const inside = [];
    ts.forEachChild(node, (child) => { inside.push(...wordsIn(child)); });
    return [...own.filter((text) => /\p{L}{2}/u.test(text)), ...inside];
};

// Where a script shows a text it does not pass through t(), as "file:line: text".
export const untranslated = () => scripts().flatMap((file) => {
    const source = parsed(file);
    const found = [];
    const check = (node) => found.push(...wordsIn(node)
        .map((text) => `${file}:${source.getLineAndCharacterOfPosition(node.getStart()).line + 1}: ${text}`));
    const visit = (node) => {
        if (ts.isBinaryExpression(node) && node.operatorToken.kind === ts.SyntaxKind.EqualsToken
            && ["textContent", "placeholder", "title"].includes(node.left.name?.text)) check(node.right);
        if (ts.isCallExpression(node)) {
            const called = node.expression.getText();
            const [first, second, third] = node.arguments;
            if (called === "el" && third) check(third);
            if (called.endsWith("setAttribute") && Object.hasOwn(ATTRIBUTES, first?.text ?? "")) check(second);
            if (/(?:alert|confirmed|createTextNode|setStatus|say)$/.test(called) && first) check(first);
        }
        ts.forEachChild(node, visit);
    };
    visit(source);
    return found;
});

// The HTML is read by the function that translates it, so the two cannot disagree.
const inHtml = (file, translateView, add) => {
    const view = document.createElement("div");
    view.innerHTML = fs.readFileSync(path.join(PAGES, file), "utf8");
    const roles = new Map([...view.querySelectorAll("*")].flatMap((element) => [
        ...Object.keys(ATTRIBUTES).map((name) => [element.getAttribute(name), ATTRIBUTES[name]]),
        ...[...element.childNodes].filter((node) => node.nodeType === 3 && node.nodeValue.trim())
            .map((node) => [node.nodeValue.replace(/\s+/g, " ").trim(), TAGS[element.localName] ?? TAGS[element.parentElement?.localName]]),
    ]));

    window.Streamyfin.translate = (text) => {
        // The name of the app, a key of the Yaml, an arrow and a cross say the same everywhere.
        if (/\p{L}/u.test(text) && text !== "Streamyfin" && !/^\w+\.\w+$/.test(text)) {
            add(text, roles.get(text) ?? "help text");
        }
    };
    translateView(view);
    delete window.Streamyfin.translate;
};

// Every text of the pages, with where it is read.
export const pageTexts = async () => {
    if (!globalThis.document) (await import("@happy-dom/global-registrator")).GlobalRegistrator.register();
    window.ApiClient ??= { getUrl: (address) => address };
    window.Streamyfin ??= { shared: true };
    const { translateView } = await import(path.join(PAGES, "shared.js"));

    const texts = new Map();
    for (const file of files()) {
        const add = (text, role) => {
            const places = texts.get(text) ?? texts.set(text, new Set()).get(text);
            places.add([placeOf(file), role].filter(Boolean).join(", "));
        };
        if (file.endsWith(".js")) inScript(file, add);
        if (file.endsWith(".html")) inHtml(file, translateView, add);
        if (file === "home-examples.json") {
            for (const example of JSON.parse(fs.readFileSync(path.join(PAGES, file), "utf8"))) {
                add(example.name, "its name");
                add(example.description, "what it holds");
                for (const { title } of example.sections) if (title) add(title, "title of a row");
            }
        }
    }
    return texts;
};

const escape = (text) => text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
const unescape = (text) => text.replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&quot;/g, "\"").replace(/&amp;/g, "&");

// The names and texts of a resx file, in its order.
export const readResx = (xml) => new Map([...xml.matchAll(/<data name="([^"]+)"[^>]*>\s*<value>(.*?)<\/value>/gs)]
    .map(([, name, value]) => [unescape(name), unescape(value)]));

// A name Crowdin and .NET know the text by: its first words, numbered when another text has them,
// since .NET compares names without case. A text already there keeps its name.
export const named = (all, before = new Map()) => {
    const texts = [...all];
    const known = new Map([...before].map(([name, text]) => [text, name]));
    const taken = new Set(texts.filter((text) => known.has(text)).map((text) => known.get(text).toLowerCase()));

    return new Map(texts.map((text) => {
        if (known.has(text)) return [text, known.get(text)];
        const words = text.match(/[A-Za-z0-9]+/g) ?? ["Text"];
        const start = words.slice(0, 6).map((word) => word[0].toUpperCase() + word.slice(1)).join("");
        let name = start;
        for (let at = 2; taken.has(name.toLowerCase()); at += 1) name = `${start}${at}`;
        taken.add(name.toLowerCase());
        return [text, name];
    }));
};

const keepOf = (text) => {
    const kept = [...new Set(text.match(/\{\w+\}|<\/?\d+>/g) ?? [])];
    return kept.length ? ` Keep ${kept.join(" ")} as written.` : "";
};

export const writeResx = (texts, before) => {
    const names = named(texts.keys(), before);
    const entries = [...texts].map(([text, places]) => `    <data name="${names.get(text)}" xml:space="preserve">
        <value>${escape(text)}</value>
        <comment>${escape([...places].join("; "))}.${escape(NOTES[text] ? ` ${NOTES[text]}.` : "")}${escape(keepOf(text))}</comment>
    </data>`);

    return `<?xml version="1.0" encoding="utf-8"?>
<!-- Written by scripts/page-texts.js from the admin pages. Change the page, then run it with write. -->
<root>
    <resheader name="resmimetype">
        <value>text/microsoft-resx</value>
    </resheader>
    <resheader name="version">
        <value>2.0</value>
    </resheader>
    <resheader name="reader">
        <value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral</value>
    </resheader>
    <resheader name="writer">
        <value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral</value>
    </resheader>

${entries.join("\n")}
</root>
`;
};

if (import.meta.main) {
    const before = fs.existsSync(RESX) ? fs.readFileSync(RESX, "utf8") : "";
    const after = writeResx(await pageTexts(), readResx(before));
    if (before === after) {
        console.log("Pages.resx says what the pages say.");
    } else if (process.argv.includes("--write")) {
        fs.writeFileSync(RESX, after);
        console.log(`Pages.resx written, ${readResx(after).size} texts.`);
    } else {
        const [was, is] = [new Set(readResx(before).values()), new Set(readResx(after).values())];
        for (const text of is) if (!was.has(text)) console.log(`+ ${text}`);
        for (const text of was) if (!is.has(text)) console.log(`- ${text}`);
        console.log("Pages.resx differs from the pages: bun scripts/page-texts.js --write");
        process.exitCode = 1;
    }
}
