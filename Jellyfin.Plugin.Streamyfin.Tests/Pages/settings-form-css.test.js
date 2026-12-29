// The stylesheet the settings form ships, read as the browser parses it. Only rules whose
// absence nobody would notice in a unit test of the page's script are checked here.
import { describe, expect, test } from "bun:test";
import { readFileSync } from "node:fs";
import { join } from "node:path";

const css = readFileSync(join(import.meta.dir, "../../Jellyfin.Plugin.Streamyfin/Pages/settings-form.css"), "utf8");
const sheet = new CSSStyleSheet();
sheet.replaceSync(css);
const rules = [...sheet.cssRules];
const rule = (selector) => rules.find((r) => r.selectorText === selector);

describe("a number field", () => {
    // The browser draws its up and down arrows inside the field, against the
    // right-aligned digits: on "Max auto play episode count" the arrows covered the
    // number, and on a dark page they were a white box.
    test("keeps its arrows clear of the digits", () => {
        expect(rule(".sf-page .sf-number::-webkit-inner-spin-button")?.style.getPropertyValue("margin-left")).toBe("0.6em");
    });

    test("draws its arrows in the page's theme", () => {
        expect(rule('.sf-page[data-sf-theme="dark"] .sf-number')?.style.getPropertyValue("color-scheme")).toBe("dark");
        expect(rule('.sf-page[data-sf-theme="light"] .sf-number')?.style.getPropertyValue("color-scheme")).toBe("light");
    });
});

describe("a number field left empty", () => {
    // It says its default, "3600 by default", and the end of it was cut: the arrows kept their
    // place beside it, and on a phone the field gave way to the setting's name.
    test("shows its default whole", () => {
        expect(rule('.sf-page .sf-number:placeholder-shown:not([placeholder=""])::-webkit-inner-spin-button')?.style.getPropertyValue("display")).toBe("none");
        expect(rule(".sf-page .sf-number")?.style.getPropertyValue("flex-shrink")).toBe("0");
        // Never wider than its row, on a page narrower than any phone.
        expect(rule(".sf-page .sf-number")?.style.getPropertyValue("max-width")).toBe("100%");
    });
});

describe("a setting's row on a phone", () => {
    // The name could shrink below its longest word, which then ran under Free, Suggested and Locked.
    test("moves what follows the name to a second line rather than over it", () => {
        expect(rule(".sf-page .sf-row[data-key] > .sf-head")?.style.getPropertyValue("flex-wrap")).toBe("wrap");
        const lead = rule(".sf-page .sf-lead")?.style;
        // Counted as its longest word, not as the whole name: a name that can break over two lines keeps the buttons beside it.
        expect(lead?.getPropertyValue("width")).toBe("min-content");
        // A key longer than the page breaks rather than leave the row.
        expect(lead?.getPropertyValue("min-width")).toStartWith("0");
        expect(rule(".sf-page .sf-lead > .sf-name")?.style.getPropertyValue("overflow-wrap")).toBe("break-word");
    });
});

describe("the Targeting and Home tabs on a phone", () => {
    const narrow = [...rules].filter((r) => r.conditionText === "(max-width: 34em)" || r.containerQuery === "(max-width: 34em)")
        .flatMap((r) => [...r.cssRules]);
    const onPhone = (selector) => narrow.find((r) => r.selectorText === selector)?.style;

    // The list beside it left an event's name and description 61 pixels, and one more word than
    // English has put the name under the list.
    test("puts who gets an event under what the event is", () => {
        expect(onPhone(".sf-page .sf-event")?.getPropertyValue("flex-wrap")).toBe("wrap");
        expect(onPhone(".sf-page .sf-event .sf-event-text")?.getPropertyValue("flex-basis")).toBe("100%");
    });

    // The title was a field of two letters between the handle and what fills the section.
    test("puts what fills a section under its title", () => {
        expect(onPhone(".sf-page .sf-home .sf-card > header")?.getPropertyValue("flex-wrap")).toBe("wrap");
        expect(onPhone(".sf-page .sf-home .sf-card > header .sf-count")?.getPropertyValue("flex-basis")).toBe("100%");
    });

    test("moves a section's list to a second line rather than over its name", () => {
        expect(rule(".sf-page .sf-home .sf-row > .sf-head")?.style.getPropertyValue("flex-wrap")).toBe("wrap");
        expect(rule(".sf-page .sf-home .sf-row > .sf-head > .sf-name")?.style.getPropertyValue("width")).toBe("min-content");
    });
});

describe("the save dock on a phone", () => {
    // With a value to fix it holds three buttons, and Save changes was half off the screen.
    test("goes to a second line rather than past its edge", () => {
        expect(rule(".sf-page .sf-dock")?.style.getPropertyValue("flex-wrap")).toBe("wrap");
    });
});

describe("the server's address in a banner", () => {
    // It has nowhere to break, and made the whole Notifications page scroll sideways on a phone.
    test("breaks rather than widen the page", () => {
        expect(rule(".sf-page .sf-banner .sf-key")?.style.getPropertyValue("overflow-wrap")).toBe("anywhere");
    });
});

describe("the help text switched off", () => {
    // Problems are written with the help text's class, so hiding every description hid
    // what was wrong with a value, and the save stayed refused for no visible reason.
    test("leaves what is wrong with a value, and an empty list's line, in view", () => {
        expect(rule(".sf-page .is-terse .sf-desc:not(.sf-problem):not(.sf-empty):not(.sf-keep)")?.style.getPropertyValue("display")).toBe("none");
    });

    test("hides the keys on any tab that asks, not only on the settings form", () => {
        expect(rule(".sf-page .is-keyless .sf-key:not(.sf-keep)")?.style.getPropertyValue("display")).toBe("none");
    });
});

describe("the legend's close button", () => {
    // The cross that hides the legend on the Application, Home, Notifications and
    // Targeting tabs was a 1.2rem glyph in a box as small as it, hard to see and to hit.
    test("is a 2rem square with a larger cross, centred in it", () => {
        const close = rule(".sf-page .sf-banner-close")?.style;
        expect([close?.getPropertyValue("width"), close?.getPropertyValue("height")]).toEqual(["2rem", "2rem"]);
        expect(close?.getPropertyValue("font-size")).toBe("1.6rem");
        expect([close?.getPropertyValue("display"), close?.getPropertyValue("align-items"), close?.getPropertyValue("justify-content")])
            .toEqual(["flex", "center", "center"]);
    });

    // The bigger box reaches into the banner's padding, so the cross stays where it was
    // drawn, in the banner's corner, rather than pushing the legend down and inwards. The
    // margins are logical, so the corner follows the dashboard's reading direction, and
    // each reaches less far than the banner's padding, so the box stays inside the banner.
    test("keeps the cross in the banner's corner, whichever way the dashboard reads", () => {
        const close = rule(".sf-page .sf-banner-close")?.style;
        const banner = rule(".sf-page .sf-banner")?.style;
        const [blockStart, blockEnd] = close?.getPropertyValue("margin-block").split(" ") ?? [];
        const [inlineStart, inlineEnd] = close?.getPropertyValue("margin-inline").split(" ") ?? [];
        expect([blockStart, blockEnd, inlineStart, inlineEnd]).toEqual(["-0.35rem", "0", "auto", "-0.45rem"]);
        expect(["margin", "margin-top", "margin-right", "margin-left"].map((name) => close?.getPropertyValue(name)))
            .toEqual(["", "", "", ""]);
        expect(-Number.parseFloat(blockStart)).toBeLessThan(Number.parseFloat(banner?.getPropertyValue("padding-top")));
        expect(-Number.parseFloat(inlineEnd)).toBeLessThan(Number.parseFloat(banner?.getPropertyValue("padding-right")));
    });
});

describe("the version a home section says under its help", () => {
    // The help spans the card's two columns. The sentence stayed in the first one, broke in two
    // there and touched the frame of the field below.
    test("spans the columns as the help does, clear of the field below", () => {
        const said = rule(".sf-page .sf-kind-help + .sf-reads")?.style;
        expect(said?.getPropertyValue("column-span")).toBe("all");
        expect(said?.getPropertyValue("margin-bottom")).toBe("0.6rem");
    });
});
