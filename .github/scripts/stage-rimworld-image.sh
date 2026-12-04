#!/usr/bin/env bash
set -euo pipefail

: "${GH_TOKEN:?GH_TOKEN is required}"
: "${GITHUB_ACTOR:?GITHUB_ACTOR is required}"
: "${GITHUB_REPOSITORY_OWNER:?GITHUB_REPOSITORY_OWNER is required}"
: "${GITHUB_ENV:?GITHUB_ENV is required}"
: "${RUNNER_TEMP:?RUNNER_TEMP is required}"

owner="${GITHUB_REPOSITORY_OWNER,,}"
image_base="ghcr.io/$owner/rimworld-game"
image="$image_base:latest"

printf '%s' "$GH_TOKEN" | docker login ghcr.io -u "$GITHUB_ACTOR" --password-stdin
if ! docker pull "$image"; then
  registry_token="$(curl --fail --silent --show-error --location \
    --user "$GITHUB_ACTOR:$GH_TOKEN" \
    "https://ghcr.io/token?scope=repository:$owner/rimworld-game:pull" | jq -er '.token')"
  version_tag="$(curl --fail --silent --show-error --location \
    --header "Authorization: Bearer $registry_token" \
    "https://ghcr.io/v2/$owner/rimworld-game/tags/list" \
    | jq -r '.tags[]? | select(test("^[0-9]+\\.[0-9]+\\.[0-9]+$"))' \
    | sort -V | tail -n 1)"
  if [[ -z "$version_tag" ]]; then
    echo "::error::No versioned RimWorld image tag is available"
    exit 1
  fi

  image="$image_base:$version_tag"
  echo "::notice::Using fallback RimWorld image tag $version_tag"
  docker pull "$image"
fi

container_id="$(docker create "$image")"
trap 'docker rm -f "$container_id" >/dev/null 2>&1 || true' EXIT
game_root="$RUNNER_TEMP/rimworld"
mkdir -p "$game_root"
docker cp "$container_id:/game/." "$game_root/"
docker rm "$container_id" >/dev/null
trap - EXIT

for assembly in Assembly-CSharp.dll RimWorld.dll UnityStubs.dll Waylith.dll Waylith.Injection.dll; do
  if [[ ! -f "$game_root/$assembly" ]]; then
    echo "::error::RimWorld image is missing $assembly"
    exit 1
  fi
done
if [[ ! -x "$game_root/RimWorld" ]]; then
  echo "::error::RimWorld image is missing the executable"
  exit 1
fi

printf 'RimWorldDirectory=%s\n' "$game_root" >> "$GITHUB_ENV"
