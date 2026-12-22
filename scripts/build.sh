#!/usr/bin/env bash
# Publishes the brain CLI to cache/publish through scripts/dotnet-guard.sh, JIT, for development and the tests. bin/brain
# runs what this produces. brain's installer, which ./install.sh and scripts/publish.sh start, builds brain and its
# plugins for an install, Native AOT by default. cache/ is derived and never committed. It publishes for this machine's
# runtime only, so cache/publish carries the native ONNX Runtime and SQLite libraries of this platform.
#
#   scripts/build.sh           publishes, then writes cache/publish/source.stamp, the stamp of the source it published from
#   scripts/build.sh --stamp   prints the stamp of the source as it is now, and builds nothing; the installer stamps its
#                              build of brain with it
#
# The stamp is a SHA-256 over the path and content of every file the CLI is built from: src/Brain, the harness it
# carries and the Directory.Build files, tracked or new, as git lists them, so build output and ignored files leave it
# alone. brain code's server reloads once cache/publish holds a stamp of other source.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

# sha256: prints the SHA-256 of stdin, with sha256sum on Linux and shasum on macOS.
sha256() {
    if command -v sha256sum >/dev/null; then
        sha256sum | cut -d ' ' -f 1
    else
        shasum -a 256 | cut -d ' ' -f 1
    fi
}

stamp() {
    local file
    git ls-files -z --cached --others --exclude-standard -- src/Brain harness Directory.Build.props Directory.Build.rsp |
        sort -z -u | while IFS= read -r -d '' file; do
        [[ -f "$file" ]] || continue
        printf '%s\n%s\n' "$file" "$(sha256 <"$file")"
    done | sha256
}

case "${1:-}" in
--stamp)
    stamp
    exit 0
    ;;
"") ;;
*)
    echo "usage: scripts/build.sh [--stamp]" >&2
    exit 2
    ;;
esac

# The stamp is taken before the publish, so a file edited during it makes the next build differ.
source_stamp="$(stamp)"
rm -f cache/publish/source.stamp
# A JIT build has brain.dll beside it and an AOT build has none. A JIT build over an AOT one empties the folder first,
# so nothing of it stays; the folder itself stays, for a server watching it.
if [[ -e cache/publish/brain && ! -f cache/publish/brain.dll ]]; then
    find cache/publish -mindepth 1 -delete
fi
scripts/dotnet-guard.sh publish src/Brain/Brain.csproj -c Release -o cache/publish --use-current-runtime --self-contained false --nologo -v:q
# The installer reads the kind of the build in the folder, so its own build of the other kind empties it first.
echo jit >cache/publish/build.kind
printf '%s\n' "$source_stamp" >cache/publish/source.stamp
