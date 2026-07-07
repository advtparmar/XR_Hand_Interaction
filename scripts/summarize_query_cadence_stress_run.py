#!/usr/bin/env python3
"""Summarize dedicated interactor-query-cadence stress runs without phase markers."""

from __future__ import annotations

import csv
import math
import re
import statistics
import sys
from collections import Counter
from pathlib import Path
from typing import Dict, List, Optional, Sequence


PROJECT_ROOT = Path(__file__).resolve().parents[1]

SUMMARY_COLUMNS = [
    "run_id",
    "selected_ovr_csv",
    "candidate_ovr_csv_count",
    "ovr_row_count",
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
    "hand_tracking_fps_mean",
    "hand_tracking_frames_dropped_delta",
    "query_cadence_init_events",
    "query_cadence_state_apply_events",
    "query_cadence_idle_boost_events",
    "query_cadence_heartbeat_events",
    "query_cadence_managed_count_max",
    "query_cadence_active_count_mean",
    "query_cadence_enabled_ratio_mean",
    "query_cadence_observed_pulse_hz_mean",
    "query_cadence_target_hz_mode",
    "query_cadence_bypass_selecting_count_max",
    "query_cadence_window_enabled_frames_mean",
    "query_cadence_states_seen",
    "stress_generated_count",
]


def parse_float(value: object) -> Optional[float]:
    if value is None:
        return None
    text = str(value).strip()
    if not text:
        return None
    try:
        return float(text)
    except ValueError:
        return None


def metric_series(rows: Sequence[Dict[str, str]], key: str) -> List[float]:
    return [value for value in (parse_float(row.get(key)) for row in rows) if value is not None]


def mean_safe(values: Sequence[float]) -> Optional[float]:
    if not values:
        return None
    return statistics.fmean(values)


def p95_safe(values: Sequence[float]) -> Optional[float]:
    if not values:
        return None
    ordered = sorted(values)
    if len(ordered) == 1:
        return ordered[0]
    index = math.ceil(0.95 * len(ordered)) - 1
    index = max(0, min(index, len(ordered) - 1))
    return ordered[index]


def delta_safe(values: Sequence[float]) -> Optional[float]:
    if len(values) < 2:
        return None
    return values[-1] - values[0]


def max_safe(values: Sequence[float]) -> Optional[float]:
    if not values:
        return None
    return max(values)


def linear_slope_c_per_min(epoch_ms: Sequence[float], values: Sequence[float]) -> Optional[float]:
    if len(epoch_ms) < 2 or len(epoch_ms) != len(values):
        return None

    x = [ms / 60000.0 for ms in epoch_ms]
    y = list(values)
    x_mean = statistics.fmean(x)
    y_mean = statistics.fmean(y)
    denominator = sum((xi - x_mean) ** 2 for xi in x)
    if denominator <= 0:
        return None
    numerator = sum((xi - x_mean) * (yi - y_mean) for xi, yi in zip(x, y))
    return numerator / denominator


def choose_latest_csv(run_dir: Path) -> Path:
    csv_files = sorted(run_dir.rglob("*.csv"))
    if not csv_files:
        raise FileNotFoundError(f"No OVR CSV files found under {run_dir}")
    return csv_files[-1]


def parse_kv_payload(line: str) -> Dict[str, str]:
    result: Dict[str, str] = {}
    for part in line.strip().split(","):
        if "=" not in part:
            continue
        key, value = part.split("=", 1)
        result[key.strip()] = value.strip()
    return result


def filter_current_run_unity_lines(lines: Sequence[str]) -> List[str]:
    unity_re = re.compile(r"I/Unity\s+\(\s*(\d+)\):\s+(.*)$")
    parsed: List[tuple[str, str, str]] = []
    current_pid: Optional[str] = None

    for line in lines:
        match = unity_re.search(line)
        if not match:
            continue
        pid, message = match.group(1), match.group(2)
        parsed.append((pid, message, line))
        if "RAYCAST_STRESS_TIMER,event=start" in message:
            current_pid = pid

    if current_pid is None:
        return [line for _, _, line in parsed]
    return [line for pid, _, line in parsed if pid == current_pid]


def fmt(value: Optional[float], digits: int = 3) -> str:
    if value is None:
        return ""
    return f"{value:.{digits}f}"


def summarize_run(run_id: str) -> Dict[str, str]:
    ovr_root = PROJECT_ROOT / "logs" / "ovr_metrics" / run_id
    raw_root = ovr_root / "raw_device_pull"
    chosen_csv = choose_latest_csv(raw_root)
    all_csvs = sorted(raw_root.rglob("*.csv"))

    with chosen_csv.open(newline="") as handle:
        rows = list(csv.DictReader(handle))

    def frame_proxy(row: Dict[str, str]) -> Optional[float]:
        app_gpu = parse_float(row.get("app_gpu_time_microseconds"))
        tw_gpu = parse_float(row.get("timewarp_gpu_time_microseconds"))
        if app_gpu is None and tw_gpu is None:
            return None
        return (app_gpu or 0.0) + (tw_gpu or 0.0)

    frame_proxy_vals = [value for value in (frame_proxy(row) for row in rows) if value is not None]
    battery_temp_vals = metric_series(rows, "battery_temperature_celcius")
    epoch_vals = metric_series(rows, "Time Stamp")
    temp_epoch_pairs = [(e, t) for e, t in zip(epoch_vals, battery_temp_vals) if e is not None and t is not None]
    thermal_slope = (
        linear_slope_c_per_min([e for e, _ in temp_epoch_pairs], [t for _, t in temp_epoch_pairs])
        if len(temp_epoch_pairs) >= 2 else None
    )

    logcat_path = PROJECT_ROOT / "logs" / "logcat" / f"{run_id}.log"
    init_events = 0
    state_apply_events = 0
    idle_boost_events = 0
    heartbeat_events = 0
    managed_counts: List[float] = []
    active_counts: List[float] = []
    enabled_ratios: List[float] = []
    observed_pulse_hz: List[float] = []
    target_hz_values: List[str] = []
    bypass_selecting_counts: List[float] = []
    window_enabled_frames: List[float] = []
    states_seen: List[str] = []
    stress_generated_count = ""

    if logcat_path.exists():
        log_lines = filter_current_run_unity_lines(logcat_path.read_text(errors="replace").splitlines())
        for raw_line in log_lines:
            if "GOV_ACTUATOR,event=actuator_init" in raw_line:
                init_events += 1
            elif "GOV_ACTUATOR,event=state_apply" in raw_line:
                state_apply_events += 1
                payload = parse_kv_payload(raw_line)
                if payload.get("target_hz"):
                    target_hz_values.append(payload["target_hz"])
                if payload.get("to"):
                    states_seen.append(payload["to"])
            elif "GOV_ACTUATOR,event=idle_reacquire_boost_armed" in raw_line:
                idle_boost_events += 1
            elif "GOV_ACTUATOR,event=query_cadence_heartbeat" in raw_line:
                heartbeat_events += 1
                payload = parse_kv_payload(raw_line)
                managed = parse_float(payload.get("managed_count"))
                if managed is not None:
                    managed_counts.append(managed)
                active = parse_float(payload.get("active_count"))
                if active is not None:
                    active_counts.append(active)
                ratio = parse_float(payload.get("enabled_ratio"))
                if ratio is not None:
                    enabled_ratios.append(ratio)
                pulse = parse_float(payload.get("observed_pulse_hz_per_interactor"))
                if pulse is not None:
                    observed_pulse_hz.append(pulse)
                if payload.get("target_hz"):
                    target_hz_values.append(payload["target_hz"])
                bypass = parse_float(payload.get("bypass_selecting_count"))
                if bypass is not None:
                    bypass_selecting_counts.append(bypass)
                enabled_frames = parse_float(payload.get("window_enabled_frames"))
                if enabled_frames is not None:
                    window_enabled_frames.append(enabled_frames)
                if payload.get("state"):
                    states_seen.append(payload["state"])
            elif "INTERACTOR_PROFILE_STRESS,event=generated" in raw_line:
                payload = parse_kv_payload(raw_line)
                stress_generated_count = payload.get("count", stress_generated_count)

    def counter_mode(values: List[str]) -> str:
        mode = Counter(values).most_common(1)
        return mode[0][0] if mode else ""

    return {
        "run_id": run_id,
        "selected_ovr_csv": str(chosen_csv.relative_to(PROJECT_ROOT)),
        "candidate_ovr_csv_count": str(len(all_csvs)),
        "ovr_row_count": str(len(rows)),
        "power_w_mean": fmt(mean_safe(metric_series(rows, "power_wattage"))),
        "power_w_p95": fmt(p95_safe(metric_series(rows, "power_wattage"))),
        "power_current_mean": fmt(mean_safe(metric_series(rows, "power_current"))),
        "battery_current_ma_mean": fmt(mean_safe(metric_series(rows, "battery_current_now_milliamps"))),
        "frame_proxy_us_mean": fmt(mean_safe(frame_proxy_vals)),
        "frame_proxy_us_p95": fmt(p95_safe(frame_proxy_vals)),
        "app_gpu_us_mean": fmt(mean_safe(metric_series(rows, "app_gpu_time_microseconds"))),
        "timewarp_gpu_us_mean": fmt(mean_safe(metric_series(rows, "timewarp_gpu_time_microseconds"))),
        "fps_mean": fmt(mean_safe(metric_series(rows, "average_frame_rate"))),
        "display_refresh_hz_mean": fmt(mean_safe(metric_series(rows, "display_refresh_rate"))),
        "cpu_util_pct_mean": fmt(mean_safe(metric_series(rows, "cpu_utilization_percentage"))),
        "gpu_util_pct_mean": fmt(mean_safe(metric_series(rows, "gpu_utilization_percentage"))),
        "temp_c_mean": fmt(mean_safe(battery_temp_vals)),
        "temp_c_delta": fmt(delta_safe(battery_temp_vals)),
        "thermal_slope_c_per_min": fmt(thermal_slope),
        "hand_tracking_fps_mean": fmt(mean_safe(metric_series(rows, "hand_tracking_frames_per_second"))),
        "hand_tracking_frames_dropped_delta": fmt(delta_safe(metric_series(rows, "hand_tracking_frames_dropped"))),
        "query_cadence_init_events": str(init_events),
        "query_cadence_state_apply_events": str(state_apply_events),
        "query_cadence_idle_boost_events": str(idle_boost_events),
        "query_cadence_heartbeat_events": str(heartbeat_events),
        "query_cadence_managed_count_max": fmt(max_safe(managed_counts), digits=0),
        "query_cadence_active_count_mean": fmt(mean_safe(active_counts)),
        "query_cadence_enabled_ratio_mean": fmt(mean_safe(enabled_ratios)),
        "query_cadence_observed_pulse_hz_mean": fmt(mean_safe(observed_pulse_hz)),
        "query_cadence_target_hz_mode": counter_mode(target_hz_values),
        "query_cadence_bypass_selecting_count_max": fmt(max_safe(bypass_selecting_counts), digits=0),
        "query_cadence_window_enabled_frames_mean": fmt(mean_safe(window_enabled_frames)),
        "query_cadence_states_seen": ";".join(sorted(set(states_seen))),
        "stress_generated_count": stress_generated_count,
    }


def write_summary(row: Dict[str, str]) -> Path:
    summary_dir = PROJECT_ROOT / "logs" / "summaries"
    summary_dir.mkdir(parents=True, exist_ok=True)
    summary_path = summary_dir / f"{row['run_id']}.query_cadence_stress_summary.csv"
    with summary_path.open("w", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=SUMMARY_COLUMNS)
        writer.writeheader()
        writer.writerow(row)
    return summary_path


def main(argv: Sequence[str]) -> int:
    if len(argv) != 2:
        print("Usage: summarize_query_cadence_stress_run.py <run_id>", file=sys.stderr)
        return 1

    row = summarize_run(argv[1])
    summary_path = write_summary(row)
    print(f"Wrote query-cadence stress summary: {summary_path}")
    print(f"  selected_ovr_csv={row['selected_ovr_csv']}")
    print(f"  ovr_row_count={row['ovr_row_count']}")
    print(f"  power_w_mean={row['power_w_mean']}")
    print(f"  frame_proxy_us_mean={row['frame_proxy_us_mean']}")
    print(f"  app_gpu_us_mean={row['app_gpu_us_mean']}")
    print(f"  cpu_util_pct_mean={row['cpu_util_pct_mean']}")
    print(f"  gpu_util_pct_mean={row['gpu_util_pct_mean']}")
    print(f"  temp_c_mean={row['temp_c_mean']}")
    print(f"  query_cadence_managed_count_max={row['query_cadence_managed_count_max']}")
    print(f"  query_cadence_observed_pulse_hz_mean={row['query_cadence_observed_pulse_hz_mean']}")
    print(f"  query_cadence_target_hz_mode={row['query_cadence_target_hz_mode']}")
    print(f"  query_cadence_states_seen={row['query_cadence_states_seen']}")
    print(f"  stress_generated_count={row['stress_generated_count']}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
