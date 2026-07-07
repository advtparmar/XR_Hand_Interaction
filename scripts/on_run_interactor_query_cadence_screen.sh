#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_ID="${RUN_ID_OVERRIDE:-20260330_subject01_querycadencestress_full_trial01}"
DEVICE_SRC_DIR="${DEVICE_SRC_DIR_OVERRIDE:-/storage/emulated/0/Android/data/com.oculus.ovrmonitormetricsservice/files/CapturedMetrics}"

usage() {
  cat <<USAGE
Usage:
  $0 start
  $0 stop

Default run id:
  $RUN_ID

Optional overrides:
  RUN_ID_OVERRIDE=<custom_run_id> $0 start|stop
  DEVICE_SRC_DIR_OVERRIDE=<path_on_quest> $0 stop
USAGE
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
  local summarize="$ROOT_DIR/scripts/summarize_query_cadence_stress_run.py"

  require_file "$run_start"
  require_file "$run_stop"
  require_file "$pull_logs"
  require_file "$summarize"

  case "$mode" in
    start)
      echo "Starting interactor-query-cadence stress run: $RUN_ID"
      echo "Pre-run checklist:"
      echo "1) Open Assets/InteractorProfileStress.unity"
      echo "2) Ensure LoadSweep_Manager -> InteractorEnableProfileActuator.controlMode = ForceFull"
      echo "3) Set LoadSweep_Manager -> InteractorQueryCadenceActuator queryIdleHz/queryApproachHz/queryActiveHz to the intended condition"
      echo "   Full condition: 90 / 90 / 90"
      echo "   Reduced condition: 12 / 12 / 12"
      "$run_start" "$RUN_ID"
      echo "Next:"
      echo "1) Turn ON 'Write to CSV' on Quest"
      echo "2) Build and Run"
      echo "3) Keep both hands close to the panel and sweep slowly without deliberate pressing until the timer says 'Capture complete'"
      echo "4) Turn OFF 'Write to CSV'"
      echo "5) Run: $0 stop"
      ;;
    stop)
      echo "Stopping and processing interactor-query-cadence stress run: $RUN_ID"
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
