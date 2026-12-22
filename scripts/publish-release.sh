#!/usr/bin/env bash
# What release.yml and prerelease.yml share once a tag may have been published already: finding
# the releases that carry it, and finishing the one an earlier attempt of the workflow left.
#
#   publish-release.sh count TAG            how many releases carry the tag, drafts included
#   publish-release.sh finish TAG ZIP...    gives that release these zips, and publishes it
#
# Making the tag and creating the release stay in each workflow: the commit that is tagged, the
# notes and the flags are not the same.
set -euo pipefail

usage() {
  echo "usage: publish-release.sh count TAG | finish TAG ZIP..." >&2
  exit 2
}

# Assigned before it is read, so that gh failing, or answering anything but a list, fails the
# step instead of passing for no release. Drafts are listed: gh creates a release as one,
# uploads, then publishes, and an attempt cancelled or killed in between leaves the draft, which
# only a published release's download URL serves. Every page, not the newest hundred
# `gh release list` stops at, beyond which an earlier attempt's draft would read as absent.
count() {
  local releases
  # bash turns -e off inside $(count ...), so the failure is passed on by hand.
  releases=$(gh api --paginate --slurp "repos/{owner}/{repo}/releases?per_page=100") || return
  jq -e --arg t "$1" 'if type == "array" and all(.[]; type == "array") then add // [] | map(select(.tag_name == $t)) | length else error("gh did not answer the list of releases") end' <<<"$releases"
}

finish() {
  local tag=$1 carrying release author zip digest
  shift

  # gh names a release by its tag, and with two it picks one: an upload or a publish could land
  # on the one the workflow did not make.
  carrying=$(count "$tag")
  if [ "$carrying" -ne 1 ]; then
    echo "::error::$carrying releases carry $tag, drafts included, and this run leaves them all as they are. Keep the one it should finish, delete the others, then rerun the failed job." >&2
    exit 1
  fi

  release=$(gh release view "$tag" --json assets,isDraft,author)

  # The tag being this run's does not make the release its own: a draft somebody prepared is
  # found the same way. The workflows make their releases with GITHUB_TOKEN, so they are the
  # bot's; a step that used another token, an App's or a person's, would change this login with
  # it. The author rather than a mark in the notes, which are rewritten by hand once it is out.
  author=$(jq -r .author.login <<<"$release")
  if [ "$author" != "github-actions[bot]" ]; then
    echo "::error::The release for $tag was made by $author, not by this workflow, and is left as it is. Delete it or give it another tag, then rerun the failed job." >&2
    exit 1
  fi

  echo "The release exists already. Replacing the assets that differ and publishing it if it is a draft."

  # By digest, not by name or size: "Re-run all jobs" rebuilds the zips, and a rebuilt zip has
  # the same size and other bytes, so the manifest's checksum would no longer match what the
  # release serves.
  for zip in "$@"; do
    digest="sha256:$(shasum -a 256 "$zip" | cut -d' ' -f1)"
    if ! jq -e --arg n "$(basename "$zip")" --arg d "$digest" \
      'any(.assets[]; .name == $n and .digest == $d and .state == "uploaded")' <<<"$release" >/dev/null; then
      gh release upload "$tag" "$zip" --clobber
    fi
  done

  if [ "$(jq -r .isDraft <<<"$release")" = "true" ]; then
    gh release edit "$tag" --draft=false
  fi
}

case "${1-}" in
  count) [ $# -eq 2 ] || usage; count "$2" ;;
  finish) [ $# -ge 3 ] || usage; finish "${@:2}" ;;
  *) usage ;;
esac
