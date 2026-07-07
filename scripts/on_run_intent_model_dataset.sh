#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_ID="${RUN_ID_OVERRIDE:-20260402_subject01_sandbox_intentmodel_trial01}"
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
  start -> starts log capture for this intent-model dataset run
  stop  -> stops log capture, pulls OVR CSV, runs extraction + validation + per-run training table export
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
quality_summary_csv = root / "logs" / "segments" / run_id / f"{run_id}.quality_summary.csv"
training_csv = root / "analysis" / "intent_model" / "runs" / f"{run_id}.training_table.csv"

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

print("\\n[training_table]")
if training_csv.exists():
    rows = list(csv.DictReader(training_csv.open()))
    print(f"rows: {len(rows)}")
    label_counts = {}
    for row in rows:
        label = row.get("weak_label", "none")
        label_counts[label] = label_counts.get(label, 0) + 1
    print(f"label_counts: {label_counts}")
else:
    print(f"Missing: {training_csv}")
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
  local extract_training="$ROOT_DIR/scripts/extract_intent_training_table.py"

  require_file "$run_start"
  require_file "$run_stop"
  require_file "$pull_logs"
  require_file "$extract_phase"
  require_file "$extract_quality"
  require_file "$check_pipeline"
  require_file "$validate_behavior"
  require_file "$extract_training"

  case "$mode" in
    start)
      echo "Starting intent-model dataset run: $RUN_ID"
      "$run_start" "$RUN_ID"
      echo "Next:"
      echo "1) In SandBox.unity, keep TrialProtocolRunner.conditionLabel = intent_model_dataset"
      echo "2) Keep HandVisualPolicyActuator.controlMode = ForceFull"
      echo "3) Turn ON 'write to CSV' on Quest"
      echo "4) Build + run the app and complete the full 4-phase trial"
      echo "5) Turn OFF 'write to CSV'"
      echo "6) Run: RUN_ID_OVERRIDE=$RUN_ID $0 stop"
      ;;
    stop)
      echo "Stopping and processing intent-model dataset run: $RUN_ID"
      "$run_stop" "$RUN_ID"
      "$pull_logs" "$RUN_ID" "$DEVICE_SRC_DIR"
      python3 "$extract_phase" "$RUN_ID" --pad-phase0-prestart --pad-phase0-target-count 30
      python3 "$extract_quality" "$RUN_ID" --strict
      python3 "$check_pipeline" "$RUN_ID"
      python3 "$validate_behavior" "$RUN_ID"
      python3 "$extract_training" "$RUN_ID" \
        --output "$ROOT_DIR/analysis/intent_model/runs/${RUN_ID}.training_table.csv"
      print_summary
      ;;
    *)
      usage
      exit 1
      ;;
  esac
}

main "$@"
