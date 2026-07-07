#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_ID="${RUN_ID_OVERRIDE:-20260324_subject01_sandbox_intentfeatures_trial01}"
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
  stop  -> stops log capture, pulls OVR CSV, runs extraction + validation + matrix update
EOF
}

require_file() {
  local path="$1"
  if [[ ! -f "$path" ]]; then
    echo "Missing file: $path"
    exit 1
  fi
}

print_summary() {
  python3 - <<PY
import csv
from pathlib import Path

run_id = "$RUN_ID"
root = Path("$ROOT_DIR")
hand_summary_csv = root / "logs" / "segments" / run_id / f"{run_id}.hand_telemetry_summary.csv"
quality_summary_csv = root / "logs" / "segments" / run_id / f"{run_id}.quality_summary.csv"
matrix_csv = root / "docs" / "experiments" / "actuator_results_matrix.csv"

print("\\n[hand_telemetry_summary]")
if hand_summary_csv.exists():
    rows = list(csv.DictReader(hand_summary_csv.open()))
    for row in rows:
        print(
            f"phase={row.get('phase_name','')}, "
            f"instant_max_intent_proxy_mean={row.get('instant_max_intent_proxy_mean','')}, "
            f"left_interaction_evidence_mean={row.get('left_interaction_evidence_mean','')}, "
            f"right_interaction_evidence_mean={row.get('right_interaction_evidence_mean','')}, "
            f"left_target_stability_seconds_mean={row.get('left_target_stability_seconds_mean','')}, "
            f"right_target_stability_seconds_mean={row.get('right_target_stability_seconds_mean','')}"
        )
else:
    print(f"Missing: {hand_summary_csv}")

print("\\n[quality_summary]")
if quality_summary_csv.exists():
    row = next(csv.DictReader(quality_summary_csv.open()))
    for k in [
        "status",
        "quality_events_total",
        "attempts_total",
        "completion_count",
        "failure_count",
        "error_rate_pct",
    ]:
        print(f"{k}: {row.get(k, '')}")
else:
    print(f"Missing: {quality_summary_csv}")

print("\\n[actuator_results_matrix row]")
if matrix_csv.exists():
    rows = list(csv.DictReader(matrix_csv.open()))
    match = [r for r in rows if r.get("run_id") == run_id]
    if match:
        row = match[-1]
        for k in [
            "condition_label",
            "condition_group",
            "actuator_name",
            "check_pipeline_overall",
            "behavior_overall",
            "hand_rows",
            "quality_status",
            "power_w_mean",
            "frame_proxy_us_mean",
            "temp_c_mean",
            "data_integrity_status",
        ]:
            print(f"{k}: {row.get(k, '')}")
    else:
        print(f"No row found for run_id={run_id}")
else:
    print(f"Missing: {matrix_csv}")
PY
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
  local extract_phase="$ROOT_DIR/scripts/extract_phase_metrics.py"
  local extract_quality="$ROOT_DIR/scripts/extract_quality_metrics.py"
  local check_pipeline="$ROOT_DIR/scripts/check_intent_pipeline.py"
  local validate_behavior="$ROOT_DIR/scripts/validate_intent_state_behavior.py"
  local update_matrix="$ROOT_DIR/scripts/update_actuator_results_matrix.py"

  require_file "$run_start"
  require_file "$run_stop"
  require_file "$pull_logs"
  require_file "$extract_phase"
  require_file "$extract_quality"
  require_file "$check_pipeline"
  require_file "$validate_behavior"
  require_file "$update_matrix"

  case "$mode" in
    start)
      echo "Starting intent-feature validation run: $RUN_ID"
      "$run_start" "$RUN_ID"
      echo "Next:"
      echo "1) Turn ON 'write to CSV' on Quest"
      echo "2) Build + run the updated app and complete the full 4-phase trial"
      echo "3) Turn OFF 'write to CSV'"
      echo "4) Run: RUN_ID_OVERRIDE=$RUN_ID $0 stop"
      ;;
    stop)
      echo "Stopping and processing intent-feature validation run: $RUN_ID"
      "$run_stop" "$RUN_ID"
      "$pull_logs" "$RUN_ID" "$DEVICE_SRC_DIR"
      python3 "$extract_phase" "$RUN_ID" --pad-phase0-prestart --pad-phase0-target-count 30
      python3 "$extract_quality" "$RUN_ID" --strict
      python3 "$check_pipeline" "$RUN_ID"
      python3 "$validate_behavior" "$RUN_ID"
      python3 "$update_matrix" "$RUN_ID" \
        --condition-group test \
        --condition-label-override "intent_features_validation" \
        --actuator-name "none" \
        --actuator-profile "" \
        --notes "intent feature validation helper"
      print_summary
      ;;
    *)
      usage
      exit 1
      ;;
  esac
}

main "$@"
