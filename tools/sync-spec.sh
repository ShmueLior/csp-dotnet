#!/usr/bin/env bash
# Vendors the Craft Sharing Protocol spec into spec/<version>/ from the
# upstream commit pinned in spec/<version>/SPEC_COMMIT.
#
# Usage:
#   tools/sync-spec.sh           rewrite spec/<version>/ from the pinned commit
#   tools/sync-spec.sh --check   fail if spec/<version>/ differs from the pinned commit
#
# Files are written from raw Git blobs (git cat-file), never from a checkout,
# so line endings and fixture bytes are exact on every OS.
set -euo pipefail

SPEC_VERSION="0.19.0"
UPSTREAM_URL="${CSP_UPSTREAM_URL:-https://github.com/craftsharingprotocol/craftsharingprotocol.git}"

# Upstream path -> path under spec/<version>/. A trailing slash copies a tree.
MAPPINGS=(
  "specification/VERSION=VERSION"
  "LICENSE=LICENSE"
  "specification/spec/openrpc.json=openrpc.json"
  "specification/spec/schemas/=schemas/"
  "specification/spec/data-model.md=spec/data-model.md"
  "specification/spec/protocol.md=spec/protocol.md"
  "specification/spec/client-requirements.md=spec/client-requirements.md"
  "specification/spec/protocol-errors.md=spec/protocol-errors.md"
  "specification/spec/glossary.md=spec/glossary.md"
  "specification/docs/MINIMAL.md=docs/MINIMAL.md"
  "specification/docs/build-a-backend.md=docs/build-a-backend.md"
  "specification/conformance/README.md=conformance/README.md"
  "specification/conformance/suite.schema.json=conformance/suite.schema.json"
  "specification/conformance/cases/=conformance/cases/"
  "specification/conformance/fixtures/=conformance/fixtures/"
)

mode="sync"
case "${1:-}" in
  "") ;;
  --check) mode="check" ;;
  *) echo "usage: $0 [--check]" >&2; exit 2 ;;
esac

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
target="$repo_root/spec/$SPEC_VERSION"
commit_file="$target/SPEC_COMMIT"

if [[ ! -f "$commit_file" ]]; then
  echo "error: $commit_file not found" >&2
  exit 1
fi
commit="$(tr -d '[:space:]' < "$commit_file")"
if [[ ! "$commit" =~ ^[0-9a-f]{40}$ ]]; then
  echo "error: $commit_file must hold a full 40-character lowercase commit SHA, found '$commit'" >&2
  exit 1
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
upstream="$work/upstream"
out="$work/out"
mkdir -p "$out"

echo "Fetching $UPSTREAM_URL at $commit"
git init -q "$upstream"
git -C "$upstream" fetch -q --depth 1 "$UPSTREAM_URL" "$commit"

actual_version="$(git -C "$upstream" cat-file blob "$commit:specification/VERSION" | tr -d '[:space:]')"
if [[ "$actual_version" != "$SPEC_VERSION" ]]; then
  echo "error: upstream specification/VERSION at $commit is '$actual_version', expected '$SPEC_VERSION'" >&2
  exit 1
fi

write_blob() {
  local src="$1" dest="$2"
  mkdir -p "$(dirname "$out/$dest")"
  git -C "$upstream" cat-file blob "$commit:$src" > "$out/$dest"
}

for mapping in "${MAPPINGS[@]}"; do
  src="${mapping%%=*}"
  dest="${mapping#*=}"
  if [[ "$src" == */ ]]; then
    count=0
    while IFS= read -r -d '' path; do
      write_blob "$path" "$dest${path#"$src"}"
      count=$((count + 1))
    done < <(git -C "$upstream" ls-tree -r -z --name-only "$commit" -- "$src")
    if [[ "$count" -eq 0 ]]; then
      echo "error: upstream tree $src is empty or missing at $commit" >&2
      exit 1
    fi
  else
    write_blob "$src" "$dest"
  fi
done
printf '%s\n' "$commit" > "$out/SPEC_COMMIT"

if [[ "$mode" == "check" ]]; then
  if diff -r "$out" "$target" > "$work/diff.txt"; then
    echo "spec/$SPEC_VERSION matches upstream $commit byte for byte."
  else
    echo "error: spec/$SPEC_VERSION differs from upstream $commit:" >&2
    cat "$work/diff.txt" >&2
    echo "Run tools/sync-spec.sh to restore it." >&2
    exit 1
  fi
else
  rm -rf "$target"
  mkdir -p "$target"
  cp -R "$out/." "$target/"
  echo "Vendored upstream $commit into spec/$SPEC_VERSION ($(find "$target" -type f | wc -l | tr -d ' ') files)."
fi
