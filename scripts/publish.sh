#!/usr/bin/env bash
# Rebuilds and reinstalls brain from this checkout on the choices the last install stored: it starts brain's installer
# with --publish, which builds brain and every plugin, makes the changes, registers each working Gmail connection and
# restarts a running window of this brain on the new build, asking nothing the stored choices answer. With no stored
# choices it opens as a first install. Every argument goes to the installer, as ./install.sh passes them.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
exec "$root/install.sh" --publish "$@"
