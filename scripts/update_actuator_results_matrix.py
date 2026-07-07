#!/usr/bin/env python3
"""Build and upsert actuator experiment matrices with strict integrity checks.

Outputs:
1) docs/experiments/actuator_results_matrix.csv  (run-level)
2) docs/experiments/actuator_phase_matrix.csv    (phase-level)

Design goals:
- Reduce run/artifact mismatches by validating run IDs and required files/columns.
- Capture primary power/perf/thermal metrics used by acceptance gates.
- Capture intent/governor telemetry summaries for behavior-quality checks.
"""

from __future__ import annotations

import argparse
import csv
import math
import random
import re
import statistics
import subprocess
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Dict, Iterable, List, Optional, Sequence, Tuple


CORE_DISTRIBUTION_METRICS = [
    "power_w",
    "frame_proxy_us",
    "app_gpu_us",
    "cpu_util_pct",
    "gpu_util_pct",
    "temp_c",
    "fps",
]

CORE_DISTRIBUTION_COLUMNS = [
    f"{metric}_{suffix}"
    for metric in CORE_DISTRIBUTION_METRICS
    for suffix in ("median", "iqr", "mean_ci95_low", "mean_ci95_high")
]


RUN_COLUMNS = [
    "run_id",
    "run_date",
    "participant",
    "scene",
    "condition_label",
    "condition_group",
    "actuator_name",
    "actuator_profile",
    "cfg_query_idle_hz",
    "cfg_query_approach_hz",
    "cfg_query_active_hz",
    "cfg_hover_idle_hz",
    "cfg_hover_approach_hz",
    "cfg_hover_active_hz",
    "cfg_raycast_idle_hz",
    "cfg_raycast_approach_hz",
    "cfg_raycast_active_hz",
    "cfg_near_idle_enabled",
    "cfg_near_approach_enabled",
    "cfg_near_active_enabled",
    "cfg_far_idle_enabled",
    "cfg_far_approach_enabled",
    "cfg_far_active_enabled",
    "cfg_poke_idle_enabled",
    "cfg_poke_approach_enabled",
    "cfg_poke_active_enabled",
    "cfg_socket_idle_enabled",
    "cfg_socket_approach_enabled",
    "cfg_socket_active_enabled",
    "cfg_hand_visual_idle_profile",
    "cfg_hand_visual_approach_profile",
    "cfg_hand_visual_active_profile",
    "cfg_joint_detail_idle_profile",
    "cfg_joint_detail_approach_profile",
    "cfg_joint_detail_active_profile",
    "cfg_smoothing_idle_strength",
    "cfg_smoothing_approach_strength",
    "cfg_smoothing_active_strength",
    "check_pipeline_overall",
    "behavior_overall",
    "check_return_code",
    "behavior_return_code",
    "extract_return_code",
    "hand_rows",
    "hand_fields_status",
    "extract_hand_samples",
    "check_transition_events",
    "behavior_transition_events",
    "idle_idle_ratio",
    "active_nonidle_ratio",
    "intent_delta",
    "speed_delta_mps",
    "ovr_rows_total",
    "phase_row_count",
    "power_w_mean",
    "power_w_p95",
    "power_current_mean",
    "battery_current_ma_mean",
    "frame_proxy_us_mean",
    "frame_proxy_us_p95",
    "app_gpu_us_mean",
    "timewarp_gpu_us_mean",
    "fps_mean",
    "display_refresh_hz_mean",
    "cpu_util_pct_mean",
    "gpu_util_pct_mean",
    "temp_c_mean",
    "temp_c_delta",
    "thermal_slope_c_per_min",
    *CORE_DISTRIBUTION_COLUMNS,
    "early_frame_count_delta",
    "stale_frame_count_delta",
    "skipped_frames_delta",
    "max_repeated_frames_max",
    "hand_tracking_fps_mean",
    "hand_tracking_frames_dropped_delta",
    "quality_extract_return_code",
    "quality_status",
    "quality_window_source",
    "quality_events_total",
    "quality_attempts_total",
    "quality_success_rate_pct",
    "quality_latency_p95_ms",
    "quality_discovered_interactable_count",
    "quality_unique_targets_touched",
    "quality_unique_interactors_used",
    "quality_target_coverage_ratio",
    "quality_events_per_min",
    "quality_attempts_per_min",
    "quality_attempts_per_interactable",
    "quality_session_count",
    "quality_discovery_events_count",
    "quality_event_attempt_start_count",
    "quality_event_attempt_end_count",
    "quality_event_attempt_abort_count",
    "quality_event_attempt_start_per_min",
    "quality_event_attempt_end_per_min",
    "quality_event_attempt_abort_per_min",
    "quality_event_select_enter_count",
    "quality_event_select_exit_count",
    "quality_event_select_enter_per_min",
    "quality_event_select_exit_per_min",
    "quality_event_activate_count",
    "quality_event_deactivate_count",
    "quality_event_activate_per_min",
    "quality_event_deactivate_per_min",
    "quality_event_hover_enter_count",
    "quality_event_hover_exit_count",
    "quality_event_hover_enter_per_min",
    "quality_event_hover_exit_per_min",
    "quality_phase_coverage_count",
    "quality_phase_with_attempts_count",
    "quality_active_attempts_max",
    "quality_timeout_count",
    "quality_no_start_count",
    "quality_abort_count",
    "quality_parse_error_count",
    "quality_filtered_outside_window_count",
    "quality_task_completion_time_ms",
    "quality_interaction_latency_ms",
    "quality_error_rate_pct",
    "quality_completion_count",
    "quality_failure_count",
    "data_integrity_status",
    "data_integrity_notes",
    "notes",
    "updated_utc",
]

PHASE_COLUMNS = [
    "run_id",
    "phase_index",
    "phase_name",
    "ovr_samples",
    "power_w_mean",
    "power_current_mean",
    "battery_current_ma_mean",
    "frame_proxy_us_mean",
    "app_gpu_us_mean",
    "timewarp_gpu_us_mean",
    "fps_mean",
    "display_refresh_hz_mean",
    "cpu_util_pct_mean",
    "gpu_util_pct_mean",
    "temp_c_mean",
    *CORE_DISTRIBUTION_COLUMNS,
    "early_frame_count_delta",
    "stale_frame_count_delta",
    "skipped_frames_delta",
    "max_repeated_frames_max",
    "hand_tracking_fps_mean",
    "hand_tracking_frames_dropped_delta",
    "hand_samples",
    "left_sample_hz_eff",
    "right_sample_hz_eff",
    "max_intent_proxy_mean",
    "instant_max_intent_proxy_mean",
    "governor_state_idle_ratio",
    "governor_state_approach_ratio",
    "governor_state_active_ratio",
    "updated_utc",
]

REQUIRED_SEGMENTED_COLUMNS = {
    "run_id",
    "interval_type",
    "phase_index",
    "phase_name",
    "absolute_epoch_ms",
    "power_wattage",
    "app_gpu_time_microseconds",
    "timewarp_gpu_time_microseconds",
    "average_frame_rate",
    "battery_temperature_celcius",
}


@dataclass
class ValidatorSummary:
    check_pipeline_overall: str
    behavior_overall: str
    check_return_code: int
    behavior_return_code: int
    extract_return_code: int
    hand_rows: str
    hand_fields_status: str
    extract_hand_samples: str
    check_transition_events: str
    behavior_transition_events: str
    idle_idle_ratio: str
    active_nonidle_ratio: str
    intent_delta: str
    speed_delta_mps: str


ACTUATOR_CONFIG_COLUMNS = [
    "cfg_query_idle_hz",
    "cfg_query_approach_hz",
    "cfg_query_active_hz",
    "cfg_hover_idle_hz",
    "cfg_hover_approach_hz",
    "cfg_hover_active_hz",
    "cfg_raycast_idle_hz",
    "cfg_raycast_approach_hz",
    "cfg_raycast_active_hz",
    "cfg_near_idle_enabled",
    "cfg_near_approach_enabled",
    "cfg_near_active_enabled",
    "cfg_far_idle_enabled",
    "cfg_far_approach_enabled",
    "cfg_far_active_enabled",
    "cfg_poke_idle_enabled",
    "cfg_poke_approach_enabled",
    "cfg_poke_active_enabled",
    "cfg_socket_idle_enabled",
    "cfg_socket_approach_enabled",
    "cfg_socket_active_enabled",
    "cfg_hand_visual_idle_profile",
    "cfg_hand_visual_approach_profile",
    "cfg_hand_visual_active_profile",
    "cfg_joint_detail_idle_profile",
    "cfg_joint_detail_approach_profile",
    "cfg_joint_detail_active_profile",
    "cfg_smoothing_idle_strength",
    "cfg_smoothing_approach_strength",
    "cfg_smoothing_active_strength",
]


ACTUATOR_PROFILE_KEY_MAP = {
    "query_idle_hz": "cfg_query_idle_hz",
    "query_approach_hz": "cfg_query_approach_hz",
    "query_active_hz": "cfg_query_active_hz",
    "interactor_query_idle_hz": "cfg_query_idle_hz",
    "interactor_query_approach_hz": "cfg_query_approach_hz",
    "interactor_query_active_hz": "cfg_query_active_hz",
    "hover_idle_hz": "cfg_hover_idle_hz",
    "hover_approach_hz": "cfg_hover_approach_hz",
    "hover_active_hz": "cfg_hover_active_hz",
    "hover_refresh_idle_hz": "cfg_hover_idle_hz",
    "hover_refresh_approach_hz": "cfg_hover_approach_hz",
    "hover_refresh_active_hz": "cfg_hover_active_hz",
    "raycast_idle_hz": "cfg_raycast_idle_hz",
    "raycast_approach_hz": "cfg_raycast_approach_hz",
    "raycast_active_hz": "cfg_raycast_active_hz",
    "ray_idle_hz": "cfg_raycast_idle_hz",
    "ray_approach_hz": "cfg_raycast_approach_hz",
    "ray_active_hz": "cfg_raycast_active_hz",
    "near_idle_enabled": "cfg_near_idle_enabled",
    "near_approach_enabled": "cfg_near_approach_enabled",
    "near_active_enabled": "cfg_near_active_enabled",
    "far_idle_enabled": "cfg_far_idle_enabled",
    "far_approach_enabled": "cfg_far_approach_enabled",
    "far_active_enabled": "cfg_far_active_enabled",
    "poke_idle_enabled": "cfg_poke_idle_enabled",
    "poke_approach_enabled": "cfg_poke_approach_enabled",
    "poke_active_enabled": "cfg_poke_active_enabled",
    "socket_idle_enabled": "cfg_socket_idle_enabled",
    "socket_approach_enabled": "cfg_socket_approach_enabled",
    "socket_active_enabled": "cfg_socket_active_enabled",
    "hand_visual_idle_profile": "cfg_hand_visual_idle_profile",
    "hand_visual_approach_profile": "cfg_hand_visual_approach_profile",
    "hand_visual_active_profile": "cfg_hand_visual_active_profile",
    "joint_detail_idle_profile": "cfg_joint_detail_idle_profile",
    "joint_detail_approach_profile": "cfg_joint_detail_approach_profile",
    "joint_detail_active_profile": "cfg_joint_detail_active_profile",
    "smoothing_idle_strength": "cfg_smoothing_idle_strength",
    "smoothing_approach_strength": "cfg_smoothing_approach_strength",
    "smoothing_active_strength": "cfg_smoothing_active_strength",
}

ACTUATOR_CONFIG_SET = set(ACTUATOR_CONFIG_COLUMNS)


def normalize_profile_key(text: str) -> str:
    return re.sub(r"[^a-z0-9]+", "_", text.strip().lower()).strip("_")


def parse_profile_key_values(profile_text: str) -> Dict[str, str]:
    if not profile_text:
        return {}
    text = profile_text.strip()
    if not text:
        return {}

    tokens = [token for token in text.split(";") if token.strip()]
    if len(tokens) <= 1 and ";" not in text:
        tokens = [token for token in text.split(",") if token.strip()]

    out: Dict[str, str] = {}
    for token in tokens:
        if "=" not in token:
            continue
        key_raw, value_raw = token.split("=", 1)
        key = normalize_profile_key(key_raw)
        value = value_raw.strip()
        if key:
            out[key] = value
    return out


def parse_actuator_profile_columns(profile_text: str) -> Dict[str, str]:
    values = {column: "" for column in ACTUATOR_CONFIG_COLUMNS}
    kv = parse_profile_key_values(profile_text)
    for key, value in kv.items():
        mapped = ACTUATOR_PROFILE_KEY_MAP.get(key)
        if mapped is None and key in ACTUATOR_CONFIG_SET:
            mapped = key
        if mapped is None:
            cfg_key = f"cfg_{key}"
            if cfg_key in ACTUATOR_CONFIG_SET:
                mapped = cfg_key
        if mapped is not None:
            values[mapped] = value
    return values


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Upsert run/phase actuator matrices from run artifacts.")
    parser.add_argument("run_ids", nargs="+", help="One or more run IDs.")
    parser.add_argument("--condition-group", default="unspecified", help="baseline|adaptive|test")
    parser.add_argument(
        "--condition-label-override",
        default="",
        help="Optional explicit condition label to store in matrix instead of parsing from logcat.",
    )
    parser.add_argument("--actuator-name", default="none", help="Actuator under test.")
    parser.add_argument("--actuator-profile", default="", help="Actuator profile/settings label.")
    parser.add_argument("--notes", default="", help="Run note applied to all provided run IDs.")
    parser.add_argument("--quality-csv", type=Path, default=None, help="Optional quality CSV keyed by run_id.")
    parser.add_argument(
        "--skip-auto-quality-extract",
        action="store_true",
        help="Skip running extract_quality_metrics.py and only use existing/optional quality CSV.",
    )
    parser.add_argument("--project-root", type=Path, default=None, help="Project root; auto-detected by default.")
    parser.add_argument(
        "--allow-integrity-fail",
        action="store_true",
        help="Write rows even if integrity checks fail (not recommended).",
    )
    return parser.parse_args()


def now_utc_iso() -> str:
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def parse_float(value: Optional[str]) -> Optional[float]:
    if value is None:
        return None
    text = str(value).strip()
    if not text:
        return None
    try:
        out = float(text)
    except ValueError:
        return None
    if out != out:  # NaN
        return None
    return out


def fmt(value: Optional[float], digits: int = 4) -> str:
    if value is None:
        return ""
    return f"{value:.{digits}f}"


def mean_safe(values: Iterable[Optional[float]]) -> Optional[float]:
    arr = [v for v in values if v is not None]
    if not arr:
        return None
    return statistics.mean(arr)


def median_safe(values: Iterable[Optional[float]]) -> Optional[float]:
    arr = sorted(v for v in values if v is not None)
    if not arr:
        return None
    return statistics.median(arr)


def quantile_sorted(arr: Sequence[float], q: float) -> Optional[float]:
    if not arr:
        return None
    if len(arr) == 1:
        return arr[0]
    pos = q * (len(arr) - 1)
    lo = int(math.floor(pos))
    hi = int(math.ceil(pos))
    if lo == hi:
        return arr[lo]
    weight = pos - lo
    return arr[lo] * (1.0 - weight) + arr[hi] * weight


def iqr_safe(values: Iterable[Optional[float]]) -> Optional[float]:
    arr = sorted(v for v in values if v is not None)
    if not arr:
        return None
    q1 = quantile_sorted(arr, 0.25)
    q3 = quantile_sorted(arr, 0.75)
    if q1 is None or q3 is None:
        return None
    return q3 - q1


def block_bootstrap_mean_ci95_safe(
    values: Iterable[Optional[float]],
    samples: int = 300,
    seed: int = 42,
) -> Tuple[Optional[float], Optional[float]]:
    arr = [v for v in values if v is not None]
    if not arr:
        return None, None
    if len(arr) == 1:
        return arr[0], arr[0]

    block_len = min(len(arr), max(5, int(round(math.sqrt(len(arr))))))
    max_start = max(0, len(arr) - block_len)
    rng = random.Random(seed + len(arr) * 17)
    sample_means: List[float] = []

    for _ in range(samples):
        boot: List[float] = []
        while len(boot) < len(arr):
            start = 0 if max_start == 0 else rng.randint(0, max_start)
            boot.extend(arr[start : start + block_len])
        boot = boot[: len(arr)]
        sample_means.append(statistics.mean(boot))

    ordered = sorted(sample_means)
    return quantile_sorted(ordered, 0.025), quantile_sorted(ordered, 0.975)


def summarize_distribution(values: Iterable[Optional[float]], seed: int) -> Dict[str, Optional[float]]:
    arr = [v for v in values if v is not None]
    ci_low, ci_high = block_bootstrap_mean_ci95_safe(arr, seed=seed)
    return {
        "median": median_safe(arr),
        "iqr": iqr_safe(arr),
        "mean_ci95_low": ci_low,
        "mean_ci95_high": ci_high,
    }


def attach_distribution_fields(
    target: Dict[str, Optional[float]],
    prefix: str,
    values: Iterable[Optional[float]],
    seed: int,
) -> None:
    summary = summarize_distribution(values, seed=seed)
    for suffix, value in summary.items():
        target[f"{prefix}_{suffix}"] = value


def p95_safe(values: Iterable[Optional[float]]) -> Optional[float]:
    arr = sorted(v for v in values if v is not None)
    if not arr:
        return None
    idx = int(round((len(arr) - 1) * 0.95))
    return arr[idx]


def delta_safe(values: Sequence[Optional[float]]) -> Optional[float]:
    arr = [v for v in values if v is not None]
    if len(arr) < 2:
        return None
    return max(0.0, arr[-1] - arr[0])


def max_safe(values: Iterable[Optional[float]]) -> Optional[float]:
    arr = [v for v in values if v is not None]
    if not arr:
        return None
    return max(arr)


def linear_slope_c_per_min(epoch_ms: Sequence[float], temperatures: Sequence[float]) -> Optional[float]:
    if len(epoch_ms) != len(temperatures) or len(epoch_ms) < 2:
        return None
    x = [(v - epoch_ms[0]) / 60000.0 for v in epoch_ms]
    y = list(temperatures)
    n = len(x)
    x_bar = sum(x) / n
    y_bar = sum(y) / n
    denom = sum((v - x_bar) ** 2 for v in x)
    if abs(denom) < 1e-12:
        return None
    numer = sum((vx - x_bar) * (vy - y_bar) for vx, vy in zip(x, y))
    return numer / denom


def parse_run_id(run_id: str) -> Tuple[str, str, str]:
    parts = run_id.split("_")
    run_date = parts[0] if len(parts) > 0 else ""
    participant = parts[1] if len(parts) > 1 else ""
    scene = parts[2] if len(parts) > 2 else ""
    return run_date, participant, scene


def read_csv_rows(path: Path) -> List[Dict[str, str]]:
    if not path.exists():
        return []
    with path.open("r", encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f))


def run_cmd(cmd: Sequence[str]) -> subprocess.CompletedProcess[str]:
    return subprocess.run(cmd, capture_output=True, text=True)


def parse_condition_from_logcat(logcat_path: Path) -> str:
    if not logcat_path.exists():
        return "unknown"
    pattern = re.compile(r"condition=([^,]+)")
    with logcat_path.open("r", encoding="utf-8", errors="replace") as f:
        for line in f:
            if "TRIAL_MARKER" in line and "event=trial_start" in line:
                m = pattern.search(line)
                if m:
                    return m.group(1).strip()
    return "unknown"


def regex_capture(text: str, pattern: str, default: str = "") -> str:
    m = re.search(pattern, text)
    return m.group(1) if m else default


def parse_validator_outputs(project_root: Path, run_id: str, integrity_notes: List[str]) -> ValidatorSummary:
    check_proc = run_cmd(["python3", str(project_root / "scripts/check_intent_pipeline.py"), run_id])
    behavior_proc = run_cmd(["python3", str(project_root / "scripts/validate_intent_state_behavior.py"), run_id])
    extract_proc = run_cmd(["python3", str(project_root / "scripts/extract_phase_metrics.py"), run_id])

    check_text = f"{check_proc.stdout or ''}{check_proc.stderr or ''}"
    behavior_text = f"{behavior_proc.stdout or ''}{behavior_proc.stderr or ''}"
    extract_text = f"{extract_proc.stdout or ''}{extract_proc.stderr or ''}"

    if "Overall:" not in check_text:
        integrity_notes.append("validator_check_missing_overall")
    if "Overall:" not in behavior_text:
        integrity_notes.append("validator_behavior_missing_overall")
    if "Run ID:" not in extract_text:
        integrity_notes.append("extract_metrics_missing_run_header")

    return ValidatorSummary(
        check_pipeline_overall=regex_capture(check_text, r"Overall:\s*(.*)", default=""),
        behavior_overall=regex_capture(behavior_text, r"Overall:\s*(.*)", default=""),
        check_return_code=check_proc.returncode,
        behavior_return_code=behavior_proc.returncode,
        extract_return_code=extract_proc.returncode,
        hand_rows=regex_capture(check_text, r"TRIAL_HAND_METRIC rows=(\d+)", default="0"),
        hand_fields_status="FAIL" if "[FAIL] hand_metric_fields" in check_text else "PASS",
        extract_hand_samples=regex_capture(extract_text, r"Hand telemetry samples:\s*(\d+)", default="0"),
        check_transition_events=regex_capture(check_text, r"transition_events=(\d+)", default="0"),
        behavior_transition_events=regex_capture(behavior_text, r"state_transition_presence: transitions=(\d+)", default="0"),
        idle_idle_ratio=regex_capture(behavior_text, r"idle_idle_ratio=([0-9.]+)", default=""),
        active_nonidle_ratio=regex_capture(behavior_text, r"active_nonidle_ratio=([0-9.]+)", default=""),
        intent_delta=regex_capture(behavior_text, r"active-idle median intent delta=([0-9.\-]+)", default=""),
        speed_delta_mps=regex_capture(behavior_text, r"active-idle median speed delta=([0-9.\-]+)", default=""),
    )


def load_quality_map(path: Optional[Path]) -> Dict[str, Dict[str, str]]:
    if path is None:
        return {}
    rows = read_csv_rows(path)
    out: Dict[str, Dict[str, str]] = {}
    for row in rows:
        run_id = (row.get("run_id") or "").strip()
        if run_id:
            out[run_id] = row
    return out


def read_single_row_csv(path: Path) -> Dict[str, str]:
    rows = read_csv_rows(path)
    return rows[0] if rows else {}


def extract_quality_summary_for_run(
    project_root: Path,
    run_id: str,
    integrity_errors: List[str],
    integrity_warnings: List[str],
    skip_auto_quality_extract: bool,
) -> Dict[str, str]:
    output_dir = project_root / "logs" / "segments" / run_id
    summary_csv = output_dir / f"{run_id}.quality_summary.csv"
    rc_text = "SKIP"

    if not skip_auto_quality_extract:
        proc = run_cmd(["python3", str(project_root / "scripts/extract_quality_metrics.py"), run_id])
        rc_text = str(proc.returncode)
        if proc.returncode != 0:
            integrity_warnings.append(f"quality_extract_nonzero_rc:{proc.returncode}")

    if not summary_csv.exists():
        integrity_warnings.append("quality_summary_missing")
        return {"quality_extract_return_code": rc_text}

    row = read_single_row_csv(summary_csv)
    if not row:
        integrity_warnings.append("quality_summary_empty")
        return {"quality_extract_return_code": rc_text}

    if (row.get("run_id") or "").strip() != run_id:
        integrity_errors.append(
            f"quality_summary_run_id_mismatch:{(row.get('run_id') or '').strip()}!=expected:{run_id}"
        )

    status = (row.get("status") or "").strip()
    if status == "NO_DATA":
        integrity_warnings.append("quality_no_data")
    elif status == "WARN":
        integrity_warnings.append("quality_status_warn")

    out = dict(row)
    out["quality_extract_return_code"] = rc_text
    return out


def validate_segmented_rows(
    segmented_csv: Path,
    run_id: str,
    integrity_errors: List[str],
    integrity_warnings: List[str],
) -> List[Dict[str, str]]:
    rows = read_csv_rows(segmented_csv)
    if not rows:
        integrity_errors.append("missing_or_empty_metrics_segmented_csv")
        return []

    fieldnames = set(rows[0].keys())
    missing_cols = sorted(REQUIRED_SEGMENTED_COLUMNS - fieldnames)
    if missing_cols:
        integrity_errors.append(f"metrics_segmented_missing_columns:{'|'.join(missing_cols)}")

    phase_rows = [row for row in rows if (row.get("interval_type") or "").strip() == "phase"]
    if not phase_rows:
        integrity_errors.append("no_phase_rows_in_segmented_csv")
        return rows

    non_empty_run_ids = {str(row.get("run_id", "")).strip() for row in phase_rows if str(row.get("run_id", "")).strip()}
    if len(non_empty_run_ids) == 0:
        integrity_warnings.append("phase_rows_missing_run_id_values")
    elif non_empty_run_ids != {run_id}:
        integrity_errors.append(f"phase_run_id_mismatch:{'|'.join(sorted(non_empty_run_ids))}!=expected:{run_id}")

    phase_indices_present = {
        int(v) for v in [row.get("phase_index", "") for row in phase_rows]
        if str(v).strip().lstrip("-").isdigit()
    }
    expected = {0, 1, 2, 3}
    missing_phases = sorted(expected - phase_indices_present)
    if missing_phases:
        integrity_errors.append(f"missing_phase_indices:{'|'.join(str(v) for v in missing_phases)}")

    epoch_vals = [parse_float(row.get("absolute_epoch_ms")) for row in phase_rows]
    epoch_clean = [v for v in epoch_vals if v is not None]
    if len(epoch_clean) < len(phase_rows):
        integrity_warnings.append("some_phase_rows_missing_absolute_epoch_ms")
    if len(epoch_clean) >= 2:
        for i in range(1, len(epoch_clean)):
            if epoch_clean[i] < epoch_clean[i - 1]:
                integrity_errors.append("absolute_epoch_ms_not_monotonic")
                break

    return rows


def metric_series(rows: Sequence[Dict[str, str]], key: str) -> List[Optional[float]]:
    return [parse_float(row.get(key)) for row in rows]


def collect_ovr_metrics(rows_all: Sequence[Dict[str, str]]) -> Tuple[Dict[str, Optional[float]], Dict[int, Dict[str, Optional[float]]]]:
    phase_rows = [row for row in rows_all if (row.get("interval_type") or "").strip() == "phase"]
    phase_rows.sort(key=lambda row: parse_float(row.get("absolute_epoch_ms")) or float("inf"))

    def frame_proxy(row: Dict[str, str]) -> Optional[float]:
        app_gpu = parse_float(row.get("app_gpu_time_microseconds"))
        tw_gpu = parse_float(row.get("timewarp_gpu_time_microseconds"))
        if app_gpu is None and tw_gpu is None:
            return None
        return (app_gpu or 0.0) + (tw_gpu or 0.0)

    frame_proxy_vals = [frame_proxy(row) for row in phase_rows]
    battery_temp_vals = metric_series(phase_rows, "battery_temperature_celcius")
    epoch_vals = metric_series(phase_rows, "absolute_epoch_ms")
    temp_epoch_pairs = [(e, t) for e, t in zip(epoch_vals, battery_temp_vals) if e is not None and t is not None]
    thermal_slope = (
        linear_slope_c_per_min([e for e, _ in temp_epoch_pairs], [t for _, t in temp_epoch_pairs])
        if len(temp_epoch_pairs) >= 2 else None
    )

    overall = {
        "ovr_rows_total": float(len(rows_all)),
        "phase_row_count": float(len(phase_rows)),
        "power_w_mean": mean_safe(metric_series(phase_rows, "power_wattage")),
        "power_w_p95": p95_safe(metric_series(phase_rows, "power_wattage")),
        "power_current_mean": mean_safe(metric_series(phase_rows, "power_current")),
        "battery_current_ma_mean": mean_safe(metric_series(phase_rows, "battery_current_now_milliamps")),
        "frame_proxy_us_mean": mean_safe(frame_proxy_vals),
        "frame_proxy_us_p95": p95_safe(frame_proxy_vals),
        "app_gpu_us_mean": mean_safe(metric_series(phase_rows, "app_gpu_time_microseconds")),
        "timewarp_gpu_us_mean": mean_safe(metric_series(phase_rows, "timewarp_gpu_time_microseconds")),
        "fps_mean": mean_safe(metric_series(phase_rows, "average_frame_rate")),
        "display_refresh_hz_mean": mean_safe(metric_series(phase_rows, "display_refresh_rate")),
        "cpu_util_pct_mean": mean_safe(metric_series(phase_rows, "cpu_utilization_percentage")),
        "gpu_util_pct_mean": mean_safe(metric_series(phase_rows, "gpu_utilization_percentage")),
        "temp_c_mean": mean_safe(battery_temp_vals),
        "temp_c_delta": delta_safe(battery_temp_vals),
        "thermal_slope_c_per_min": thermal_slope,
        "early_frame_count_delta": delta_safe(metric_series(phase_rows, "early_frame_count")),
        "stale_frame_count_delta": delta_safe(metric_series(phase_rows, "stale_frame_count")),
        "skipped_frames_delta": delta_safe(metric_series(phase_rows, "skipped_frames")),
        "max_repeated_frames_max": max_safe(metric_series(phase_rows, "max_repeated_frames")),
        "hand_tracking_fps_mean": mean_safe(metric_series(phase_rows, "hand_tracking_frames_per_second")),
        "hand_tracking_frames_dropped_delta": delta_safe(metric_series(phase_rows, "hand_tracking_frames_dropped")),
    }

    overall_series = {
        "power_w": metric_series(phase_rows, "power_wattage"),
        "frame_proxy_us": frame_proxy_vals,
        "app_gpu_us": metric_series(phase_rows, "app_gpu_time_microseconds"),
        "cpu_util_pct": metric_series(phase_rows, "cpu_utilization_percentage"),
        "gpu_util_pct": metric_series(phase_rows, "gpu_utilization_percentage"),
        "temp_c": battery_temp_vals,
        "fps": metric_series(phase_rows, "average_frame_rate"),
    }
    for seed_offset, (metric_name, series) in enumerate(overall_series.items(), start=1):
        attach_distribution_fields(overall, metric_name, series, seed=1000 + seed_offset)

    phase_metrics: Dict[int, Dict[str, Optional[float]]] = {}
    for phase_index in range(4):
        subset = [
            row for row in phase_rows
            if str(row.get("phase_index", "")).strip() == str(phase_index)
        ]
        frame_proxy_subset = [frame_proxy(row) for row in subset]
        phase_metrics[phase_index] = {
            "ovr_samples": float(len(subset)),
            "power_w_mean": mean_safe(metric_series(subset, "power_wattage")),
            "power_current_mean": mean_safe(metric_series(subset, "power_current")),
            "battery_current_ma_mean": mean_safe(metric_series(subset, "battery_current_now_milliamps")),
            "frame_proxy_us_mean": mean_safe(frame_proxy_subset),
            "app_gpu_us_mean": mean_safe(metric_series(subset, "app_gpu_time_microseconds")),
            "timewarp_gpu_us_mean": mean_safe(metric_series(subset, "timewarp_gpu_time_microseconds")),
            "fps_mean": mean_safe(metric_series(subset, "average_frame_rate")),
            "display_refresh_hz_mean": mean_safe(metric_series(subset, "display_refresh_rate")),
            "cpu_util_pct_mean": mean_safe(metric_series(subset, "cpu_utilization_percentage")),
            "gpu_util_pct_mean": mean_safe(metric_series(subset, "gpu_utilization_percentage")),
            "temp_c_mean": mean_safe(metric_series(subset, "battery_temperature_celcius")),
            "early_frame_count_delta": delta_safe(metric_series(subset, "early_frame_count")),
            "stale_frame_count_delta": delta_safe(metric_series(subset, "stale_frame_count")),
            "skipped_frames_delta": delta_safe(metric_series(subset, "skipped_frames")),
            "max_repeated_frames_max": max_safe(metric_series(subset, "max_repeated_frames")),
            "hand_tracking_fps_mean": mean_safe(metric_series(subset, "hand_tracking_frames_per_second")),
            "hand_tracking_frames_dropped_delta": delta_safe(metric_series(subset, "hand_tracking_frames_dropped")),
        }
        phase_series = {
            "power_w": metric_series(subset, "power_wattage"),
            "frame_proxy_us": frame_proxy_subset,
            "app_gpu_us": metric_series(subset, "app_gpu_time_microseconds"),
            "cpu_util_pct": metric_series(subset, "cpu_utilization_percentage"),
            "gpu_util_pct": metric_series(subset, "gpu_utilization_percentage"),
            "temp_c": metric_series(subset, "battery_temperature_celcius"),
            "fps": metric_series(subset, "average_frame_rate"),
        }
        for seed_offset, (metric_name, series) in enumerate(phase_series.items(), start=1):
            attach_distribution_fields(
                phase_metrics[phase_index],
                metric_name,
                series,
                seed=2000 + phase_index * 100 + seed_offset,
            )
    return overall, phase_metrics


def collect_hand_phase_metrics(
    hand_summary_csv: Path,
    hand_telemetry_csv: Path,
    integrity_warnings: List[str],
) -> Dict[int, Dict[str, Optional[float]]]:
    phase_data: Dict[int, Dict[str, Optional[float]]] = {
        i: {
            "hand_samples": 0.0,
            "left_sample_hz_eff": 0.0,
            "right_sample_hz_eff": 0.0,
            "max_intent_proxy_mean": 0.0,
            "instant_max_intent_proxy_mean": 0.0,
            "governor_state_idle_ratio": 0.0,
            "governor_state_approach_ratio": 0.0,
            "governor_state_active_ratio": 0.0,
        }
        for i in range(4)
    }

    summary_rows = read_csv_rows(hand_summary_csv)
    if summary_rows and len(summary_rows) < 4:
        integrity_warnings.append("hand_summary_has_fewer_than_4_rows")

    for row in summary_rows:
        p_raw = row.get("phase_index", "")
        if not str(p_raw).strip().lstrip("-").isdigit():
            continue
        p = int(p_raw)
        if p not in phase_data:
            continue
        phase_data[p]["hand_samples"] = parse_float(row.get("sample_count")) or 0.0
        phase_data[p]["left_sample_hz_eff"] = parse_float(row.get("left_effective_sample_hz")) or 0.0
        phase_data[p]["right_sample_hz_eff"] = parse_float(row.get("right_effective_sample_hz")) or 0.0
        phase_data[p]["max_intent_proxy_mean"] = parse_float(row.get("max_intent_proxy_mean")) or 0.0
        phase_data[p]["instant_max_intent_proxy_mean"] = parse_float(row.get("instant_max_intent_proxy_mean")) or 0.0

    state_counts: Dict[int, Dict[str, int]] = {i: {"Idle": 0, "Approach": 0, "Active": 0, "_total": 0} for i in range(4)}
    for row in read_csv_rows(hand_telemetry_csv):
        p_raw = row.get("phase_index", "")
        if not str(p_raw).strip().lstrip("-").isdigit():
            continue
        p = int(p_raw)
        if p not in state_counts:
            continue
        state = (row.get("governor_state") or "").strip()
        if state in ("Idle", "Approach", "Active"):
            state_counts[p][state] += 1
        state_counts[p]["_total"] += 1

    for p in range(4):
        total = state_counts[p]["_total"]
        if total > 0:
            phase_data[p]["governor_state_idle_ratio"] = state_counts[p]["Idle"] / total
            phase_data[p]["governor_state_approach_ratio"] = state_counts[p]["Approach"] / total
            phase_data[p]["governor_state_active_ratio"] = state_counts[p]["Active"] / total
    return phase_data


def upsert_csv(path: Path, columns: Sequence[str], key_fields: Sequence[str], new_rows: Sequence[Dict[str, str]]) -> None:
    existing: List[Dict[str, str]] = []
    if path.exists():
        with path.open("r", encoding="utf-8", newline="") as f:
            existing = list(csv.DictReader(f))

    def key_of(row: Dict[str, str]) -> Tuple[str, ...]:
        return tuple(str(row.get(k, "")) for k in key_fields)

    new_index = {key_of(row): row for row in new_rows}
    merged: List[Dict[str, str]] = []
    seen: set[Tuple[str, ...]] = set()

    for row in existing:
        key = key_of(row)
        if key in new_index:
            merged.append(new_index[key])
            seen.add(key)
        else:
            merged.append({c: row.get(c, "") for c in columns})

    for key, row in new_index.items():
        if key not in seen:
            merged.append(row)

    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(columns))
        writer.writeheader()
        for row in merged:
            writer.writerow({c: row.get(c, "") for c in columns})


def build_run_rows(
    project_root: Path,
    run_ids: Sequence[str],
    quality_map: Dict[str, Dict[str, str]],
    args: argparse.Namespace,
) -> Tuple[List[Dict[str, str]], List[Dict[str, str]], List[str]]:
    now_iso = now_utc_iso()
    run_rows: List[Dict[str, str]] = []
    phase_rows_all: List[Dict[str, str]] = []
    failure_messages: List[str] = []

    for run_id in run_ids:
        run_date, participant, scene = parse_run_id(run_id)
        logcat_path = project_root / "logs" / "logcat" / f"{run_id}.log"
        segmented_csv = project_root / "logs" / "segments" / run_id / f"{run_id}.metrics_segmented.csv"
        hand_summary_csv = project_root / "logs" / "segments" / run_id / f"{run_id}.hand_telemetry_summary.csv"
        hand_telemetry_csv = project_root / "logs" / "segments" / run_id / f"{run_id}.hand_telemetry.csv"

        integrity_errors: List[str] = []
        integrity_warnings: List[str] = []

        for required_file in [logcat_path, segmented_csv]:
            if not required_file.exists():
                integrity_errors.append(f"missing_file:{required_file}")

        validator = parse_validator_outputs(project_root, run_id, integrity_warnings)
        all_rows = validate_segmented_rows(segmented_csv, run_id, integrity_errors, integrity_warnings)
        ovr_overall, ovr_phase = collect_ovr_metrics(all_rows)
        hand_phase = collect_hand_phase_metrics(hand_summary_csv, hand_telemetry_csv, integrity_warnings)
        auto_quality = extract_quality_summary_for_run(
            project_root=project_root,
            run_id=run_id,
            integrity_errors=integrity_errors,
            integrity_warnings=integrity_warnings,
            skip_auto_quality_extract=args.skip_auto_quality_extract,
        )

        extract_samples = int((validator.extract_hand_samples or "0").strip() or "0")
        hand_total = int(sum((hand_phase[i]["hand_samples"] or 0.0) for i in range(4)))
        if extract_samples > 0 and hand_total == 0:
            integrity_errors.append("extract_reports_hand_samples_but_hand_summary_is_empty")

        manual_quality = quality_map.get(run_id, {})
        quality = {**auto_quality, **manual_quality}
        run_integrity_status = "FAIL" if integrity_errors else ("WARN" if integrity_warnings else "PASS")
        run_integrity_notes = "|".join(integrity_errors + integrity_warnings)

        if integrity_errors and not args.allow_integrity_fail:
            failure_messages.append(f"{run_id}: {run_integrity_notes}")
            continue

        parsed_condition_label = parse_condition_from_logcat(logcat_path)
        condition_label = (args.condition_label_override or "").strip() or parsed_condition_label
        actuator_cfg = parse_actuator_profile_columns(args.actuator_profile)

        run_row = {
            "run_id": run_id,
            "run_date": run_date,
            "participant": participant,
            "scene": scene,
            "condition_label": condition_label,
            "condition_group": args.condition_group,
            "actuator_name": args.actuator_name,
            "actuator_profile": args.actuator_profile,
            **actuator_cfg,
            "check_pipeline_overall": validator.check_pipeline_overall,
            "behavior_overall": validator.behavior_overall,
            "check_return_code": str(validator.check_return_code),
            "behavior_return_code": str(validator.behavior_return_code),
            "extract_return_code": str(validator.extract_return_code),
            "hand_rows": validator.hand_rows,
            "hand_fields_status": validator.hand_fields_status,
            "extract_hand_samples": validator.extract_hand_samples,
            "check_transition_events": validator.check_transition_events,
            "behavior_transition_events": validator.behavior_transition_events,
            "idle_idle_ratio": validator.idle_idle_ratio,
            "active_nonidle_ratio": validator.active_nonidle_ratio,
            "intent_delta": validator.intent_delta,
            "speed_delta_mps": validator.speed_delta_mps,
            "ovr_rows_total": str(int(ovr_overall["ovr_rows_total"] or 0.0)),
            "phase_row_count": str(int(ovr_overall["phase_row_count"] or 0.0)),
            "power_w_mean": fmt(ovr_overall["power_w_mean"], digits=3),
            "power_w_p95": fmt(ovr_overall["power_w_p95"], digits=3),
            "power_current_mean": fmt(ovr_overall["power_current_mean"], digits=3),
            "battery_current_ma_mean": fmt(ovr_overall["battery_current_ma_mean"], digits=3),
            "frame_proxy_us_mean": fmt(ovr_overall["frame_proxy_us_mean"], digits=3),
            "frame_proxy_us_p95": fmt(ovr_overall["frame_proxy_us_p95"], digits=3),
            "app_gpu_us_mean": fmt(ovr_overall["app_gpu_us_mean"], digits=3),
            "timewarp_gpu_us_mean": fmt(ovr_overall["timewarp_gpu_us_mean"], digits=3),
            "fps_mean": fmt(ovr_overall["fps_mean"], digits=3),
            "display_refresh_hz_mean": fmt(ovr_overall["display_refresh_hz_mean"], digits=3),
            "cpu_util_pct_mean": fmt(ovr_overall["cpu_util_pct_mean"], digits=3),
            "gpu_util_pct_mean": fmt(ovr_overall["gpu_util_pct_mean"], digits=3),
            "temp_c_mean": fmt(ovr_overall["temp_c_mean"], digits=3),
            "temp_c_delta": fmt(ovr_overall["temp_c_delta"], digits=3),
            "thermal_slope_c_per_min": fmt(ovr_overall["thermal_slope_c_per_min"], digits=6),
            "power_w_median": fmt(ovr_overall.get("power_w_median"), digits=3),
            "power_w_iqr": fmt(ovr_overall.get("power_w_iqr"), digits=3),
            "power_w_mean_ci95_low": fmt(ovr_overall.get("power_w_mean_ci95_low"), digits=3),
            "power_w_mean_ci95_high": fmt(ovr_overall.get("power_w_mean_ci95_high"), digits=3),
            "frame_proxy_us_median": fmt(ovr_overall.get("frame_proxy_us_median"), digits=3),
            "frame_proxy_us_iqr": fmt(ovr_overall.get("frame_proxy_us_iqr"), digits=3),
            "frame_proxy_us_mean_ci95_low": fmt(ovr_overall.get("frame_proxy_us_mean_ci95_low"), digits=3),
            "frame_proxy_us_mean_ci95_high": fmt(ovr_overall.get("frame_proxy_us_mean_ci95_high"), digits=3),
            "app_gpu_us_median": fmt(ovr_overall.get("app_gpu_us_median"), digits=3),
            "app_gpu_us_iqr": fmt(ovr_overall.get("app_gpu_us_iqr"), digits=3),
            "app_gpu_us_mean_ci95_low": fmt(ovr_overall.get("app_gpu_us_mean_ci95_low"), digits=3),
            "app_gpu_us_mean_ci95_high": fmt(ovr_overall.get("app_gpu_us_mean_ci95_high"), digits=3),
            "cpu_util_pct_median": fmt(ovr_overall.get("cpu_util_pct_median"), digits=3),
            "cpu_util_pct_iqr": fmt(ovr_overall.get("cpu_util_pct_iqr"), digits=3),
            "cpu_util_pct_mean_ci95_low": fmt(ovr_overall.get("cpu_util_pct_mean_ci95_low"), digits=3),
            "cpu_util_pct_mean_ci95_high": fmt(ovr_overall.get("cpu_util_pct_mean_ci95_high"), digits=3),
            "gpu_util_pct_median": fmt(ovr_overall.get("gpu_util_pct_median"), digits=3),
            "gpu_util_pct_iqr": fmt(ovr_overall.get("gpu_util_pct_iqr"), digits=3),
            "gpu_util_pct_mean_ci95_low": fmt(ovr_overall.get("gpu_util_pct_mean_ci95_low"), digits=3),
            "gpu_util_pct_mean_ci95_high": fmt(ovr_overall.get("gpu_util_pct_mean_ci95_high"), digits=3),
            "temp_c_median": fmt(ovr_overall.get("temp_c_median"), digits=3),
            "temp_c_iqr": fmt(ovr_overall.get("temp_c_iqr"), digits=3),
            "temp_c_mean_ci95_low": fmt(ovr_overall.get("temp_c_mean_ci95_low"), digits=3),
            "temp_c_mean_ci95_high": fmt(ovr_overall.get("temp_c_mean_ci95_high"), digits=3),
            "fps_median": fmt(ovr_overall.get("fps_median"), digits=3),
            "fps_iqr": fmt(ovr_overall.get("fps_iqr"), digits=3),
            "fps_mean_ci95_low": fmt(ovr_overall.get("fps_mean_ci95_low"), digits=3),
            "fps_mean_ci95_high": fmt(ovr_overall.get("fps_mean_ci95_high"), digits=3),
            "early_frame_count_delta": fmt(ovr_overall["early_frame_count_delta"], digits=3),
            "stale_frame_count_delta": fmt(ovr_overall["stale_frame_count_delta"], digits=3),
            "skipped_frames_delta": fmt(ovr_overall["skipped_frames_delta"], digits=3),
            "max_repeated_frames_max": fmt(ovr_overall["max_repeated_frames_max"], digits=3),
            "hand_tracking_fps_mean": fmt(ovr_overall["hand_tracking_fps_mean"], digits=3),
            "hand_tracking_frames_dropped_delta": fmt(ovr_overall["hand_tracking_frames_dropped_delta"], digits=3),
            "quality_extract_return_code": (quality.get("quality_extract_return_code") or "").strip(),
            "quality_status": (quality.get("status") or "").strip(),
            "quality_window_source": (quality.get("window_source") or "").strip(),
            "quality_events_total": (quality.get("quality_events_total") or "").strip(),
            "quality_attempts_total": (quality.get("attempts_total") or "").strip(),
            "quality_success_rate_pct": (quality.get("success_rate_pct") or "").strip(),
            "quality_latency_p95_ms": (quality.get("interaction_latency_p95_ms") or "").strip(),
            "quality_discovered_interactable_count": (quality.get("discovered_interactable_count") or "").strip(),
            "quality_unique_targets_touched": (quality.get("unique_targets_touched") or "").strip(),
            "quality_unique_interactors_used": (quality.get("unique_interactors_used") or "").strip(),
            "quality_target_coverage_ratio": (quality.get("target_coverage_ratio") or "").strip(),
            "quality_events_per_min": (quality.get("events_per_min") or "").strip(),
            "quality_attempts_per_min": (quality.get("attempts_per_min") or "").strip(),
            "quality_attempts_per_interactable": (quality.get("attempts_per_interactable") or "").strip(),
            "quality_session_count": (quality.get("session_count") or "").strip(),
            "quality_discovery_events_count": (quality.get("discovery_events_count") or "").strip(),
            "quality_event_attempt_start_count": (quality.get("event_attempt_start_count") or "").strip(),
            "quality_event_attempt_end_count": (quality.get("event_attempt_end_count") or "").strip(),
            "quality_event_attempt_abort_count": (quality.get("event_attempt_abort_count") or "").strip(),
            "quality_event_attempt_start_per_min": (quality.get("event_attempt_start_per_min") or "").strip(),
            "quality_event_attempt_end_per_min": (quality.get("event_attempt_end_per_min") or "").strip(),
            "quality_event_attempt_abort_per_min": (quality.get("event_attempt_abort_per_min") or "").strip(),
            "quality_event_select_enter_count": (quality.get("event_select_enter_count") or "").strip(),
            "quality_event_select_exit_count": (quality.get("event_select_exit_count") or "").strip(),
            "quality_event_select_enter_per_min": (quality.get("event_select_enter_per_min") or "").strip(),
            "quality_event_select_exit_per_min": (quality.get("event_select_exit_per_min") or "").strip(),
            "quality_event_activate_count": (quality.get("event_activate_count") or "").strip(),
            "quality_event_deactivate_count": (quality.get("event_deactivate_count") or "").strip(),
            "quality_event_activate_per_min": (quality.get("event_activate_per_min") or "").strip(),
            "quality_event_deactivate_per_min": (quality.get("event_deactivate_per_min") or "").strip(),
            "quality_event_hover_enter_count": (quality.get("event_hover_enter_count") or "").strip(),
            "quality_event_hover_exit_count": (quality.get("event_hover_exit_count") or "").strip(),
            "quality_event_hover_enter_per_min": (quality.get("event_hover_enter_per_min") or "").strip(),
            "quality_event_hover_exit_per_min": (quality.get("event_hover_exit_per_min") or "").strip(),
            "quality_phase_coverage_count": (quality.get("phase_coverage_count") or "").strip(),
            "quality_phase_with_attempts_count": (quality.get("phase_with_attempts_count") or "").strip(),
            "quality_active_attempts_max": (quality.get("active_attempts_max") or "").strip(),
            "quality_timeout_count": (quality.get("timeout_count") or "").strip(),
            "quality_no_start_count": (quality.get("no_start_count") or "").strip(),
            "quality_abort_count": (quality.get("abort_count") or "").strip(),
            "quality_parse_error_count": (quality.get("parse_error_count") or "").strip(),
            "quality_filtered_outside_window_count": (quality.get("filtered_outside_window_count") or "").strip(),
            "quality_task_completion_time_ms": (quality.get("task_completion_time_ms") or "").strip(),
            "quality_interaction_latency_ms": (quality.get("interaction_latency_ms") or "").strip(),
            "quality_error_rate_pct": (quality.get("error_rate_pct") or "").strip(),
            "quality_completion_count": (quality.get("completion_count") or "").strip(),
            "quality_failure_count": (quality.get("failure_count") or "").strip(),
            "data_integrity_status": run_integrity_status,
            "data_integrity_notes": run_integrity_notes,
            "notes": args.notes,
            "updated_utc": now_iso,
        }
        run_rows.append(run_row)

        for phase_index in range(4):
            phase = ovr_phase.get(phase_index, {})
            hand = hand_phase.get(phase_index, {})
            phase_rows_all.append(
                {
                    "run_id": run_id,
                    "phase_index": str(phase_index),
                    "phase_name": {0: "Idle_OnScreen", 1: "Idle_Peripheral", 2: "Reach", 3: "Interaction"}.get(phase_index, f"Phase_{phase_index}"),
                    "ovr_samples": str(int(phase.get("ovr_samples") or 0.0)),
                    "power_w_mean": fmt(phase.get("power_w_mean"), digits=3),
                    "power_current_mean": fmt(phase.get("power_current_mean"), digits=3),
                    "battery_current_ma_mean": fmt(phase.get("battery_current_ma_mean"), digits=3),
                    "frame_proxy_us_mean": fmt(phase.get("frame_proxy_us_mean"), digits=3),
                    "app_gpu_us_mean": fmt(phase.get("app_gpu_us_mean"), digits=3),
                    "timewarp_gpu_us_mean": fmt(phase.get("timewarp_gpu_us_mean"), digits=3),
                    "fps_mean": fmt(phase.get("fps_mean"), digits=3),
                    "display_refresh_hz_mean": fmt(phase.get("display_refresh_hz_mean"), digits=3),
                    "cpu_util_pct_mean": fmt(phase.get("cpu_util_pct_mean"), digits=3),
                    "gpu_util_pct_mean": fmt(phase.get("gpu_util_pct_mean"), digits=3),
                    "temp_c_mean": fmt(phase.get("temp_c_mean"), digits=3),
                    "power_w_median": fmt(phase.get("power_w_median"), digits=3),
                    "power_w_iqr": fmt(phase.get("power_w_iqr"), digits=3),
                    "power_w_mean_ci95_low": fmt(phase.get("power_w_mean_ci95_low"), digits=3),
                    "power_w_mean_ci95_high": fmt(phase.get("power_w_mean_ci95_high"), digits=3),
                    "frame_proxy_us_median": fmt(phase.get("frame_proxy_us_median"), digits=3),
                    "frame_proxy_us_iqr": fmt(phase.get("frame_proxy_us_iqr"), digits=3),
                    "frame_proxy_us_mean_ci95_low": fmt(phase.get("frame_proxy_us_mean_ci95_low"), digits=3),
                    "frame_proxy_us_mean_ci95_high": fmt(phase.get("frame_proxy_us_mean_ci95_high"), digits=3),
                    "app_gpu_us_median": fmt(phase.get("app_gpu_us_median"), digits=3),
                    "app_gpu_us_iqr": fmt(phase.get("app_gpu_us_iqr"), digits=3),
                    "app_gpu_us_mean_ci95_low": fmt(phase.get("app_gpu_us_mean_ci95_low"), digits=3),
                    "app_gpu_us_mean_ci95_high": fmt(phase.get("app_gpu_us_mean_ci95_high"), digits=3),
                    "cpu_util_pct_median": fmt(phase.get("cpu_util_pct_median"), digits=3),
                    "cpu_util_pct_iqr": fmt(phase.get("cpu_util_pct_iqr"), digits=3),
                    "cpu_util_pct_mean_ci95_low": fmt(phase.get("cpu_util_pct_mean_ci95_low"), digits=3),
                    "cpu_util_pct_mean_ci95_high": fmt(phase.get("cpu_util_pct_mean_ci95_high"), digits=3),
                    "gpu_util_pct_median": fmt(phase.get("gpu_util_pct_median"), digits=3),
                    "gpu_util_pct_iqr": fmt(phase.get("gpu_util_pct_iqr"), digits=3),
                    "gpu_util_pct_mean_ci95_low": fmt(phase.get("gpu_util_pct_mean_ci95_low"), digits=3),
                    "gpu_util_pct_mean_ci95_high": fmt(phase.get("gpu_util_pct_mean_ci95_high"), digits=3),
                    "temp_c_median": fmt(phase.get("temp_c_median"), digits=3),
                    "temp_c_iqr": fmt(phase.get("temp_c_iqr"), digits=3),
                    "temp_c_mean_ci95_low": fmt(phase.get("temp_c_mean_ci95_low"), digits=3),
                    "temp_c_mean_ci95_high": fmt(phase.get("temp_c_mean_ci95_high"), digits=3),
                    "fps_median": fmt(phase.get("fps_median"), digits=3),
                    "fps_iqr": fmt(phase.get("fps_iqr"), digits=3),
                    "fps_mean_ci95_low": fmt(phase.get("fps_mean_ci95_low"), digits=3),
                    "fps_mean_ci95_high": fmt(phase.get("fps_mean_ci95_high"), digits=3),
                    "early_frame_count_delta": fmt(phase.get("early_frame_count_delta"), digits=3),
                    "stale_frame_count_delta": fmt(phase.get("stale_frame_count_delta"), digits=3),
                    "skipped_frames_delta": fmt(phase.get("skipped_frames_delta"), digits=3),
                    "max_repeated_frames_max": fmt(phase.get("max_repeated_frames_max"), digits=3),
                    "hand_tracking_fps_mean": fmt(phase.get("hand_tracking_fps_mean"), digits=3),
                    "hand_tracking_frames_dropped_delta": fmt(phase.get("hand_tracking_frames_dropped_delta"), digits=3),
                    "hand_samples": str(int(hand.get("hand_samples") or 0.0)),
                    "left_sample_hz_eff": fmt(hand.get("left_sample_hz_eff"), digits=3),
                    "right_sample_hz_eff": fmt(hand.get("right_sample_hz_eff"), digits=3),
                    "max_intent_proxy_mean": fmt(hand.get("max_intent_proxy_mean"), digits=4),
                    "instant_max_intent_proxy_mean": fmt(hand.get("instant_max_intent_proxy_mean"), digits=4),
                    "governor_state_idle_ratio": fmt(hand.get("governor_state_idle_ratio"), digits=4),
                    "governor_state_approach_ratio": fmt(hand.get("governor_state_approach_ratio"), digits=4),
                    "governor_state_active_ratio": fmt(hand.get("governor_state_active_ratio"), digits=4),
                    "updated_utc": now_iso,
                }
            )
    return run_rows, phase_rows_all, failure_messages


def main() -> int:
    args = parse_args()
    project_root = (args.project_root or Path(__file__).resolve().parents[1]).resolve()
    quality_map = load_quality_map(args.quality_csv)

    run_rows, phase_rows, failures = build_run_rows(project_root, args.run_ids, quality_map, args)
    if failures:
        print("Integrity check failed for one or more runs:")
        for msg in failures:
            print(f"  - {msg}")
        print("No CSV rows were written. Re-run with --allow-integrity-fail to override.")
        return 2

    if not run_rows:
        print("No rows to write.")
        return 1

    results_csv = project_root / "docs" / "experiments" / "actuator_results_matrix.csv"
    phase_csv = project_root / "docs" / "experiments" / "actuator_phase_matrix.csv"

    upsert_csv(results_csv, RUN_COLUMNS, key_fields=["run_id"], new_rows=run_rows)
    upsert_csv(phase_csv, PHASE_COLUMNS, key_fields=["run_id", "phase_index"], new_rows=phase_rows)

    print(f"Updated: {results_csv}")
    print(f"Updated: {phase_csv}")
    print(f"Runs recorded: {', '.join(args.run_ids)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
