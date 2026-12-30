// A throwaway Jellyfin in Docker, with a build of the plugin put in it the way the catalogue
// leaves one. Nothing here is fixed that another job could hold: Docker picks the port, and the
// data lives in two volumes of its own. Nothing is mounted from the disk either, so there are no
// file rights to repair afterwards.
//
// Every function takes `tools`, the only way this script touches the world: commands, requests
// and the clock. index.js builds the real one.

const fs = require('fs');
const path = require('path');

// Empty folders: a library with nothing in it is enough for every route, and there is no scan to wait for.
const MEDIA = { Movies: 'movies', Private: 'movies', Shows: 'tvshows', Music: 'music' };

async function docker(tools, args, limitMs) {
    const { code, stdout, stderr } = await tools.run('docker', args, limitMs);
    if (code !== 0) {
        throw new Error(`docker ${args[0]} failed: ${stderr.trim() || `code ${code}`}`);
    }

    return stdout.trim();
}

async function container(tools, image, config, cache) {
    // The plugin calls https://exp.host. In here that name leads back to the container, where
    // nothing listens, so a push sent by mistake fails at once and says so in the log.
    const id = await docker(tools, [
        'create', '-p', '127.0.0.1::8096', '--add-host', 'exp.host:127.0.0.1',
        '-v', `${config}:/config`, '-v', `${cache}:/cache`, image,
    ]);

    try {
        const media = path.join(tools.temp(), 'media');
        for (const name of Object.keys(MEDIA)) {
            fs.mkdirSync(path.join(media, name), { recursive: true });
        }
        await docker(tools, ['cp', media, `${id}:/`]);
    } catch (error) {
        // Nobody else knows its id. Its volumes can be another server's, so they are not its to remove.
        await tools.run('docker', ['rm', '-f', id]);
        throw error;
    }

    return { id, image, config, cache, base: null };
}

async function pull(tools, image) {
    const there = await tools.run('docker', ['image', 'inspect', image]);
    if (there.code !== 0) {
        const pulled = await tools.run('docker', ['pull', image], 600000);
        if (pulled.code !== 0) {
            throw new Error(`could not pull ${image}: ${pulled.stderr.trim()}`);
        }
    }
}

async function create(tools, image) {
    await pull(tools, image);
    const volumes = [];
    try {
        volumes.push(await docker(tools, ['volume', 'create']));
        volumes.push(await docker(tools, ['volume', 'create']));

        return await container(tools, image, ...volumes);
    } catch (error) {
        if (volumes.length > 0) {
            await tools.run('docker', ['volume', 'rm', ...volumes]);
        }
        throw error;
    }
}

// The same server under another Jellyfin, as when its image is updated: the data stays, the
// container goes.
async function onVolumesOf(tools, server, image) {
    await pull(tools, image);
    const moved = await container(tools, image, server.config, server.cache);
    await docker(tools, ['rm', '-f', server.id]);

    return moved;
}

// Jellyfin answers its routes one after the other while it starts, so what is waited for is
// always the route needed next, and never a fixed time.
async function waitFor(tools, what, ready, limitMs = 120000) {
    const limit = tools.now() + limitMs;
    for (;;) {
        try {
            if (await ready()) {
                return;
            }
        } catch {
            // Not there yet, which is what the limit is for.
        }
        if (tools.now() >= limit) {
            throw new Error(`${what} did not answer within ${limitMs / 1000} s`);
        }
        await tools.sleep(500);
    }
}

async function boot(tools, server, limitMs = 120000) {
    await docker(tools, ['start', server.id]);
    // The port changes at every start.
    const address = (await docker(tools, ['port', server.id, '8096/tcp'])).split('\n')[0];
    server.base = `http://${address}`;
    await waitFor(tools, 'Jellyfin', async () => (await call(tools, server, null, 'GET', '/System/Info/Public')).status === 200, limitMs);

    return server.base;
}

async function stop(tools, server) {
    await docker(tools, ['stop', server.id]);
}

async function remove(tools, server) {
    await tools.run('docker', ['rm', '-f', server.id]);
    await tools.run('docker', ['volume', 'rm', server.config, server.cache]);
}

async function logs(tools, server, since) {
    const { code, stdout, stderr } = await tools.run('docker', ['logs', ...(since ? ['--since', since] : []), server.id]);
    if (code !== 0) {
        throw new Error(`docker logs failed: ${stderr.trim()}`);
    }

    return stdout + stderr;
}

// A file of the server, which has to be stopped, or null when it has none there.
async function takeOut(tools, server, file) {
    const copy = path.join(tools.temp(), path.basename(file));
    const { code } = await tools.run('docker', ['cp', `${server.id}:${file}`, copy]);

    return code === 0 ? fs.readFileSync(copy) : null;
}

async function putPlugin(tools, server, { folder, version, abi }) {
    // An update leaves one version behind it, never two.
    await docker(tools, [
        'run', '--rm', '--volumes-from', server.id, '--entrypoint', '/bin/sh', server.image,
        '-c', 'rm -rf /config/plugins/Streamyfin_*',
    ]);

    const plugins = path.join(tools.temp(), 'plugins');
    const placed = path.join(plugins, `Streamyfin_${version}`);
    fs.cpSync(folder, placed, { recursive: true });
    // Without it the plugin loads under another id. No update of its own, or the catalogue's
    // build would take the place of the one on trial.
    fs.writeFileSync(path.join(placed, 'meta.json'), JSON.stringify({
        category: 'General',
        changelog: '',
        description: '',
        guid: '1e9e5d38-6e67-4615-8719-e98a5c34f004',
        name: 'Streamyfin',
        overview: '',
        owner: 'streamyfin',
        targetAbi: abi,
        timestamp: '2026-10-09T00:00:00.0000000Z',
        version,
        status: 'Active',
        autoUpdate: false,
        imagePath: '',
        assemblies: [],
    }));
    await docker(tools, ['cp', plugins, `${server.id}:/config/`]);
}

async function call(tools, server, who, method, route, body) {
    const headers = {};
    if (who) {
        headers.Authorization = `MediaBrowser Client="trial", Device="ci", DeviceId="trial-${who.name}", Version="1.0"`
            + (who.token ? `, Token="${who.token}"` : '');
    }
    if (body !== undefined) {
        headers['Content-Type'] = 'application/json';
    }

    const response = await tools.fetch(`${server.base}${route}`, {
        method,
        headers,
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: AbortSignal.timeout(30000),
    });
    const text = await response.text();
    let json = null;
    try {
        json = JSON.parse(text);
    } catch {
        // A refusal can be a sentence, and a success can be empty.
        json = text || null;
    }

    return { status: response.status, json };
}

// The same, for what the trial cannot go on without.
async function need(tools, server, who, method, route, body) {
    const { status, json } = await call(tools, server, who, method, route, body);
    if (status !== 200 && status !== 204) {
        throw new Error(`${method} ${route} answered ${status}`);
    }

    return json;
}

async function signIn(tools, server, name, password) {
    const signedIn = await need(tools, server, { name }, 'POST', '/Users/AuthenticateByName', { Username: name, Pw: password });
    tools.hide(signedIn.AccessToken);

    return { name, id: signedIn.User.Id, token: signedIn.AccessToken };
}

function newPassword(tools) {
    const password = tools.secret();
    tools.hide(password);

    return password;
}

async function firstSetUp(tools, server) {
    const setUp = { name: 'admin' };
    const password = newPassword(tools);

    // Jellyfin 12 answers /System/Info/Public before its wizard is ready.
    await waitFor(tools, 'the wizard', async () => (await call(tools, server, setUp, 'GET', '/Startup/Configuration')).status === 200);
    await need(tools, server, setUp, 'POST', '/Startup/Configuration', { UICulture: 'en-US', MetadataCountryCode: 'US', PreferredMetadataLanguage: 'en' });
    await need(tools, server, setUp, 'GET', '/Startup/User');
    await need(tools, server, setUp, 'POST', '/Startup/User', { Name: 'admin', Password: password });
    await need(tools, server, setUp, 'POST', '/Startup/RemoteAccess', { EnableRemoteAccess: true, EnableAutomaticPortMapping: false });
    await need(tools, server, setUp, 'POST', '/Startup/Complete');

    return { ...await signIn(tools, server, 'admin', password), password };
}

// Who calls: an administrator, a user, one who sees two libraries out of four, one whose account is
// disabled, and an API key.
async function people(tools, server, admin) {
    for (const [name, type] of Object.entries(MEDIA)) {
        await need(tools, server, admin, 'POST', `/Library/VirtualFolders?name=${name}&collectionType=${type}&refreshLibrary=false`, {
            LibraryOptions: { PathInfos: [{ Path: `/media/${name}` }], EnableInternetProviders: false },
        });
    }
    await need(tools, server, admin, 'POST', '/Library/Refresh');

    // A library only gets its id once it has been scanned.
    let libraries;
    await waitFor(tools, 'the four libraries', async () => {
        const { json } = await call(tools, server, admin, 'GET', '/Library/VirtualFolders');
        libraries = Object.fromEntries(json.filter((folder) => folder.ItemId).map((folder) => [folder.Name, folder.ItemId]));
        return Object.keys(MEDIA).every((name) => libraries[name]);
    });

    const account = async (name) => {
        const password = newPassword(tools);
        await need(tools, server, admin, 'POST', '/Users/New', { Name: name, Password: password });
        return signIn(tools, server, name, password);
    };
    const allow = async ({ id }, change) => {
        const { Policy } = await need(tools, server, admin, 'GET', `/Users/${id}`);
        await need(tools, server, admin, 'POST', `/Users/${id}/Policy`, { ...Policy, ...change });
    };

    const user = await account('alex');
    const limited = await account('kid');
    const disabled = await account('dana');
    await allow(limited, { EnableAllFolders: false, EnabledFolders: [libraries.Movies, libraries.Shows] });
    // Signed in first: what is tried is the token of an account disabled since.
    await allow(disabled, { IsDisabled: true });

    await need(tools, server, admin, 'POST', '/Auth/Keys?app=trial');
    const token = (await need(tools, server, admin, 'GET', '/Auth/Keys')).Items.find((key) => key.AppName === 'trial').AccessToken;
    tools.hide(token);

    return { admin, user, limited, disabled, key: { name: 'key', token }, libraries };
}

async function afterRestart(tools, server, admin, limitMs = 120000) {
    await waitFor(tools, 'the list of plugins', async () => (await call(tools, server, admin, 'GET', '/Plugins')).status === 200, limitMs);
}

async function pluginState(tools, server, admin) {
    const plugins = await need(tools, server, admin, 'GET', '/Plugins');
    const found = plugins.find((plugin) => plugin.Name === 'Streamyfin');

    return found ? { version: found.Version, status: found.Status } : null;
}

async function jellyfinVersion(tools, server) {
    return (await need(tools, server, null, 'GET', '/System/Info/Public')).Version;
}

module.exports = {
    docker, pull, create, onVolumesOf, boot, stop, remove, logs, takeOut, putPlugin, waitFor, call, need, firstSetUp, people, afterRestart, pluginState, jellyfinVersion,
};
