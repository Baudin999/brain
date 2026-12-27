#!/usr/bin/env bash
# The wipe drill: proves a fresh clone restores the brain and that uninstall puts back what was there. It clones this
# repo into a temp dir and runs the clone's ./install.sh, which builds brain's installer and opens its window, against
# a temp CLAUDE_CONFIG_DIR, LOCAL_BIN, BRAIN_HOME, XDG_CONFIG_HOME and XDG_STATE_HOME. A stub browser stands in for the
# window: the drill trades the launch code it was handed and makes the window's calls, as the page does.
#
#   1. A .NET SDK older than the target framework stops the install before anything changes, a machine without the
#      prerequisites hears each one named, and native Windows is sent to WSL.
#   2. The window says what brain is, offers the default permission mode, shows each change with its diff, and asks
#      replace or keep for a CLAUDE.md and a settings.json of the user's own. It refuses to install while that is
#      unanswered, and a window closed before continue keeps the choice made in it and changes nothing else outside the
#      checkout.
#   3. Continue over the user's CLAUDE.md and settings.json, with a seeded data repo cloned into BRAIN_HOME first, the
#      restore path, built JIT. The seed carries a private harness/: a rule and a settings overlay. The installer runs
#      as a bare binary, so it unpacks its harness into BRAIN_HOME/cache/harness and every part links there,
#      settings.json merges the overlay and the permission mode and runs every hook from CLAUDE_CONFIG_DIR, the private
#      rule is linked, the user's files are backed up, brain and every plugin are built and the choices are stored.
#   4. The installed CLI checks and reads the data, and scripts/publish.sh, on the stored choices, changes nothing and
#      asks nothing. The embedding model downloads from a mirror on disk, never the network, at the sources the window
#      shows: stub files are refused by their pinned SHA-256 and the install goes on. When this checkout's cache/model
#      holds the real model in its directory, the publish downloads it from the mirror and lookup ranks by meaning;
#      otherwise the drill says it skipped that.
#   5. Development, with every part, relinks each part into the clone, as brain's own development runs, saying so
#      plainly and making no backup of brain's own links, and a publish after it changes nothing.
#   6. A running brain serve, with a `brain land` waiting on it, restarts on the new build when a publish runs. The
#      successor is a child of the old server, not of the installer. The write stays before the user, and the
#      restarted window's yes lands it once and reaches the waiting land. Its source changes first, so the publish
#      rebuilds brain before the restart. A window that cannot restart ends the install with the command that fixes it.
#   7. An install with --data creating an empty data repo.
#   8. brain uninstall --yes restores the user's CLAUDE.md and settings.json byte for byte, removes every link, the
#      unpacked harness, the model, the backups and the directories it created, and leaves the data repo as it was.
#
# The clone's builds go through its own scripts/dotnet-guard.sh, and through this machine's guard, which the drill's
# config directory links. Only committed work is cloned, so the drill tests the HEAD of the worktree it runs in: a
# worker's branch before it lands, the default branch after.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# As it resolves: macOS's temp dir is under /var, a link to /private/var, and a build there takes one project for two.
tmp="$(cd "$(mktemp -d)" && pwd -P)"
clone="$tmp/brain"
seed="$tmp/seed"
machine_guard="${XDG_CONFIG_HOME:-$HOME/.config}/brain/guard"
# mise, where a machine has it find dotnet, reads its config and state under XDG_CONFIG_HOME and XDG_STATE_HOME, which
# the drill moves, so it keeps its own.
export MISE_CONFIG_DIR="${MISE_CONFIG_DIR:-${XDG_CONFIG_HOME:-$HOME/.config}/mise}"
export MISE_STATE_DIR="${MISE_STATE_DIR:-${XDG_STATE_HOME:-$HOME/.local/state}/mise}"
export CLAUDE_CONFIG_DIR="$tmp/claude" LOCAL_BIN="$tmp/bin" BRAIN_HOME="$tmp/data"
export XDG_CONFIG_HOME="$tmp/config" XDG_STATE_HOME="$tmp/state"
# The window server of the drill's data repo listens on a port of the drill's own, never the user's, and lands without
# the judge or a desktop notification. A page the installer opens in the user's browser is only recorded.
export BRAIN_PORT=$((20000 + RANDOM % 20000)) BRAIN_JUDGE=off BRAIN_NOTIFY_SEND=off BRAIN_OPEN="$tmp/stub/open"
origin="http://127.0.0.1:$BRAIN_PORT"
land_pid=""
events_pid=""
installer_pid=""
installer_events=""

# serve_pid: prints the pid of the clone's brain serve, if one runs.
serve_pid() {
    pgrep -f -- "^$clone/cache/publish/brain serve\$" || true
}

# stop_serve: stops the drill's brain serve when one runs, and exits 1 when its port still answers five seconds later.
stop_serve() {
    local i pid
    pid="$(serve_pid)"
    [[ -z "$pid" ]] || kill "$pid" 2>/dev/null || true
    for ((i = 0; i < 50; i++)); do
        curl -s -o /dev/null "$origin/" || return 0
        sleep 0.1
    done
    return 1
}
cleanup() {
    stop_serve || true
    local pid
    for pid in "$land_pid" "$events_pid" "$installer_events" "$installer_pid"; do
        [[ -z "$pid" ]] || kill "$pid" 2>/dev/null || true
    done
    rm -rf "$tmp"
}
trap cleanup EXIT

fail() {
    echo "drill: $*" >&2
    exit 1
}

mkdir -p "$tmp/stub" "$XDG_CONFIG_HOME/brain"
# The installer refuses a machine without the claude CLI, and the drill registers nothing with it, so a machine without
# one, such as a runner of GitHub Actions, gets a stand-in.
if ! command -v claude >/dev/null; then
    mkdir "$tmp/claude-cli"
    printf '#!/usr/bin/env bash\n' >"$tmp/claude-cli/claude"
    chmod +x "$tmp/claude-cli/claude"
    export PATH="$tmp/claude-cli:$PATH"
fi
[[ ! -x "$machine_guard" ]] || ln -s "$machine_guard" "$XDG_CONFIG_HOME/brain/guard"
# record <stub> <file>: a stub program that records the argument it is started with in <file>.
record() {
    cat >"$1" <<EOF
#!/usr/bin/env bash
printf '%s\n' "\$1" >>"$2"
EOF
    chmod +x "$1"
}
record "$tmp/stub/open" "$tmp/browsed"
record "$tmp/stub/installer-browser" "$tmp/installer-opened"
touch "$tmp/installer-opened"

# installer_start <log> <script> [flag...]: starts the clone's <script>, install.sh or scripts/publish.sh, waits for the
# window the installer opens, trades its launch code as the page does and holds its event stream, so the installer
# serves until installer_close. It sets installer, the window's origin, and token, its session.
installer_start() {
    local log=$1 script=$2 seen i launch url code
    shift 2
    seen="$(wc -l <"$tmp/installer-opened")"
    BRAIN_BROWSER="$tmp/stub/installer-browser" "$clone/$script" "$@" >"$log" 2>&1 </dev/null &
    installer_pid=$!
    for ((i = 0; i < 6000; i++)); do
        (($(wc -l <"$tmp/installer-opened") == seen)) || break
        kill -0 "$installer_pid" 2>/dev/null || {
            cat "$log"
            fail "$script ended before the installer opened its window"
        }
        sleep 0.1
    done
    launch="$(tail -n 1 "$tmp/installer-opened")"
    launch="${launch#--app=file://}"
    url="$(grep -oE 'http://127\.0\.0\.1:[0-9]+/#launch=[0-9a-f]+' "$launch" | head -n 1)"
    [[ -n "$url" ]] || fail "the installer's launch file holds no launch URL: $(cat "$launch")"
    installer="${url%%/#*}"
    code="${url##*=}"
    token="$(curl -fsS -X POST -H "Origin: $installer" -H 'Content-Type: application/json' -d "{\"code\":\"$code\"}" "$installer/api/launch" | jq -r .token)"
    [[ -n "$token" && "$token" != null ]] || fail "the installer's launch code did not trade for a session"
    curl -sSN -H "X-Window-Session: $token" "$installer/api/events" >/dev/null 2>&1 &
    installer_events=$!
}

# state: prints the installer's state, the one query its window asks.
state() {
    curl -fsS -H "X-Window-Session: $token" "$installer/api/state"
}

# say <command> [args-json]: runs one of the window's commands and prints the status it answered.
say() {
    curl -sS -o "$tmp/said" -w '%{http_code}' -X POST -H "Origin: $installer" -H "X-Window-Session: $token" -H 'Content-Type: application/json' \
        -d "{\"name\":\"$1\",\"args\":${2:-"{}"}}" "$installer/api/command"
}

# installer_log <log>: waits until the installer has installed, writes its log to <log>, and fails the drill with that
# log, its problem and the last lines of each build when it failed.
installer_log() {
    local i now
    for ((i = 0; i < 12000; i++)); do
        now="$(state | jq -r .status)"
        [[ "$now" == installing || "$now" == choosing && $i -lt 50 ]] || break
        sleep 0.1
    done
    state >"$1.json"
    jq -r '.log[]' "$1.json" >"$1"
    [[ "$now" == installed ]] || {
        cat "$1"
        jq -r '.problem // empty, (.build.targets[] | .name, .tail[])' "$1.json"
        fail "the installer did not install: it is $now"
    }
}

# installer_close: closes the window, as its page does, and waits until the installer has ended.
installer_close() {
    local i
    curl -fsS -o /dev/null -X POST -H "Origin: $installer" -H "X-Window-Session: $token" -d '' "$installer/api/bye" || true
    kill "$installer_events" 2>/dev/null || true
    installer_events=""
    for ((i = 0; i < 300; i++)); do
        kill -0 "$installer_pid" 2>/dev/null || break
        sleep 0.1
    done
    ! kill -0 "$installer_pid" 2>/dev/null || fail "the installer still runs after its window closed"
    wait "$installer_pid" || fail "the installer failed when its window closed"
    installer_pid=""
}

# run_installer <log> <script> [flag...]: an install through the window: it presses continue unless a publish runs on its
# own, then closes the window once it installed.
run_installer() {
    local log=$1 script=$2 said
    shift 2
    installer_start "$log.out" "$script" "$@"
    if [[ "$script" != scripts/publish.sh ]]; then
        said="$(say install)"
        [[ "$said" == 204 ]] || fail "continue answered $said: $(cat "$tmp/said")"
    fi
    installer_log "$log"
    installer_close
}

git clone -q "$root" "$clone"

# A private data repo with one node, as a restore would clone it.
mkdir -p "$seed/graph/global" "$seed/graph/personal"
cat >"$seed/graph/global/drill.md" <<'EOF'
---
kind: information
subjects: []
named-by: agent
born: 2026-10-17
---
# The node the wipe drill seeds its data repo with

## Why
The drill needs one valid node to prove a restore reads the data.

## Edges
EOF
git -C "$seed" init -q
git -C "$seed" add -A
git -C "$seed" -c user.name=drill -c user.email=drill@localhost commit -q -m seed

# The private harness the user keeps in their data repo.
mkdir -p "$seed/harness/rules"
echo "# A rule of the drill's own machine" >"$seed/harness/rules/drill.md"
printf '{"hooks": {"PreToolUse": [{"matcher": "Bash", "hooks": [{"type": "command", "command": "drill-hook"}]}]}}\n' >"$seed/harness/settings.json"
git -C "$seed" add -A
git -C "$seed" -c user.name=drill -c user.email=drill@localhost commit -q -m harness

# A CLAUDE.md and a settings.json of the user's own, from before brain.
mkdir -p "$CLAUDE_CONFIG_DIR"
echo "# The user's own instructions" >"$CLAUDE_CONFIG_DIR/CLAUDE.md"
echo '{"theme": "dark"}' >"$CLAUDE_CONFIG_DIR/settings.json"
cp "$CLAUDE_CONFIG_DIR/CLAUDE.md" "$tmp/own-CLAUDE.md"
cp "$CLAUDE_CONFIG_DIR/settings.json" "$tmp/own-settings.json"

# A Gmail account from before its directory moved under brain's: a client with no login, so nothing calls Google.
former_gmail="$XDG_CONFIG_HOME/brain-gmail"
mkdir -m 700 "$former_gmail"
echo '{"client_id": "drill", "client_secret": "drill"}' >"$former_gmail/work.json"
cp "$former_gmail/work.json" "$tmp/own-work.json"

git clone -q "$seed" "$BRAIN_HOME"

# installed_nothing <why>: fails the drill when the install changed a file it installs.
installed_nothing() {
    [[ ! -e "$LOCAL_BIN" && ! -e "$CLAUDE_CONFIG_DIR/backups" && ! -e "$BRAIN_HOME/cache/harness" ]] || fail "install touched files $1"
    cmp -s "$CLAUDE_CONFIG_DIR/CLAUDE.md" "$tmp/own-CLAUDE.md" || fail "install changed CLAUDE.md $1"
    { cmp -s "$former_gmail/work.json" "$tmp/own-work.json" && [[ ! -e "$XDG_CONFIG_HOME/brain/gmail" ]]; } || fail "install moved the Gmail account $1"
}

# untouched <why>: fails the drill when anything outside the checkout changed, install.json included.
untouched() {
    installed_nothing "$1"
    [[ ! -e "$XDG_CONFIG_HOME/brain/install.json" ]] || fail "install stored choices $1"
}

# A .NET SDK older than the target framework stops the installer before anything is touched. A stub dotnet stands in.
printf '#!/usr/bin/env bash\necho 8.0.100\n' >"$tmp/stub/dotnet"
chmod +x "$tmp/stub/dotnet"
if PATH="$tmp/stub:$PATH" "$clone/install.sh" >"$tmp/old-sdk.log" 2>&1 </dev/null; then
    fail "install went on with a too old .NET SDK"
fi
grep -q 'needs the .NET 10 SDK or newer.*found .NET SDK 8.0.100' "$tmp/old-sdk.log" || fail "install did not name the SDK it needs: $(tail -n 2 "$tmp/old-sdk.log")"
grep -q 'dotnet.microsoft.com/download' "$tmp/old-sdk.log" || fail "install did not say where to get the SDK"
untouched "after the .NET refusal"
rm "$tmp/stub/dotnet"

# A machine with none of the prerequisites hears each one named, and nothing changes. Its PATH has only the commands
# the checks run.
mkdir -p "$tmp/bare"
for tool in bash uname grep sed head dirname date tr; do
    ln -s "$(command -v "$tool")" "$tmp/bare/$tool"
done
if PATH="$tmp/bare" "$clone/install.sh" >"$tmp/bare.log" 2>&1 </dev/null; then
    fail "install went on without its prerequisites"
fi
for need in 'needs git,' 'no .NET SDK was found' '^install: 2 missing\.'; do
    grep -q "$need" "$tmp/bare.log" || fail "install did not say: $need"
done
untouched "without its prerequisites"

# Native Windows stops and points at WSL. A stub uname stands in.
printf '#!/usr/bin/env bash\necho MINGW64_NT-10.0\n' >"$tmp/stub/uname"
chmod +x "$tmp/stub/uname"
if PATH="$tmp/stub:$PATH" "$clone/install.sh" >"$tmp/windows.log" 2>&1 </dev/null; then
    fail "install went on on native Windows"
fi
grep -q 'from WSL' "$tmp/windows.log" || fail "install did not point Windows at WSL: $(tail -n 1 "$tmp/windows.log")"
rm "$tmp/stub/uname"

# The model's mirror, served from disk. It is empty until the window shows where each file comes from.
mirror="$tmp/mirror"
mkdir -p "$mirror"
export BRAIN_MODEL_URL="file://$mirror"

# The first window: it says what brain is, shows every change with its diff and asks replace or keep for the user's
# own files. It refuses to install before that answer, and closed without continue it changes nothing.
installer_start "$tmp/first.out" install.sh
state >"$tmp/first.json"
about="$(jq -r '.about | join(" ")' "$tmp/first.json")"
for said in 'never writes code itself' 'beta under active development' 'What it costs' 'Opus' 'Sonnet judge'; do
    grep -q -- "$said" <<<"$about" || fail "the window did not say: $said"
done
[[ ! -e "$XDG_CONFIG_HOME/brain/install.json" ]] || fail "the window did not open as a first install"
[[ "$(jq -r .settings.preview.data "$tmp/first.json")" == null ]] || fail "the window would make a data repo over the pre-cloned one"
[[ "$(jq -r .settings.choices.mode "$tmp/first.json")" == default ]] || fail "a first install did not offer the default permission mode"
[[ "$(jq -c .settings.choices.asks "$tmp/first.json")" == '["keepClaudeMd","keepSettings"]' ]] ||
    fail "the window did not ask replace or keep for CLAUDE.md and settings.json: $(jq -c .settings.choices.asks "$tmp/first.json")"
jq -e --arg t "$CLAUDE_CONFIG_DIR/CLAUDE.md" '.settings.preview.changes[] | select(.target == $t) | (.loss | startswith("This file is yours")) and (.diff | index("-# The user'"'"'s own instructions"))' "$tmp/first.json" >/dev/null ||
    fail "the window did not show the user's CLAUDE.md with its diff and its loss"
jq -e --arg f "+++ $CLAUDE_CONFIG_DIR/hooks/graph-door.sh" '[.settings.preview.changes[].diff[]] | index($f)' "$tmp/first.json" >/dev/null ||
    fail "the window did not show the diff of the hooks it links"
said="$(say install)"
[[ "$said" == 409 ]] || fail "the installer installed before replace or keep was answered: $said"
grep -q 'choose to replace or keep' "$tmp/said" || fail "the installer installed before replace or keep was answered: $said $(cat "$tmp/said")"
[[ "$(say choose '{"field":"keepClaudeMd","value":"true"}')" == 204 ]] || fail "the window could not keep CLAUDE.md: $(cat "$tmp/said")"
[[ "$(state | jq -c .settings.choices.asks)" == '["keepSettings"]' ]] || fail "keeping CLAUDE.md did not answer its ask"
installer_close
installed_nothing "after its window closed before continue"
[[ "$(jq -r .keepClaudeMd "$XDG_CONFIG_HOME/brain/install.json")" == true ]] || fail "the window lost the choice made before it closed"

# The model's directory and the mirror path of each of its files, as the window showed them. Each file is a stub, so
# its hash is wrong.
model_dir="$(jq -r '.settings.preview.model[]' "$tmp/first.json" | sed -n "s|^new     $clone/\(cache/model/[^:]*\): the embedding model .*|\1|p")"
[[ -n "$model_dir" ]] || fail "the window did not show where the embedding model goes"
model_files=()
while IFS= read -r file; do
    model_files+=("$file")
done < <(jq -r '.settings.preview.model[]' "$tmp/first.json" | grep -o "^        file://$mirror/.*" | sed "s|^ *file://$mirror/||")
((${#model_files[@]} > 0)) || fail "the window did not show where the embedding model's files come from"
for file in "${model_files[@]}"; do
    mkdir -p "$(dirname "$mirror/$file")"
    echo stub >"$mirror/$file"
done

run_installer "$tmp/install.log" install.sh --permission-mode acceptEdits --replace-claude-md --replace-settings --jit
grep -q "$(basename "${model_files[0]}") does not match its pinned SHA-256" "$tmp/install.log" || fail "install did not refuse a model with the wrong hash"
[[ ! -e "$clone/$model_dir" && ! -e "$clone/$model_dir.part" ]] || fail "install kept a model with the wrong hash"
grep -q '^building   brain and its plugins, JIT$' "$tmp/install.log" || fail "install did not build brain JIT"
[[ -x "$clone/cache/publish/brain" && -x "$clone/cache/plugins/gmail/brain-gmail" && -x "$clone/cache/plugins/slack/brain-slack" ]] ||
    fail "install did not build brain and the Gmail and Slack plugins"
choices="$XDG_CONFIG_HOME/brain/install.json"
[[ "$(jq -c .gmail.former.moving "$tmp/first.json")" == '["work"]' ]] || fail "the window did not say it moves the Gmail account"
cmp -s "$XDG_CONFIG_HOME/brain/gmail/work.json" "$tmp/own-work.json" || fail "install did not move the Gmail account"
[[ ! -e "$former_gmail" ]] || fail "install left the former Gmail directory"
grep -q '^moved      gmail work: ' "$tmp/install.log" || fail "install did not say it moved the Gmail account"
[[ "$(jq -r '.mode, .aot, .keepClaudeMd' "$choices" | tr '\n' ' ')" == 'acceptEdits false false ' ]] || fail "install did not store its choices: $(cat "$choices")"

# expect_link <source> <target>
expect_link() {
    [[ -L "$2" && "$(readlink "$2")" == "$1" ]] || fail "$2 is not a link to $1"
    links=$((links + 1))
}

# expect_parts <root>: every part of the harness links into <root>, one link for CLAUDE.md and for each child of
# agents, hooks and skills.
expect_parts() {
    local item name child
    shopt -s nullglob dotglob
    for item in "$clone"/harness/*; do
        name="$(basename "$item")"
        if [[ "$name" == settings.json ]]; then
            continue
        elif [[ -d "$item" ]]; then
            for child in "$item"/*; do
                expect_link "$1/$name/$(basename "$child")" "$CLAUDE_CONFIG_DIR/$name/$(basename "$child")"
            done
        else
            expect_link "$1/$name" "$CLAUDE_CONFIG_DIR/$name"
        fi
    done
    shopt -u nullglob dotglob
}

# The bare binary unpacked the harness it carries into the data repo's cache: every file as the clone has it,
# executable where the clone's is. Every part links there.
unpacked="$BRAIN_HOME/cache/harness"
copies=0
while IFS= read -r file; do
    copy="$unpacked/${file#harness/}"
    { [[ -f "$copy" ]] && cmp -s "$copy" "$clone/$file"; } || fail "$copy is not the clone's $file"
    [[ ! -x "$clone/$file" || -x "$copy" ]] || fail "$copy is not executable"
    copies=$((copies + 1))
done < <(git -C "$clone" ls-files harness)
links=0
expect_parts "$unpacked"
expect_link "$clone/bin/brain" "$LOCAL_BIN/brain"
expect_link "$BRAIN_HOME/harness/rules/drill.md" "$CLAUDE_CONFIG_DIR/rules/drill.md"

settings="$CLAUDE_CONFIG_DIR/settings.json"
[[ -f "$settings" && ! -L "$settings" ]] || fail "$settings is not a file of its own"
[[ "$(jq -r .agent "$settings")" == brain ]] || fail "settings.json lacks brain's settings"
[[ "$(jq -r .permissions.defaultMode "$settings")" == acceptEdits ]] || fail "settings.json lacks the permission mode"
[[ "$(jq -r .autoMemoryEnabled "$settings")" == false ]] || fail "settings.json leaves Claude Code auto-memory on"
# The hooks run from the config directory, as a hook command spells it: under ~ when it lies in the home.
hooks="$CLAUDE_CONFIG_DIR/hooks"
# shellcheck disable=SC2088 # the tilde is the text settings.json holds, not a path to expand
[[ "$hooks" != "$HOME"/* ]] || hooks="~/${hooks#"$HOME"/}"
jq -e --arg h "$hooks" '[.hooks.PreToolUse[].hooks[].command] | index("\($h)/refusal.sh drill-hook") and index("\($h)/refusal.sh \($h)/graph-door.sh")' "$settings" >/dev/null ||
    fail "settings.json did not merge the private hooks into brain's, each through refusal.sh from $hooks"
jq -e --arg h "$hooks" '[.hooks.PreToolUse[].hooks[].command | select(startswith("\($h)/refusal.sh ") | not)] == []' "$settings" >/dev/null ||
    fail "a PreToolUse hook in settings.json does not run through refusal.sh"
# shellcheck disable=SC2088 # the tilde is the text settings.json must not hold
! grep -qF '~/.claude/' "$settings" || fail "settings.json names ~/.claude, not CLAUDE_CONFIG_DIR"
git -C "$clone" diff --quiet -- harness/settings.json || fail "install changed the tracked harness/settings.json"
for own in CLAUDE.md settings.json; do
    grep -qF "$own" "$CLAUDE_CONFIG_DIR/backups/brain-install.tsv" || fail "the install record has no backup of the user's $own"
done
[[ -f "$BRAIN_HOME/graph/global/drill.md" ]] || fail "the pre-cloned seed is gone from $BRAIN_HOME"

cd "$tmp"
check="$("$LOCAL_BIN/brain" check)" || fail "brain check failed: $check"
nodes="$(grep -oE '^check: [0-9]+ nodes' <<<"$check" | grep -oE '[0-9]+' || echo 0)"
((nodes > 0)) || fail "brain check found no nodes: $check"

context="$("$LOCAL_BIN/brain" context)"
grep -q '^personal ' <<<"$context" || fail "brain context has no personal scope"
grep -q '^global ' <<<"$context" || fail "brain context has no global scope"

# A publish on the stored choices installs without a press, and changes nothing.
model=1
for file in "${model_files[@]}"; do
    [[ -f "$root/$model_dir/$(basename "$file")" ]] || model=0
done
if ((model)); then
    for file in "${model_files[@]}"; do
        cp "$root/$model_dir/$(basename "$file")" "$mirror/$file"
    done
fi
run_installer "$tmp/again.log" scripts/publish.sh
grep -q '^install: 0 linked, 0 written, 0 backed up, ' "$tmp/again.log" || fail "a publish changed something: $(grep '^install:' "$tmp/again.log")"
jq -e '.settings.preview.changes == [] and (.settings.preview.inPlace | index("CLAUDE.md") and index("settings.json"))' "$tmp/again.log.json" >/dev/null ||
    fail "after a publish the window did not name everything as in place: $(jq -c .settings.preview "$tmp/again.log.json")"
if ((model)); then
    grep -q "^downloaded $clone/$model_dir " "$tmp/again.log" || fail "the publish did not download the model from the mirror: $(tail -n 1 "$tmp/again.log")"
    found="$("$LOCAL_BIN/brain" lookup proves a restore reads what was kept 2>"$tmp/lookup.err")"
    [[ ! -s "$tmp/lookup.err" ]] || fail "lookup did not rank by meaning: $(cat "$tmp/lookup.err")"
    grep -q '^global:drill ' <<<"$found" || fail "lookup did not find the seeded node: $found"
else
    echo "drill: $root/$model_dir has no model, so the download from the mirror and search by meaning were skipped"
fi
grep -q "^brain ui: no brain serve of this brain runs" "$tmp/again.log" ||
    fail "the publish did not say no window ran: $(tail -n 3 "$tmp/again.log")"

# Development links every part into the clone, as brain's own development runs. The links it replaces were brain's,
# so the window says each one changes target, and the install backs none up and records none as the user's.
backups_before="$(find "$CLAUDE_CONFIG_DIR/backups" -mindepth 1 -maxdepth 1 -type d | LC_ALL=C sort)"
installer_start "$tmp/link.out" install.sh --development
[[ "$(state | jq -r .settings.choices.mode)" == acceptEdits ]] || fail "a second install did not open on the stored choices"
state | jq -e --arg h "relink  $CLAUDE_CONFIG_DIR/CLAUDE.md: it links to $unpacked/CLAUDE.md now, and will link to $clone/harness/CLAUDE.md" \
    '[.settings.preview.changes[].heading] | index($h)' >/dev/null || fail "the development install did not say CLAUDE.md changes target"
[[ "$(say install)" == 204 ]] || fail "continue answered: $(cat "$tmp/said")"
installer_log "$tmp/link.log"
installer_close
expect_parts "$clone/harness"
! grep -q '^backed up  ' "$tmp/link.log" || fail "the development install backed up brain's own links: $(grep '^backed up' "$tmp/link.log")"
[[ "$(find "$CLAUDE_CONFIG_DIR/backups" -mindepth 1 -maxdepth 1 -type d | LC_ALL=C sort)" == "$backups_before" ]] ||
    fail "the development install made a backup directory for brain's own links"
[[ "$(grep -c '^saved' "$CLAUDE_CONFIG_DIR/backups/brain-install.tsv")" == 2 ]] || fail "the development install recorded brain's links as the user's"
run_installer "$tmp/link-again.log" scripts/publish.sh
grep -q '^install: 0 linked, 0 written, 0 backed up, ' "$tmp/link-again.log" ||
    fail "a publish after the development install changed something: $(grep '^install:' "$tmp/link-again.log")"

# A running brain serve restarts on the build, and the write a waiting brain land put before the user survives it.
# The stub browser records the launch file each window opens on. The window brain ui opens trades its launch code and
# listens on its event stream, as the page does, so the restart moves it onto the successor and opens no second one.
record "$tmp/stub/browser" "$tmp/opened"
BRAIN_BROWSER="$tmp/stub/browser" "$LOCAL_BIN/brain" ui >"$tmp/ui.log" 2>&1 || fail "brain ui did not start brain serve: $(cat "$tmp/ui.log")"
for ((i = 0; i < 50; i++)); do
    [[ ! -s "$tmp/opened" ]] || break
    sleep 0.1
done
first="$(head -n 1 "$tmp/opened")"
first="${first#--app=file://}"
first_code="$(grep -oE '#launch=[0-9a-f]{64}' "$first" | head -n 1 | cut -d = -f 2)"
first_token="$(curl -fsS -X POST -H "Origin: $origin" -H 'Content-Type: application/json' -d "{\"code\":\"$first_code\"}" "$origin/api/launch" | jq -r .token)"
curl -sSN -H "X-Brain-Session: $first_token" "$origin/api/events" >"$tmp/events" 2>/dev/null &
events_pid=$!
staged="$("$LOCAL_BIN/brain" add global tea "The drill drinks tea" --subjects drinks --kind idea)"
id="$(grep -oE 'pending [0-9a-f]{12}' <<<"$staged" | cut -d ' ' -f 2)"
[[ -n "$id" ]] || fail "brain add staged nothing: $staged"
"$LOCAL_BIN/brain" land "$id" >"$tmp/land.log" 2>&1 &
land_pid=$!
for ((i = 0; i < 50; i++)); do
    [[ ! -f "$BRAIN_HOME/cache/pending/asked/$id.json" ]] || break
    sleep 0.1
done
[[ -f "$BRAIN_HOME/cache/pending/asked/$id.json" ]] || fail "brain land did not put $id before the user: $(cat "$tmp/land.log")"
old_key="$(cat "$BRAIN_HOME/cache/serve/key")"
old_pid="$(serve_pid)"
[[ -n "$old_pid" ]] || fail "no brain serve of the clone runs after brain ui"

# The source changes, as after a pull, so the publish rebuilds brain before it restarts the window on it.
printf '// The drill changed this source.\n' >>"$clone/src/Brain/Cli.cs"
run_installer "$tmp/restart.log" scripts/publish.sh
rebuilt="$(grep -n '^building   brain and its plugins' "$tmp/restart.log" | cut -d : -f 1)"
restarted="$(grep -n "^brain ui: restarted brain serve on 127.0.0.1:$BRAIN_PORT" "$tmp/restart.log" | cut -d : -f 1)"
[[ -n "$rebuilt" ]] || fail "the publish did not rebuild brain: $(cat "$tmp/restart.log")"
[[ -n "$restarted" ]] || fail "the publish did not restart brain serve: $(tail -n 3 "$tmp/restart.log")"
((rebuilt < restarted)) || fail "the publish restarted brain serve before it rebuilt brain"
[[ "$(cat "$clone/cache/publish/source.stamp")" == "$("$clone/scripts/build.sh" --stamp)" ]] ||
    fail "the rebuild did not stamp the source it was built from"
[[ "$(cat "$BRAIN_HOME/cache/serve/key")" != "$old_key" ]] || fail "brain serve kept its old key, so it did not restart"
for ((i = 0; i < 50; i++)); do
    kill -0 "$old_pid" 2>/dev/null || break
    sleep 0.1
done
! kill -0 "$old_pid" 2>/dev/null || fail "the old brain serve did not exit after its restart"
new_pid="$(serve_pid)"
[[ -n "$new_pid" ]] || fail "no new brain serve runs the published binary: $(cat "$BRAIN_HOME/cache/serve.log")"
# The old server started the successor and has exited since, so whoever adopted the successor is its parent, never
# the drill that ran the publish or a process of the installer.
parent="$(ps -o ppid= -p "$new_pid" | tr -d ' ')"
if [[ "$parent" == "$$" ]] || grep -qE 'install\.sh|publish\.sh|brain-installer|brain ui' <<<"$(ps -o args= -p "$parent")"; then
    fail "the new brain serve is a child of the installer: $(ps -o args= -p "$parent")"
fi
grep -q '^event: moved$' "$tmp/events" || fail "the restart did not move the open window onto the successor: $(cat "$tmp/events")"
(($(wc -l <"$tmp/opened") == 1)) || fail "the restarted brain serve opened a second window"
kill -0 "$land_pid" 2>/dev/null || fail "brain land stopped waiting when brain serve restarted: $(cat "$tmp/land.log")"
wait "$events_pid" || true
events_pid=""

# The window that moved trades the launch code it was handed, as the page does, and says yes to the write it lists.
code="$(grep -oE "^data: $origin/#launch=[0-9a-f]{64}$" "$tmp/events" | cut -d = -f 2)"
[[ -n "$code" ]] || fail "the restart did not hand the window a launch code on the successor: $(cat "$tmp/events")"
token="$(curl -fsS -X POST -H "Origin: $origin" -H 'Content-Type: application/json' -d "{\"code\":\"$code\"}" "$origin/api/launch" | jq -r .token)"
# A new session answers once it is armed, two seconds after the trade.
sleep 3
digest="$(curl -fsS -H "X-Brain-Session: $token" "$origin/api/pending" | jq -r --arg id "$id" '.[] | select(.id == $id) | .digest')"
[[ -n "$digest" ]] || fail "the restarted window does not list the waiting write $id"
answer="{\"id\":\"$id\",\"digest\":\"$digest\",\"answer\":\"yes\"}"
curl -fsS -X POST -H "Origin: $origin" -H "X-Brain-Session: $token" -H 'Content-Type: application/json' -d "$answer" "$origin/api/answer" >/dev/null ||
    fail "the restarted window could not answer $id"
wait "$land_pid" || fail "brain land failed after the yes: $(cat "$tmp/land.log")"
land_pid=""
[[ -f "$BRAIN_HOME/graph/global/tea.md" ]] || fail "the yes did not land global:tea"

# The data repo's usage log holds every call and the answer, and through the installed hook a validator's round of
# findings; brain stats reports every section from it.
logged="$(cat "$BRAIN_HOME"/usage/*.jsonl)"
grep -q '"event":"call",.*"command":"check"' <<<"$logged" || fail "the usage log has no call of brain check"
grep -q '"event":"answer",.*"verdict":"yes","landed":true' <<<"$logged" || fail "the usage log has no yes to $id"
jq -e --arg h "$hooks" '[.hooks.PostToolUse[].hooks[].command] | index("\($h)/usage.sh")' "$settings" >/dev/null ||
    fail "settings.json does not run the usage hook"
jq -cn '{session_id: "s-drill", tool_name: "Agent", agent_type: "brain", tool_input: {subagent_type: "builder"}, tool_response: {agentId: "b-drill"}}' |
    "$CLAUDE_CONFIG_DIR/hooks/usage.sh" || fail "the installed usage hook did not record a spawn"
jq -cn '{session_id: "s-drill", tool_name: "SendMessage", agent_id: "v-drill", agent_type: "validator", tool_input: {to: "b-drill"}}' |
    "$CLAUDE_CONFIG_DIR/hooks/usage.sh" || fail "the installed usage hook did not record a message"
stats="$("$LOCAL_BIN/brain" stats)" || fail "brain stats failed: $stats"
for section in Cost "Knowledge reuse" "Hit rate" Saves Validator Rework; do
    grep -qx "$section" <<<"$stats" || fail "brain stats has no $section section: $stats"
done
grep -q '^  1 answers: 1 yes, 0 no, 0 no with words$' <<<"$stats" || fail "brain stats did not count the yes: $stats"
grep -q '^  1 rounds of findings sent to 1 builders' <<<"$stats" || fail "brain stats did not count the validator's round: $stats"
twice="$(curl -sS -o /dev/null -w '%{http_code}' -X POST -H "Origin: $origin" -H "X-Brain-Session: $token" -H 'Content-Type: application/json' -d "$answer" "$origin/api/answer")"
[[ "$twice" == 409 ]] || fail "a second yes to $id answered $twice, not 409"
stop_serve || fail "brain serve did not stop: $(cat "$BRAIN_HOME/cache/serve.log")"

# A window that cannot restart, here another brain's brain serve on the port, ends the install with the command that
# fixes it.
mkdir -p "$tmp/other/graph/personal" "$tmp/other/graph/global"
BRAIN_BROWSER="$tmp/stub/browser" BRAIN_HOME="$tmp/other" "$LOCAL_BIN/brain" ui >"$tmp/other-ui.log" 2>&1 || fail "brain ui did not start another brain's serve: $(cat "$tmp/other-ui.log")"
other_pid="$(serve_pid)"
run_installer "$tmp/stale.log" scripts/publish.sh
grep -qF "fix it with: kill $other_pid && brain ui" "$tmp/stale.log" ||
    fail "the publish did not say the command that fixes the window: $(tail -n 3 "$tmp/stale.log")"
grep -q "^install: brain's window was not restarted" "$tmp/stale.log" ||
    fail "the publish did not say the window was not restarted: $(tail -n 3 "$tmp/stale.log")"
stop_serve || fail "another brain's serve did not stop: $(cat "$tmp/other/cache/serve.log")"

run_installer "$tmp/fresh.log" install.sh --data "$tmp/fresh"
for dir in graph/personal graph/global voices .git; do
    [[ -d "$tmp/fresh/$dir" ]] || fail "a fresh install made no $dir"
done
BRAIN_HOME="$tmp/fresh" "$LOCAL_BIN/brain" check >/dev/null || fail "brain check failed on a fresh data repo"

data_before="$(cd "$BRAIN_HOME" && find . -path ./.git -prune -o -path ./cache -prune -o -type f -print | LC_ALL=C sort | xargs cksum)"
"$clone/bin/brain" uninstall --yes >"$tmp/uninstall.log" 2>&1 </dev/null || {
    cat "$tmp/uninstall.log"
    fail "brain uninstall failed"
}
cmp -s "$CLAUDE_CONFIG_DIR/CLAUDE.md" "$tmp/own-CLAUDE.md" || fail "uninstall did not restore the user's CLAUDE.md"
cmp -s "$CLAUDE_CONFIG_DIR/settings.json" "$tmp/own-settings.json" || fail "uninstall did not restore the user's settings.json"
[[ ! -e "$LOCAL_BIN" ]] || fail "uninstall left $LOCAL_BIN, which brain created: $(find "$LOCAL_BIN")"
[[ ! -e "$unpacked" ]] || fail "uninstall left the unpacked harness in $unpacked"
[[ ! -e "$CLAUDE_CONFIG_DIR/backups" ]] || fail "uninstall left backups: $(find "$CLAUDE_CONFIG_DIR/backups")"
[[ ! -e "$clone/cache/model" ]] || fail "uninstall left the model in $clone/cache/model"
leftover="$(find "$CLAUDE_CONFIG_DIR" -type l)"
[[ -z "$leftover" ]] || fail "uninstall left links: $leftover"
for dir in hooks skills agents rules; do
    [[ ! -e "$CLAUDE_CONFIG_DIR/$dir" ]] || fail "uninstall left $CLAUDE_CONFIG_DIR/$dir: $(find "$CLAUDE_CONFIG_DIR/$dir")"
done
[[ "$(cd "$BRAIN_HOME" && find . -path ./.git -prune -o -path ./cache -prune -o -type f -print | LC_ALL=C sort | xargs cksum)" == "$data_before" ]] ||
    fail "uninstall touched the data repo"
grep -q "^Your data repo at $BRAIN_HOME is left alone, but for the harness brain unpacked into its cache.$" "$tmp/uninstall.log" ||
    fail "uninstall did not say it left the data repo"

echo "drill: $copies unpacked, $links links, $nodes nodes, personal and global in context, fresh data repo checks, uninstall restores"
