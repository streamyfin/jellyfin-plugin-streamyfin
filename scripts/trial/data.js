// What the trial stores before an update, through the routes, and how it is read back and compared
// after. Only what was written is compared: a setting taken out of the app must not fail an update.

const path = require('path');
const server = require('./server');

const DEVICE = '00000000-0000-4000-8000-00000000da7a';

async function send(tools, made, who, method, route, body) {
    const { status, json } = await server.call(tools, made, who, method, `/streamyfin/${route}`, body);
    if (status !== 200 && status !== 204) {
        throw new Error(`${method} ${route} answered ${status}`);
    }
    // The YAML route answers 200 to a document it refuses, and says so in the body.
    if (json?.error === true || json?.Error === true) {
        throw new Error(`${method} ${route} was refused: ${json.message ?? json.Message}`);
    }

    return json;
}

async function write(tools, made, { admin, user, limited }) {
    await send(tools, made, admin, 'POST', 'v1/config/yaml', { value: 'settings:\n  forwardSkipTime:\n    locked: true\n    value: 45\n' });
    await send(tools, made, admin, 'POST', 'v1/groups', { name: 'trial data', priority: 5, settings: { rewindSkipTime: { value: 20 } }, userIds: [user.id] });
    await send(tools, made, admin, 'PUT', `v1/users/${limited.id}/settings`, { settings: { rewindSkipTime: { value: 25 } } });
    await send(tools, made, user, 'POST', 'v1/devices', { deviceId: DEVICE, token: 'ExponentPushToken[trial-data]' });
    await send(tools, made, user, 'PUT', 'v1/notifications/mine', { events: { itemAdded: false } });
    await send(tools, made, user, 'POST', 'v1/notifications/mine/pause', { hours: 24 });
    await send(tools, made, user, 'POST', 'v1/notifications/mine/awaited', { mediaType: 'movie', tmdbId: 603, title: 'The Matrix', year: 1999 });
}

const setting = (given) => ({ value: given?.value, locked: given?.locked === true });

async function read(tools, made, { admin, user, limited }) {
    const resolvedFor = async (who) => {
        const served = await send(tools, made, who, 'GET', 'v1/config/resolved');
        const settings = served.settings ?? served;
        return { forwardSkipTime: setting(settings.forwardSkipTime), rewindSkipTime: setting(settings.rewindSkipTime) };
    };
    const resolved = { admin: await resolvedFor(admin), user: await resolvedFor(user), limited: await resolvedFor(limited) };

    const group = (await send(tools, made, admin, 'GET', 'v1/groups')).find(({ name }) => name === 'trial data');
    const override = await send(tools, made, admin, 'GET', `v1/users/${limited.id}/settings`);
    const mine = await send(tools, made, user, 'GET', 'v1/notifications/mine');
    const awaited = await send(tools, made, user, 'GET', 'v1/notifications/mine/awaited');

    return {
        resolved,
        group: {
            name: group?.name,
            priority: group?.priority,
            rewindSkipTime: { value: group?.settings?.rewindSkipTime?.value },
            userIds: [...group?.userIds ?? []].sort(),
        },
        override: { rewindSkipTime: { value: override.settings?.rewindSkipTime?.value } },
        choices: { itemAdded: mine.events.find(({ key }) => key === 'itemAdded')?.enabled, pausedUntil: mine.pause?.until },
        awaited: awaited.map(({ mediaType, tmdbId, title, year }) => ({ mediaType, tmdbId, title, year })),
    };
}

// The first thing written that is not served, or null. Without this, a value read from the wrong
// place would be missing before and after, and compare as kept.
function notStored(seen) {
    const wanted = {
        'resolved.admin.forwardSkipTime.value': 45,
        'resolved.admin.forwardSkipTime.locked': true,
        'resolved.user.forwardSkipTime.value': 45,
        'resolved.user.forwardSkipTime.locked': true,
        'resolved.limited.forwardSkipTime.value': 45,
        'resolved.limited.forwardSkipTime.locked': true,
        'resolved.user.rewindSkipTime.value': 20,
        'resolved.limited.rewindSkipTime.value': 25,
        'group.priority': 5,
        'group.rewindSkipTime.value': 20,
        'group.userIds.length': 1,
        'override.rewindSkipTime.value': 25,
        'choices.itemAdded': false,
        'awaited.0.tmdbId': 603,
    };
    const at = (where) => where.split('.').reduce((object, name) => object?.[name], seen);

    return Object.keys(wanted).find((where) => at(where) !== wanted[where]) ?? (at('choices.pausedUntil') ? null : 'choices.pausedUntil');
}

const isObject = (value) => value !== null && typeof value === 'object';
const written = (value) => (isObject(value) ? JSON.stringify(value) : String(value));

function differences(before, after, allowed) {
    const found = [];
    const compare = (one, other, where) => {
        if (allowed.some((known) => known.path === where)) {
            return;
        }
        if (Array.isArray(one) && Array.isArray(other) && one.length !== other.length) {
            found.push(`${where}: ${one.length} before, ${other.length} after`);
        } else if (isObject(one) && isObject(other)) {
            for (const name of new Set([...Object.keys(one), ...Object.keys(other)])) {
                compare(one[name], other[name], where ? `${where}.${name}` : name);
            }
        } else if (one !== other) {
            found.push(`${where}: ${written(one)} before, ${written(other)} after`);
        }
    };
    compare(before, after, '');

    return found;
}

// No route lists the devices, so they are read from the plugin's database. Always from a copy, of
// a server that is stopped: read while it runs, it has given answers that were wrong. The two
// other files are what SQLite had not written into the first one yet, when there is any.
async function devices(tools, made) {
    const folder = tools.temp();
    for (const file of ['streamyfin.db', 'streamyfin.db-wal', 'streamyfin.db-shm']) {
        const { code, stderr } = await tools.run('docker', ['cp', `${made.id}:/config/data/${file}`, path.join(folder, file)]);
        if (code !== 0 && file === 'streamyfin.db') {
            throw new Error(`could not copy the plugin's database: ${stderr.trim()}`);
        }
    }

    const { code, stdout, stderr } = await tools.run('sqlite3', [
        '-readonly', '-json', path.join(folder, 'streamyfin.db'), 'SELECT DeviceId, Token, UserId FROM DeviceTokens ORDER BY DeviceId',
    ]);
    if (code !== 0) {
        throw new Error(`could not read the plugin's database: ${stderr.trim()}`);
    }

    // sqlite3 prints nothing at all for no row.
    return JSON.parse(stdout.trim() || '[]').map(({ DeviceId, Token, UserId }) => ({
        deviceId: DeviceId.toLowerCase(), token: Token, userId: UserId.toLowerCase(),
    }));
}

const missing = (before, after) => before.filter((one) =>
    !after.some((other) => other.deviceId === one.deviceId && other.token === one.token && other.userId === one.userId));

module.exports = { write, read, notStored, differences, devices, missing };
