#!/usr/bin/env python3
"""Compare extracted hand telemetry summaries between two runs.

Expected input files:
  logs/segments/<run_id>/<run_id>.hand_telemetry_summary.csv
"""

from __future__ import annotations

import argparse
import csv
from pathlib import Path
from typing import Dict, List, Tuple


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Compare effective hand sample rates and tracking ratios between two runs."
    )
    parser.add_argument("run_a", help="First run ID (e.g., baseline_low trial)")
    parser.add_argument("run_b", help="Second run ID (e.g., baseline_high trial)")
    parser.add_argument("--label-a", default="A", help="Display label for first run")
    parser.add_argument("--label-b", default="B", help="Display label for second run")
    parser.add_argument(
        "--segments-root",
        type=Path,
        default=None,
        help="Path to logs/segments root. Defaults to <repo>/logs/segments.",
    )
    parser.add_argument(
        "--include-buffers",
        action="store_true",
        help="Include buffer rows in comparison. Default compares only phase rows.",
    )
    return parser.parse_args()


def to_float(value: str, default: float = 0.0) -> float:
    try:
        return float(value)
    except ValueError:
        return default


def to_int(value: str, default: int = 0) -> int:
    try:
        return int(value)
    except ValueError:
        try:
            return int(float(value))
        except ValueError:
            return default


def load_summary(path: Path, include_buffers: bool) -> Dict[Tuple[str, int, str], Dict[str, float]]:
    if not path.exists():
        raise FileNotFoundError(f"Summary CSV not found: {path}")

    rows: Dict[Tuple[str, int, str], Dict[str, float]] = {}
    with path.open("r", encoding="utf-8", newline="") as f:
        reader = csv.DictReader(f)
        for row in reader:
            interval = (row.get("interval_type") or "").strip()
            if interval != "phase" and not (include_buffers and interval == "buffer"):
                continue

            phase_index = to_int(row.get("phase_index", "-1"), default=-1)
            phase_name = (row.get("phase_name") or "none").strip()
            key = (interval, phase_index, phase_name)
            rows[key] = {
                "sample_count": to_float(row.get("sample_count", "0")),
                "total_window_ms": to_float(row.get("total_window_ms", "0")),
                "total_frames": to_float(row.get("total_frames", "0")),
                "left_effective_sample_hz": to_float(row.get("left_effective_sample_hz", "0")),
                "right_effective_sample_hz": to_float(row.get("right_effective_sample_hz", "0")),
                "left_tracked_ratio": to_float(row.get("left_tracked_ratio", "0")),
                "right_tracked_ratio": to_float(row.get("right_tracked_ratio", "0")),
                "both_tracked_ratio": to_float(row.get("both_tracked_ratio", "0")),
            }
    return rows


def weighted_overall(rows: Dict[Tuple[str, int, str], Dict[str, float]]) -> Dict[str, float]:
    total_ms = sum(v["total_window_ms"] for v in rows.values())
    if total_ms <= 0:
        return {
            "left_effective_sample_hz": 0.0,
            "right_effective_sample_hz": 0.0,
            "left_tracked_ratio": 0.0,
            "right_tracked_ratio": 0.0,
            "both_tracked_ratio": 0.0,
            "total_window_ms": 0.0,
        }

    def wm(metric: str) -> float:
        return sum(v[metric] * v["total_window_ms"] for v in rows.values()) / total_ms

    return {
        "left_effective_sample_hz": wm("left_effective_sample_hz"),
        "right_effective_sample_hz": wm("right_effective_sample_hz"),
        "left_tracked_ratio": wm("left_tracked_ratio"),
        "right_tracked_ratio": wm("right_tracked_ratio"),
        "both_tracked_ratio": wm("both_tracked_ratio"),
        "total_window_ms": total_ms,
    }


def print_phase_table(
    rows_a: Dict[Tuple[str, int, str], Dict[str, float]],
    rows_b: Dict[Tuple[str, int, str], Dict[str, float]],
    label_a: str,
    label_b: str,
) -> None:
    shared = sorted(set(rows_a.keys()) & set(rows_b.keys()), key=lambda k: k[1])
    if not shared:
        print("No shared phase rows found between the two runs.")
        return

    print("Per-phase comparison (B - A):")
    print(
        "phase_idx,phase_name,"
        f"{label_a}_left_hz,{label_b}_left_hz,delta_left_hz,"
        f"{label_a}_right_hz,{label_b}_right_hz,delta_right_hz,"
        f"{label_a}_both_tracked,{label_b}_both_tracked,delta_both_tracked"
    )
    for interval, phase_idx, phase_name in shared:
        a = rows_a[(interval, phase_idx, phase_name)]
        b = rows_b[(interval, phase_idx, phase_name)]
        print(
            f"{phase_idx},{phase_name},"
            f"{a['left_effective_sample_hz']:.3f},{b['left_effective_sample_hz']:.3f},{(b['left_effective_sample_hz'] - a['left_effective_sample_hz']):.3f},"
            f"{a['right_effective_sample_hz']:.3f},{b['right_effective_sample_hz']:.3f},{(b['right_effective_sample_hz'] - a['right_effective_sample_hz']):.3f},"
            f"{a['both_tracked_ratio']:.4f},{b['both_tracked_ratio']:.4f},{(b['both_tracked_ratio'] - a['both_tracked_ratio']):.4f}"
        )


def main() -> int:
    args = parse_args()
    root_dir = Path(__file__).resolve().parents[1]
    segments_root = args.segments_root or (root_dir / "logs" / "segments")

    summary_a = segments_root / args.run_a / f"{args.run_a}.hand_telemetry_summary.csv"
    summary_b = segments_root / args.run_b / f"{args.run_b}.hand_telemetry_summary.csv"

    rows_a = load_summary(summary_a, include_buffers=args.include_buffers)
    rows_b = load_summary(summary_b, include_buffers=args.include_buffers)

    print(f"{args.label_a} run: {args.run_a}")
    print(f"{args.label_b} run: {args.run_b}")
    print(f"{args.label_a} summary: {summary_a}")
    print(f"{args.label_b} summary: {summary_b}")
    print_phase_table(rows_a, rows_b, args.label_a, args.label_b)

    overall_a = weighted_overall(rows_a)
    overall_b = weighted_overall(rows_b)
    print()
    print("Overall weighted comparison (B - A):")
    print(f"left_effective_sample_hz: {overall_a['left_effective_sample_hz']:.3f} -> {overall_b['left_effective_sample_hz']:.3f} (delta {(overall_b['left_effective_sample_hz'] - overall_a['left_effective_sample_hz']):.3f})")
    print(f"right_effective_sample_hz: {overall_a['right_effective_sample_hz']:.3f} -> {overall_b['right_effective_sample_hz']:.3f} (delta {(overall_b['right_effective_sample_hz'] - overall_a['right_effective_sample_hz']):.3f})")
    print(f"both_tracked_ratio: {overall_a['both_tracked_ratio']:.4f} -> {overall_b['both_tracked_ratio']:.4f} (delta {(overall_b['both_tracked_ratio'] - overall_a['both_tracked_ratio']):.4f})")
    print(f"left_tracked_ratio: {overall_a['left_tracked_ratio']:.4f} -> {overall_b['left_tracked_ratio']:.4f} (delta {(overall_b['left_tracked_ratio'] - overall_a['left_tracked_ratio']):.4f})")
    print(f"right_tracked_ratio: {overall_a['right_tracked_ratio']:.4f} -> {overall_b['right_tracked_ratio']:.4f} (delta {(overall_b['right_tracked_ratio'] - overall_a['right_tracked_ratio']):.4f})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
