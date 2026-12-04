#!/usr/bin/env bash
set -euo pipefail

: "${GITHUB_ENV:?GITHUB_ENV is required}"
: "${GITHUB_WORKSPACE:?GITHUB_WORKSPACE is required}"
: "${HOME:?HOME is required}"
: "${Workshop_IDs_File:?Workshop_IDs_File is required}"
: "${VEHICLE_FRAMEWORK_WORKSHOP_ID:?VEHICLE_FRAMEWORK_WORKSHOP_ID is required}"

if [[ ! "$VEHICLE_FRAMEWORK_WORKSHOP_ID" =~ ^[0-9]+$ ]]; then
  echo "::error::Vehicle Framework Workshop ID must be numeric."
  exit 1
fi

mapfile -t mod_ids < <(yq eval -r '.[] | select(to_string | test("^[0-9]+$"))' "$Workshop_IDs_File")
if ((${#mod_ids[@]} == 0)); then
  echo "::error::No numeric Workshop IDs found in $Workshop_IDs_File"
  exit 1
fi
mod_ids+=("$VEHICLE_FRAMEWORK_WORKSHOP_ID")

steam_root="$HOME/Steam"
steamcmd="$steam_root/steamcmd.sh"
mkdir -p "$steam_root"
if [[ ! -x "$steamcmd" ]]; then
  curl -sqL "https://steamcdn-a.akamaihd.net/client/installer/steamcmd_linux.tar.gz" |
    tar -xz -C "$steam_root"
fi

workshop_root="$steam_root/steamapps/workshop/content/294100"
bash "$GITHUB_WORKSPACE/.github/scripts/download-workshop-mods.sh" \
  "$steamcmd" "$workshop_root" 294100 "${mod_ids[@]}"

mods_hash=$(find "$workshop_root" -type f -printf '%P\n' |
  LC_ALL=C sort |
  while IFS= read -r relative_path; do
    printf '%s %s\n' "$relative_path" "$(sha256sum "$workshop_root/$relative_path" | cut -d' ' -f1)"
  done |
  sha256sum | awk '{print $1}')

printf 'STEAM_WORKSHOP_ROOT=%s\nMODS_HASH=%s\n' "$workshop_root" "$mods_hash" >> "$GITHUB_ENV"
