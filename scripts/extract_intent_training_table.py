#!/usr/bin/env python3
"""Extract high-rate intent training samples and weak labels from run logcat files."""

from __future__ import annotations

import argparse
import csv
import re
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple


ROOT_DIR = Path("/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project")
TRIAL_START_TOKEN = "TRIAL_MARKER,event=trial_start"
TRAIN_TOKEN = "TRIAL_HAND_TRAIN,"
QUALITY_TOKEN = "TRIAL_QUALITY,"
UNITY_LINE_RE = re.compile(r"I/Unity\s+\(\s*(\d+)\):\s+(.*)$")


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description=(
            "Build a weakly labeled training table from one or more run logcat files "
            "using TRIAL_HAND_TRAIN and TRIAL_QUALITY entries."
        )
    )
    parser.add_argument("run_ids", nargs="+", help="One or more run IDs to extract.")
    parser.add_argument(
        "--output",
        type=Path,
        default=ROOT_DIR / "analysis" / "intent_model" / "training_table.csv",
        help="Output CSV path.",
    )
    parser.add_argument(
        "--pre-active-ms",
        type=int,
        default=750,
        help="Window before attempt_start labeled as Approach.",
    )
    parser.add_argument(
        "--late-active-ms",
        type=int,
        default=250,
        help="Late pre-attempt window inside Interaction relabeled as Active.",
    )
    parser.add_argument(
        "--reach-min-speed-mps",
        type=float,
        default=0.03,
        help="Minimum motion to keep Reach samples labeled as Approach; slower Reach boundary samples become Unlabeled.",
    )
    return parser.parse_args()


def parse_kv_payload(payload: str) -> Dict[str, str]:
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


def filter_current_run_messages(logcat_path: Path) -> List[str]:
    if not logcat_path.exists():
        raise FileNotFoundError(f"Logcat file not found: {logcat_path}")

    lines = logcat_path.read_text(encoding="utf-8", errors="replace").splitlines()
    candidate_pid: Optional[str] = None
    for line in lines:
        match = UNITY_LINE_RE.search(line)
        if not match:
            continue
        pid, message = match.groups()
        if TRIAL_START_TOKEN in message:
            candidate_pid = pid

    messages: List[str] = []
    for line in lines:
        match = UNITY_LINE_RE.search(line)
        if not match:
            continue
        pid, message = match.groups()
        if candidate_pid is None or pid == candidate_pid:
            messages.append(message)
    return messages


def build_attempt_windows(messages: Sequence[str], run_end_ms: int) -> List[Tuple[int, int]]:
    windows: List[Tuple[int, int]] = []
    open_attempts: Dict[str, int] = {}

    for message in messages:
        idx = message.find(QUALITY_TOKEN)
        if idx < 0:
            continue
        payload = message[idx + len(QUALITY_TOKEN) :].strip()
        kv = parse_kv_payload(payload)
        event = kv.get("event", "")
        utc_ms = parse_int(kv.get("utc_ms"), default=-1)
        if utc_ms < 0:
            continue

        key = f"{kv.get('target', 'none')}|{kv.get('interactor', 'none')}"
        if event == "attempt_start":
            open_attempts[key] = utc_ms
        elif event in ("attempt_end", "attempt_abort"):
            start_ms = open_attempts.pop(key, None)
            if start_ms is not None and utc_ms >= start_ms:
                windows.append((start_ms, utc_ms))

    for start_ms in open_attempts.values():
        if run_end_ms >= start_ms:
            windows.append((start_ms, run_end_ms))

    windows.sort()
    return windows


def classify_sample(
    sample_kv: Dict[str, str],
    windows: Sequence[Tuple[int, int]],
    pre_active_ms: int,
    late_active_ms: int,
    reach_min_speed_mps: float,
) -> Tuple[str, str, int, int]:
    phase = sample_kv.get("phase", "none")
    utc_ms = parse_int(sample_kv.get("utc_ms"), default=0)
    in_active = 0
    in_preactive = 0
    ms_to_next_attempt_start: Optional[int] = None

    for start_ms, end_ms in windows:
        if start_ms <= utc_ms <= end_ms:
            in_active = 1
            break
        if (start_ms - pre_active_ms) <= utc_ms < start_ms:
            in_preactive = 1
            delta = start_ms - utc_ms
            if ms_to_next_attempt_start is None or delta < ms_to_next_attempt_start:
                ms_to_next_attempt_start = delta
        elif utc_ms < start_ms:
            delta = start_ms - utc_ms
            if ms_to_next_attempt_start is None or delta < ms_to_next_attempt_start:
                ms_to_next_attempt_start = delta

    if in_active:
        return "Active", "attempt_window", in_active, in_preactive
    if phase == "Interaction" and ms_to_next_attempt_start is not None and ms_to_next_attempt_start <= late_active_ms:
        return "Active", "late_pre_attempt_window", in_active, in_preactive
    if in_preactive:
        return "Approach", "pre_attempt_window", in_active, in_preactive
    if phase == "Reach":
        max_speed_mps = parse_float(sample_kv.get("max_speed_mps"), default=0.0)
        if max_speed_mps >= reach_min_speed_mps:
            return "Approach", "phase_reach", in_active, in_preactive
        return "Unlabeled", "phase_reach_low_motion", in_active, in_preactive
    if phase in ("Idle_OnScreen", "Idle_Peripheral"):
        return "Idle", "phase_idle", in_active, in_preactive
    return "Unlabeled", "none", in_active, in_preactive


OUTPUT_COLUMNS = [
    "run_id",
    "protocol",
    "participant",
    "condition",
    "phase",
    "phase_index",
    "interval",
    "utc_ms",
    "mono_ms",
    "elapsed_ms",
    "governor_state",
    "left_tracked",
    "right_tracked",
    "left_has_target",
    "right_has_target",
    "left_speed_mps",
    "right_speed_mps",
    "max_speed_mps",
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
    "head_linear_speed_mps",
    "head_angular_speed_dps",
    "weak_label",
    "weak_label_source",
    "in_active_window",
    "in_preactive_window",
]


def extract_rows_for_run(
    run_id: str,
    pre_active_ms: int,
    late_active_ms: int,
    reach_min_speed_mps: float,
) -> List[Dict[str, str]]:
    logcat_path = ROOT_DIR / "logs" / "logcat" / f"{run_id}.log"
    messages = filter_current_run_messages(logcat_path)
    samples: List[Dict[str, str]] = []
    run_end_ms = 0

    for message in messages:
        idx = message.find(TRAIN_TOKEN)
        if idx < 0:
            continue
        payload = message[idx + len(TRAIN_TOKEN) :].strip()
        kv = parse_kv_payload(payload)
        if kv.get("event") not in ("sample", ""):
            continue
        utc_ms = parse_int(kv.get("utc_ms"), default=-1)
        if utc_ms < 0:
            continue
        run_end_ms = max(run_end_ms, utc_ms)
        samples.append(kv)

    if not samples:
        raise ValueError(f"No TRIAL_HAND_TRAIN rows found for run {run_id}")

    attempt_windows = build_attempt_windows(messages, run_end_ms)
    extracted: List[Dict[str, str]] = []

    for kv in samples:
        weak_label, label_source, in_active, in_preactive = classify_sample(
            kv,
            attempt_windows,
            pre_active_ms,
            late_active_ms,
            reach_min_speed_mps,
        )

        row = {column: "" for column in OUTPUT_COLUMNS}
        row.update(
            {
                "run_id": run_id,
                "protocol": kv.get("protocol", "none"),
                "participant": kv.get("participant", "none"),
                "condition": kv.get("condition", "none"),
                "phase": kv.get("phase", "none"),
                "phase_index": str(parse_int(kv.get("phase_index"), default=-1)),
                "interval": kv.get("interval", "none"),
                "utc_ms": str(parse_int(kv.get("utc_ms"), default=0)),
                "mono_ms": str(parse_int(kv.get("mono_ms"), default=0)),
                "elapsed_ms": str(parse_int(kv.get("elapsed_ms"), default=0)),
                "governor_state": kv.get("governor_state", "none"),
                "left_tracked": str(parse_int(kv.get("left_tracked"), default=0)),
                "right_tracked": str(parse_int(kv.get("right_tracked"), default=0)),
                "left_has_target": str(parse_int(kv.get("left_has_target"), default=0)),
                "right_has_target": str(parse_int(kv.get("right_has_target"), default=0)),
                "left_speed_mps": f"{parse_float(kv.get('left_speed_mps')):.4f}",
                "right_speed_mps": f"{parse_float(kv.get('right_speed_mps')):.4f}",
                "max_speed_mps": f"{parse_float(kv.get('max_speed_mps')):.4f}",
                "left_nearest_target_distance_m": f"{parse_float(kv.get('left_nearest_target_distance_m')):.4f}",
                "right_nearest_target_distance_m": f"{parse_float(kv.get('right_nearest_target_distance_m')):.4f}",
                "left_approach_rate_mps": f"{parse_float(kv.get('left_approach_rate_mps')):.4f}",
                "right_approach_rate_mps": f"{parse_float(kv.get('right_approach_rate_mps')):.4f}",
                "left_hand_gaze_alignment": f"{parse_float(kv.get('left_hand_gaze_alignment')):.4f}",
                "right_hand_gaze_alignment": f"{parse_float(kv.get('right_hand_gaze_alignment')):.4f}",
                "left_target_gaze_alignment": f"{parse_float(kv.get('left_target_gaze_alignment')):.4f}",
                "right_target_gaze_alignment": f"{parse_float(kv.get('right_target_gaze_alignment')):.4f}",
                "left_interaction_evidence": f"{parse_float(kv.get('left_interaction_evidence')):.4f}",
                "right_interaction_evidence": f"{parse_float(kv.get('right_interaction_evidence')):.4f}",
                "left_target_stability_seconds": f"{parse_float(kv.get('left_target_stability_seconds')):.4f}",
                "right_target_stability_seconds": f"{parse_float(kv.get('right_target_stability_seconds')):.4f}",
                "left_intent_proxy": f"{parse_float(kv.get('left_intent_proxy')):.4f}",
                "right_intent_proxy": f"{parse_float(kv.get('right_intent_proxy')):.4f}",
                "max_intent_proxy": f"{parse_float(kv.get('max_intent_proxy')):.4f}",
                "head_linear_speed_mps": f"{parse_float(kv.get('head_linear_speed_mps')):.4f}",
                "head_angular_speed_dps": f"{parse_float(kv.get('head_angular_speed_dps')):.4f}",
                "weak_label": weak_label,
                "weak_label_source": label_source,
                "in_active_window": str(in_active),
                "in_preactive_window": str(in_preactive),
            }
        )
        extracted.append(row)

    return extracted


def write_csv(path: Path, rows: Sequence[Dict[str, str]]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=OUTPUT_COLUMNS)
        writer.writeheader()
        writer.writerows(rows)


def main() -> None:
    args = parse_args()
    rows: List[Dict[str, str]] = []
    for run_id in args.run_ids:
        rows.extend(
            extract_rows_for_run(
                run_id,
                args.pre_active_ms,
                args.late_active_ms,
                args.reach_min_speed_mps,
            )
        )

    rows.sort(key=lambda row: (row["run_id"], parse_int(row["utc_ms"], 0)))
    write_csv(args.output, rows)
    print(f"Wrote {len(rows)} rows to {args.output}")


if __name__ == "__main__":
    main()
