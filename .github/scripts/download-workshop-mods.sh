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

pending_ids=("${mod_ids[@]}")
for ((attempt = 1; attempt <= max_attempts; attempt++)); do
  echo "Workshop update attempt $attempt/$max_attempts; items: ${pending_ids[*]}"
  script_path="$temp_dir/steam_script.txt"
  {
    echo "login anonymous"
    for mod_id in "${pending_ids[@]}"; do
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
  remaining_ids=()
  for mod_id in "${pending_ids[@]}"; do
    if ((steamcmd_status != 0)) ||
       ! grep -Fq "Success. Downloaded item $mod_id to " "$log_path" ||
       ! item_has_files "$mod_id"; then
      remaining_ids+=("$mod_id")
    fi
  done
  if ((steamcmd_status != 0)) || ((${#remaining_ids[@]} > 0)); then
    echo "::warning::SteamCMD exited with code $steamcmd_status; unverified items: ${remaining_ids[*]}"
    tail -n 40 "$log_path"
  fi
  if ((${#remaining_ids[@]} == 0)); then
    echo "All requested Workshop items were updated and verified."
    exit 0
  fi

  pending_ids=("${remaining_ids[@]}")
  if ((attempt < max_attempts)); then
    sleep "$((10 * attempt))"
  fi
done

echo "::error::Workshop items not verified after $max_attempts attempts: ${pending_ids[*]}"
exit 1
