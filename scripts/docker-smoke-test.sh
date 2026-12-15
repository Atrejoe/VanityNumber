#!/usr/bin/env bash
# Smoke test for the Docker images: builds the compose stack, starts it, and checks that
#  - the API container runs on the .NET runtime matching <TargetFramework>,
#  - the API answers through the gateway,
#  - the Blazor WebAssembly app (and its _framework runtime files) is served through the gateway.
#
# Usage: scripts/docker-smoke-test.sh            (from the repository root)
set -euo pipefail

cd "$(dirname "$0")/.."

BASE_URL="${BASE_URL:-http://localhost:8083}"
COMPOSE=(docker compose -f docker-compose.yml -p vanity-smoke)

cleanup() {
    if [[ "${1:-0}" != "0" ]]; then
        echo "::group::docker compose logs"
        "${COMPOSE[@]}" logs --no-color || true
        echo "::endgroup::"
    fi
    "${COMPOSE[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
}
trap 'cleanup $?' EXIT

fail() { echo "❌ $*" >&2; exit 1; }

tfm=$(sed -n 's:.*<TargetFramework>\(net[0-9.]*\)</TargetFramework>.*:\1:p' VanityNumber.Api/VanityNumber.Api.csproj)
expected_version="${tfm#net}"
echo "🎯 Target framework: $tfm (expecting .NET $expected_version runtime)"

echo "🔨 Building images"
"${COMPOSE[@]}" build

echo "🔍 Checking .NET runtime inside the API image"
runtimes=$("${COMPOSE[@]}" run --rm --no-deps --entrypoint dotnet vanity-api --list-runtimes)
echo "$runtimes"
grep -q "^Microsoft.AspNetCore.App ${expected_version//./\\.}\." <<<"$runtimes" \
    || fail "API image does not contain Microsoft.AspNetCore.App $expected_version"

echo "🚀 Starting stack"
"${COMPOSE[@]}" up -d

echo "⏳ Waiting for gateway at $BASE_URL"
for _ in $(seq 1 60); do
    if curl -fsS "$BASE_URL/api/VanityNumber/dictionaries" >/dev/null 2>&1; then break; fi
    sleep 2
done

echo "🔍 API: dictionaries"
dictionaries=$(curl -fsS "$BASE_URL/api/VanityNumber/dictionaries") || fail "dictionaries endpoint unreachable"
grep -q '"wordCount"' <<<"$dictionaries" || fail "unexpected dictionaries response: $dictionaries"

echo "🔍 API: convert"
convert=$(curl -fsS "$BASE_URL/api/VanityNumber/convert/2255?dictionaries=English") || fail "convert endpoint failed"
grep -q '"matches":\[{' <<<"$convert" || fail "convert returned no matches: $convert"

echo "🔍 Web: index.html"
index=$(curl -fsS "$BASE_URL/") || fail "web index unreachable"
grep -q "<title>Vanity Number Generator</title>" <<<"$index" || fail "index.html does not look like the Blazor app"

echo "🔍 Web: Blazor runtime files referenced by index.html"
# blazor.webassembly.js plus the fingerprinted .NET runtime files from the importmap
# (the un-fingerprinted importmap keys are not real files, so they are skipped).
mapfile -t framework_js < <(grep -oE '_framework/(blazor\.webassembly|[a-z.]+\.[a-z0-9]{8,})\.js' <<<"$index" | sort -u)
printf '%s\n' "${framework_js[@]}" | grep -q '^_framework/blazor\.webassembly\.js$' || fail "index.html does not load blazor.webassembly.js"
printf '%s\n' "${framework_js[@]}" | grep -q '^_framework/dotnet\.[a-z0-9]*\.js$' || fail "index.html does not reference the .NET WebAssembly runtime (dotnet.<fingerprint>.js)"
for js in "${framework_js[@]}"; do
    # Check the content type too: the SPA fallback would answer 200 with index.html for a missing file.
    content_type=$(curl -fsS -o /dev/null -w '%{content_type}' "$BASE_URL/$js") || fail "$js is not served"
    [[ "$content_type" == *javascript* ]] || fail "$js served as '$content_type' instead of JavaScript"
    echo "  ✓ $js"
done

echo "✅ Docker smoke test passed"
