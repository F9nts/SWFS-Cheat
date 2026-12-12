#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -ne 1 ]; then
    echo "usage: $0 /path/to/SexWithFemmeSoule-Full-Windows" >&2
    exit 1
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
managed="$1/StarShipCitizenRemasteredUE5RemakeInRust_Data/Managed"
dll="$managed/Assembly-CSharp.dll"
backup="$managed/Assembly-CSharp.dll.original"
patched="$dll.patched"

if [ ! -f "$dll" ]; then
    echo "Assembly-CSharp.dll not found at $dll" >&2
    exit 1
fi

if [ ! -f "$backup" ]; then
    cp "$dll" "$backup"
fi

rm -f "$patched"
dotnet run --project "$repo_root/src/SWFSCheat" -- "$backup" "$patched" "$managed"
cp "$patched" "$dll"
rm -f "$patched"

echo "Installed. In game: F7 antidote, F8 reveal, F9 unlock all scenes."
echo "Original backup: $backup"
