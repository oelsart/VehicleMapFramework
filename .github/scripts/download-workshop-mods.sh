#!/usr/bin/env bash
set -euo pipefail

if (($# < 4)); then
  echo "Usage: $0 <steamcmd> <workshop-root> <app-id> <mod-id>..." >&2
  exit 2
fi

steamcmd="$1"
workshop_root="$2"
app_id="$3"
shift 3
mod_ids=("$@")
max_attempts=3

mkdir -p "$workshop_root"
temp_dir="$(mktemp -d)"
trap 'rm -rf "$temp_dir"' EXIT

item_has_files() {
  local item_dir="$workshop_root/$1"
  [[ -d "$item_dir" ]] && find "$item_dir" -type f -print -quit | grep -q .
}

for ((attempt = 1; attempt <= max_attempts; attempt++)); do
  missing_ids=()
  for mod_id in "${mod_ids[@]}"; do
    if ! item_has_files "$mod_id"; then
      missing_ids+=("$mod_id")
    fi
  done

  if ((${#missing_ids[@]} == 0)); then
    echo "All requested Workshop items are present."
    exit 0
  fi

  echo "Workshop download attempt $attempt/$max_attempts; missing items: ${missing_ids[*]}"
  script_path="$temp_dir/steam_script.txt"
  {
    echo "login anonymous"
    for mod_id in "${missing_ids[@]}"; do
      echo "workshop_download_item $app_id $mod_id validate"
    done
    echo "quit"
  } > "$script_path"

  log_path="$temp_dir/steamcmd-$attempt.log"
  if "$steamcmd" +runscript "$script_path" >"$log_path" 2>&1; then
    steamcmd_status=0
  else
    steamcmd_status=$?
  fi
  if ((steamcmd_status != 0)); then
    echo "::warning::SteamCMD exited with code $steamcmd_status; checking downloaded files."
  fi

  remaining_ids=()
  for mod_id in "${missing_ids[@]}"; do
    if ! item_has_files "$mod_id"; then
      remaining_ids+=("$mod_id")
    fi
  done
  if ((steamcmd_status != 0)) || ((${#remaining_ids[@]} > 0)); then
    tail -n 40 "$log_path"
  fi
  if ((${#remaining_ids[@]} == 0)); then
    echo "All requested Workshop items are present."
    exit 0
  fi

  if ((attempt < max_attempts)); then
    sleep "$((10 * attempt))"
  fi
done

missing_ids=()
for mod_id in "${mod_ids[@]}"; do
  if ! item_has_files "$mod_id"; then
    missing_ids+=("$mod_id")
  fi
done

if ((${#missing_ids[@]} > 0)); then
  echo "::error::Workshop items still missing after $max_attempts attempts: ${missing_ids[*]}"
  exit 1
fi

echo "All requested Workshop items are present."
