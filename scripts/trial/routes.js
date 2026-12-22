// The table of what every route answers every kind of caller (routes.json), and how it is read.
//
// It is written by hand on purpose. Worked out from the controller, it would follow a route opened
// by mistake and expect it open, which is what it is there to catch. TrialRouteTableTests keeps it
// complete.

const CALLERS = ['anonymous', 'user', 'limited', 'disabled', 'admin', 'key'];

const isStatus = (value) => Number.isInteger(value) && value >= 100 && value <= 599;

function load(text) {
    const rows = JSON.parse(text);
    const seen = new Set();

    for (const { route, case: why, expect } of rows) {
        if (!/^[A-Z]+ [^\s/]\S*$/.test(route)) {
            throw new Error(`${route}: a route is a method and a path`);
        }
        for (const caller of Object.keys(expect)) {
            if (!CALLERS.includes(caller)) {
                throw new Error(`${route}: ${caller} is not a caller`);
            }
        }
        for (const caller of CALLERS) {
            if (!(caller in expect)) {
                throw new Error(`${route}: no status for ${caller}`);
            }
            if (!isStatus(expect[caller])) {
                throw new Error(`${route}: ${caller} expects ${expect[caller]}, which is not a status`);
            }
        }

        const played = JSON.stringify([route, why]);
        if (seen.has(played)) {
            throw new Error(`${route}: twice, and no case says why`);
        }
        seen.add(played);
    }

    return rows;
}

module.exports = { CALLERS, load };
