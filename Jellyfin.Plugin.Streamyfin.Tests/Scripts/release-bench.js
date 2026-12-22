// What the tests of the publishing scripts share: git on its own, and a stand-in for gh that keeps
// its releases in a folder and records what it is asked to change. One stand-in, so that what is
// learnt about gh is written once (#317).

import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

// Git run from a hook exports GIT_DIR, GIT_INDEX_FILE and GIT_WORK_TREE with absolute
// paths, and every git below would then act on the developer's own repository. None of
// them, and no global or system configuration either.
const isolated = Object.fromEntries(Object.entries(process.env).filter(([key]) => !key.startsWith("GIT_")));
const base = {
    ...isolated,
    GIT_CONFIG_GLOBAL: "/dev/null",
    GIT_CONFIG_NOSYSTEM: "1",
    // Who commits, here rather than in each repository: four processes less for every one made.
    GIT_AUTHOR_NAME: "test",
    GIT_AUTHOR_EMAIL: "test@example.com",
    GIT_COMMITTER_NAME: "test",
    GIT_COMMITTER_EMAIL: "test@example.com",
};

const decode = (bytes) => new TextDecoder().decode(bytes);
export const sh = (cwd, args, env = {}) => {
    const result = Bun.spawnSync(args, { cwd, env: { ...base, ...env }, stdout: "pipe", stderr: "pipe" });
    return { code: result.exitCode, output: decode(result.stdout) + decode(result.stderr) };
};
export const git = (cwd, ...args) => {
    const result = sh(cwd, ["git", ...args]);
    if (result.code !== 0) throw new Error(`git ${args.join(" ")} failed: ${result.output}`);
    return result.output.trim();
};

// gh as the workflows use it. Each release is a folder with its tag and author, so a tag
// can carry several, as GitHub allows for drafts. release create makes a draft, uploads,
// then publishes, and deletes its draft when an upload fails; only a gh that is killed
// leaves the draft behind. It refuses a tag only when a published release has it: its check
// is a HEAD on releases/tags/<tag>, which answers for published releases alone
// (publishedReleaseExists in cli/cli). view, upload and edit name a release by its tag.
// Which one gh gets when several carry it is not defined, v2.98 running the published and
// the draft lookups at once and keeping the first to answer; this one takes the published
// release, else the oldest draft, and the script refuses a tag several releases carry, so
// no test depends on the order. view prints only the fields --json asks for, as gh does,
// and upload refuses an asset that is there already unless told --clobber. The list of releases
// includes drafts, view gives each asset's digest, and each can be told to fail the way a call to
// GitHub can, by a file in $STATE.
const GH = `#!/usr/bin/env bash
set -eu
mkdir -p "$STATE/releases"
# gh api lists the releases a page at a time, the newest first, per_page to a page (30
# when it says nothing); --paginate reads every page and --slurp puts them in one array.
if [ "$1" = api ]; then
  if [ -f "$STATE/fail-list" ]; then echo "HTTP 502: Bad Gateway" >&2; exit 1; fi
  if [ -f "$STATE/odd-list" ]; then echo '{"message":"Server Error"}'; exit 0; fi
  paginate=0; slurp=0; per=30
  for arg in "$@"; do
    case "$arg" in
      --paginate) paginate=1 ;;
      --slurp) slurp=1 ;;
      *per_page=*) per="\${arg##*per_page=}" ;;
    esac
  done
  pages=(); page=""; n=0
  for name in $(ls -r "$STATE/releases"); do
    r="$STATE/releases/$name"
    [ -d "$r" ] || continue
    draft=false; [ -f "$r/draft" ] && draft=true
    read -r tagged < "$r/tag"
    page="$page\${page:+,}{\\"tag_name\\":\\"$tagged\\",\\"draft\\":$draft}"; n=$((n + 1))
    if [ $n -eq "$per" ]; then pages+=("[$page]"); page=""; n=0; fi
  done
  [ -z "$page" ] && [ \${#pages[@]} -gt 0 ] || pages+=("[$page]")
  [ $paginate = 1 ] || pages=("\${pages[0]}")
  if [ $slurp = 1 ]; then (IFS=,; printf '[%s]\\n' "\${pages[*]}"); else printf '%s\\n' "\${pages[@]}"; fi
  exit 0
fi
verb="$2"
tag="$3"; shift 3
named() {
  local r tagged first=""
  for r in "$STATE"/releases/*; do
    [ -d "$r" ] && read -r tagged < "$r/tag" && [ "$tagged" = "$tag" ] || continue
    if [ ! -f "$r/draft" ]; then echo "$r"; return; fi
    [ -n "$first" ] || first=$r
  done
  echo "$first"
}
release=$(named)
case "$verb" in
  view)
    [ -n "$release" ] || { echo "release not found" >&2; exit 1; }
    fields=""; while [ $# -gt 0 ]; do [ "$1" = "--json" ] && fields="$2"; shift; done
    out=""
    for field in $(echo "$fields" | tr ',' ' '); do
      case "$field" in
        isDraft) value=false; [ -f "$release/draft" ] && value=true ;;
        author) value="{\\"login\\":\\"$(cat "$release/author")\\"}" ;;
        assets)
          value="["; first=1
          for f in "$release"/assets/*; do
            [ -e "$f" ] || continue
            [ $first = 1 ] || value="$value,"; first=0
            value="$value{\\"name\\":\\"$(basename "$f")\\",\\"size\\":$(wc -c < "$f" | tr -d ' '),\\"digest\\":\\"sha256:$(shasum -a 256 "$f" | cut -d' ' -f1)\\",\\"state\\":\\"uploaded\\"}"
          done
          value="$value]" ;;
        *) echo "unexpected field: $field" >&2; exit 2 ;;
      esac
      out="$out\${out:+,}\\"$field\\":$value"
    done
    printf '{%s}\\n' "$out" ;;
  create)
    if [ -f "$STATE/fail-create" ]; then echo "HTTP 502: release not created" >&2; exit 1; fi
    if [ -n "$release" ] && [ ! -f "$release/draft" ]; then echo "a release with the same tag name already exists: $tag" >&2; exit 1; fi
    last=$(ls "$STATE/releases" | sort | tail -1)
    release="$STATE/releases/$(printf '%03d' $(( 10#\${last:-0} + 1 )))"
    mkdir -p "$release/assets"; echo "$tag" > "$release/tag"; echo "github-actions[bot]" > "$release/author"; touch "$release/draft"
    # Every option is read before the draft is made, wherever it stands among the files.
    files=()
    while [ $# -gt 0 ]; do
      case "$1" in
        --title|--notes|--target) shift ;;
        --prerelease) touch "$release/prerelease" ;;
        -*) ;;
        *) files+=("$1") ;;
      esac
      shift
    done
    for f in "\${files[@]}"; do
      if [ -n "$(ls "$release/assets")" ]; then
        if [ -f "$STATE/kill-upload" ]; then exit 137; fi
        if [ -f "$STATE/fail-upload" ]; then rm -rf "$release"; echo "upload failed, draft cleaned up" >&2; exit 1; fi
      fi
      cp "$f" "$release/assets/"
    done
    rm -f "$release/draft"; echo "create $tag" >> "$STATE/log" ;;
  upload)
    [ -n "$release" ] || exit 1
    clobber=false; for f in "$@"; do [ "$f" = "--clobber" ] && clobber=true; done
    for f in "$@"; do
      case "$f" in -*) continue ;; esac
      if [ -e "$release/assets/$(basename "$f")" ] && [ $clobber = false ]; then echo "asset under the same name already exists: $(basename "$f")" >&2; exit 1; fi
      cp "$f" "$release/assets/"; echo "upload $(basename "$f")" >> "$STATE/log"
    done ;;
  edit)
    [ -n "$release" ] || exit 1; rm -f "$release/draft"; echo "publish $tag" >> "$STATE/log" ;;
  *) echo "unexpected: gh release $verb $tag $*" >&2; exit 2 ;;
esac
`;

// A folder of its own with the stand-ins first in PATH, and what removes them all.
const benches = [];
export const cleanUp = () => {
    for (const dir of benches.splice(0)) rmSync(dir, { recursive: true, force: true });
};
export const bench = (name, standIns = {}) => {
    const root = mkdtempSync(join(tmpdir(), `${name}-`));
    benches.push(root);
    const box = { root, origin: join(root, "origin.git"), bin: join(root, "bin"), state: join(root, "state") };
    for (const dir of [box.bin, box.state, join(root, "tmp")]) mkdirSync(dir);
    for (const [command, script] of Object.entries({ gh: GH, ...standIns })) {
        writeFileSync(join(box.bin, command), script);
        chmodSync(join(box.bin, command), 0o755);
    }
    box.env = { PATH: `${box.bin}:${process.env.PATH}`, GITHUB_TOKEN: "unused", RUNNER_TEMP: join(root, "tmp"), STATE: box.state };
    return box;
};

// Makes gh fail, or answer something odd, the way the file it looks for says.
export const tell = (box, what) => writeFileSync(join(box.state, what), "");
export const untell = (box, what) => rmSync(join(box.state, what));

export const BOT = "github-actions[bot]";
export const zipsOf = (version) => ["jf11", "jf12"].map((target) => `streamyfin-${version}-${target}.zip`);

// A release that is there before the script runs, made by an earlier attempt or by a person.
// `assets` gives the content of each.
export const leave = (box, { tag, author = BOT, draft = false, prerelease = false, assets = {}, notes }) => {
    const root = join(box.state, "releases");
    mkdirSync(root, { recursive: true });
    const last = Number(readdirSync(root).sort().at(-1) ?? 0);
    const dir = join(root, String(last + 1).padStart(3, "0"));
    mkdirSync(join(dir, "assets"), { recursive: true });
    writeFileSync(join(dir, "tag"), `${tag}\n`);
    writeFileSync(join(dir, "author"), `${author}\n`);
    if (draft) writeFileSync(join(dir, "draft"), "");
    if (prerelease) writeFileSync(join(dir, "prerelease"), "");
    if (notes) writeFileSync(join(dir, "notes"), notes);
    for (const [asset, content] of Object.entries(assets)) writeFileSync(join(dir, "assets", asset), content);
};
// Every release carrying the tag, in the order they were made, with what each asset holds.
export const releasesOf = (box, tag) => {
    const root = join(box.state, "releases");
    if (!existsSync(root)) return [];
    return readdirSync(root).sort().map((name) => join(root, name))
        .filter((dir) => readFileSync(join(dir, "tag"), "utf8").trim() === tag)
        .map((dir) => ({
            author: readFileSync(join(dir, "author"), "utf8").trim(),
            draft: existsSync(join(dir, "draft")),
            prerelease: existsSync(join(dir, "prerelease")),
            assets: Object.fromEntries(readdirSync(join(dir, "assets")).sort().map((name) => [name, readFileSync(join(dir, "assets", name), "utf8")])),
            ...(existsSync(join(dir, "notes")) ? { notes: readFileSync(join(dir, "notes"), "utf8") } : {}),
        }));
};
// What gh was asked to change, nothing when it was never reached.
export const changes = (box) => {
    const log = join(box.state, "log");
    return existsSync(log) ? readFileSync(log, "utf8").trim().split("\n").filter(Boolean) : [];
};
// The commit a ref of the origin is on, or null.
export const onOrigin = (box, ref) => {
    const result = sh(box.root, ["git", "--git-dir", box.origin, "rev-parse", "--verify", "--quiet", `${ref}^{commit}`]);
    return result.code === 0 ? result.output.trim() : null;
};
