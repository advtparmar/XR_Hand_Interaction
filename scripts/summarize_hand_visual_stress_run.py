#!/usr/bin/env python3
"""Summarize dedicated hand-visual-policy stress runs without phase markers."""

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
    "early_frame_count_delta",
    "stale_frame_count_delta",
    "skipped_frames_delta",
    "max_repeated_frames_max",
    "hand_tracking_fps_mean",
    "hand_tracking_frames_dropped_delta",
    "hand_visual_apply_events",
    "hand_visual_heartbeat_events",
    "hand_visual_managed_visualizer_count_max",
    "hand_visual_managed_aux_renderer_count_max",
    "hand_visual_draw_mesh_enabled_count_mode",
    "hand_visual_aux_renderer_enabled_count_mode",
    "hand_visual_target_draw_meshes_mode",
    "hand_visual_target_show_auxiliary_mode",
    "hand_visual_modes_seen",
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
    apply_events = 0
    heartbeat_events = 0
    managed_visualizer_counts: List[float] = []
    managed_aux_renderer_counts: List[float] = []
    draw_mesh_enabled_counts: List[str] = []
    aux_renderer_enabled_counts: List[str] = []
    target_draw_meshes: List[str] = []
    target_show_auxiliary: List[str] = []
    modes_seen: List[str] = []

    if logcat_path.exists():
        log_lines = filter_current_run_unity_lines(logcat_path.read_text(errors="replace").splitlines())
        for raw_line in log_lines:
            if "GOV_ACTUATOR,event=hand_visual_policy_apply" in raw_line:
                apply_events += 1
                payload = parse_kv_payload(raw_line)
                if payload.get("target_draw_meshes"):
                    target_draw_meshes.append(payload["target_draw_meshes"])
                if payload.get("target_show_auxiliary"):
                    target_show_auxiliary.append(payload["target_show_auxiliary"])
                if payload.get("mode"):
                    modes_seen.append(payload["mode"])
            elif "GOV_ACTUATOR,event=hand_visual_policy_heartbeat" in raw_line:
                heartbeat_events += 1
                payload = parse_kv_payload(raw_line)
                managed_visualizer = parse_float(payload.get("managed_visualizer_count"))
                if managed_visualizer is not None:
                    managed_visualizer_counts.append(managed_visualizer)
                managed_aux = parse_float(payload.get("managed_auxiliary_renderer_count"))
                if managed_aux is not None:
                    managed_aux_renderer_counts.append(managed_aux)
                if payload.get("draw_mesh_enabled_count"):
                    draw_mesh_enabled_counts.append(payload["draw_mesh_enabled_count"])
                if payload.get("auxiliary_renderer_enabled_count"):
                    aux_renderer_enabled_counts.append(payload["auxiliary_renderer_enabled_count"])
                if payload.get("target_draw_meshes"):
                    target_draw_meshes.append(payload["target_draw_meshes"])
                if payload.get("target_show_auxiliary"):
                    target_show_auxiliary.append(payload["target_show_auxiliary"])
                if payload.get("mode"):
                    modes_seen.append(payload["mode"])

    draw_mesh_mode = Counter(draw_mesh_enabled_counts).most_common(1)
    aux_renderer_mode = Counter(aux_renderer_enabled_counts).most_common(1)
    target_draw_mode = Counter(target_draw_meshes).most_common(1)
    target_aux_mode = Counter(target_show_auxiliary).most_common(1)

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
        "early_frame_count_delta": fmt(delta_safe(metric_series(rows, "early_frame_count"))),
        "stale_frame_count_delta": fmt(delta_safe(metric_series(rows, "stale_frame_count"))),
        "skipped_frames_delta": fmt(delta_safe(metric_series(rows, "skipped_frames"))),
        "max_repeated_frames_max": fmt(max_safe(metric_series(rows, "max_repeated_frames"))),
        "hand_tracking_fps_mean": fmt(mean_safe(metric_series(rows, "hand_tracking_frames_per_second"))),
        "hand_tracking_frames_dropped_delta": fmt(delta_safe(metric_series(rows, "hand_tracking_frames_dropped"))),
        "hand_visual_apply_events": str(apply_events),
        "hand_visual_heartbeat_events": str(heartbeat_events),
        "hand_visual_managed_visualizer_count_max": fmt(max_safe(managed_visualizer_counts), digits=0),
        "hand_visual_managed_aux_renderer_count_max": fmt(max_safe(managed_aux_renderer_counts), digits=0),
        "hand_visual_draw_mesh_enabled_count_mode": draw_mesh_mode[0][0] if draw_mesh_mode else "",
        "hand_visual_aux_renderer_enabled_count_mode": aux_renderer_mode[0][0] if aux_renderer_mode else "",
        "hand_visual_target_draw_meshes_mode": target_draw_mode[0][0] if target_draw_mode else "",
        "hand_visual_target_show_auxiliary_mode": target_aux_mode[0][0] if target_aux_mode else "",
        "hand_visual_modes_seen": ";".join(sorted(set(modes_seen))),
    }


def write_summary(row: Dict[str, str]) -> Path:
    summary_dir = PROJECT_ROOT / "logs" / "summaries"
    summary_dir.mkdir(parents=True, exist_ok=True)
    summary_path = summary_dir / f"{row['run_id']}.hand_visual_stress_summary.csv"
    with summary_path.open("w", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=SUMMARY_COLUMNS)
        writer.writeheader()
        writer.writerow(row)
    return summary_path


def print_summary(row: Dict[str, str], summary_path: Path) -> None:
    print("[hand_visual_stress_summary]")
    print(f"summary_csv: {summary_path}")
    for key in SUMMARY_COLUMNS:
        print(f"{key}: {row.get(key, '')}")


def main(argv: Sequence[str]) -> int:
    if len(argv) != 2:
        print("Usage: summarize_hand_visual_stress_run.py <run_id>", file=sys.stderr)
        return 1

    run_id = argv[1]
    row = summarize_run(run_id)
    summary_path = write_summary(row)
    print_summary(row, summary_path)
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
