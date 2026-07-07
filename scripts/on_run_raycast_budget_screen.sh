#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_ID="${RUN_ID_OVERRIDE:-20260325_subject01_raycaststress_raycastbudget_high_trial01}"
DEVICE_SRC_DIR="${DEVICE_SRC_DIR_OVERRIDE:-/storage/emulated/0/Android/data/com.oculus.ovrmonitormetricsservice/files/CapturedMetrics}"

usage() {
  cat <<EOF
Usage:
  $0 start
  $0 stop

Default run id:
  $RUN_ID

Optional overrides:
  RUN_ID_OVERRIDE=<custom_run_id> $0 start|stop
  DEVICE_SRC_DIR_OVERRIDE=<path_on_quest> $0 stop

What each mode does:
  start -> starts log capture for this run id
  stop  -> stops log capture, pulls OVR CSVs, runs whole-run raycast stress summary
EOF
}

require_file() {
  local path="$1"
  if [[ ! -f "$path" ]]; then
    echo "Missing file: $path"
    exit 1
  fi
}

main() {
  local mode="${1:-}"
  if [[ -z "$mode" ]]; then
    usage
    exit 1
  fi

  local run_start="$ROOT_DIR/scripts/run_start.sh"
  local run_stop="$ROOT_DIR/scripts/run_stop.sh"
  local pull_logs="$ROOT_DIR/scripts/pull_logs.sh"
  local summarize="$ROOT_DIR/scripts/summarize_raycast_stress_run.py"

  require_file "$run_start"
  require_file "$run_stop"
  require_file "$pull_logs"
  require_file "$summarize"

  case "$mode" in
    start)
      echo "Starting raycast-budget stress run: $RUN_ID"
      echo "Pre-run checklist:"
      echo "1) Open Assets/RaycastBudgetStress.unity"
      echo "2) Ensure LoadSweep_Manager -> RaycastBudgetActuator is set to the intended control mode"
      echo "3) Ensure the wall count is set as intended on InteractorLoadSweepSpawner"
      "$run_start" "$RUN_ID"
      echo "Next:"
      echo "1) Turn ON 'Write to CSV' on Quest"
      echo "2) Build and Run"
      echo "3) Keep the stress scene active for the measurement window"
      echo "4) Turn OFF 'Write to CSV'"
      echo "5) Run: $0 stop"
      ;;
    stop)
      echo "Stopping and processing raycast-budget stress run: $RUN_ID"
      "$run_stop" "$RUN_ID"
      "$pull_logs" "$RUN_ID" "$DEVICE_SRC_DIR"
      python3 "$summarize" "$RUN_ID"
      ;;
    *)
      usage
      exit 1
      ;;
  esac
}

main "$@"
