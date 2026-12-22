// The table of what every route answers every kind of caller (routes.json): how it is read, played
// on a server, and compared.
//
// It is written by hand on purpose. Worked out from the controller, it would follow a route opened
// by mistake and expect it open, which is what it is there to catch. TrialRouteTableTests keeps it
// complete.

const crypto = require('crypto');
const server = require('./server');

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

// What a row can act on: a group, and the YAML the administrator is served, which can be sent back.
async function fixtures(tools, made, people) {
    const groupName = 'trial fixture';
    const group = await server.need(tools, made, people.admin, 'POST', '/streamyfin/v1/groups', { name: groupName });
    const config = await server.need(tools, made, people.admin, 'GET', '/streamyfin/v1/config/yaml');

    return { groupId: group.id ?? group.Id, groupName, yaml: config.value ?? config.Value };
}

// What a row can name between braces, new for every request.
function values(people, { groupId, groupName, yaml }, caller, n) {
    return {
        userId: people.user.id,
        limitedId: people.limited.id,
        adminId: people.admin.id,
        disabledId: people.disabled.id,
        // A key is no one, so it names someone else, and nobody has no account to name.
        callerId: caller === 'anonymous' ? '00000000-0000-0000-0000-000000000000' : (people[caller].id ?? people.user.id),
        groupId,
        groupName,
        yaml,
        mediaType: 'movie',
        tmdbId: '603',
        hugeToken: 'x'.repeat(1048576),
        uuid: crypto.randomUUID(),
        n: String(n),
    };
}

function fill({ route, body }, given) {
    const text = (written) => written.replace(/\{(\w+)\}/g, (named, name) => {
        if (given[name] === undefined) {
            throw new Error(`no value for ${named} in ${route}`);
        }
        return given[name];
    });
    const deep = (value) => {
        if (typeof value === 'string') {
            return text(value);
        }
        if (Array.isArray(value)) {
            return value.map(deep);
        }
        if (value && typeof value === 'object') {
            return Object.fromEntries(Object.entries(value).map(([key, one]) => [key, deep(one)]));
        }
        return value;
    };
    const [method, path] = route.split(' ');

    return { method, path: `/streamyfin/${text(path)}`, body: deep(body) };
}

// Every row in the order of the file, each as the six callers. Nothing is asked twice: a wrong
// status is a wrong status, and 0 is a request that got no answer.
async function play(tools, made, people, rows, given) {
    const results = [];
    let n = 0;
    for (const row of rows) {
        const seen = {};
        for (const caller of CALLERS) {
            const { method, path, body } = fill(row, values(people, given, caller, ++n));
            const who = caller === 'anonymous' ? null : people[caller];
            seen[caller] = await server.call(tools, made, who, method, path, body).then(({ status }) => status, () => 0);
        }
        results.push({ row, seen });
    }

    return results;
}

// Written as the file would hold them, so that a change made on purpose is pasted into it.
const mismatches = (results) => results
    .filter(({ row, seen }) => CALLERS.some((caller) => row.expect[caller] !== seen[caller]))
    .map(({ row, seen }) => JSON.stringify({ ...row, expect: seen }));

module.exports = { CALLERS, load, fixtures, values, fill, play, mismatches };
