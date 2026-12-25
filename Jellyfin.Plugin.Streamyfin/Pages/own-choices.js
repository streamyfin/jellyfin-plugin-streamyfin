// What a person chose for their own notifications, in one line for the Targeting tab. An
// administrator cannot change it, and reads it when somebody says a notification never came.
//
// Kept apart from the page, like the home editor, so the line is tested without a browser.

// In the dashboard's language once shared.js has read the texts, in English until then.
const t = (text, values = {}) => (window.Streamyfin?.translate?.(text) ?? text)
    .replace(/\{(\w+)\}/g, (left, name) => values[name] ?? left);

// A text written here and translated where it is shown, since this runs before the texts are read.
const later = (text) => text;

// The page names the server's events. Seerr's two are only known on the person's side.
const SEERR_LABELS = {
    seerrRequests: later("Seerr requests they made"),
    seerrPending: later("Seerr requests to approve"),
};

/** The names of what the person turned off: events, then libraries, then shows. */
const named = (choices, labels) => [
    ...(choices.events ?? []).filter((event) => !event.enabled).map((event) => t(labels[event.key] ?? event.key)),
    ...(choices.libraries ?? []).filter((library) => !library.enabled).map((library) => library.name),
    ...(choices.mutedShows ?? []).map((show) => show.name),
];

/**
 * The pause, or null when there is none. The server keeps a pause after it ends, and it then
 * holds nothing back. One that ends on another day names the day, since it can last a week and
 * a time alone reads as today.
 */
const pauseText = (pause, { locale, timeZone, now }) => {
    if (!pause) return null;
    if (!pause.until) return t("paused until they turn it back on");

    const end = new Date(pause.until);
    if (end <= now) return null;

    const day = (date) => date.toLocaleDateString(locale, { timeZone });
    const time = { hour: "2-digit", minute: "2-digit", timeZone };
    const when = day(end) === day(now)
        ? end.toLocaleTimeString(locale, time)
        : end.toLocaleString(locale, { weekday: "short", day: "numeric", month: "short", ...time });
    return t("paused until {when}", { when });
};

/** The line for the Targeting tab, or null when nothing the person chose holds anything back. */
export const describeOwnChoices = (choices, labels, { locale = undefined, timeZone = undefined, now = new Date() } = {}) => {
    if (!choices) return null;

    const off = named(choices, { ...SEERR_LABELS, ...labels });
    const parts = [
        pauseText(choices.pause, { locale, timeZone, now }),
        off.length > 0 ? t("off for {names}", { names: off.join(", ") }) : null,
    ].filter(Boolean);

    return parts.length === 0 ? null : t("Their own choices: {choices}.", { choices: parts.join("; ") });
};
