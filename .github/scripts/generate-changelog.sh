#!/usr/bin/env bash
set -euo pipefail

channel=""
current_ref="${GITHUB_REF_NAME:-}"
while (($#)); do
  case "$1" in
    --channel)
      channel="${2:?--channel requires a value}"
      shift 2
      ;;
    --current-ref)
      current_ref="${2:?--current-ref requires a value}"
      shift 2
      ;;
    *)
      echo "::error::Unknown argument: $1" >&2
      exit 1
      ;;
  esac
done

if [[ "$channel" != "dev" && "$channel" != "stable" ]]; then
  echo "::error::--channel must be dev or stable" >&2
  exit 1
fi

for command in git curl jq; do
  if ! command -v "$command" >/dev/null 2>&1; then
    echo "::error::$command is required to generate the changelog" >&2
    exit 1
  fi
done

categories=(Fixed Added Changed Removed Improved Other)
ignored_prefixes=" build chore ci doc docs refactor style test tests "
prefix_pattern='^([A-Za-z][A-Za-z -]{0,20}):[[:space:]]*'
issue_reference='([a-z0-9_.-]+/[a-z0-9_.-]+)?#[0-9]+'
issue_only_pattern="^[[:space:]]*(close|closes|closed|fix|fixes|fixed|resolve|resolves|resolved)[[:space:]]*:?[[:space:]]+${issue_reference}([[:space:]]*(,|and)[[:space:]]*${issue_reference})*[[:space:]]*[.!]?[[:space:]]*$"
channel_pattern="v[0-9]*"
if [[ "$channel" == "dev" ]]; then
  channel_pattern="dev-v*"
fi

head="$(git rev-parse HEAD)"
baseline=""
nearest_distance=""
while IFS= read -r tag; do
  [[ -n "$tag" ]] || continue
  [[ "$tag" != "$current_ref" ]] || continue
  if git merge-base --is-ancestor "$tag" "$head" >/dev/null 2>&1; then
    distance="$(git rev-list --count "$tag..$head")"
    if [[ -z "$nearest_distance" || "$distance" -lt "$nearest_distance" ]]; then
      baseline="$tag"
      nearest_distance="$distance"
    fi
  else
    status=$?
    if [[ "$status" -ne 1 ]]; then
      echo "::error::Could not determine whether tag $tag is an ancestor" >&2
      exit "$status"
    fi
  fi
done < <(git tag --list "$channel_pattern")

if [[ -n "$baseline" ]]; then
  history_range="$baseline..$head"
else
  history_range="$head"
fi

if [[ "$current_ref" == $channel_pattern ]] && [[ "$(git rev-parse --verify --quiet "refs/tags/$current_ref^{commit}")" == "$head" ]]; then
  heading="$current_ref"
else
  heading="## Changelog"
fi

declare -a entry_categories=()
declare -a entry_texts=()
declare -a entry_hashes=()
commits="$(git log --reverse --no-merges --format='%H%x1f%s' "$history_range")"
if [[ -n "$commits" ]]; then
  while IFS=$'\x1f' read -r commit_hash subject; do
    [[ -n "$subject" ]] || continue
    [[ "${subject,,}" =~ $issue_only_pattern ]] && continue
    category=""
    text="$subject"
    if [[ "$subject" =~ $prefix_pattern ]]; then
      prefix_name="${BASH_REMATCH[1],,}"
      if [[ "$ignored_prefixes" == *" $prefix_name "* ]]; then
        continue
      fi
      case "$prefix_name" in
        fix|fixed|bug) category="Fixed" ;;
        add|added|feat|feature|new|implement|support) category="Added" ;;
        change|changed|update|updated) category="Changed" ;;
        remove|removed|delete|deleted) category="Removed" ;;
        improve|improved|performance) category="Improved" ;;
      esac
      if [[ -n "$category" ]]; then
        text="${subject#*:}"
        text="${text#"${text%%[![:space:]]*}"}"
      fi
    fi
    [[ -n "$text" ]] || text="$subject"
    entry_categories+=("$category")
    entry_texts+=("$text")
    entry_hashes+=("${commit_hash:0:7}")
  done <<< "$commits"
fi

write_output() {
  local body="$1"
  if [[ -z "${GITHUB_OUTPUT:-}" ]]; then
    printf '%s\n' "$body"
    return
  fi

  local delimiter="CHANGELOG_${RANDOM}_${RANDOM}_$$"
  {
    printf 'body<<%s\n' "$delimiter"
    printf '%s\n' "$body"
    printf '%s\n' "$delimiter"
  } >> "$GITHUB_OUTPUT"
}

if ((${#entry_texts[@]} == 0)); then
  write_output "$heading"$'\n\n'"No user-facing changes since the previous release."
  exit 0
fi

api_key="${DEEPL_AUTH_KEY:-}"
if [[ -z "$api_key" ]]; then
  echo "::error::DEEPL_AUTH_KEY is required to translate the changelog" >&2
  exit 1
fi

endpoint="https://api.deepl.com/v2/translate"
if [[ "$api_key" == *:fx ]]; then
  endpoint="https://api-free.deepl.com/v2/translate"
fi

declare -a translated_texts=()
declare -a batch_texts=()
batch_size=0

translate_batch() {
  local -a curl_args=(--fail --silent --show-error --location
    --header "Authorization: DeepL-Auth-Key $api_key"
    --data-urlencode "target_lang=EN")
  local text response encoded
  for text in "${batch_texts[@]}"; do
    curl_args+=(--data-urlencode "text=$text")
  done

  if ! response="$(curl "${curl_args[@]}" "$endpoint")"; then
    echo "::error::DeepL translation request failed" >&2
    return 1
  fi
  if ! encoded="$(jq -er --argjson expected "${#batch_texts[@]}" '
    .translations as $items
    | if ($items | type) != "array"
      or ($items | length) != $expected
      or any($items[]; (.text | type) != "string" or (.text | length) == 0)
      then error("invalid translation response")
      else $items[] | .text | @base64
      end
  ' <<< "$response")"; then
    echo "::error::DeepL returned an invalid translation response" >&2
    return 1
  fi

  while IFS= read -r text; do
    translated_texts+=("$(printf '%s' "$text" | base64 --decode)")
  done <<< "$encoded"
}

for text in "${entry_texts[@]}"; do
  if ((${#batch_texts[@]} >= 50 || batch_size + ${#text} > 8000)); then
    translate_batch
    batch_texts=()
    batch_size=0
  fi
  batch_texts+=("$text")
  batch_size=$((batch_size + ${#text}))
done
if ((${#batch_texts[@]} > 0)); then
  translate_batch
fi

is_non_user_facing() {
  local text="${1,,}"
  [[ "$text" =~ ^[[:space:]]*(refactor(ing)?|cleanup|clean[[:space:]]up|format(ting)?)([^a-z]|$) ]] ||
    [[ "$text" =~ ^[[:space:]]*(add|update|fix|remove|improve|change)(ed|s)?[[:space:]]+(the[[:space:]]+)?(unit[[:space:]]+tests?|tests?|test[[:space:]]suite|build[[:space:]]system|ci[[:space:]]workflow|documentation|docs?)([^a-z]|$) ]] ||
    [[ "$text" =~ (^|[^a-z])no[[:space:]](behavior|functional)[[:space:]]change([^a-z]|$) ]]
}

classify_translated_subject() {
  local text="${1,,}"
  if [[ "$text" =~ (^|[^a-z])(remove|delete|drop|deprecate)[a-z]*([^a-z]|$) ]]; then
    printf '%s' "Removed"
  elif [[ "$text" =~ (^|[^a-z])(fix|bug|resolve|prevent|correct|repair)[a-z]*([^a-z]|$) ]]; then
    printf '%s' "Fixed"
  elif [[ "$text" =~ (^|[^a-z])(add|introduce|implement|support|feature|new)[a-z]*([^a-z]|$) ]]; then
    printf '%s' "Added"
  elif [[ "$text" =~ (^|[^a-z])(optimi[sz]e|performance|improv|speed)[a-z]*([^a-z]|$) ]]; then
    printf '%s' "Improved"
  elif [[ "$text" =~ (^|[^a-z])(change|update|adjust|rework|replace)[a-z]*([^a-z]|$) ]]; then
    printf '%s' "Changed"
  fi
  return 0
}

declare -A grouped
for category in "${categories[@]}"; do
  grouped["$category"]=""
done

for ((index = 0; index < ${#translated_texts[@]}; index++)); do
  text="${translated_texts[$index]}"
  category="${entry_categories[$index]}"
  if [[ -z "$category" ]] && is_non_user_facing "$text"; then
    continue
  fi

  if [[ -z "$category" ]]; then
    category="$(classify_translated_subject "$text")"
  fi
  category="${category:-Other}"
  grouped["$category"]+=$'\n'"- $text (${entry_hashes[$index]})"
done

body="$heading"
has_user_facing_changes=false
for category in "${categories[@]}"; do
  if [[ -n "${grouped[$category]}" ]]; then
    body+=$'\n\n'"$category:""${grouped[$category]}"
    has_user_facing_changes=true
  fi
done

if [[ "$has_user_facing_changes" == false ]]; then
  body+=$'\n\n'"No user-facing changes since the previous release."
fi
write_output "$body"
