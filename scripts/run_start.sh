#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_ID="${1:-$(date +%Y%m%d_%H%M%S)}"

LOGCAT_DIR="$ROOT_DIR/logs/logcat"
RUNS_DIR="$ROOT_DIR/logs/runs"
OVR_DIR="$ROOT_DIR/logs/ovr_metrics/$RUN_ID"
mkdir -p "$LOGCAT_DIR" "$RUNS_DIR" "$OVR_DIR"

if ! command -v adb >/dev/null 2>&1; then
  echo "Error: adb not found. Install Android platform-tools and retry."
  exit 1
fi

DEVICE_SERIAL="$(adb devices | awk 'NR>1 && $2=="device" {print $1; exit}')"
if [[ -z "$DEVICE_SERIAL" ]]; then
  echo "Error: no connected ADB device in 'device' state."
  echo "Hint: verify Quest 3 USB debugging authorization."
  exit 1
fi

LOGCAT_FILE="$LOGCAT_DIR/${RUN_ID}.log"
PID_FILE="$RUNS_DIR/${RUN_ID}.logcat.pid"
RUNINFO_FILE="$RUNS_DIR/${RUN_ID}.runinfo"
MANIFEST_FILE="$RUNS_DIR/run_manifest.csv"
START_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

if [[ -f "$PID_FILE" ]]; then
  echo "Error: PID file already exists at $PID_FILE."
  echo "Run stop first or choose a different run ID."
  exit 1
fi

if [[ ! -f "$MANIFEST_FILE" ]]; then
  echo "run_id,start_utc,device_serial,logcat_file,ovr_metrics_dir,notes" > "$MANIFEST_FILE"
fi

adb logcat -c

{
  echo "run_id=$RUN_ID"
  echo "start_utc=$START_UTC"
  echo "device_serial=$DEVICE_SERIAL"
  echo "device_model=$(adb -s "$DEVICE_SERIAL" shell getprop ro.product.model | tr -d '\r')"
  echo "android_release=$(adb -s "$DEVICE_SERIAL" shell getprop ro.build.version.release | tr -d '\r')"
  echo "logcat_file=logs/logcat/${RUN_ID}.log"
  echo "ovr_metrics_dir=logs/ovr_metrics/${RUN_ID}"
} > "$RUNINFO_FILE"

nohup adb -s "$DEVICE_SERIAL" logcat -v time > "$LOGCAT_FILE" 2>&1 &
LOGCAT_PID="$!"
echo "$LOGCAT_PID" > "$PID_FILE"

echo "$RUN_ID,$START_UTC,$DEVICE_SERIAL,logs/logcat/${RUN_ID}.log,logs/ovr_metrics/${RUN_ID}," >> "$MANIFEST_FILE"

echo "Started logging session."
echo "Run ID:      $RUN_ID"
echo "ADB device:  $DEVICE_SERIAL"
echo "Logcat file: $LOGCAT_FILE"
echo "PID file:    $PID_FILE"
