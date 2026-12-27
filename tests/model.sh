#!/usr/bin/env bash
# Downloads the default embedding model into <model root>/<model>, as brain's installer does, for a runner that has none:
# the drill and the smoke test then rank by meaning. The urls and the SHA-256 of each file are the ones the model's
# profile pins, and a file that does not match fails.
#
#   tests/model.sh cache/model
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
profile="$root/src/Brain/Search/Profiles/BgeSmall.cs"
name="$(sed -n 's/^ *"\(bge-[^"]*\)",$/\1/p' "$profile")"
revision="$(sed -n 's/.*Revision = "\([^"]*\)";$/\1/p' "$profile")"
files="$(sed -n 's/.*Revision + "\([^"]*\)"), "\([0-9a-f]\{64\}\)").*/\2 \1/p' "$profile")"
[[ -n "$name" && -n "$revision" && -n "$files" ]] || {
    echo "model: cannot read the model's name, revision and files from $profile" >&2
    exit 1
}

target="$1/$name"
mkdir -p "$target"
while read -r hash path; do
    file="$target/$(basename "$path")"
    curl -fsSL --retry 5 --retry-all-errors -o "$file" "$revision$path"
    echo "$hash  $file" | shasum -a 256 -c -
done <<<"$files"
