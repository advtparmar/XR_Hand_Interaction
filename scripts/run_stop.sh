#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUNS_DIR="$ROOT_DIR/logs/runs"

RUN_ID="${1:-}"
if [[ -z "$RUN_ID" ]]; then
  echo "Usage: $0 <run_id>"
  exit 1
fi

PID_FILE="$RUNS_DIR/${RUN_ID}.logcat.pid"
RUNINFO_FILE="$RUNS_DIR/${RUN_ID}.runinfo"
END_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

if [[ ! -f "$PID_FILE" ]]; then
  echo "Error: PID file not found for run ID '$RUN_ID'."
  exit 1
fi

LOGCAT_PID="$(cat "$PID_FILE")"
if kill -0 "$LOGCAT_PID" >/dev/null 2>&1; then
  kill "$LOGCAT_PID"
  sleep 1
fi

rm -f "$PID_FILE"

if [[ -f "$RUNINFO_FILE" ]]; then
  echo "end_utc=$END_UTC" >> "$RUNINFO_FILE"
fi

echo "Stopped logging session for run ID: $RUN_ID"
echo "End time (UTC): $END_UTC"
