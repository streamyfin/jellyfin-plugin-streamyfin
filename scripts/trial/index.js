// Tries a build of the plugin on a real Jellyfin, from an empty server to its removal, and says
// what is wrong with it. build.yml runs it on every Jellyfin the build is offered to. By hand,
// from the root of the repository:
//
//   node scripts/trial short --image jellyfin/jellyfin:12 --target jf12 --plugin <unpacked build> --logs <folder>

const { spawn } = require('child_process');
const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { parseArgs } = require('util');
const server = require('./server');

const USAGE = 'usage: node scripts/trial short --image <image> --target <jf11|jf12> --plugin <folder> [--version <version>] --logs <folder>';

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

// Runs a trial on a server of its own. What it throws is a problem like any other, and whatever
// happens the log is kept first, then the server goes.
async function onServer(tools, { image, name, logs }, trial) {
    const problems = [];
    const held = { server: null };
    const started = tools.now();

    try {
        held.server = await server.create(tools, image);
        await trial(held, problems);
    } catch (error) {
        problems.push(error.message);
    }

    if (held.server) {
        if (problems.length > 0) {
            fs.mkdirSync(logs, { recursive: true });
            fs.writeFileSync(path.join(logs, `${name.replace(/[/:]/g, '-')}.log`), await server.logs(tools, held.server));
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

async function short(tools, { image, target, plugin, version, logs }) {
    tools.say(`== ${target} on ${image}`);

    return onServer(tools, { image, name: `${target}-on-${image}`, logs }, async (held, problems) => {
        await server.putPlugin(tools, held.server, { folder: plugin, version, abi: await abiOf(tools, target) });

        const started = tools.now();
        await server.boot(tools, held.server);
        const admin = await server.firstSetUp(tools, held.server);
        tools.say(`ready in ${seconds(tools, started)} s`);

        await checkState(tools, held.server, admin, version, problems);
    });
}

async function sayTools(tools) {
    const docker = await tools.run('docker', ['version', '--format', '{{.Server.Version}}']);
    const found = async (command, args) => ((await tools.run(command, args)).code === 0 ? 'found' : 'missing');
    tools.say(`tools: docker ${docker.stdout.trim()}, node ${process.version}, unzip ${await found('unzip', ['-v'])}, sqlite3 ${await found('sqlite3', ['--version'])}`);
}

function read(argv) {
    const [command, ...rest] = argv;
    if (command !== 'short') {
        throw new Error(`${command ?? 'nothing'} is not a trial`);
    }

    const { values } = parseArgs({
        args: rest,
        options: {
            image: { type: 'string' },
            target: { type: 'string' },
            plugin: { type: 'string' },
            version: { type: 'string' },
            logs: { type: 'string' },
        },
    });
    for (const name of ['image', 'target', 'plugin', 'logs']) {
        if (!values[name]) {
            throw new Error(`--${name} is missing`);
        }
    }

    return values;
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
    const version = given.version || await versionOf(tools, given.target);
    const { ok } = await short(tools, { ...given, version });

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
        hide: (value) => {
            if (process.env.GITHUB_ACTIONS) {
                console.log(`::add-mask::${value}`);
            }
        },
    };
}

module.exports = { short, abiOf, versionOf, main };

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
