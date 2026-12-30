// Tries a build of the plugin on a real Jellyfin, from an empty server to its removal, and says
// what is wrong with it. build.yml runs it on every Jellyfin the build is offered to. By hand,
// from the root of the repository:
//
//   node scripts/trial short --image jellyfin/jellyfin:12 --target jf12 --plugin <unpacked build> --logs <folder>
//
// short is one server, from empty. long is what takes a server that already holds something: an
// update, and what it held is served as before. all is both, on the zips a release is about to
// publish: release.yml and prerelease.yml run it, and publish nothing when it fails.

const { spawn } = require('child_process');
const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { parseArgs } = require('util');
const catalog = require('./catalog');
const data = require('./data');
const log = require('./log');
const routes = require('./routes');
const server = require('./server');

const KNOWN_DIFFERENCES = require('./known-differences.json');
const KNOWN_LOG_ENTRIES = require('./known-log-entries.json');
// The matrix of build.yml, kept the same by a test.
const LINES = require('./lines.json');

// The next Jellyfin moves under our feet: what it breaks is worth seeing, not worth holding a release.
const NEVER_BLOCKS = 'unstable';

const USAGE = [
    'usage: node scripts/trial short --image <image> --target <jf11|jf12> --plugin <folder> [--version <version>] --logs <folder> [--repeat <times>]',
    '       node scripts/trial long --image11 <image> --image12 <image> --jf11 <folder> --jf12 <folder> [--version <version>] --logs <folder>',
    '       node scripts/trial all --zips <folder> --version <version> --logs <folder>',
].join('\n');

const seconds = (tools, since) => Math.round((tools.now() - since) / 1000);

async function property(tools, name, target) {
    const { code, stdout, stderr } = await tools.run('dotnet', [
        'msbuild', 'Jellyfin.Plugin.Streamyfin', `-getProperty:${name}`, `-p:JellyfinTarget=${target}`, '-nologo',
    ]);
    if (code !== 0 || !stdout.trim()) {
        throw new Error(`could not read ${name} of the ${target} build: ${(stderr || stdout).trim()}`);
    }

    return stdout.trim();
}

const abiOf = (tools, target) => property(tools, 'JellyfinAbi', target);

// A build of a pull request is not stamped, so it carries the version of the project.
const versionOf = (tools, target) => property(tools, 'AssemblyVersion', target);

// Read last, so that it holds what everything before it made the plugin say.
async function readLog(tools, held, name, problems) {
    const text = await server.logs(tools, held.server, held.since);
    const { unexpected, others } = log.verdict(text, KNOWN_LOG_ENTRIES);
    const naming = log.naming(text);

    tools.say(`log: ${naming} entries name the plugin, ${unexpected.length} not expected`);
    for (const entry of unexpected) {
        tools.say(entry.text);
    }
    if (others.length > 0) {
        const own = others.map((entry) => entry.text).join('\n');
        tools.say(`Jellyfin's own errors, shown only:\n${own}`);
        tools.summary(`### ${name}\n\nJellyfin's own errors, shown only:\n\n\`\`\`text\n${own}\n\`\`\`\n`);
    }

    // Jellyfin says it loaded the plugin, so a log where nothing names it is one this cannot read,
    // and finding nothing wrong in it proves nothing.
    if (naming === 0 && problems.length === 0) {
        problems.push('log: nothing in it names the plugin, so nothing was checked');
    }
    problems.push(...unexpected.map((entry) => `log: ${entry.text.split('\n')[0]}`));

    return text;
}

// Runs a trial on the server it puts in `held`. What it throws is a problem like any other, and
// whatever happens the log is kept first, then the server goes.
async function onServer(tools, { name, logs }, trial) {
    const problems = [];
    // since: when what is on trial went in, for a server that ran something else before.
    // earlier: the log of a container that is gone, for a server that moved to another.
    const held = { server: null, since: undefined, earlier: '' };
    const started = tools.now();

    try {
        await trial(held, problems);
    } catch (error) {
        problems.push(error.message);
    }

    if (held.server) {
        try {
            await readLog(tools, held, name, problems);
            if (problems.length > 0) {
                fs.mkdirSync(logs, { recursive: true });
                fs.writeFileSync(path.join(logs, `${name.replace(/[/:]/g, '-')}.log`), held.earlier + await server.logs(tools, held.server));
            }
        } catch (error) {
            problems.push(error.message);
        }
        await server.remove(tools, held.server);
    }

    for (const problem of problems) {
        tools.say(`FAILED ${problem}`);
    }
    tools.say(`done in ${seconds(tools, started)} s`);

    return { ok: problems.length === 0, problems };
}

// Whether the plugin runs, which is what the rest of a trial needs.
async function checkState(tools, made, admin, version, problems) {
    const state = await server.pluginState(tools, made, admin);
    if (!state) {
        problems.push('Streamyfin is not in the list of plugins');
        return false;
    }
    if (state.status !== 'Active') {
        problems.push(`Streamyfin is ${state.status}, not Active`);
        return false;
    }
    if (state.version !== version) {
        problems.push(`Streamyfin is ${state.version}, not ${version}`);
        return true;
    }
    tools.say(`Streamyfin ${state.version} is Active on Jellyfin ${await server.jellyfinVersion(tools, made)}`);

    return true;
}

// The first requests the plugin gets, all at once, as when the dashboard opens on it: what is only
// made ready by the first of them is not ready for the others (#236).
async function firstReads(tools, made, admin) {
    const reads = Array.from({ length: 16 }, (_, i) => `/streamyfin/config/${i % 2 ? 'default' : 'yaml'}`);
    const answered = await Promise.all(reads.map((path) =>
        server.call(tools, made, admin, 'GET', path).then(({ status }) => status, () => 'no answer')));
    const wrong = answered.filter((status) => status !== 200);
    if (wrong.length > 0) {
        return `first reads: ${wrong.length} of 16 did not answer 200 (${[...new Set(wrong)].join(', ')})`;
    }
    tools.say('first reads: 16 of 16 answered 200');

    return null;
}

async function playTable(tools, made, people, title, problems) {
    const rows = routes.load(fs.readFileSync(path.join(__dirname, 'routes.json'), 'utf8'));
    const given = await routes.fixtures(tools, made, people);
    const differing = routes.mismatches(await routes.play(tools, made, people, rows, given));
    if (differing.length === 0) {
        tools.say(`routes: ${rows.length} rows, none differs`);
        return;
    }

    const problem = `routes: ${differing.length} rows differ`;
    problems.push(problem);
    tools.say(`${problem}. As this server answers them:`);
    differing.forEach((row) => tools.say(row));
    tools.summary(`### ${title}\n\n${problem}. As this server answers them:\n\n\`\`\`json\n${differing.join('\n')}\n\`\`\`\n`);
}

async function short(tools, { image, target, plugin, version, logs, turn = '' }) {
    const title = `${target} on ${image}${turn && ` (${turn})`}`;
    tools.say(`== ${title}`);

    return onServer(tools, { name: `${target}-on-${image}${turn && `-${turn.split(' ')[0]}`}`, logs }, async (held, problems) => {
        held.server = await server.create(tools, image);
        await server.putPlugin(tools, held.server, { folder: plugin, version, abi: await abiOf(tools, target) });

        const started = tools.now();
        await server.boot(tools, held.server);
        const admin = await server.firstSetUp(tools, held.server);
        tools.say(`ready in ${seconds(tools, started)} s`);

        // A plugin that does not run answers nothing, and every row would only say it again.
        if (!await checkState(tools, held.server, admin, version, problems)) {
            return;
        }
        const late = await firstReads(tools, held.server, admin);
        if (late) {
            problems.push(late);
        }
        await playTable(tools, held.server, await server.people(tools, held.server, admin), title, problems);
    });
}

// A server of its own with an older version in it, set up, and that version active.
async function startFrom(tools, held, image, entry) {
    const folder = await catalog.download(tools, entry);
    held.server = await server.create(tools, image);
    await server.putPlugin(tools, held.server, { folder, version: entry.version, abi: entry.targetAbi });
    await server.boot(tools, held.server);
    const people = await server.people(tools, held.server, await server.firstSetUp(tools, held.server));

    // Not the build's fault, so not said as if it were.
    const problems = [];
    await checkState(tools, held.server, people.admin, entry.version, problems);
    if (problems.length > 0) {
        throw new Error(`the version before: ${problems[0]}`);
    }

    return people;
}

// The build takes the place of what the server ran, which is stopped, and it starts again.
async function replaceWith(tools, held, { plugin, version, target }, admin, problems) {
    held.since = new Date(tools.now()).toISOString();
    await server.putPlugin(tools, held.server, { folder: plugin, version, abi: await abiOf(tools, target) });
    await server.boot(tools, held.server);
    await server.afterRestart(tools, held.server, admin);

    return checkState(tools, held.server, admin, version, problems);
}

// Writes, reads it back, and stops the server, which is when its devices can be read.
async function store(tools, made, people, what) {
    await data.write(tools, made, people);
    const seen = await data.read(tools, made, people);
    await server.stop(tools, made);
    const devices = await data.devices(tools, made);
    const lost = data.notStored(seen) ?? (devices.length === 0 ? 'the device' : null);
    if (lost) {
        throw new Error(`${what} did not store what was written: ${lost}`);
    }

    return { seen, devices };
}

function sayKept(tools, differing, held, gone, problems) {
    if (differing.length === 0 && gone.length === 0) {
        tools.say(`kept: everything written is served as before, and the ${held.length} device is there`);
    }
    problems.push(...differing.map((difference) => `data: ${difference}`));
    if (gone.length > 0) {
        problems.push(`devices: ${held.length} before, ${held.length - gone.length} of them after`);
    }
}

// The release people have, then the build in its place.
async function update(tools, { image, target, plugin, version, logs }) {
    return onServer(tools, { name: `update-${target}-on-${image}`, logs }, async (held, problems) => {
        const entry = catalog.before(await catalog.versions(tools), target);
        tools.say(`== update from ${entry.version} on ${image} with ${target}`);

        const people = await startFrom(tools, held, image, entry);
        const { seen, devices } = await store(tools, held.server, people, 'the version before');

        if (!await replaceWith(tools, held, { plugin, version, target }, people.admin, problems)) {
            return;
        }
        const differing = data.differences(seen, await data.read(tools, held.server, people), KNOWN_DIFFERENCES);
        await server.stop(tools, held.server);
        sayKept(tools, differing, devices, data.missing(devices, await data.devices(tools, held.server)), problems);
    });
}

// The last version before the rewrite, which kept its settings in an XML file and its devices in
// another database. Both are taken over, and both are left as they were.
async function fromOld(tools, { image, plugin, version, logs }) {
    return onServer(tools, { name: `update-from-0.68.1.0-on-${image}`, logs }, async (held, problems) => {
        const entry = catalog.named(await catalog.versions(tools), '0.68.1.0');
        tools.say(`== update from ${entry.version} on ${image} with jf11`);

        const people = await startFrom(tools, held, image, entry);
        await data.writeOld(tools, held.server, people);
        const before = await data.readOld(tools, held.server, people);
        if (Object.values(before).some(({ value, locked }) => value !== 45 || !locked)) {
            throw new Error(`0.68.1.0 did not store what was written: ${JSON.stringify(before)}`);
        }
        await server.stop(tools, held.server);
        const files = await data.fingerprints(tools, held.server);
        if (!files.xml || !files.database) {
            throw new Error(`0.68.1.0 left no ${files.xml ? 'database' : 'XML'} to compare`);
        }

        if (!await replaceWith(tools, held, { plugin, version, target: 'jf11' }, people.admin, problems)) {
            return;
        }
        const found = [];
        for (const route of ['config', 'v1/config']) {
            const after = await data.readOld(tools, held.server, people, route);
            for (const who of Object.keys(before)) {
                const [one, other] = [before[who], after[who]].map((setting) => JSON.stringify(setting));
                if (one !== other) {
                    found.push(`data: forwardSkipTime for ${who} by ${route}: ${one} before, ${other} after`);
                }
            }
        }

        await server.stop(tools, held.server);
        const left = await data.fingerprints(tools, held.server);
        if (left.xml !== files.xml) {
            found.push('the old XML changed');
        }
        if (left.database !== files.database) {
            found.push('the old database changed');
        }
        if (!data.holdsOldDevice(await data.devices(tools, held.server), people)) {
            found.push('devices: the one 0.68.1.0 held is not in the new database');
        }
        if (found.length === 0) {
            tools.say('kept: the setting and the device were taken over, and the old files are as they were');
        }
        problems.push(...found);
    });
}

// A server that moves from 10.11 to 12 keeps the jf11 build until the next release.
async function moves(tools, { image11, image12, plugin, version, logs }) {
    return onServer(tools, { name: `move-from-${image11}-to-${image12}`, logs }, async (held, problems) => {
        const title = `Jellyfin moves from ${image11} to ${image12} with jf11`;
        tools.say(`== ${title}`);

        held.server = await server.create(tools, image11);
        await server.putPlugin(tools, held.server, { folder: plugin, version, abi: await abiOf(tools, 'jf11') });
        await server.boot(tools, held.server);
        const people = await server.people(tools, held.server, await server.firstSetUp(tools, held.server));
        if (!await checkState(tools, held.server, people.admin, version, problems)) {
            return;
        }
        const { seen, devices } = await store(tools, held.server, people, `the build on ${image11}`);

        // Jellyfin 12 rewrites its own database the first time it starts on 10.11's.
        const limit = 300000;
        held.earlier = await readLog(tools, held, image11, problems);
        held.server = await server.onVolumesOf(tools, held.server, image12);
        const started = tools.now();
        await server.boot(tools, held.server, limit);
        await server.afterRestart(tools, held.server, people.admin, limit);
        tools.say(`moved in ${seconds(tools, started)} s`);
        if (!await checkState(tools, held.server, people.admin, version, problems)) {
            return;
        }

        // Compared before the table is played: the table changes what it is compared to.
        const differing = data.differences(seen, await data.read(tools, held.server, people), KNOWN_DIFFERENCES);
        await playTable(tools, held.server, people, title, problems);
        await server.stop(tools, held.server);
        sayKept(tools, differing, devices, data.missing(devices, await data.devices(tools, held.server)), problems);
    });
}

// Every scenario runs, whatever the one before said.
async function long(tools, { image11, image12, jf11, jf12, version, logs }) {
    const results = [
        await update(tools, { image: image11, target: 'jf11', plugin: jf11, version, logs }),
        await update(tools, { image: image12, target: 'jf12', plugin: jf12, version, logs }),
        await fromOld(tools, { image: image11, plugin: jf11, version, logs }),
        await moves(tools, { image11, image12, plugin: jf11, version, logs }),
    ];

    return { ok: results.every(({ ok }) => ok), problems: results.flatMap(({ problems }) => problems) };
}

async function unpacked(tools, zips, version, target) {
    const file = `streamyfin-${version}-${target}.zip`;
    if (!fs.existsSync(path.join(zips, file))) {
        throw new Error(`no ${file} in ${zips}`);
    }

    return catalog.unpack(tools, path.join(zips, file));
}

// The folder a plugin resolves against, out of its image.
async function jellyfinOf(tools, image) {
    const folder = path.join(tools.temp(), 'jellyfin');
    await server.pull(tools, image);
    const id = await server.docker(tools, ['create', image]);
    try {
        await server.docker(tools, ['cp', `${id}:/jellyfin`, folder]);
    } finally {
        await tools.run('docker', ['rm', '-f', id]);
    }

    return folder;
}

// What one job of build.yml does: the static check of each build, then a server with it.
async function tryLine(tools, { jellyfin, target, builds, kept }, { folders, version, logs }) {
    const image = `jellyfin/jellyfin:${jellyfin}`;
    let folder;
    try {
        folder = await jellyfinOf(tools, image);
    } catch (error) {
        // With no image there is no server to start either.
        return [`${jellyfin}: ${error.message}`];
    }

    const problems = [];
    for (const build of builds.split(' ')) {
        const name = `${build} on ${jellyfin}`;
        tools.say(`-- static check of ${name}`);
        const { code, stdout, stderr } = await tools.run('dotnet', [
            'run', '--project', 'scripts/abi-check', '-c', 'Release', `-p:JellyfinTarget=${target}`, '--',
            folders[build], folder, ...(kept ? [kept] : []),
        ]);
        tools.say(`${stdout}${stderr}`.trim());
        if (code !== 0) {
            problems.push(`${name}: the static check failed`);
        }

        const tried = await short(tools, { image, target: build, plugin: folders[build], version, logs });
        problems.push(...tried.problems.map((problem) => `${name}: ${problem}`));
    }

    return problems;
}

// Everything runs, whatever failed before it: one run says all there is to fix.
async function all(tools, { zips, version, logs }) {
    const folders = {};
    try {
        for (const target of ['jf11', 'jf12']) {
            folders[target] = await unpacked(tools, zips, version, target);
        }
    } catch (error) {
        tools.say(`FAILED ${error.message}`);
        return { ok: false, problems: [error.message], shown: [] };
    }

    const problems = [];
    const shown = [];
    for (const line of LINES) {
        (line.jellyfin === NEVER_BLOCKS ? shown : problems).push(...await tryLine(tools, line, { folders, version, logs }));
    }
    const updates = await long(tools, {
        image11: 'jellyfin/jellyfin:10.11', image12: 'jellyfin/jellyfin:12', ...folders, version, logs,
    });
    problems.push(...updates.problems.map((problem) => `updates: ${problem}`));

    // Said again at the end, where somebody whose publication stopped looks first.
    const said = [...problems.map((problem) => `FAILED ${problem}`), ...shown.map((problem) => `shown only: ${problem}`)];
    said.forEach((line) => tools.say(line));
    if (said.length > 0) {
        tools.summary(`### The trial of ${version}\n\n\`\`\`text\n${said.join('\n')}\n\`\`\`\n`);
    }

    return { ok: problems.length === 0, problems, shown };
}

async function sayTools(tools) {
    const docker = await tools.run('docker', ['version', '--format', '{{.Server.Version}}']);
    const found = async (command, args) => ((await tools.run(command, args)).code === 0 ? 'found' : 'missing');
    tools.say(`tools: docker ${docker.stdout.trim()}, node ${process.version}, unzip ${await found('unzip', ['-v'])}, sqlite3 ${await found('sqlite3', ['--version'])}`);
}

// A new server each time, up to the first that fails: that one is what there is to look into.
async function repeated(tools, { repeat, ...given }) {
    for (let i = 1; i < repeat; i++) {
        const result = await short(tools, { ...given, turn: `${i} of ${repeat}` });
        if (!result.ok) {
            return result;
        }
    }

    return short(tools, { ...given, turn: repeat > 1 ? `${repeat} of ${repeat}` : '' });
}

const COMMANDS = {
    short: { trial: repeated, needs: ['image', 'target', 'plugin', 'logs'], takes: ['repeat'] },
    long: { trial: long, needs: ['image11', 'image12', 'jf11', 'jf12', 'logs'] },
    // The zips are named after the version, so nothing can stand in for it.
    all: { trial: all, needs: ['zips', 'version', 'logs'] },
};

function read([command, ...rest]) {
    if (!Object.hasOwn(COMMANDS, command ?? '')) {
        throw new Error(`${command ?? 'nothing'} is not a trial`);
    }

    const { trial, needs, takes = [] } = COMMANDS[command];
    const { values } = parseArgs({
        // Written --repeat=-1, or parseArgs takes the value for an option of its own.
        args: rest.flatMap((arg, i) => (arg === '--repeat' && i + 1 < rest.length ? [`--repeat=${rest[i + 1]}`] : rest[i - 1] === '--repeat' ? [] : [arg])),
        options: Object.fromEntries([...needs, ...takes, 'version'].map((name) => [name, { type: 'string' }])),
    });
    for (const name of needs) {
        if (!values[name]) {
            throw new Error(`--${name} is missing`);
        }
    }

    // Empty for every event but a run started from the form, which is every pull request.
    const repeat = values.repeat || '1';
    if (!/^[1-9]\d*$/.test(repeat)) {
        throw new Error('--repeat takes a whole number, 1 or more');
    }

    return { trial, values: { ...values, repeat: Number(repeat) } };
}

async function main(argv, tools) {
    let given;
    try {
        given = read(argv);
    } catch (error) {
        tools.say(error.message);
        tools.say(USAGE);
        return 2;
    }

    await sayTools(tools);
    const { trial, values } = given;
    const version = values.version || await versionOf(tools, values.target ?? 'jf11');
    const { ok } = await trial(tools, { ...values, version });

    return ok ? 0 : 1;
}

// A command that is still running at the limit is stopped, and ends with the code `timeout` gives.
function run(command, args, limitMs = 300000) {
    return new Promise((resolve) => {
        const child = spawn(command, args, { stdio: ['ignore', 'pipe', 'pipe'] });
        const stdout = [];
        const stderr = [];
        let late = false;
        const timer = setTimeout(() => {
            late = true;
            child.kill('SIGKILL');
        }, limitMs);
        const end = (code, more = '') => {
            clearTimeout(timer);
            resolve({ code, stdout: Buffer.concat(stdout).toString(), stderr: Buffer.concat(stderr).toString() + more });
        };

        child.stdout.on('data', (chunk) => stdout.push(chunk));
        child.stderr.on('data', (chunk) => stderr.push(chunk));
        child.on('error', (error) => end(127, error.message));
        child.on('close', (code) => (late ? end(124, `still running after ${limitMs / 1000} s`) : end(code ?? 1)));
    });
}

function realTools() {
    const folders = [];
    process.on('exit', () => folders.forEach((folder) => fs.rmSync(folder, { recursive: true, force: true })));

    return {
        run,
        fetch: (url, init) => fetch(url, init),
        sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        now: () => Date.now(),
        temp: () => {
            folders.push(fs.mkdtempSync(path.join(os.tmpdir(), 'trial-')));
            return folders.at(-1);
        },
        secret: () => crypto.randomBytes(18).toString('base64url'),
        say: (line) => console.log(line),
        summary: (markdown) => {
            if (process.env.GITHUB_STEP_SUMMARY) {
                fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${markdown}\n`);
            }
        },
        hide: (value) => {
            if (process.env.GITHUB_ACTIONS) {
                console.log(`::add-mask::${value}`);
            }
        },
    };
}

module.exports = { NEVER_BLOCKS, short, update, fromOld, moves, long, all, firstReads, abiOf, versionOf, main };

if (require.main === module) {
    main(process.argv.slice(2), realTools()).then(
        (code) => {
            process.exitCode = code;
        },
        (error) => {
            console.error(error);
            process.exitCode = 1;
        });
}
