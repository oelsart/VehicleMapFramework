#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 2 ]]; then
  echo "Usage: $0 <workshop-root> <mods-directory>" >&2
  exit 2
fi

workshop_root=$1
mods_dir=$2

if [[ ! -d "$workshop_root" || ! -d "$mods_dir" ]]; then
  echo "Workshop root and Mods directory must exist" >&2
  exit 1
fi

package_id() {
  local about_xml
  for about_xml in "$1/About/About.xml" "$1/About.xml"; do
    if [[ -f "$about_xml" ]]; then
      perl -0777 -ne 'if (/<packageId>\s*([^<]*?)\s*<\/packageId>/s) { print $1 }' "$about_xml"
      return
    fi
  done
}

declare -A local_packages
for path in "$mods_dir"/*; do
  [[ -d "$path" ]] || continue
  id=$(package_id "$path")
  [[ -n "$id" ]] || continue
  key=${id,,}
  local_packages["$key"]+="${local_packages[$key]:+, }${path##*/}"
done

for source in "$workshop_root"/*; do
  [[ -d "$source" ]] || continue
  mod_id=${source##*/}
  id=$(package_id "$source")
  key=${id,,}

  if [[ -n "$id" && -n "${local_packages[$key]:-}" ]]; then
    echo "Skipping Workshop mod $mod_id ($id); local mod already provides it: ${local_packages[$key]}"
    continue
  fi

  destination="$mods_dir/$mod_id"
  if [[ -e "$destination" || -L "$destination" ]]; then
    echo "Cannot stage Workshop mod $mod_id: $destination already exists" >&2
    exit 1
  fi
  ln -s "$source" "$destination"
done
