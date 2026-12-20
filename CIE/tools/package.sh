#!/usr/bin/env bash
# Build a source-only release archive for CIE.
#
# Excludes build output (bin/, obj/), IDE/tooling state (.polydev/, .vs/),
# local scratch (tmp/) and any local learning state. Run from the repo root:
#
#   ./tools/package.sh [output.zip]
#
# The archive is written to dist/ by default and is reproducible: the file
# list is derived from the working tree, never from a stale zip.

set -euo pipefail

cd "$(dirname "$0")/.."
ROOT="$PWD"
OUT="${1:-$ROOT/dist/cie-release.zip}"

# Everything that must never ship. Keep in sync with .gitignore.
EXCLUDES=(
  "bin" "obj"
  ".polydev" ".vs" ".vscode" ".idea" ".git"
  "tmp" "dist" "TestResults"
  "*.user" "*.suo" "*.trx" "*.coverage" "*.swp" "*.tmp"
  "cie-learning.json" "*.bak"
)

if ! command -v zip >/dev/null 2>&1; then
  echo "error: 'zip' is not installed (apk add zip)" >&2
  exit 1
fi

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT

# Copy the tree, then prune. tar is used because it handles the exclude list
# in one pass and preserves the relative paths.
mkdir -p "$STAGE/cie"
tar -C "$ROOT" -cf - \
  $(printf -- '--exclude=%s ' "${EXCLUDES[@]}") \
  . | tar -C "$STAGE/cie" -xf -

# Assert the package is clean before zipping: a leak here is a release bug.
leaked="$(find "$STAGE/cie" \( -name bin -o -name obj -o -name .polydev -o -name tmp \) -print | head -5)"
if [ -n "$leaked" ]; then
  echo "error: excluded directories leaked into the package:" >&2
  echo "$leaked" >&2
  exit 1
fi

mkdir -p "$(dirname "$OUT")"
rm -f "$OUT"
( cd "$STAGE" && zip -qr "$OUT" cie )

echo "wrote $OUT"
echo "files: $(unzip -Z1 "$OUT" | wc -l)"
echo "contains .polydev: $(unzip -Z1 "$OUT" | grep -c '\.polydev/' || true)"
echo "contains bin/obj: $(unzip -Z1 "$OUT" | grep -cE '/(bin|obj)/' || true)"
