#!/usr/bin/env bash
# Fails when a Modelwright package ID is already taken on nuget.org, so a first publish never collides with, or gets mistaken for, someone else's package.
# Packages are published to GitHub Packages only, where IDs are scoped to this owner; a nuget.org package of the same ID would still confuse restores that use both sources.
# Usage: scripts/check-package-ids.sh   (from anywhere; reads the package project names under src/)
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
taken=0

for project in "$root"/src/*/*.csproj; do
  id="$(basename "$project" .csproj)"
  lower="$(printf '%s' "$id" | tr '[:upper:]' '[:lower:]')"
  status="$(curl --silent --output /dev/null --write-out '%{http_code}' --retry 3 "https://api.nuget.org/v3-flatcontainer/$lower/index.json")"
  case "$status" in
    404) echo "available: $id" ;;
    200) echo "TAKEN on nuget.org: $id" >&2; taken=1 ;;
    *) echo "could not check $id: nuget.org answered HTTP $status" >&2; exit 2 ;;
  esac
done

exit "$taken"
