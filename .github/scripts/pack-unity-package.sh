#!/usr/bin/env bash
set -euo pipefail

tag="${1:?Expected a release tag such as v0.1.0}"
output_dir="${2:?Expected an output directory}"
package_dir="./Packages/com.simulationfidelity.prototype"
version="$(node --print "require('$package_dir/package.json').version")"

if [[ ! "$version" =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$ || "$tag" != "v$version" ]]; then
  printf 'Tag %s does not match a supported package version (%s).\n' "$tag" "$version" >&2
  exit 1
fi

mkdir -p "$output_dir"
if ! awk -v heading="## [$version]" '
  /^## / {
    if (found) exit
    if ($0 == heading || index($0, heading " - ") == 1) found = 1
    next
  }
  found {
    print
    if ($0 ~ /[^[:space:]]/) has_notes = 1
  }
  END { if (!has_notes) exit 1 }
' "$package_dir/CHANGELOG.md" > "$output_dir/release-notes.md"; then
  printf 'CHANGELOG.md must contain release notes under ## [%s].\n' "$version" >&2
  exit 1
fi

npm pack "$package_dir" --ignore-scripts --pack-destination "$output_dir"
