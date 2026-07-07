#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_START_SCRIPT="$ROOT_DIR/scripts/run_start.sh"
RUN_STOP_SCRIPT="$ROOT_DIR/scripts/run_stop.sh"
PULL_SCRIPT="$ROOT_DIR/scripts/pull_logs.sh"

RUN_ID="${1:-}"
DURATION_SEC="${2:-}"
PACKAGE_NAME="${3:-com.DefaultCompany.HandTracking}"
ACTIVITY_NAME="${4:-com.unity3d.player.UnityPlayerActivity}"
DEVICE_SRC_DIR="${5:-/sdcard/Android/data/com.oculus.ovrmonitormetricsservice/files/CapturedMetrics}"

usage() {
  cat <<EOF
Usage:
  $0 <run_id> <duration_sec> [package_name] [activity_name] [device_source_dir]

Example:
  $0 20260302_subject01_sandbox_baseline_low_trial01 120 \\
     com.DefaultCompany.HandTracking com.unity3d.player.UnityPlayerActivity
EOF
}

now_epoch_ms() {
  python3 -c 'import time; print(int(time.time() * 1000))'
}

log_event() {
  local event_name="$1"
  local details="${2:-}"
  local now_utc
  now_utc="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  local now_ms
  now_ms="$(now_epoch_ms)"
  printf "%s,%s,%s,%s\n" "$event_name" "$now_utc" "$now_ms" "$details" >> "$TIMING_FILE"
}

if [[ -z "$RUN_ID" || -z "$DURATION_SEC" ]]; then
  usage
  exit 1
fi

if ! [[ "$DURATION_SEC" =~ ^[0-9]+$ ]] || [[ "$DURATION_SEC" -le 0 ]]; then
  echo "Error: duration_sec must be a positive integer."
  exit 1
fi

if [[ ! -x "$RUN_START_SCRIPT" || ! -x "$RUN_STOP_SCRIPT" || ! -x "$PULL_SCRIPT" ]]; then
  echo "Error: required scripts are missing or not executable in scripts/."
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

mkdir -p "$ROOT_DIR/logs/runs"
TIMING_FILE="$ROOT_DIR/logs/runs/${RUN_ID}.trial_timing.csv"
echo "event,utc_iso,epoch_ms,details" > "$TIMING_FILE"

APP_COMPONENT="$PACKAGE_NAME/$ACTIVITY_NAME"
if [[ "$ACTIVITY_NAME" == */* ]]; then
  APP_COMPONENT="$ACTIVITY_NAME"
fi

STARTED=0
STOPPED=0

cleanup_on_error() {
  local exit_code="$1"
  if [[ "$exit_code" -ne 0 ]]; then
    log_event "wrapper_error" "exit_code=$exit_code"
  fi

  if [[ "$STARTED" -eq 1 && "$STOPPED" -eq 0 ]]; then
    log_event "run_stop_start" "cleanup=true"
    "$RUN_STOP_SCRIPT" "$RUN_ID" || true
    log_event "run_stop_done" "cleanup=true"
  fi
}

trap 'cleanup_on_error $?' EXIT

echo "Starting timed trial wrapper..."
echo "Run ID: $RUN_ID"
echo "Duration (s): $DURATION_SEC"
echo "App component: $APP_COMPONENT"
echo "Timing log: $TIMING_FILE"

log_event "wrapper_start" "duration_sec=$DURATION_SEC;app_component=$APP_COMPONENT;device=$DEVICE_SERIAL"

log_event "run_start_start"
"$RUN_START_SCRIPT" "$RUN_ID"
STARTED=1
log_event "run_start_done"

log_event "app_launch_start"
adb -s "$DEVICE_SERIAL" shell am start -W -n "$APP_COMPONENT" >/dev/null
log_event "app_launch_done"

log_event "trial_sleep_start" "duration_sec=$DURATION_SEC"
sleep "$DURATION_SEC"
log_event "trial_sleep_end"

log_event "run_stop_start"
"$RUN_STOP_SCRIPT" "$RUN_ID"
STOPPED=1
log_event "run_stop_done"

log_event "pull_start" "source_dir=$DEVICE_SRC_DIR"
"$PULL_SCRIPT" "$RUN_ID" "$DEVICE_SRC_DIR"
log_event "pull_done"

log_event "wrapper_end"
trap - EXIT

echo "Timed trial completed successfully."
echo "Run logs:"
echo "  - logs/logcat/${RUN_ID}.log"
echo "  - logs/runs/${RUN_ID}.runinfo"
echo "  - logs/runs/${RUN_ID}.trial_timing.csv"
echo "  - logs/ovr_metrics/${RUN_ID}/"
