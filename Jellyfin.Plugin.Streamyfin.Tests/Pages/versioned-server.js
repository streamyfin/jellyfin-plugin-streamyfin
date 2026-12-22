// The server's side of config/yaml for the pages' tests, as the plugin answers it: a document made
// from another version than the one it holds is refused with a 409, which ApiClient hands over as a
// rejection with the response, and a stored one is answered with what was made of it.
export const versionedServer = (jsYaml, config) => {
    let gate = null;
    const answered = (answer) => ({ json: async () => answer });

    const server = {
        holds: jsYaml.dump(config),
        // The same content is the same version, as the plugin's digest is.
        get version() {
            return `v${Bun.hash(server.holds)}`;
        },
        posts: [],
        reads: 0,

        // What it makes of a document it stores, the sentence it refuses one with, whether it
        // stores one and loses its answer, and whether it can be reached at all.
        keep: (yaml) => yaml,
        refuses: null,
        lost: false,
        down: false,

        stored: () => jsYaml.load(server.holds),
        // Somebody else's save.
        elsewhere: (change) => {
            const now = server.stored();
            change(now);
            server.holds = jsYaml.dump(now);
        },
        // Holds the answer to the next save back until what this gives is called.
        hold: () => {
            let release;
            gate = new Promise((resolve) => { release = resolve; });
            return release;
        },

        ajax: async ({ type = "GET", data }) => {
            if (server.down) throw new TypeError("Failed to fetch");
            if (type === "GET") {
                server.reads += 1;
                return answered({ Value: server.holds, Version: server.version });
            }

            const { Value, Version } = JSON.parse(data);
            const waited = gate;
            gate = null;
            server.posts.push({ Value, Version });

            if (server.refuses) {
                const refusal = answered({ Error: true, Message: server.refuses });
                await waited;
                return refusal;
            }
            if (Version !== undefined && Version !== server.version) {
                await waited;
                throw { status: 409, ...answered({ Error: true, Message: "Nothing was saved: the configuration was changed since this page read it." }) };
            }

            server.holds = server.keep(Value);
            const stored = answered({ Error: false, Value: server.holds, Version: server.version });
            const { lost } = server;
            await waited;
            if (lost) throw { status: 504 };
            return stored;
        },
    };
    return server;
};

// What Jellyfin's dashboard gives a page, with what it was asked to say.
export const dashboard = () => {
    const alerts = [];
    return {
        alerts,
        showLoadingMsg() {},
        hideLoadingMsg() {},
        processPluginConfigurationUpdateResult() {},
        alert: (message) => alerts.push(message),
    };
};
