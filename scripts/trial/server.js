// A throwaway Jellyfin in Docker, with a build of the plugin put in it the way the catalogue
// leaves one. Nothing here is fixed that another job could hold: Docker picks the port, and the
// data lives in two volumes of its own. Nothing is mounted from the disk either, so there are no
// file rights to repair afterwards.
//
// Every function takes `tools`, the only way this script touches the world: commands, requests
// and the clock. index.js builds the real one.

const fs = require('fs');
const path = require('path');

const MEDIA = ['Movies', 'Private', 'Shows', 'Music'];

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

    const media = path.join(tools.temp(), 'media');
    for (const name of MEDIA) {
        fs.mkdirSync(path.join(media, name), { recursive: true });
    }
    await docker(tools, ['cp', media, `${id}:/`]);

    return { id, image, config, cache, base: null };
}

async function create(tools, image) {
    const there = await tools.run('docker', ['image', 'inspect', image]);
    if (there.code !== 0) {
        const pulled = await tools.run('docker', ['pull', image], 600000);
        if (pulled.code !== 0) {
            throw new Error(`could not pull ${image}: ${pulled.stderr.trim()}`);
        }
    }

    const config = await docker(tools, ['volume', 'create']);
    const cache = await docker(tools, ['volume', 'create']);

    return container(tools, image, config, cache);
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
    create, boot, stop, remove, logs, putPlugin, waitFor, call, need, firstSetUp, afterRestart, pluginState, jellyfinVersion,
};
