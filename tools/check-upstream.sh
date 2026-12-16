#!/usr/bin/env bash
# Checks whether upstream CSP moved past the vendored spec. Compares the
# upstream branch's specification/VERSION and conformance tree with the commit
# pinned in spec/<version>/SPEC_COMMIT. Prints a summary and exits 1 when
# either changed. Read-only: it opens and posts nothing.
#
# Usage: tools/check-upstream.sh [branch]   (default: main)
set -euo pipefail

SPEC_VERSION="0.19.0"
UPSTREAM_URL="${CSP_UPSTREAM_URL:-https://github.com/craftsharingprotocol/craftsharingprotocol.git}"
branch="${1:-main}"

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
pinned="$(tr -d '[:space:]' < "$repo_root/spec/$SPEC_VERSION/SPEC_COMMIT")"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
git init -q "$work/upstream"
cd "$work/upstream"
git fetch -q --filter=blob:none "$UPSTREAM_URL" "$pinned" "refs/heads/$branch:refs/remotes/upstream/$branch"
head="$(git rev-parse "upstream/$branch")"

pinned_version="$(git cat-file blob "$pinned:specification/VERSION" | tr -d '[:space:]')"
head_version="$(git cat-file blob "$head:specification/VERSION" | tr -d '[:space:]')"
pinned_tree="$(git rev-parse "$pinned:specification/conformance")"
head_tree="$(git rev-parse "$head:specification/conformance")"

echo "Pinned:   $pinned (VERSION $pinned_version)"
echo "Upstream: $branch at $head (VERSION $head_version)"

changed=0
if [[ "$pinned_version" != "$head_version" ]]; then
  echo
  echo "specification/VERSION changed: $pinned_version -> $head_version"
  changed=1
fi
if [[ "$pinned_tree" != "$head_tree" ]]; then
  echo
  echo "specification/conformance changed:"
  git diff --stat "$pinned" "$head" -- specification/conformance
  changed=1
fi

tags="$(git ls-remote --tags --refs "$UPSTREAM_URL" 'csp--v*' | sed 's#.*refs/tags/##' | sort -V)"
if [[ -n "$tags" ]]; then
  echo
  echo "Upstream spec tags: $(echo "$tags" | tr '\n' ' ')"
fi

if [[ "$changed" -eq 1 ]]; then
  echo
  echo "Upstream moved past the vendored spec. To port: pin the new commit in"
  echo "spec/<version>/SPEC_COMMIT, run tools/sync-spec.sh, and review the conformance delta."
  exit 1
fi
echo
echo "No change in VERSION or the conformance tree."
