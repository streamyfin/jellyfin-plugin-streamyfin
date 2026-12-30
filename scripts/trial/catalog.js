// The versions people update from, taken from the catalogue their server reads.

const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

const CATALOG = 'https://raw.githubusercontent.com/streamyfin/jellyfin-plugin-streamyfin/main/manifest.json';

const WAITS = [5000, 10000, 20000];

// GitHub answers a 5xx now and then, which says nothing about the build on trial: it is asked again.
async function fetched(tools, url) {
    const ask = () => tools.fetch(url, { signal: AbortSignal.timeout(30000) });
    let response = await ask();
    for (const wait of WAITS) {
        if (response.status < 500) {
            break;
        }

        await tools.sleep(wait);
        response = await ask();
    }

    return response;
}

async function versions(tools, url = CATALOG) {
    const response = await fetched(tools, url);
    if (!response.ok) {
        throw new Error(`the catalogue answered ${response.status}`);
    }

    return JSON.parse(await response.text())[0].versions;
}

// The build of the first version listed. One it lacks is said rather than replaced by an older
// one, which would try an update nobody makes.
function before(entries, target) {
    const { version } = entries[0];
    const found = entries.find((entry) => entry.version === version && entry.sourceUrl.endsWith(`-${target}.zip`));
    if (!found) {
        throw new Error(`${version} has no ${target} build in the catalogue`);
    }

    return found;
}

function named(entries, version) {
    const found = entries.find((entry) => entry.version === version);
    if (!found) {
        throw new Error(`${version} is not in the catalogue`);
    }

    return found;
}

async function unpack(tools, zip) {
    const folder = tools.temp();
    const { code, stderr } = await tools.run('unzip', ['-q', zip, '-d', folder]);
    if (code !== 0) {
        throw new Error(`could not unpack ${path.basename(zip)}: ${stderr.trim()}`);
    }

    return folder;
}

async function download(tools, entry) {
    const file = path.basename(new URL(entry.sourceUrl).pathname);
    const response = await fetched(tools, entry.sourceUrl);
    if (!response.ok) {
        throw new Error(`could not download ${file}: ${response.status}`);
    }

    const bytes = Buffer.from(await response.arrayBuffer());
    // MD5, because that is what Jellyfin's catalogue format carries.
    const sum = crypto.createHash('md5').update(bytes).digest('hex');
    if (sum !== entry.checksum.toLowerCase()) {
        throw new Error(`checksum of ${file} is ${sum}, the catalogue says ${entry.checksum}`);
    }

    const zip = path.join(tools.temp(), file);
    fs.writeFileSync(zip, bytes);

    return unpack(tools, zip);
}

module.exports = { CATALOG, versions, before, named, unpack, download };
