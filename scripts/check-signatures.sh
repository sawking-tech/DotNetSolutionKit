#!/usr/bin/env bash
#
# Fails when a commit that reached a protected branch lost its signature.
#
#   scripts/check-signatures.sh <branch> <base commit or sha>
#
# A pull request reaches dev by fast-forward, never by rebase or merge commit (CLAUDE.md): a fast-forward moves
# the branch and leaves each commit as it was, so its signature and the checks that ran on it stay with it. A
# rebase recreates every commit - new SHA, no signature, and no CI run of its own - while the diff stays the same,
# so nothing that looks at a pull request can see the loss: by the time the button is pressed, the commits that
# arrived are not the commits that were checked.
#
# GitHub cannot forbid it from the ruleset: a pull request rule must name at least one merge method, squash is off
# repository-wide, and required_linear_history refuses a merge commit, which leaves rebase as the only button. So
# the loss is caught here, after the push, and a red run is the signal that a rebase merge happened.
#
#   scripts/check-signatures.sh dev origin/dev~5   the five commits that arrived last on dev
#   scripts/check-signatures.sh dev <base-sha>     everything after that commit
set -euo pipefail

branch="$1" base="$2"

commits=$(git rev-list "$base..origin/$branch" 2>/dev/null || git rev-list "$base..$branch")
[ -n "$commits" ] || { echo "nothing on $branch after $base to check"; exit 0; }

unsigned=""
while read -r sha; do
    [ -n "$sha" ] || continue
    # The question is whether the commit carries a signature, read from the object itself. `%G?` answers a different
    # one - whether this machine can verify it - and a CI runner has no keyring and no allowed signers file, so an ssh
    # signature there reports as none at all, and git writes "gpg.ssh.allowedSignersFile needs to be configured".
    if ! git cat-file commit "$sha" | grep -qi '^gpgsig'; then
        unsigned+="    ${sha:0:7} $(git log -1 --format='%s' "$sha")"$'\n'
    fi
done <<< "$commits"

if [ -n "$unsigned" ]; then
    echo "::error::$branch carries commits without a signature:"
    printf '%s' "$unsigned"
    echo "A pull request reaches $branch by fast-forward, never by rebase (CLAUDE.md): a rebase recreates every commit, and the signature and the checks that ran on it are lost with the old SHA."
    echo "A pull request rule must allow one merge method, squash is off, and linear history refuses a merge commit - so the button cannot be removed. Merge the next pull request by fast-forward, through promote.yml."
    exit 1
fi

echo "$branch: every commit after $base keeps its signature"
