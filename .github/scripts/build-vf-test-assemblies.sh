#!/usr/bin/env bash
set -euo pipefail

: "${GITHUB_WORKSPACE:?GITHUB_WORKSPACE is required}"
: "${RimWorldDirectory:?RimWorldDirectory is required}"

solution="$GITHUB_WORKSPACE/Vehicle-Framework/Source/Vehicles/Vehicles.sln"
assemblies="$GITHUB_WORKSPACE/Vehicle-Framework/1.7/Assemblies"

dotnet restore "$solution" "/p:RefDir=$RimWorldDirectory/"
dotnet build "$solution" \
  --configuration ReleaseTesting \
  --no-restore \
  "/p:RefDir=$RimWorldDirectory/"

for assembly in CoreLib.dll DevTools.dll SmashTools.dll Test_Vehicles.dll Vehicles.dll; do
  if [[ ! -f "$assemblies/$assembly" ]]; then
    echo "::error::Vehicle Framework test build did not produce $assembly"
    exit 1
  fi
done
