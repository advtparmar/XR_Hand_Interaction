#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_ID="${RUN_ID_OVERRIDE:-20260414_subject01_sandbox_interactorenableprofile_statichigh_trial01}"
DEVICE_SRC_DIR="${DEVICE_SRC_DIR_OVERRIDE:-/storage/emulated/0/Android/data/com.oculus.ovrmonitormetricsservice/files/CapturedMetrics}"
CONDITION_GROUP="${CONDITION_GROUP_OVERRIDE:-test}"
CONDITION_LABEL="${CONDITION_LABEL_OVERRIDE:-interactor_enable_profile_static_high}"
ACTUATOR_NAME="${ACTUATOR_NAME_OVERRIDE:-interactor_enable_profile}"
ACTUATOR_PROFILE="${ACTUATOR_PROFILE_OVERRIDE:-near_idle_enabled=false;near_approach_enabled=true;near_active_enabled=true;poke_idle_enabled=false;poke_approach_enabled=true;poke_active_enabled=true;gaze_idle_enabled=true;gaze_approach_enabled=true;gaze_active_enabled=true;control_mode=ForceFull;query_cadence_actuator=disabled;raycast_control=ForceHigh;hand_visual_control=ForceFull}"
NOTES="${NOTES_OVERRIDE:-interactor enable profile real-task helper with query-cadence disabled, raycast held ForceHigh, and hand visuals held ForceFull}"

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
  CONDITION_GROUP_OVERRIDE=<group> $0 stop
  CONDITION_LABEL_OVERRIDE=<label> $0 stop
  ACTUATOR_NAME_OVERRIDE=<name> $0 stop
  ACTUATOR_PROFILE_OVERRIDE=<profile_string> $0 stop
  NOTES_OVERRIDE=<notes> $0 stop

What each mode does:
  start -> starts log capture for this real-task run id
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
    for row in csv.DictReader(hand_summary_csv.open()):
        print(
            f"phase={row.get('phase_name','')}, "
            f"governor_state_idle_ratio={row.get('governor_state_idle_ratio','')}, "
            f"governor_state_approach_ratio={row.get('governor_state_approach_ratio','')}, "
            f"governor_state_active_ratio={row.get('governor_state_active_ratio','')}"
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
        "interaction_latency_ms",
        "task_completion_time_ms",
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
            "cfg_near_idle_enabled",
            "cfg_near_approach_enabled",
            "cfg_near_active_enabled",
            "cfg_poke_idle_enabled",
            "cfg_poke_approach_enabled",
            "cfg_poke_active_enabled",
            "power_w_mean",
            "frame_proxy_us_mean",
            "app_gpu_us_mean",
            "cpu_util_pct_mean",
            "gpu_util_pct_mean",
            "quality_status",
            "quality_error_rate_pct",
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
      echo "Starting interactor-enable-profile real-task run: $RUN_ID"
      "$run_start" "$RUN_ID"
      echo "Condition label: $CONDITION_LABEL"
      echo "Actuator profile: $ACTUATOR_PROFILE"
      echo "Next:"
      echo "1) Confirm SandBox.unity -> Study_Manager -> InteractorEnableProfileActuator.controlMode matches this condition"
      echo "2) Keep InteractorQueryCadenceActuator disabled for isolation"
      echo "3) Keep RaycastBudgetActuator.controlMode = ForceHigh"
      echo "4) Keep HandVisualPolicyActuator.controlMode = ForceFull"
      echo "5) Turn ON 'Write to CSV' on Quest"
      echo "6) Build + run the app and complete the full 4-phase trial"
      echo "7) Turn OFF 'Write to CSV'"
      echo "8) Run: RUN_ID_OVERRIDE=$RUN_ID CONDITION_LABEL_OVERRIDE=$CONDITION_LABEL ACTUATOR_PROFILE_OVERRIDE='$ACTUATOR_PROFILE' $0 stop"
      ;;
    stop)
      echo "Stopping and processing interactor-enable-profile real-task run: $RUN_ID"
      "$run_stop" "$RUN_ID"
      "$pull_logs" "$RUN_ID" "$DEVICE_SRC_DIR"
      python3 "$extract_phase" "$RUN_ID" --pad-phase0-prestart --pad-phase0-target-count 30
      python3 "$extract_quality" "$RUN_ID" --strict
      python3 "$check_pipeline" "$RUN_ID"
      python3 "$validate_behavior" "$RUN_ID"
      python3 "$update_matrix" "$RUN_ID" \
        --condition-group "$CONDITION_GROUP" \
        --condition-label-override "$CONDITION_LABEL" \
        --actuator-name "$ACTUATOR_NAME" \
        --actuator-profile "$ACTUATOR_PROFILE" \
        --notes "$NOTES"
      print_summary
      ;;
    *)
      usage
      exit 1
      ;;
  esac
}

main "$@"
