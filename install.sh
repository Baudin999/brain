#!/usr/bin/env bash
# Installs brain from this checkout, on Linux, macOS or WSL. On Windows, run it and claude from WSL.
#
#   ./install.sh [--settings <path>] [presets]
#
# It checks what building needs, builds brain's installer, a quick JIT build of src/installer, and opens its window,
# the one way to install brain. The window builds brain and every plugin, shows every choice and every change on disk
# with its diff before it makes it, and sets up the Gmail connections. Every argument goes to the installer, and
# ./install.sh --help names them. scripts/publish.sh starts the same installer on the stored choices.
#
#   checks   bash 3.2 or newer, git and the .NET SDK of the projects' target framework, read from
#            Directory.Build.props. It names each one missing and stops, changing nothing. Native Windows stops too,
#            and WSL warns when this checkout lives on a Windows drive under /mnt.
if [ -z "${BASH_VERSION:-}" ] || [ "${BASH_VERSINFO[0]}" -lt 3 ] || { [ "${BASH_VERSINFO[0]}" -eq 3 ] && [ "${BASH_VERSINFO[1]}" -lt 2 ]; }; then
    echo "install: brain needs bash 3.2 or newer. Run it as ./install.sh with bash. Nothing was changed." >&2
    exit 1
fi
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

case "$(uname -s)" in
MINGW* | MSYS* | CYGWIN*)
    echo "install: brain runs on Linux, macOS and WSL, not on Windows itself. Install WSL, clone brain inside it, and" >&2
    echo "run ./install.sh and claude from WSL. Nothing was changed." >&2
    exit 1
    ;;
esac
if grep -qi microsoft /proc/version 2>/dev/null && [[ "$root" == /mnt/* ]]; then
    echo "install: warning: $root is on a Windows drive. Builds and hooks there are slow, and links may not work." >&2
    echo "Clone brain into your WSL home, such as ~/brain, and run ./install.sh from there." >&2
fi

# Every missing prerequisite is named before the installer stops, so one round of installs fixes them all. The
# installer checks what the installed brain needs at run time itself.
missing=0
if ! command -v git >/dev/null; then
    echo "install: brain needs git, and it is not on PATH. Install it with your package manager." >&2
    missing=$((missing + 1))
fi

# The version comes from Directory.Build.props, never from this script.
tfm="$(sed -n 's|.*<TargetFramework>\(net[0-9][0-9.]*\)</TargetFramework>.*|\1|p' "$root/Directory.Build.props" | head -n 1)"
framework="${tfm#net}"
framework="${framework%%.*}"
if [[ -z "$framework" ]]; then
    echo "install: cannot read the target framework from $root/Directory.Build.props. Nothing was changed." >&2
    exit 1
fi
sdk="$(dotnet --version 2>/dev/null || true)"
major="${sdk%%.*}"
if [[ ! "$major" =~ ^[0-9]+$ ]] || ((major < framework)); then
    found="no .NET SDK was found"
    [[ -n "$sdk" ]] && found="found .NET SDK $sdk"
    echo "install: brain needs the .NET $framework SDK or newer to build, and $found." >&2
    echo "Get it from https://dotnet.microsoft.com/download" >&2
    missing=$((missing + 1))
fi
if ((missing > 0)); then
    echo "install: $missing missing. Install them and run ./install.sh again. Nothing was changed." >&2
    exit 1
fi

echo "building   brain's installer, from this checkout's source"
"$root/scripts/dotnet-guard.sh" build "$root/src/installer/Installer.csproj" -c Release --nologo -v:q
exec "$root/src/installer/bin/Release/$tfm/brain-installer" "$@"
