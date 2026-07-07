#!/usr/bin/env python3
"""Segment OVR metrics CSV by Unity TRIAL_MARKER phase windows.

By default, transition buffers (phase_buffer_start/end) are excluded.
"""

from __future__ import annotations

import argparse
import csv
import re
import sys
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple


TRIAL_MARKER_TOKEN = "TRIAL_MARKER,"
TRIAL_HAND_METRIC_TOKEN = "TRIAL_HAND_METRIC,"
TRIAL_HAND_FEATURE_TOKEN = "TRIAL_HAND_FEATURE,"
FILENAME_TIME_RE = re.compile(r"(\d{8}_\d{6})")


@dataclass(frozen=True)
class Marker:
    event: str
    phase: str
    phase_index: int
    utc_ms: int
    instruction: str


@dataclass(frozen=True)
class Window:
    interval_type: str  # "phase" | "buffer"
    phase: str
    phase_index: int
    start_ms: int
    end_ms: int
    instruction: str

    @property
    def duration_ms(self) -> int:
        return max(0, self.end_ms - self.start_ms)


@dataclass(frozen=True)
class HandMetricSample:
    utc_ms: int
    protocol: str
    participant: str
    condition: str
    interval_type: str
    phase: str
    phase_index: int
    window_ms: int
    frame_count: int
    left_getstate_success_frames: int
    right_getstate_success_frames: int
    left_tracked_frames: int
    right_tracked_frames: int
    both_tracked_frames: int
    left_sample_updates: int
    right_sample_updates: int
    left_sample_hz: float
    right_sample_hz: float
    left_speed_mps: float
    right_speed_mps: float
    left_nearest_target_distance_m: float
    right_nearest_target_distance_m: float
    left_approach_rate_mps: float
    right_approach_rate_mps: float
    left_hand_gaze_alignment: float
    right_hand_gaze_alignment: float
    left_target_gaze_alignment: float
    right_target_gaze_alignment: float
    left_interaction_evidence: float
    right_interaction_evidence: float
    left_target_stability_seconds: float
    right_target_stability_seconds: float
    left_intent_proxy: float
    right_intent_proxy: float
    max_intent_proxy: float
    governor_state: str
    instant_max_speed_mps: float
    instant_max_intent_proxy: float


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description=(
            "Extract phase-segmented OVR metrics for a run_id using Unity TRIAL_MARKER logs. "
            "Transition buffers are excluded unless --include-buffers is set."
        )
    )
    parser.add_argument("run_id", help="Run ID used in scripts/run_trial.sh")
    parser.add_argument(
        "--metrics-csv",
        type=Path,
        default=None,
        help="Path to OVR metrics CSV. If omitted, auto-select from logs/ovr_metrics/<run_id>/...",
    )
    parser.add_argument(
        "--logcat",
        type=Path,
        default=None,
        help="Path to logcat file. Default: logs/logcat/<run_id>.log",
    )
    parser.add_argument(
        "--timing-csv",
        type=Path,
        default=None,
        help="Path to wrapper timing CSV. Default: logs/runs/<run_id>.trial_timing.csv",
    )
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=None,
        help="Output directory. Default: logs/segments/<run_id>",
    )
    parser.add_argument(
        "--include-buffers",
        action="store_true",
        help="Include 5s transition buffer windows in segmented outputs.",
    )
    parser.add_argument(
        "--pad-phase0-prestart",
        action="store_true",
        help=(
            "If phase 0 has fewer samples than --pad-phase0-target-count, "
            "append the nearest pre-phase sample and label it as phase 0."
        ),
    )
    parser.add_argument(
        "--pad-phase0-target-count",
        type=int,
        default=30,
        help="Target minimum sample count for phase 0 when --pad-phase0-prestart is enabled (default: 30).",
    )
    return parser.parse_args()


def parse_timing_window_ms(timing_csv: Path) -> Tuple[int, int]:
    if not timing_csv.exists():
        raise FileNotFoundError(f"Timing CSV not found: {timing_csv}")

    by_event: Dict[str, int] = {}
    with timing_csv.open("r", encoding="utf-8", newline="") as f:
        reader = csv.DictReader(f)
        for row in reader:
            event = (row.get("event") or "").strip()
            epoch_ms_raw = (row.get("epoch_ms") or "").strip()
            if not event or not epoch_ms_raw:
                continue
            try:
                by_event[event] = int(epoch_ms_raw)
            except ValueError:
                continue

    start_ms = by_event.get("trial_sleep_start") or by_event.get("wrapper_start")
    end_ms = by_event.get("trial_sleep_end") or by_event.get("wrapper_end")
    if start_ms is None or end_ms is None:
        raise ValueError(
            "Could not determine trial window from timing CSV. "
            "Expected trial_sleep_start/trial_sleep_end or wrapper_start/wrapper_end."
        )
    if end_ms <= start_ms:
        raise ValueError(f"Invalid timing window: start={start_ms}, end={end_ms}")
    return start_ms, end_ms


def parse_runinfo_window_ms(runinfo_path: Path) -> Tuple[int, int]:
    if not runinfo_path.exists():
        raise FileNotFoundError(f"Runinfo file not found: {runinfo_path}")

    values: Dict[str, str] = {}
    with runinfo_path.open("r", encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line or "=" not in line:
                continue
            key, value = line.split("=", 1)
            values[key.strip()] = value.strip()

    start_utc = values.get("start_utc")
    end_utc = values.get("end_utc")
    if not start_utc or not end_utc:
        raise ValueError(f"runinfo missing start_utc/end_utc: {runinfo_path}")

    start_ms = int(datetime.fromisoformat(start_utc.replace("Z", "+00:00")).timestamp() * 1000)
    end_ms = int(datetime.fromisoformat(end_utc.replace("Z", "+00:00")).timestamp() * 1000)
    if end_ms <= start_ms:
        raise ValueError(f"Invalid runinfo window: start={start_ms}, end={end_ms}")
    return start_ms, end_ms


def parse_marker_payload(payload: str) -> Dict[str, str]:
    parsed: Dict[str, str] = {}
    for token in payload.split(","):
        if "=" not in token:
            continue
        key, value = token.split("=", 1)
        parsed[key.strip()] = value.strip()
    return parsed


def parse_int(value: Optional[str], default: int = 0) -> int:
    if value is None:
        return default
    try:
        return int(value)
    except ValueError:
        try:
            return int(float(value))
        except ValueError:
            return default


def parse_float(value: Optional[str], default: float = 0.0) -> float:
    if value is None:
        return default
    try:
        return float(value)
    except ValueError:
        return default


def parse_markers(logcat_path: Path) -> List[Marker]:
    if not logcat_path.exists():
        raise FileNotFoundError(f"Logcat file not found: {logcat_path}")

    markers: List[Marker] = []
    with logcat_path.open("r", encoding="utf-8", errors="replace") as f:
        for line in f:
            idx = line.find(TRIAL_MARKER_TOKEN)
            if idx < 0:
                continue
            payload = line[idx + len(TRIAL_MARKER_TOKEN) :].strip()
            kv = parse_marker_payload(payload)
            event = kv.get("event", "")
            if not event:
                continue
            try:
                utc_ms = int(kv.get("utc_ms", ""))
            except ValueError:
                continue
            try:
                phase_index = int(kv.get("phase_index", "-1"))
            except ValueError:
                phase_index = -1
            markers.append(
                Marker(
                    event=event,
                    phase=kv.get("phase", "none"),
                    phase_index=phase_index,
                    utc_ms=utc_ms,
                    instruction=kv.get("instruction", "none"),
                )
            )

    markers.sort(key=lambda m: m.utc_ms)
    if not markers:
        raise ValueError(f"No TRIAL_MARKER entries found in {logcat_path}")
    return markers


def parse_hand_metric_samples(logcat_path: Path) -> List[HandMetricSample]:
    if not logcat_path.exists():
        raise FileNotFoundError(f"Logcat file not found: {logcat_path}")

    metric_rows: List[Dict[str, str]] = []
    feature_rows: Dict[Tuple[int, str, str, int], Dict[str, str]] = {}
    with logcat_path.open("r", encoding="utf-8", errors="replace") as f:
        for line in f:
            idx = line.find(TRIAL_HAND_METRIC_TOKEN)
            if idx >= 0:
                payload = line[idx + len(TRIAL_HAND_METRIC_TOKEN) :].strip()
                kv = parse_marker_payload(payload)

                if kv.get("event") in ("sample", ""):
                    metric_rows.append(kv)
                continue

            idx = line.find(TRIAL_HAND_FEATURE_TOKEN)
            if idx < 0:
                continue

            payload = line[idx + len(TRIAL_HAND_FEATURE_TOKEN) :].strip()
            kv = parse_marker_payload(payload)
            if kv.get("event") not in ("sample", ""):
                continue
            utc_ms = parse_int(kv.get("utc_ms"), default=-1)
            if utc_ms < 0:
                continue

            key = (
                utc_ms,
                kv.get("interval", "none"),
                kv.get("phase", "none"),
                parse_int(kv.get("phase_index"), default=-1),
            )
            feature_rows[key] = kv

    samples: List[HandMetricSample] = []
    for kv in metric_rows:
        utc_ms = parse_int(kv.get("utc_ms"), default=-1)
        if utc_ms < 0:
            continue

        key = (
            utc_ms,
            kv.get("interval", "none"),
            kv.get("phase", "none"),
            parse_int(kv.get("phase_index"), default=-1),
        )
        merged = dict(kv)
        merged.update(feature_rows.get(key, {}))

        samples.append(
                HandMetricSample(
                    utc_ms=utc_ms,
                    protocol=merged.get("protocol", "none"),
                    participant=merged.get("participant", "none"),
                    condition=merged.get("condition", "none"),
                    interval_type=merged.get("interval", "none"),
                    phase=merged.get("phase", "none"),
                    phase_index=parse_int(merged.get("phase_index"), default=-1),
                    window_ms=parse_int(merged.get("window_ms"), default=0),
                    frame_count=parse_int(merged.get("frame_count"), default=0),
                    left_getstate_success_frames=parse_int(merged.get("left_getstate_success_frames"), default=0),
                    right_getstate_success_frames=parse_int(merged.get("right_getstate_success_frames"), default=0),
                    left_tracked_frames=parse_int(merged.get("left_tracked_frames"), default=0),
                    right_tracked_frames=parse_int(merged.get("right_tracked_frames"), default=0),
                    both_tracked_frames=parse_int(merged.get("both_tracked_frames"), default=0),
                    left_sample_updates=parse_int(merged.get("left_sample_updates"), default=0),
                    right_sample_updates=parse_int(merged.get("right_sample_updates"), default=0),
                    left_sample_hz=parse_float(merged.get("left_sample_hz"), default=0.0),
                    right_sample_hz=parse_float(merged.get("right_sample_hz"), default=0.0),
                    left_speed_mps=parse_float(merged.get("left_speed_mps"), default=0.0),
                    right_speed_mps=parse_float(merged.get("right_speed_mps"), default=0.0),
                    left_nearest_target_distance_m=parse_float(merged.get("left_nearest_target_distance_m"), default=0.0),
                    right_nearest_target_distance_m=parse_float(merged.get("right_nearest_target_distance_m"), default=0.0),
                    left_approach_rate_mps=parse_float(merged.get("left_approach_rate_mps"), default=0.0),
                    right_approach_rate_mps=parse_float(merged.get("right_approach_rate_mps"), default=0.0),
                    left_hand_gaze_alignment=parse_float(merged.get("left_hand_gaze_alignment"), default=0.0),
                    right_hand_gaze_alignment=parse_float(merged.get("right_hand_gaze_alignment"), default=0.0),
                    left_target_gaze_alignment=parse_float(merged.get("left_target_gaze_alignment"), default=0.0),
                    right_target_gaze_alignment=parse_float(merged.get("right_target_gaze_alignment"), default=0.0),
                    left_interaction_evidence=parse_float(merged.get("left_interaction_evidence"), default=0.0),
                    right_interaction_evidence=parse_float(merged.get("right_interaction_evidence"), default=0.0),
                    left_target_stability_seconds=parse_float(merged.get("left_target_stability_seconds"), default=0.0),
                    right_target_stability_seconds=parse_float(merged.get("right_target_stability_seconds"), default=0.0),
                    left_intent_proxy=parse_float(merged.get("left_intent_proxy"), default=0.0),
                    right_intent_proxy=parse_float(merged.get("right_intent_proxy"), default=0.0),
                    max_intent_proxy=parse_float(merged.get("max_intent_proxy"), default=0.0),
                    governor_state=merged.get("governor_state", "none"),
                    instant_max_speed_mps=parse_float(merged.get("instant_max_speed_mps"), default=0.0),
                    instant_max_intent_proxy=parse_float(merged.get("instant_max_intent_proxy"), default=0.0),
                )
            )

    samples.sort(key=lambda s: s.utc_ms)
    return samples


def build_windows(markers: Sequence[Marker]) -> List[Window]:
    windows: List[Window] = []

    phase_open: Dict[int, Marker] = {}
    buffer_open: Optional[Marker] = None

    for marker in markers:
        if marker.event == "phase_start":
            phase_open[marker.phase_index] = marker
            continue
        if marker.event == "phase_end":
            start = phase_open.pop(marker.phase_index, None)
            if start is None:
                continue
            if marker.utc_ms <= start.utc_ms:
                continue
            windows.append(
                Window(
                    interval_type="phase",
                    phase=start.phase,
                    phase_index=start.phase_index,
                    start_ms=start.utc_ms,
                    end_ms=marker.utc_ms,
                    instruction=start.instruction,
                )
            )
            continue

        if marker.event == "phase_buffer_start":
            buffer_open = marker
            continue
        if marker.event == "phase_buffer_end" and buffer_open is not None:
            if marker.utc_ms > buffer_open.utc_ms:
                windows.append(
                    Window(
                        interval_type="buffer",
                        phase=buffer_open.phase,
                        phase_index=buffer_open.phase_index,
                        start_ms=buffer_open.utc_ms,
                        end_ms=marker.utc_ms,
                        instruction=buffer_open.instruction,
                    )
                )
            buffer_open = None

    windows.sort(key=lambda w: (w.start_ms, w.end_ms, w.interval_type))
    if not windows:
        raise ValueError("No phase windows could be built from TRIAL_MARKER events.")
    return windows


def derive_trial_window_ms_from_markers(markers: Sequence[Marker]) -> Optional[Tuple[int, int]]:
    trial_starts = [m.utc_ms for m in markers if m.event == "trial_start"]
    trial_ends = [m.utc_ms for m in markers if m.event == "trial_end"]
    if trial_starts and trial_ends:
        start_ms = min(trial_starts)
        end_ms = max(trial_ends)
        if end_ms > start_ms:
            return start_ms, end_ms

    phase_starts = [m.utc_ms for m in markers if m.event == "phase_start"]
    phase_ends = [m.utc_ms for m in markers if m.event == "phase_end"]
    if phase_starts and phase_ends:
        start_ms = min(phase_starts)
        end_ms = max(phase_ends)
        if end_ms > start_ms:
            return start_ms, end_ms

    return None


def infer_metrics_start_epoch_ms(metrics_csv: Path) -> int:
    match = FILENAME_TIME_RE.search(metrics_csv.name)
    if not match:
        raise ValueError(
            f"Could not infer timestamp from metrics filename: {metrics_csv.name} "
            "(expected ...-YYYYMMDD_HHMMSS.csv)"
        )
    dt_local = datetime.strptime(match.group(1), "%Y%m%d_%H%M%S").replace(
        tzinfo=datetime.now().astimezone().tzinfo
    )
    return int(dt_local.timestamp() * 1000)


def read_metrics_bounds_ms(metrics_csv: Path, start_epoch_ms: int) -> Tuple[int, int]:
    min_ts: Optional[int] = None
    max_ts: Optional[int] = None
    with metrics_csv.open("r", encoding="utf-8-sig", newline="") as f:
        reader = csv.DictReader(f)
        if "Time Stamp" not in (reader.fieldnames or []):
            raise ValueError(f"'Time Stamp' column missing in metrics CSV: {metrics_csv}")
        for row in reader:
            raw = (row.get("Time Stamp") or "").strip()
            if not raw:
                continue
            try:
                ts = int(float(raw))
            except ValueError:
                continue
            min_ts = ts if min_ts is None else min(min_ts, ts)
            max_ts = ts if max_ts is None else max(max_ts, ts)

    if min_ts is None or max_ts is None:
        raise ValueError(f"No valid rows found in metrics CSV: {metrics_csv}")
    return start_epoch_ms + min_ts, start_epoch_ms + max_ts


def overlap_ms(a_start: int, a_end: int, b_start: int, b_end: int) -> int:
    return max(0, min(a_end, b_end) - max(a_start, b_start))


def auto_select_metrics_csv(run_id: str, root_dir: Path, trial_start: int, trial_end: int) -> Path:
    metrics_dir = root_dir / "logs" / "ovr_metrics" / run_id / "raw_device_pull" / "CapturedMetrics"
    if not metrics_dir.exists():
        raise FileNotFoundError(f"Metrics directory not found: {metrics_dir}")

    candidates = sorted(metrics_dir.glob("*.csv"))
    if not candidates:
        raise FileNotFoundError(f"No metrics CSV found in {metrics_dir}")

    best_path: Optional[Path] = None
    best_overlap = -1
    best_start = -1

    for candidate in candidates:
        try:
            base_ms = infer_metrics_start_epoch_ms(candidate)
            c_start, c_end = read_metrics_bounds_ms(candidate, base_ms)
        except Exception:
            continue
        ov = overlap_ms(c_start, c_end, trial_start, trial_end)
        if ov > best_overlap or (ov == best_overlap and c_start > best_start):
            best_overlap = ov
            best_start = c_start
            best_path = candidate

    if best_path is None:
        raise ValueError("Could not select a valid metrics CSV candidate.")
    return best_path


def windows_by_type(windows: Sequence[Window], include_buffers: bool) -> List[Window]:
    if include_buffers:
        return list(windows)
    return [w for w in windows if w.interval_type == "phase"]


def find_window_for_ts(ts_ms: int, ordered_windows: Sequence[Window], cursor: int) -> Tuple[Optional[int], int]:
    if not ordered_windows:
        return None, cursor

    i = max(0, min(cursor, len(ordered_windows) - 1))
    while i < len(ordered_windows) and ts_ms > ordered_windows[i].end_ms:
        i += 1
    if i >= len(ordered_windows):
        return None, len(ordered_windows) - 1

    current = ordered_windows[i]
    if current.start_ms <= ts_ms <= current.end_ms:
        return i, i
    return None, i


def sanitize_name(value: str) -> str:
    sanitized = re.sub(r"[^A-Za-z0-9._-]+", "_", value.strip())
    return sanitized.strip("_") or "phase"


def to_utc_iso(epoch_ms: int) -> str:
    return datetime.fromtimestamp(epoch_ms / 1000.0, tz=timezone.utc).isoformat().replace("+00:00", "Z")


def write_windows_csv(path: Path, windows: Sequence[Window]) -> None:
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(
            [
                "interval_type",
                "phase_index",
                "phase_name",
                "start_utc_iso",
                "start_epoch_ms",
                "end_utc_iso",
                "end_epoch_ms",
                "duration_ms",
                "instruction",
            ]
        )
        for w in windows:
            writer.writerow(
                [
                    w.interval_type,
                    w.phase_index,
                    w.phase,
                    to_utc_iso(w.start_ms),
                    w.start_ms,
                    to_utc_iso(w.end_ms),
                    w.end_ms,
                    w.duration_ms,
                    w.instruction,
                ]
            )


def write_hand_telemetry_csv(path: Path, samples: Sequence[HandMetricSample]) -> None:
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(
            [
                "utc_iso",
                "utc_ms",
                "protocol",
                "participant",
                "condition",
                "interval_type",
                "phase_index",
                "phase_name",
                "window_ms",
                "frame_count",
                "left_getstate_success_frames",
                "right_getstate_success_frames",
                "left_tracked_frames",
                "right_tracked_frames",
                "both_tracked_frames",
                "left_sample_updates",
                "right_sample_updates",
                "left_sample_hz",
                "right_sample_hz",
                "left_speed_mps",
                "right_speed_mps",
                "left_nearest_target_distance_m",
                "right_nearest_target_distance_m",
                "left_approach_rate_mps",
                "right_approach_rate_mps",
                "left_hand_gaze_alignment",
                "right_hand_gaze_alignment",
                "left_target_gaze_alignment",
                "right_target_gaze_alignment",
                "left_interaction_evidence",
                "right_interaction_evidence",
                "left_target_stability_seconds",
                "right_target_stability_seconds",
                "left_intent_proxy",
                "right_intent_proxy",
                "max_intent_proxy",
                "governor_state",
                "instant_max_speed_mps",
                "instant_max_intent_proxy",
            ]
        )
        for s in samples:
            writer.writerow(
                [
                    to_utc_iso(s.utc_ms),
                    s.utc_ms,
                    s.protocol,
                    s.participant,
                    s.condition,
                    s.interval_type,
                    s.phase_index,
                    s.phase,
                    s.window_ms,
                    s.frame_count,
                    s.left_getstate_success_frames,
                    s.right_getstate_success_frames,
                    s.left_tracked_frames,
                    s.right_tracked_frames,
                    s.both_tracked_frames,
                    s.left_sample_updates,
                    s.right_sample_updates,
                    f"{s.left_sample_hz:.3f}",
                    f"{s.right_sample_hz:.3f}",
                    f"{s.left_speed_mps:.4f}",
                    f"{s.right_speed_mps:.4f}",
                    f"{s.left_nearest_target_distance_m:.4f}",
                    f"{s.right_nearest_target_distance_m:.4f}",
                    f"{s.left_approach_rate_mps:.4f}",
                    f"{s.right_approach_rate_mps:.4f}",
                    f"{s.left_hand_gaze_alignment:.4f}",
                    f"{s.right_hand_gaze_alignment:.4f}",
                    f"{s.left_target_gaze_alignment:.4f}",
                    f"{s.right_target_gaze_alignment:.4f}",
                    f"{s.left_interaction_evidence:.4f}",
                    f"{s.right_interaction_evidence:.4f}",
                    f"{s.left_target_stability_seconds:.4f}",
                    f"{s.right_target_stability_seconds:.4f}",
                    f"{s.left_intent_proxy:.4f}",
                    f"{s.right_intent_proxy:.4f}",
                    f"{s.max_intent_proxy:.4f}",
                    s.governor_state,
                    f"{s.instant_max_speed_mps:.4f}",
                    f"{s.instant_max_intent_proxy:.4f}",
                ]
            )


def summarize_hand_telemetry(
    samples: Sequence[HandMetricSample], include_buffers: bool
) -> List[Dict[str, str]]:
    grouped: Dict[Tuple[str, int, str], Dict[str, float]] = {}

    for s in samples:
        if s.interval_type == "phase":
            pass
        elif include_buffers and s.interval_type == "buffer":
            pass
        else:
            continue

        key = (s.interval_type, s.phase_index, s.phase)
        agg = grouped.setdefault(
            key,
            {
                "sample_count": 0.0,
                "total_window_ms": 0.0,
                "total_frames": 0.0,
                "left_getstate_success_frames": 0.0,
                "right_getstate_success_frames": 0.0,
                "left_tracked_frames": 0.0,
                "right_tracked_frames": 0.0,
                "both_tracked_frames": 0.0,
                "left_sample_updates": 0.0,
                "right_sample_updates": 0.0,
                "sum_left_sample_hz": 0.0,
                "sum_right_sample_hz": 0.0,
                "sum_left_speed_mps": 0.0,
                "sum_right_speed_mps": 0.0,
                "sum_left_nearest_target_distance_m": 0.0,
                "sum_right_nearest_target_distance_m": 0.0,
                "sum_left_approach_rate_mps": 0.0,
                "sum_right_approach_rate_mps": 0.0,
                "sum_left_hand_gaze_alignment": 0.0,
                "sum_right_hand_gaze_alignment": 0.0,
                "sum_left_target_gaze_alignment": 0.0,
                "sum_right_target_gaze_alignment": 0.0,
                "sum_left_interaction_evidence": 0.0,
                "sum_right_interaction_evidence": 0.0,
                "sum_left_target_stability_seconds": 0.0,
                "sum_right_target_stability_seconds": 0.0,
                "sum_left_intent_proxy": 0.0,
                "sum_right_intent_proxy": 0.0,
                "sum_max_intent_proxy": 0.0,
                "sum_instant_max_speed_mps": 0.0,
                "sum_instant_max_intent_proxy": 0.0,
            },
        )
        agg["sample_count"] += 1.0
        agg["total_window_ms"] += max(0, s.window_ms)
        agg["total_frames"] += max(0, s.frame_count)
        agg["left_getstate_success_frames"] += max(0, s.left_getstate_success_frames)
        agg["right_getstate_success_frames"] += max(0, s.right_getstate_success_frames)
        agg["left_tracked_frames"] += max(0, s.left_tracked_frames)
        agg["right_tracked_frames"] += max(0, s.right_tracked_frames)
        agg["both_tracked_frames"] += max(0, s.both_tracked_frames)
        agg["left_sample_updates"] += max(0, s.left_sample_updates)
        agg["right_sample_updates"] += max(0, s.right_sample_updates)
        agg["sum_left_sample_hz"] += s.left_sample_hz
        agg["sum_right_sample_hz"] += s.right_sample_hz
        agg["sum_left_speed_mps"] += s.left_speed_mps
        agg["sum_right_speed_mps"] += s.right_speed_mps
        agg["sum_left_nearest_target_distance_m"] += s.left_nearest_target_distance_m
        agg["sum_right_nearest_target_distance_m"] += s.right_nearest_target_distance_m
        agg["sum_left_approach_rate_mps"] += s.left_approach_rate_mps
        agg["sum_right_approach_rate_mps"] += s.right_approach_rate_mps
        agg["sum_left_hand_gaze_alignment"] += s.left_hand_gaze_alignment
        agg["sum_right_hand_gaze_alignment"] += s.right_hand_gaze_alignment
        agg["sum_left_target_gaze_alignment"] += s.left_target_gaze_alignment
        agg["sum_right_target_gaze_alignment"] += s.right_target_gaze_alignment
        agg["sum_left_interaction_evidence"] += s.left_interaction_evidence
        agg["sum_right_interaction_evidence"] += s.right_interaction_evidence
        agg["sum_left_target_stability_seconds"] += s.left_target_stability_seconds
        agg["sum_right_target_stability_seconds"] += s.right_target_stability_seconds
        agg["sum_left_intent_proxy"] += s.left_intent_proxy
        agg["sum_right_intent_proxy"] += s.right_intent_proxy
        agg["sum_max_intent_proxy"] += s.max_intent_proxy
        agg["sum_instant_max_speed_mps"] += s.instant_max_speed_mps
        agg["sum_instant_max_intent_proxy"] += s.instant_max_intent_proxy

    rows: List[Dict[str, str]] = []
    for (interval_type, phase_index, phase_name), agg in sorted(grouped.items(), key=lambda kv: kv[0][1]):
        total_window_ms = agg["total_window_ms"]
        total_frames = agg["total_frames"]
        window_sec = total_window_ms / 1000.0 if total_window_ms > 0 else 0.0

        left_effective_hz = (agg["left_sample_updates"] / window_sec) if window_sec > 0 else 0.0
        right_effective_hz = (agg["right_sample_updates"] / window_sec) if window_sec > 0 else 0.0

        left_tracked_ratio = (agg["left_tracked_frames"] / total_frames) if total_frames > 0 else 0.0
        right_tracked_ratio = (agg["right_tracked_frames"] / total_frames) if total_frames > 0 else 0.0
        both_tracked_ratio = (agg["both_tracked_frames"] / total_frames) if total_frames > 0 else 0.0
        left_getstate_ratio = (agg["left_getstate_success_frames"] / total_frames) if total_frames > 0 else 0.0
        right_getstate_ratio = (agg["right_getstate_success_frames"] / total_frames) if total_frames > 0 else 0.0

        sample_count = int(agg["sample_count"])
        mean_left_sample_hz = (agg["sum_left_sample_hz"] / sample_count) if sample_count > 0 else 0.0
        mean_right_sample_hz = (agg["sum_right_sample_hz"] / sample_count) if sample_count > 0 else 0.0
        mean_left_speed_mps = (agg["sum_left_speed_mps"] / sample_count) if sample_count > 0 else 0.0
        mean_right_speed_mps = (agg["sum_right_speed_mps"] / sample_count) if sample_count > 0 else 0.0
        mean_left_nearest_target_distance_m = (
            agg["sum_left_nearest_target_distance_m"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_right_nearest_target_distance_m = (
            agg["sum_right_nearest_target_distance_m"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_left_approach_rate_mps = (agg["sum_left_approach_rate_mps"] / sample_count) if sample_count > 0 else 0.0
        mean_right_approach_rate_mps = (agg["sum_right_approach_rate_mps"] / sample_count) if sample_count > 0 else 0.0
        mean_left_hand_gaze_alignment = (
            agg["sum_left_hand_gaze_alignment"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_right_hand_gaze_alignment = (
            agg["sum_right_hand_gaze_alignment"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_left_target_gaze_alignment = (
            agg["sum_left_target_gaze_alignment"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_right_target_gaze_alignment = (
            agg["sum_right_target_gaze_alignment"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_left_interaction_evidence = (
            agg["sum_left_interaction_evidence"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_right_interaction_evidence = (
            agg["sum_right_interaction_evidence"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_left_target_stability_seconds = (
            agg["sum_left_target_stability_seconds"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_right_target_stability_seconds = (
            agg["sum_right_target_stability_seconds"] / sample_count
        ) if sample_count > 0 else 0.0
        mean_left_intent_proxy = (agg["sum_left_intent_proxy"] / sample_count) if sample_count > 0 else 0.0
        mean_right_intent_proxy = (agg["sum_right_intent_proxy"] / sample_count) if sample_count > 0 else 0.0
        mean_max_intent_proxy = (agg["sum_max_intent_proxy"] / sample_count) if sample_count > 0 else 0.0
        mean_instant_max_speed_mps = (agg["sum_instant_max_speed_mps"] / sample_count) if sample_count > 0 else 0.0
        mean_instant_max_intent_proxy = (agg["sum_instant_max_intent_proxy"] / sample_count) if sample_count > 0 else 0.0

        rows.append(
            {
                "interval_type": interval_type,
                "phase_index": str(phase_index),
                "phase_name": phase_name,
                "sample_count": str(sample_count),
                "total_window_ms": str(int(total_window_ms)),
                "total_frames": str(int(total_frames)),
                "left_sample_updates_total": str(int(agg["left_sample_updates"])),
                "right_sample_updates_total": str(int(agg["right_sample_updates"])),
                "left_effective_sample_hz": f"{left_effective_hz:.3f}",
                "right_effective_sample_hz": f"{right_effective_hz:.3f}",
                "left_tracked_ratio": f"{left_tracked_ratio:.4f}",
                "right_tracked_ratio": f"{right_tracked_ratio:.4f}",
                "both_tracked_ratio": f"{both_tracked_ratio:.4f}",
                "left_getstate_success_ratio": f"{left_getstate_ratio:.4f}",
                "right_getstate_success_ratio": f"{right_getstate_ratio:.4f}",
                "left_sample_hz_mean": f"{mean_left_sample_hz:.3f}",
                "right_sample_hz_mean": f"{mean_right_sample_hz:.3f}",
                "left_speed_mps_mean": f"{mean_left_speed_mps:.4f}",
                "right_speed_mps_mean": f"{mean_right_speed_mps:.4f}",
                "left_nearest_target_distance_m_mean": f"{mean_left_nearest_target_distance_m:.4f}",
                "right_nearest_target_distance_m_mean": f"{mean_right_nearest_target_distance_m:.4f}",
                "left_approach_rate_mps_mean": f"{mean_left_approach_rate_mps:.4f}",
                "right_approach_rate_mps_mean": f"{mean_right_approach_rate_mps:.4f}",
                "left_hand_gaze_alignment_mean": f"{mean_left_hand_gaze_alignment:.4f}",
                "right_hand_gaze_alignment_mean": f"{mean_right_hand_gaze_alignment:.4f}",
                "left_target_gaze_alignment_mean": f"{mean_left_target_gaze_alignment:.4f}",
                "right_target_gaze_alignment_mean": f"{mean_right_target_gaze_alignment:.4f}",
                "left_interaction_evidence_mean": f"{mean_left_interaction_evidence:.4f}",
                "right_interaction_evidence_mean": f"{mean_right_interaction_evidence:.4f}",
                "left_target_stability_seconds_mean": f"{mean_left_target_stability_seconds:.4f}",
                "right_target_stability_seconds_mean": f"{mean_right_target_stability_seconds:.4f}",
                "left_intent_proxy_mean": f"{mean_left_intent_proxy:.4f}",
                "right_intent_proxy_mean": f"{mean_right_intent_proxy:.4f}",
                "max_intent_proxy_mean": f"{mean_max_intent_proxy:.4f}",
                "instant_max_speed_mps_mean": f"{mean_instant_max_speed_mps:.4f}",
                "instant_max_intent_proxy_mean": f"{mean_instant_max_intent_proxy:.4f}",
            }
        )

    return rows


def write_hand_telemetry_summary_csv(path: Path, rows: Sequence[Dict[str, str]]) -> None:
    fieldnames = [
        "interval_type",
        "phase_index",
        "phase_name",
        "sample_count",
        "total_window_ms",
        "total_frames",
        "left_sample_updates_total",
        "right_sample_updates_total",
        "left_effective_sample_hz",
        "right_effective_sample_hz",
        "left_tracked_ratio",
        "right_tracked_ratio",
        "both_tracked_ratio",
        "left_getstate_success_ratio",
        "right_getstate_success_ratio",
        "left_sample_hz_mean",
        "right_sample_hz_mean",
        "left_speed_mps_mean",
        "right_speed_mps_mean",
        "left_nearest_target_distance_m_mean",
        "right_nearest_target_distance_m_mean",
        "left_approach_rate_mps_mean",
        "right_approach_rate_mps_mean",
        "left_hand_gaze_alignment_mean",
        "right_hand_gaze_alignment_mean",
        "left_target_gaze_alignment_mean",
        "right_target_gaze_alignment_mean",
        "left_interaction_evidence_mean",
        "right_interaction_evidence_mean",
        "left_target_stability_seconds_mean",
        "right_target_stability_seconds_mean",
        "left_intent_proxy_mean",
        "right_intent_proxy_mean",
        "max_intent_proxy_mean",
        "instant_max_speed_mps_mean",
        "instant_max_intent_proxy_mean",
    ]
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        for row in rows:
            writer.writerow(row)


def segment_metrics(
    run_id: str,
    metrics_csv: Path,
    metrics_start_epoch_ms: int,
    selected_windows: Sequence[Window],
    output_dir: Path,
    pad_phase0_prestart: bool,
    pad_phase0_target_count: int,
) -> Tuple[Path, Dict[Tuple[str, int], Path], int, bool]:
    output_dir.mkdir(parents=True, exist_ok=True)
    combined_path = output_dir / f"{run_id}.metrics_segmented.csv"

    per_phase_paths: Dict[Tuple[str, int], Path] = {}
    included_rows = 0
    padded_phase0 = False

    phase_windows = [w for w in selected_windows if w.interval_type == "phase"]
    phase0_window: Optional[Window] = None
    if phase_windows:
        phase0_window = min(phase_windows, key=lambda w: (w.start_ms, w.phase_index))

    with metrics_csv.open("r", encoding="utf-8-sig", newline="") as src:
        reader = csv.DictReader(src)
        if "Time Stamp" not in (reader.fieldnames or []):
            raise ValueError(f"'Time Stamp' column missing in metrics CSV: {metrics_csv}")

        base_fields = list(reader.fieldnames or [])
        extra_fields = ["run_id", "absolute_epoch_ms", "absolute_utc_iso", "interval_type", "phase_index", "phase_name"]
        segmented_rows: List[Dict[str, str]] = []
        window_cursor = 0
        phase0_prestart_candidate: Optional[Tuple[int, Dict[str, str]]] = None

        for row in reader:
            raw_ts = (row.get("Time Stamp") or "").strip()
            if not raw_ts:
                continue
            try:
                rel_ms = int(float(raw_ts))
            except ValueError:
                continue
            abs_ms = metrics_start_epoch_ms + rel_ms

            if phase0_window is not None and abs_ms < phase0_window.start_ms:
                phase0_prestart_candidate = (abs_ms, dict(row))

            window_idx, window_cursor = find_window_for_ts(abs_ms, selected_windows, window_cursor)
            if window_idx is None:
                continue
            w = selected_windows[window_idx]

            out_row = dict(row)
            out_row.update(
                {
                    "run_id": run_id,
                    "absolute_epoch_ms": str(abs_ms),
                    "absolute_utc_iso": to_utc_iso(abs_ms),
                    "interval_type": w.interval_type,
                    "phase_index": str(w.phase_index),
                    "phase_name": w.phase,
                }
            )
            segmented_rows.append(out_row)

    # Optional phase-0 padding: add one nearest pre-phase sample to reach target count.
    if pad_phase0_prestart and phase0_window is not None and phase0_prestart_candidate is not None:
        phase0_count = sum(
            1
            for row in segmented_rows
            if row.get("interval_type") == "phase" and row.get("phase_index") == str(phase0_window.phase_index)
        )
        if phase0_count < max(1, pad_phase0_target_count):
            pad_abs_ms, pad_source_row = phase0_prestart_candidate
            duplicate = any(
                row.get("interval_type") == "phase"
                and row.get("phase_index") == str(phase0_window.phase_index)
                and row.get("absolute_epoch_ms") == str(pad_abs_ms)
                for row in segmented_rows
            )
            if not duplicate:
                pad_row = dict(pad_source_row)
                pad_row.update(
                    {
                        "run_id": run_id,
                        "absolute_epoch_ms": str(pad_abs_ms),
                        "absolute_utc_iso": to_utc_iso(pad_abs_ms),
                        "interval_type": "phase",
                        "phase_index": str(phase0_window.phase_index),
                        "phase_name": phase0_window.phase,
                    }
                )
                segmented_rows.append(pad_row)
                padded_phase0 = True

    segmented_rows.sort(key=lambda row: int(row.get("absolute_epoch_ms", "0")))
    included_rows = len(segmented_rows)

    with combined_path.open("w", encoding="utf-8", newline="") as combined_file:
        combined_writer = csv.DictWriter(combined_file, fieldnames=base_fields + extra_fields)
        combined_writer.writeheader()
        for row in segmented_rows:
            combined_writer.writerow(row)

    grouped_phase_rows: Dict[Tuple[str, int], List[Dict[str, str]]] = {}
    for row in segmented_rows:
        if row.get("interval_type") != "phase":
            continue
        phase_name = row.get("phase_name", "phase")
        phase_index_raw = row.get("phase_index", "-1")
        try:
            phase_index = int(phase_index_raw)
        except ValueError:
            phase_index = -1
        grouped_phase_rows.setdefault((phase_name, phase_index), []).append(row)

    for (phase_name, phase_index), rows in sorted(grouped_phase_rows.items(), key=lambda x: x[0][1]):
        phase_file_name = f"{run_id}.phase_{phase_index:02d}_{sanitize_name(phase_name)}.csv"
        phase_path = output_dir / phase_file_name
        with phase_path.open("w", encoding="utf-8", newline="") as phase_file:
            writer = csv.DictWriter(phase_file, fieldnames=base_fields + extra_fields)
            writer.writeheader()
            for row in rows:
                writer.writerow(row)
        per_phase_paths[(phase_name, phase_index)] = phase_path

    return combined_path, per_phase_paths, included_rows, padded_phase0


def main() -> int:
    args = parse_args()
    root_dir = Path(__file__).resolve().parents[1]

    run_id = args.run_id
    logcat_path = args.logcat or (root_dir / "logs" / "logcat" / f"{run_id}.log")
    timing_csv = args.timing_csv or (root_dir / "logs" / "runs" / f"{run_id}.trial_timing.csv")
    runinfo_path = root_dir / "logs" / "runs" / f"{run_id}.runinfo"
    output_dir = args.output_dir or (root_dir / "logs" / "segments" / run_id)

    markers = parse_markers(logcat_path)
    all_windows = build_windows(markers)
    window_source = ""

    marker_window = derive_trial_window_ms_from_markers(markers)
    if marker_window is not None:
        trial_start_ms, trial_end_ms = marker_window
        window_source = "trial markers"
    elif timing_csv.exists():
        trial_start_ms, trial_end_ms = parse_timing_window_ms(timing_csv)
        window_source = "timing CSV"
    elif runinfo_path.exists():
        trial_start_ms, trial_end_ms = parse_runinfo_window_ms(runinfo_path)
        window_source = "runinfo"
    else:
        raise ValueError(
            "Could not determine run window from markers, timing CSV, or runinfo. "
            "Provide --timing-csv explicitly if available."
        )

    metrics_csv = args.metrics_csv
    if metrics_csv is None:
        metrics_csv = auto_select_metrics_csv(run_id, root_dir, trial_start_ms, trial_end_ms)
    if not metrics_csv.exists():
        raise FileNotFoundError(f"Metrics CSV not found: {metrics_csv}")

    metrics_start_epoch_ms = infer_metrics_start_epoch_ms(metrics_csv)
    selected_windows = windows_by_type(all_windows, args.include_buffers)
    selected_windows.sort(key=lambda w: (w.start_ms, w.end_ms))

    output_dir.mkdir(parents=True, exist_ok=True)
    windows_csv_path = output_dir / f"{run_id}.phase_windows.csv"
    write_windows_csv(windows_csv_path, all_windows)

    hand_samples = parse_hand_metric_samples(logcat_path)
    hand_telemetry_csv_path = output_dir / f"{run_id}.hand_telemetry.csv"
    hand_summary_csv_path = output_dir / f"{run_id}.hand_telemetry_summary.csv"
    hand_summary_rows: List[Dict[str, str]] = []
    if hand_samples:
        write_hand_telemetry_csv(hand_telemetry_csv_path, hand_samples)
        hand_summary_rows = summarize_hand_telemetry(hand_samples, include_buffers=args.include_buffers)
        write_hand_telemetry_summary_csv(hand_summary_csv_path, hand_summary_rows)

    combined_path, per_phase_paths, included_rows, padded_phase0 = segment_metrics(
        run_id=run_id,
        metrics_csv=metrics_csv,
        metrics_start_epoch_ms=metrics_start_epoch_ms,
        selected_windows=selected_windows,
        output_dir=output_dir,
        pad_phase0_prestart=args.pad_phase0_prestart,
        pad_phase0_target_count=args.pad_phase0_target_count,
    )

    print(f"Run ID: {run_id}")
    print(f"Logcat: {logcat_path}")
    if timing_csv.exists():
        print(f"Timing CSV: {timing_csv}")
    else:
        print(f"Timing CSV: (missing) {timing_csv}")
    print(f"Run window source: {window_source}")
    print(f"Run window UTC: {to_utc_iso(trial_start_ms)} -> {to_utc_iso(trial_end_ms)}")
    print(f"Metrics CSV: {metrics_csv}")
    print(f"Metrics base epoch (inferred): {metrics_start_epoch_ms} ({to_utc_iso(metrics_start_epoch_ms)})")
    print(f"Phase windows CSV: {windows_csv_path}")
    print(f"Segmented CSV: {combined_path}")
    print(f"Included rows: {included_rows}")
    print(f"Per-phase files: {len(per_phase_paths)}")
    for (phase, idx), path in sorted(per_phase_paths.items(), key=lambda x: x[0][1]):
        print(f"  - phase {idx} {phase}: {path}")

    if hand_samples:
        print(f"Hand telemetry samples: {len(hand_samples)}")
        print(f"Hand telemetry CSV: {hand_telemetry_csv_path}")
        print(f"Hand telemetry summary CSV: {hand_summary_csv_path}")
        print(f"Hand telemetry summary rows: {len(hand_summary_rows)}")
    else:
        print("Hand telemetry samples: 0 (no TRIAL_HAND_METRIC rows found in logcat)")

    if padded_phase0:
        print("Phase 0 padding: applied nearest pre-phase sample to compensate a missing tick.")
    else:
        print("Phase 0 padding: not applied.")

    if not args.include_buffers:
        print("Buffers: excluded (default). Use --include-buffers to include transition windows.")
    else:
        print("Buffers: included.")

    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:  # pragma: no cover
        print(f"Error: {exc}", file=sys.stderr)
        raise SystemExit(1)
