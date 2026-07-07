#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

RUN_ID="${1:-}"
DEVICE_SRC_DIR="${2:-/sdcard/Android/data/com.oculus.ovrmonitormetricsservice/files/CapturedMetrics}"

if [[ -z "$RUN_ID" ]]; then
  echo "Usage: $0 <run_id> [device_source_dir]"
  exit 1
fi

if ! command -v adb >/dev/null 2>&1; then
  echo "Error: adb not found. Install Android platform-tools and retry."
  exit 1
fi

DEVICE_SERIAL="$(adb devices | awk 'NR>1 && $2=="device" {print $1; exit}')"
if [[ -z "$DEVICE_SERIAL" ]]; then
  echo "Error: no connected ADB device in 'device' state."
  exit 1
fi

DEST_DIR="$ROOT_DIR/logs/ovr_metrics/$RUN_ID"
DEST_RAW_DIR="$DEST_DIR/raw_device_pull"
mkdir -p "$DEST_RAW_DIR"

PULL_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
MANIFEST_FILE="$DEST_DIR/pull_manifest.txt"

echo "Checking source path on device: $DEVICE_SRC_DIR"
if ! adb -s "$DEVICE_SERIAL" shell "ls -la \"$DEVICE_SRC_DIR\"" >/dev/null 2>&1; then
  echo "Error: device source path not accessible: $DEVICE_SRC_DIR"
  echo "Pass the correct source path as second argument."
  exit 1
fi

adb -s "$DEVICE_SERIAL" pull "$DEVICE_SRC_DIR" "$DEST_RAW_DIR" >/dev/null

{
  echo "run_id=$RUN_ID"
  echo "pull_utc=$PULL_UTC"
  echo "device_serial=$DEVICE_SERIAL"
  echo "device_source_dir=$DEVICE_SRC_DIR"
  echo "destination_dir=logs/ovr_metrics/$RUN_ID/raw_device_pull"
} > "$MANIFEST_FILE"

echo "Pulled OVR metrics artifacts to: $DEST_RAW_DIR"
echo "Manifest written to: $MANIFEST_FILE"
