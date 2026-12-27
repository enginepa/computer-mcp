#!/usr/bin/env bash
# Builds a flashable Android Root module ZIP (Magisk / KernelSU / APatch) from a
# published linux-bionic-arm64 self-contained ComputerMcp directory.
#
# Usage:
#   ./packaging/android-module/build-android-module.sh <publish_dir> <output_zip> [version_tag]

set -euo pipefail

PUBLISH_DIR="${1:?publish_dir required}"
OUTPUT_ZIP="${2:?output_zip required}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEFAULT_VER="$(sed -n 's/^version=//p' "$SCRIPT_DIR/module.prop" | head -n1)"
VERSION_TAG="${3:-${DEFAULT_VER:-v1.8.1}}"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

cp "$SCRIPT_DIR/module.prop" "$WORK_DIR/"
cp "$SCRIPT_DIR/customize.sh" "$WORK_DIR/"
cp "$SCRIPT_DIR/service.sh" "$WORK_DIR/"
cp "$SCRIPT_DIR/action.sh" "$WORK_DIR/"
cp "$SCRIPT_DIR/uninstall.sh" "$WORK_DIR/"
mkdir -p "$WORK_DIR/webroot" "$WORK_DIR/bin"
cp -R "$SCRIPT_DIR/webroot/." "$WORK_DIR/webroot/"
cp -R "$PUBLISH_DIR/." "$WORK_DIR/bin/"

# Strip non-Bionic glibc libe_sqlite3.so if present so BionicSqliteResolver
# falls back cleanly to Android's native /system/lib64/libsqlite.so.
if [ -f "$WORK_DIR/bin/libe_sqlite3.so" ]; then
  IS_GLIBC=0
  if command -v readelf >/dev/null 2>&1; then
    if readelf -d "$WORK_DIR/bin/libe_sqlite3.so" 2>/dev/null | grep -qi 'libc\.so\.6'; then
      IS_GLIBC=1
    fi
  elif grep -aq 'libc\.so\.6' "$WORK_DIR/bin/libe_sqlite3.so" 2>/dev/null; then
    IS_GLIBC=1
  fi
  if [ "$IS_GLIBC" = "1" ]; then
    echo "Stripping glibc-linked libe_sqlite3.so (will bind /system/lib64/libsqlite.so at runtime)"
    rm -f "$WORK_DIR/bin/libe_sqlite3.so"
  fi
fi

# Sync module.prop version with tag
sed -i.bak "s/^version=.*/version=${VERSION_TAG}/" "$WORK_DIR/module.prop"
rm -f "$WORK_DIR/module.prop.bak"

mkdir -p "$(dirname "$OUTPUT_ZIP")"
ABS_OUT="$(cd "$(dirname "$OUTPUT_ZIP")" && pwd)/$(basename "$OUTPUT_ZIP")"
rm -f "$ABS_OUT"
if command -v zip >/dev/null 2>&1; then
  (cd "$WORK_DIR" && zip -r9 "$ABS_OUT" .)
else
  PY_BIN="$(command -v python3 || command -v python)"
  "$PY_BIN" -c '
import os, sys, zipfile
src, dst = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    for root, _, files in os.walk(src):
        for name in sorted(files):
            full = os.path.join(root, name)
            rel = os.path.relpath(full, src).replace("\\", "/")
            zf.write(full, rel)
' "$WORK_DIR" "$ABS_OUT"
fi
echo "Built Android Root module: $ABS_OUT"
