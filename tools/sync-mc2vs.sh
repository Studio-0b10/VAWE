#!/bin/bash
# Copies the shared Minecraft converter from the MC2VS source into src/Mc/Core. Change it there, not here.
# Use: tools/sync-mc2vs.sh <folder of the MC2VS source>
set -e
from="$1/Buildport.Core"; to="$(dirname "$0")/../src/Mc/Core"
[ -f "$from/Converter.cs" ] || { echo "No MC2VS source in $1"; exit 1; }
rm -rf "$to"; mkdir -p "$to/data"
for f in BuildWarnings ChiselsAndBits Converter LegacyModNames McHelpers McLegacy McMapper McMapperMods McNbt McReader ModBlocks Passes VsBlockData VsGrid VsReader VsRegistry VsTree Voxels; do
  cp "$from/$f.cs" "$to/"
done
cp "$from/Data/mod-blocks.json" "$to/data/"
echo "MC2VS $(grep -o '<Version>[^<]*' "$from/Buildport.Core.csproj" | cut -d'>' -f2), commit $(git -C "$1" rev-parse --short HEAD)" > "$to/data/version.txt"
cat "$to/data/version.txt"
