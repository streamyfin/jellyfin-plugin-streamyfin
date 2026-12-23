// What a server's log says about the plugin. Jellyfin's own errors are shown and fail nothing: a
// catalogue it cannot reach, or a warning new in a version out since yesterday, is not a bug of the
// plugin. An error in a route, a migration or a start step of the plugin has its name in the trace.

// [21:14:03] up to 10.11, [21:14:03.114] from 12.
const DATED = /^\[\d\d:\d\d:\d\d(?:\.\d+)?\] \[([A-Z]{3})\]/;
const PLUGIN = /streamyfin/i;

// An entry is a dated line with the lines under it, which is where the trace of an exception is.
function entries(text) {
    const found = [];
    for (const line of text.split(/\r?\n/)) {
        const level = DATED.exec(line)?.[1];
        if (level) {
            found.push({ level, text: line });
        } else if (found.length > 0 && line) {
            found.at(-1).text += `\n${line}`;
        }
    }

    return found;
}

function verdict(text, known) {
    const read = entries(text);
    const expected = (entry) => known.some(({ pattern }) => entry.text.includes(pattern));

    return {
        unexpected: read.filter((entry) => ['WRN', 'ERR', 'FTL'].includes(entry.level) && PLUGIN.test(entry.text) && !expected(entry)),
        others: read.filter((entry) => ['ERR', 'FTL'].includes(entry.level) && !PLUGIN.test(entry.text)),
    };
}

const naming = (text) => entries(text).filter((entry) => PLUGIN.test(entry.text)).length;

module.exports = { entries, verdict, naming };
