#!/usr/bin/env bash
# Builds the plugin and packs the install files into dist/MovieBoxPro/.
# Usage: ./build.sh [jellyfin-version]
#   jellyfin-version: the Jellyfin server version to build against (default 12.4.0).
#   The targetAbi in meta.json is set to <version>.0, for example 12.1.0.0.
set -euo pipefail

cd "$(dirname "$0")"
DOTNET="${DOTNET:-dotnet}"
JF_VERSION="${1:-12.4.0}"
TARGET_ABI="${JF_VERSION}.0"
OUT="dist/MovieBoxPro"
PROJECT="Jellyfin.Plugin.MovieBoxPro/Jellyfin.Plugin.MovieBoxPro.csproj"

rm -rf dist
"$DOTNET" publish "$PROJECT" -c Release -p:JellyfinVersion="$JF_VERSION" -o "$OUT"

# Jellyfin loads every dll in the plugin folder together with the server. Keep only the plugin dll.
find "$OUT" -maxdepth 1 -name '*.dll' ! -name 'Jellyfin.Plugin.MovieBoxPro.dll' -delete
find "$OUT" -maxdepth 1 -name '*.pdb' -delete
find "$OUT" -maxdepth 1 -name '*.deps.json' -delete
find "$OUT" -maxdepth 1 -name '*.json' ! -name 'meta.json' -delete
rm -rf "$OUT/runtimes" 2>/dev/null || true

# meta.json: set the targetAbi to the Jellyfin version this build was made for.
sed -E "s/\"targetAbi\": \"[^\"]*\"/\"targetAbi\": \"${TARGET_ABI}\"/" meta.json > "$OUT/meta.json"

(
  cd dist
  rm -f ../MovieBoxPro.zip "../MovieBoxPro-${JF_VERSION}.zip"
  if command -v zip >/dev/null 2>&1; then
    zip -r -q "../MovieBoxPro-${JF_VERSION}.zip" MovieBoxPro
  else
    powershell.exe -NoProfile -Command "Compress-Archive -Path 'MovieBoxPro' -DestinationPath '../MovieBoxPro-${JF_VERSION}.zip' -Force"
  fi
  cp "../MovieBoxPro-${JF_VERSION}.zip" ../MovieBoxPro.zip
)

echo "Built for Jellyfin ${JF_VERSION} (targetAbi ${TARGET_ABI})"
echo "Install folder: $(cd dist && pwd)/MovieBoxPro"
ls -la "$OUT"
echo "Zip archive: $(cd dist && pwd)/MovieBoxPro-${JF_VERSION}.zip"
echo "Copy '$OUT' to <jellyfin config dir>/plugins/MovieBoxPro and restart Jellyfin."
echo "Docker: docker cp '$OUT' <container>:/config/plugins/MovieBoxPro && docker restart <container>"
