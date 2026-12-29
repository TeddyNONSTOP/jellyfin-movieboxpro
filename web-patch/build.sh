#!/usr/bin/env bash
# Builds a patched jellyfin-web with the MovieBoxPro search row.
# Usage: ./build.sh [jellyfin-web-tag] [jellyfin-server-version]
#   defaults: v12.1 and 12.1.0
# Needs: Docker (pulls node:24-alpine), curl and tar.
set -euo pipefail

cd "$(dirname "$0")"
WEB_TAG="${1:-v12.1}"
JF_VERSION="${2:-${WEB_TAG#v}.0}"
VERSION="${WEB_TAG#v}"
WORK="$(mktemp -d)"
TARBALL="$WORK/jellyfin-web-$WEB_TAG.tar.gz"
CONTAINER="jfw-build-$$"
FILES="src/apps/legacy/features/search/components"

cleanup() {
    docker rm -f "$CONTAINER" >/dev/null 2>&1 || true
    rm -rf "$WORK"
}
trap cleanup EXIT

echo "Downloading jellyfin-web $WEB_TAG ..."
curl -fsSL "https://github.com/jellyfin/jellyfin-web/archive/refs/tags/$WEB_TAG.tar.gz" -o "$TARBALL"
tar -xzf "$TARBALL" -C "$WORK"

SRC="$WORK/jellyfin-web-$VERSION"
if [ ! -d "$SRC/$FILES" ]; then
    echo "Folder $SRC/$FILES not found after unpacking the tarball." >&2
    exit 1
fi

echo "Applying MovieBoxPro search row ..."
cp "$FILES/MovieBoxProResultsRow.tsx" "$SRC/$FILES/"
cp "$FILES/movieboxpro.scss" "$SRC/$FILES/"
cp "$FILES/SearchResults.tsx" "$SRC/$FILES/"

echo "Building in node:24-alpine for Jellyfin $JF_VERSION (this takes about 3 minutes) ..."
docker run -d --name "$CONTAINER" node:24-alpine sleep infinity >/dev/null
docker cp "$SRC/." "$CONTAINER:/src"
docker exec "$CONTAINER" sh -c "cd /src && npm ci --no-audit && JELLYFIN_VERSION=$JF_VERSION npm run build:production"

rm -rf dist
docker cp "$CONTAINER:/src/dist" dist
echo
echo "Done. Patched web client: $(pwd)/dist"
echo "Copy this folder to a place Jellyfin can read, for example ./jellyfin-web-$VERSION-movieboxpro."
echo "Then mount it read-only over /jellyfin/jellyfin-web in the Jellyfin container and recreate the container."
