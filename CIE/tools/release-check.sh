#!/bin/sh
# CIE release check: build the solution, run every test project, smoke-test the CLI.
# Exits non-zero if anything fails.
#
#   ./tools/release-check.sh
#
# Set CIE_DOTNET_HOME to override the CLI home (defaults to a temp dir, which
# works around the "File size limit exceeded" crash on some sandboxes).
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$ROOT"

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_CLI_HOME="${CIE_DOTNET_HOME:-/tmp/dnhome}"
export DOTNET_EnableWriteXorExecute=0

echo "== SDK =="
dotnet --version

echo
echo "== Build =="
dotnet build CIE.sln -v q --nologo

echo
echo "== Tests =="
# Build the runner first so its output is not mixed into the results.
dotnet build tools/CIE.TestRunner/CIE.TestRunner.csproj -v q --nologo

ASSEMBLIES=$(ls tests/*/bin/Debug/net8.0/CIE.*.Tests.dll)
if [ -z "$ASSEMBLIES" ]; then
    echo "no test assemblies found" >&2
    exit 1
fi

dotnet run --project tools/CIE.TestRunner --no-build -- $ASSEMBLIES

echo
echo "== CLI smoke test =="
SMOKE=$(mktemp)
cat > "$SMOKE" <<'INPUT'
open an application
notepad
the weather is pleasant today
set volume to
75
:quit
INPUT

OUT=$(./src/CIE.Cli/bin/Debug/net8.0/cie --store "$(mktemp -u)" < "$SMOKE")
rm -f "$SMOKE"

printf '%s\n' "$OUT" | grep -E 'outcome|intent:|ask:|plan:' || true

# The unrelated sentence must not be treated as a command.
if printf '%s\n' "$OUT" | grep -q 'the weather.*application.open'; then
    echo "SMOKE FAIL: unrelated sentence matched an intent" >&2
    exit 1
fi

echo
echo "RELEASE CHECK PASSED"
