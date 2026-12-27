#!/usr/bin/env bash
# Runs a published Native AOT binary on a machine without .NET, and fails when one is there or when the binary needs it.
#
#   tests/smoke.sh <folder>/brain       the graph is read, searched by words and by meaning, and written only as a
#                                       pending write, and the window's server answers
#   tests/smoke.sh <folder>/brain-<x>   the connector prints its usage and lists its two tools to an MCP client
#
# Everything it writes goes into temp dirs. brain finds its embedding model in the folder beside its own, so the brain
# smoke downloads it there.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
binary="$1"
folder="$(cd "$(dirname "$binary")" && pwd)"
binary="$folder/$(basename "$binary")"
tmp="$(mktemp -d)"
serve_pid=""
cleanup() {
    [[ -z "$serve_pid" ]] || kill "$serve_pid" 2>/dev/null || true
    rm -rf "$tmp"
}
trap cleanup EXIT

fail() {
    echo "smoke: $*" >&2
    exit 1
}

# Everywhere a .NET program looks for its runtime: DOTNET_ROOT, the install location file and the default folders.
! command -v dotnet >/dev/null || fail "dotnet is on PATH, so this proves nothing: $(command -v dotnet)"
[[ -z "$(env | grep '^DOTNET_ROOT' || true)" ]] || fail "DOTNET_ROOT is set, so this proves nothing"
for place in /usr/share/dotnet /usr/lib/dotnet /usr/local/share/dotnet /etc/dotnet; do
    [[ ! -e "$place" ]] || fail "$place is there, so this proves nothing"
done
[[ -z "$(find "$folder" -name '*.dll')" ]] || fail "$folder holds managed code, so it is not Native AOT: $(find "$folder" -name '*.dll')"

export HOME="$tmp/home" BRAIN_HOME="$tmp/data" CLAUDE_CONFIG_DIR="$tmp/claude"
export XDG_CONFIG_HOME="$tmp/config" XDG_DATA_HOME="$tmp/share" XDG_STATE_HOME="$tmp/state"
mkdir -p "$HOME"
cd "$tmp"

# wait_for <file> <pattern>: waits up to 30 seconds until the file holds the pattern.
wait_for() {
    local i
    for ((i = 0; i < 300; i++)); do
        ! grep -q "$2" "$1" 2>/dev/null || return 0
        sleep 0.1
    done
    return 1
}

smoke_brain() {
    local node="$BRAIN_HOME/graph/global/smoke.md" before staged found page
    mkdir -p "$BRAIN_HOME/graph/global" "$BRAIN_HOME/graph/personal"
    cat >"$node" <<'NODE'
---
kind: information
subjects: []
named-by: agent
born: 2026-12-27
---
# The cat sleeps on a warm windowsill

## Why
Kittens like the sun.

## Edges
NODE
    git -C "$BRAIN_HOME" init -q
    git -C "$BRAIN_HOME" add -A
    git -C "$BRAIN_HOME" -c user.name=smoke -c user.email=smoke@localhost commit -q -m seed

    "$binary" check || fail "brain check failed"

    # The node shares no word that counts with the query, so only the model, run by ONNX Runtime, can find it.
    "$root/tests/model.sh" "$folder/../model"
    found="$("$binary" lookup where a feline naps 2>"$tmp/lookup.err")" || fail "brain lookup failed: $(cat "$tmp/lookup.err")"
    [[ ! -s "$tmp/lookup.err" ]] || fail "lookup did not rank by meaning: $(cat "$tmp/lookup.err")"
    echo "$found"
    grep -q '^global:smoke ' <<<"$found" || fail "lookup by meaning did not find global:smoke"
    # The words of a node are kept in SQLite's full-text index.
    grep -q '^global:smoke ' <<<"$("$binary" lookup windowsill)" || fail "lookup by keyword did not find global:smoke"
    [[ "$(head -c 15 "$BRAIN_HOME/cache/search.sqlite")" == "SQLite format 3" ]] || fail "lookup wrote no SQLite index"

    before="$(git -C "$BRAIN_HOME" status --porcelain -- graph)"
    staged="$(BRAIN_JUDGE=off "$binary" add global pot "A teapot holds tea" --subjects drinks --kind idea)" || fail "brain add failed"
    grep -q 'pending [0-9a-f]\{12\}' <<<"$staged" || fail "brain add staged nothing: $staged"
    [[ "$(git -C "$BRAIN_HOME" status --porcelain -- graph)" == "$before" ]] || fail "brain add wrote to the graph without a yes"

    export BRAIN_PORT=$((20000 + RANDOM % 20000)) BRAIN_BROWSER="$tmp/browser"
    printf '#!/usr/bin/env bash\necho opened >"%s"\n' "$tmp/opened" >"$BRAIN_BROWSER"
    chmod +x "$BRAIN_BROWSER"
    "$binary" serve >"$tmp/serve.log" 2>&1 &
    serve_pid=$!
    wait_for "$tmp/opened" opened || fail "brain serve opened no window: $(cat "$tmp/serve.log")"
    page="$(curl -fsS "http://127.0.0.1:$BRAIN_PORT/")" || fail "brain serve did not serve its page: $(cat "$tmp/serve.log")"
    grep -qi '<!doctype html>' <<<"$page" || fail "brain serve served no page: $page"

    [[ ! -e "$XDG_DATA_HOME/brain" ]] || fail "brain wrote outside BRAIN_HOME"
}

smoke_connector() {
    local status=0 tools
    "$binary" 2>"$tmp/usage" || status=$?
    [[ "$status" == 2 ]] || fail "$(basename "$binary") without a command exited $status: $(cat "$tmp/usage")"
    grep -q '^usage:' "$tmp/usage" || fail "$(basename "$binary") printed no usage: $(cat "$tmp/usage")"

    # stdin stays open until the server listed its tools, since a server ends when its client goes away.
    # shellcheck disable=SC2094 # reading the answers while the server writes them is the wait itself
    {
        printf '%s\n' \
            '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"smoke","version":"1"}}}' \
            '{"jsonrpc":"2.0","method":"notifications/initialized"}' \
            '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
        wait_for "$tmp/answers" '"id":2' || true
    } | "$binary" serve smoke >"$tmp/answers" 2>"$tmp/serve.log" || fail "$(basename "$binary") serve failed: $(cat "$tmp/serve.log")"
    tools="$(jq -r 'select(.id == 2) | [.result.tools[].name] | sort | join(" ")' "$tmp/answers")"
    [[ "$tools" == "fetch search" ]] || fail "$(basename "$binary") did not list fetch and search: $(cat "$tmp/answers" "$tmp/serve.log")"
}

case "$(basename "$binary")" in
brain) smoke_brain ;;
*) smoke_connector ;;
esac
echo "smoke: $(basename "$binary") runs on $(uname -sm) without .NET"
