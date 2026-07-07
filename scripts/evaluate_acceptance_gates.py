#!/usr/bin/env python3
"""Evaluate intent-governor acceptance gates from segmented OVR metrics.

This script compares two run groups:
  - baseline (reference)
  - adaptive (intent-governor candidate)

It computes run-level aggregates from:
  logs/segments/<run_id>/<run_id>.metrics_segmented.csv

and then evaluates pass/fail gates aligned with:
  docs/experiments/intent_governor_preflight_checklist.md
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import random
from dataclasses import asdict, dataclass
from pathlib import Path
from statistics import mean
from typing import Dict, Iterable, List, Optional, Sequence, Tuple


@dataclass(frozen=True)
class RunAggregate:
    run_id: str
    sample_count: int
    mean_power_wattage: float
    mean_frame_time_proxy_us: float
    mean_battery_temp_c: float
    thermal_slope_c_per_min: float


@dataclass(frozen=True)
class GroupAggregate:
    label: str
    run_count: int
    mean_power_wattage: float
    mean_frame_time_proxy_us: float
    mean_battery_temp_c: float
    mean_thermal_slope_c_per_min: float


@dataclass(frozen=True)
class GateResult:
    name: str
    status: str  # PASS | FAIL | SKIP
    detail: str


@dataclass(frozen=True)
class QualityAggregate:
    run_count: int
    mean_task_completion_time_ms: float
    mean_interaction_latency_ms: float
    mean_error_rate_pct: float


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description=(
            "Evaluate acceptance gates for baseline vs adaptive run groups. "
            "Uses segmented OVR metrics and optional task-quality CSV."
        )
    )
    parser.add_argument(
        "--baseline-runs",
        nargs="+",
        required=True,
        help="Baseline run IDs.",
    )
    parser.add_argument(
        "--adaptive-runs",
        nargs="+",
        required=True,
        help="Adaptive (intent-governor) run IDs.",
    )
    parser.add_argument(
        "--segments-root",
        type=Path,
        default=None,
        help="Path to logs/segments root. Defaults to <repo>/logs/segments.",
    )
    parser.add_argument(
        "--include-buffers",
        action="store_true",
        help="Include transition buffer rows. Default uses phase rows only.",
    )
    parser.add_argument(
        "--exploratory",
        action="store_true",
        help=(
            "Exploratory mode: does not hard-fail on missing quality CSV or minimum run-count gate. "
            "Use this for initial characterization runs."
        ),
    )
    parser.add_argument(
        "--allow-missing-quality",
        action="store_true",
        help="If set, missing quality CSV is SKIP instead of FAIL in strict mode.",
    )
    parser.add_argument(
        "--quality-csv",
        type=Path,
        default=None,
        help=(
            "Optional per-run quality CSV with columns: "
            "run_id,task_completion_time_ms,interaction_latency_ms,error_rate_pct"
        ),
    )

    parser.add_argument("--min-power-reduction-pct", type=float, default=8.0)
    parser.add_argument("--min-frame-time-proxy-reduction-pct", type=float, default=5.0)
    parser.add_argument("--max-task-time-regression-pct", type=float, default=5.0)
    parser.add_argument("--max-latency-regression-ms", type=float, default=100.0)
    parser.add_argument("--max-error-increase-pp", type=float, default=2.0)
    parser.add_argument("--required-runs-per-condition", type=int, default=6)
    parser.add_argument("--max-thermal-slope-increase-c-per-min", type=float, default=0.02)

    parser.add_argument("--bootstrap-samples", type=int, default=4000)
    parser.add_argument("--seed", type=int, default=7)

    parser.add_argument(
        "--output-json",
        type=Path,
        default=None,
        help="Optional JSON output path for machine-readable report.",
    )
    return parser.parse_args()


def parse_float(value: str) -> Optional[float]:
    text = (value or "").strip()
    if not text:
        return None
    try:
        numeric = float(text)
    except ValueError:
        return None
    if not math.isfinite(numeric):
        return None
    return numeric


def finite_mean(values: Iterable[Optional[float]]) -> float:
    valid = [v for v in values if v is not None and math.isfinite(v)]
    return mean(valid) if valid else 0.0


def percent_reduction(baseline_value: float, adaptive_value: float) -> float:
    if abs(baseline_value) < 1e-9:
        return 0.0
    return ((baseline_value - adaptive_value) / baseline_value) * 100.0


def percent_change(baseline_value: float, new_value: float) -> float:
    if abs(baseline_value) < 1e-9:
        return 0.0
    return ((new_value - baseline_value) / baseline_value) * 100.0


def linear_slope_c_per_min(epoch_ms: Sequence[float], temperatures: Sequence[float]) -> float:
    if len(epoch_ms) != len(temperatures) or len(epoch_ms) < 2:
        return 0.0

    x_min = [(x - epoch_ms[0]) / 60000.0 for x in epoch_ms]
    y = list(temperatures)
    n = len(x_min)

    x_bar = sum(x_min) / n
    y_bar = sum(y) / n
    denom = sum((x - x_bar) ** 2 for x in x_min)
    if abs(denom) < 1e-12:
        return 0.0
    numer = sum((x - x_bar) * (yy - y_bar) for x, yy in zip(x_min, y))
    return numer / denom


def load_run_aggregate(run_id: str, segments_root: Path, include_buffers: bool) -> RunAggregate:
    csv_path = segments_root / run_id / f"{run_id}.metrics_segmented.csv"
    if not csv_path.exists():
        raise FileNotFoundError(f"Missing segmented CSV for run {run_id}: {csv_path}")

    power_values: List[float] = []
    frame_proxy_values: List[float] = []
    temp_values: List[float] = []
    temp_times: List[float] = []

    with csv_path.open("r", encoding="utf-8-sig", newline="") as f:
        reader = csv.DictReader(f)
        for row in reader:
            interval = (row.get("interval_type") or "").strip()
            if not include_buffers and interval != "phase":
                continue

            power = parse_float(row.get("power_wattage", ""))
            app_gpu = parse_float(row.get("app_gpu_time_microseconds", ""))
            tw_gpu = parse_float(row.get("timewarp_gpu_time_microseconds", ""))
            temp = parse_float(row.get("battery_temperature_celcius", ""))
            epoch_ms = parse_float(row.get("absolute_epoch_ms", ""))

            if power is not None:
                power_values.append(power)
            if app_gpu is not None or tw_gpu is not None:
                frame_proxy_values.append((app_gpu or 0.0) + (tw_gpu or 0.0))
            if temp is not None and epoch_ms is not None:
                temp_values.append(temp)
                temp_times.append(epoch_ms)

    sample_count = len(power_values)
    if sample_count == 0:
        raise ValueError(f"No usable phase rows found for run {run_id} in {csv_path}")

    return RunAggregate(
        run_id=run_id,
        sample_count=sample_count,
        mean_power_wattage=finite_mean(power_values),
        mean_frame_time_proxy_us=finite_mean(frame_proxy_values),
        mean_battery_temp_c=finite_mean(temp_values),
        thermal_slope_c_per_min=linear_slope_c_per_min(temp_times, temp_values),
    )


def summarize_group(label: str, runs: Sequence[RunAggregate]) -> GroupAggregate:
    return GroupAggregate(
        label=label,
        run_count=len(runs),
        mean_power_wattage=finite_mean([r.mean_power_wattage for r in runs]),
        mean_frame_time_proxy_us=finite_mean([r.mean_frame_time_proxy_us for r in runs]),
        mean_battery_temp_c=finite_mean([r.mean_battery_temp_c for r in runs]),
        mean_thermal_slope_c_per_min=finite_mean([r.thermal_slope_c_per_min for r in runs]),
    )


def bootstrap_power_reduction_ci(
    baseline_runs: Sequence[RunAggregate],
    adaptive_runs: Sequence[RunAggregate],
    n_samples: int,
    seed: int,
) -> Tuple[float, float, float]:
    rng = random.Random(seed)
    baseline_power = [r.mean_power_wattage for r in baseline_runs]
    adaptive_power = [r.mean_power_wattage for r in adaptive_runs]
    if not baseline_power or not adaptive_power:
        return 0.0, 0.0, 0.0

    reductions: List[float] = []
    for _ in range(max(100, n_samples)):
        b_sample = [rng.choice(baseline_power) for _ in range(len(baseline_power))]
        a_sample = [rng.choice(adaptive_power) for _ in range(len(adaptive_power))]
        reductions.append(percent_reduction(mean(b_sample), mean(a_sample)))

    reductions.sort()
    mid_idx = len(reductions) // 2
    lo_idx = int((len(reductions) - 1) * 0.025)
    hi_idx = int((len(reductions) - 1) * 0.975)
    return reductions[lo_idx], reductions[mid_idx], reductions[hi_idx]


def load_quality_aggregates(
    quality_csv: Path,
    baseline_ids: Sequence[str],
    adaptive_ids: Sequence[str],
) -> Tuple[Optional[QualityAggregate], Optional[QualityAggregate]]:
    if not quality_csv.exists():
        raise FileNotFoundError(f"Quality CSV not found: {quality_csv}")

    baseline_set = set(baseline_ids)
    adaptive_set = set(adaptive_ids)
    baseline_rows: List[Tuple[float, float, float]] = []
    adaptive_rows: List[Tuple[float, float, float]] = []

    with quality_csv.open("r", encoding="utf-8", newline="") as f:
        reader = csv.DictReader(f)
        required = {
            "run_id",
            "task_completion_time_ms",
            "interaction_latency_ms",
            "error_rate_pct",
        }
        if not required.issubset(set(reader.fieldnames or [])):
            missing = sorted(required - set(reader.fieldnames or []))
            raise ValueError(f"Quality CSV missing required columns: {missing}")

        for row in reader:
            run_id = (row.get("run_id") or "").strip()
            if not run_id:
                continue
            t_ms = parse_float(row.get("task_completion_time_ms", ""))
            l_ms = parse_float(row.get("interaction_latency_ms", ""))
            e_pct = parse_float(row.get("error_rate_pct", ""))
            if t_ms is None or l_ms is None or e_pct is None:
                continue
            item = (t_ms, l_ms, e_pct)
            if run_id in baseline_set:
                baseline_rows.append(item)
            if run_id in adaptive_set:
                adaptive_rows.append(item)

    def aggregate(rows: Sequence[Tuple[float, float, float]]) -> Optional[QualityAggregate]:
        if not rows:
            return None
        return QualityAggregate(
            run_count=len(rows),
            mean_task_completion_time_ms=mean([r[0] for r in rows]),
            mean_interaction_latency_ms=mean([r[1] for r in rows]),
            mean_error_rate_pct=mean([r[2] for r in rows]),
        )

    return aggregate(baseline_rows), aggregate(adaptive_rows)


def build_gate_results(
    args: argparse.Namespace,
    baseline_group: GroupAggregate,
    adaptive_group: GroupAggregate,
    baseline_runs: Sequence[RunAggregate],
    adaptive_runs: Sequence[RunAggregate],
    quality_baseline: Optional[QualityAggregate],
    quality_adaptive: Optional[QualityAggregate],
) -> Tuple[List[GateResult], Dict[str, float]]:
    gates: List[GateResult] = []

    power_reduction = percent_reduction(
        baseline_group.mean_power_wattage,
        adaptive_group.mean_power_wattage,
    )
    frame_reduction = percent_reduction(
        baseline_group.mean_frame_time_proxy_us,
        adaptive_group.mean_frame_time_proxy_us,
    )

    thermal_increase = (
        adaptive_group.mean_thermal_slope_c_per_min
        - baseline_group.mean_thermal_slope_c_per_min
    )

    ci_lo, ci_mid, ci_hi = bootstrap_power_reduction_ci(
        baseline_runs,
        adaptive_runs,
        n_samples=args.bootstrap_samples,
        seed=args.seed,
    )

    gate_runs_ok = (
        len(baseline_runs) >= args.required_runs_per_condition
        and len(adaptive_runs) >= args.required_runs_per_condition
    )
    if args.exploratory:
        status = "SKIP" if not gate_runs_ok else "PASS"
    else:
        status = "PASS" if gate_runs_ok else "FAIL"
    gates.append(
        GateResult(
            name="run_count_per_condition",
            status=status,
            detail=(
                f"baseline={len(baseline_runs)}, adaptive={len(adaptive_runs)}, "
                f"required={args.required_runs_per_condition}"
            ),
        )
    )

    power_or_frame_ok = (
        power_reduction >= args.min_power_reduction_pct
        or frame_reduction >= args.min_frame_time_proxy_reduction_pct
    )
    gates.append(
        GateResult(
            name="power_or_frame_proxy_improvement",
            status="PASS" if power_or_frame_ok else "FAIL",
            detail=(
                f"power_reduction={power_reduction:.2f}% (target >= {args.min_power_reduction_pct:.2f}%) ; "
                f"frame_proxy_reduction={frame_reduction:.2f}% (target >= {args.min_frame_time_proxy_reduction_pct:.2f}%)"
            ),
        )
    )

    thermal_ok = thermal_increase <= args.max_thermal_slope_increase_c_per_min
    gates.append(
        GateResult(
            name="thermal_non_worsening_trend",
            status="PASS" if thermal_ok else "FAIL",
            detail=(
                f"thermal_slope_delta={thermal_increase:.4f} C/min "
                f"(max allowed +{args.max_thermal_slope_increase_c_per_min:.4f} C/min)"
            ),
        )
    )

    ci_ok = ci_lo > 0.0
    if args.exploratory:
        ci_status = "SKIP"
    else:
        ci_status = "PASS" if ci_ok else "FAIL"
    gates.append(
        GateResult(
            name="power_delta_confidence_interval",
            status=ci_status,
            detail=(
                f"bootstrap_power_reduction_95CI=[{ci_lo:.2f}%, {ci_hi:.2f}%], median={ci_mid:.2f}% ; "
                "expected direction: > 0%"
            ),
        )
    )

    if quality_baseline and quality_adaptive:
        task_reg_pct = percent_change(
            baseline_value=quality_baseline.mean_task_completion_time_ms,
            new_value=quality_adaptive.mean_task_completion_time_ms,
        )
        latency_reg_ms = (
            quality_adaptive.mean_interaction_latency_ms
            - quality_baseline.mean_interaction_latency_ms
        )
        error_increase_pp = (
            quality_adaptive.mean_error_rate_pct
            - quality_baseline.mean_error_rate_pct
        )

        task_ok = task_reg_pct <= args.max_task_time_regression_pct
        latency_ok = latency_reg_ms <= args.max_latency_regression_ms
        error_ok = error_increase_pp <= args.max_error_increase_pp

        gates.append(
            GateResult(
                name="task_completion_regression",
                status="PASS" if task_ok else "FAIL",
                detail=(
                    f"task_time_regression={task_reg_pct:.2f}% "
                    f"(max allowed {args.max_task_time_regression_pct:.2f}%)"
                ),
            )
        )
        gates.append(
            GateResult(
                name="latency_regression",
                status="PASS" if latency_ok else "FAIL",
                detail=(
                    f"latency_regression={latency_reg_ms:.2f} ms "
                    f"(max allowed {args.max_latency_regression_ms:.2f} ms)"
                ),
            )
        )
        gates.append(
            GateResult(
                name="error_rate_increase",
                status="PASS" if error_ok else "FAIL",
                detail=(
                    f"error_rate_increase={error_increase_pp:.2f} pp "
                    f"(max allowed +{args.max_error_increase_pp:.2f} pp)"
                ),
            )
        )
    else:
        if args.exploratory or args.allow_missing_quality:
            status = "SKIP"
        else:
            status = "FAIL"
        gates.append(
            GateResult(
                name="quality_regression_gates",
                status=status,
                detail=(
                    "Quality CSV missing or does not cover both groups. "
                    "Provide --quality-csv with run_id,task_completion_time_ms,"
                    "interaction_latency_ms,error_rate_pct"
                ),
            )
        )

    metrics = {
        "power_reduction_pct": power_reduction,
        "frame_proxy_reduction_pct": frame_reduction,
        "thermal_slope_delta_c_per_min": thermal_increase,
        "power_reduction_ci_lo_pct": ci_lo,
        "power_reduction_ci_mid_pct": ci_mid,
        "power_reduction_ci_hi_pct": ci_hi,
    }
    return gates, metrics


def print_run_table(label: str, runs: Sequence[RunAggregate]) -> None:
    print(f"{label} runs ({len(runs)}):")
    print(
        "  run_id, sample_count, mean_power_w, mean_frame_proxy_us, "
        "mean_battery_temp_c, thermal_slope_c_per_min"
    )
    for r in runs:
        print(
            f"  {r.run_id}, {r.sample_count}, {r.mean_power_wattage:.3f}, "
            f"{r.mean_frame_time_proxy_us:.2f}, {r.mean_battery_temp_c:.2f}, "
            f"{r.thermal_slope_c_per_min:.4f}"
        )


def print_group_summary(group: GroupAggregate) -> None:
    print(f"{group.label} summary:")
    print(f"  run_count: {group.run_count}")
    print(f"  mean_power_wattage: {group.mean_power_wattage:.3f}")
    print(f"  mean_frame_time_proxy_us: {group.mean_frame_time_proxy_us:.2f}")
    print(f"  mean_battery_temp_c: {group.mean_battery_temp_c:.2f}")
    print(f"  mean_thermal_slope_c_per_min: {group.mean_thermal_slope_c_per_min:.4f}")


def main() -> int:
    args = parse_args()
    root_dir = Path(__file__).resolve().parents[1]
    segments_root = args.segments_root or (root_dir / "logs" / "segments")

    baseline_runs = [
        load_run_aggregate(run_id, segments_root, include_buffers=args.include_buffers)
        for run_id in args.baseline_runs
    ]
    adaptive_runs = [
        load_run_aggregate(run_id, segments_root, include_buffers=args.include_buffers)
        for run_id in args.adaptive_runs
    ]

    baseline_group = summarize_group("baseline", baseline_runs)
    adaptive_group = summarize_group("adaptive", adaptive_runs)

    quality_baseline: Optional[QualityAggregate] = None
    quality_adaptive: Optional[QualityAggregate] = None
    if args.quality_csv is not None:
        quality_baseline, quality_adaptive = load_quality_aggregates(
            args.quality_csv,
            args.baseline_runs,
            args.adaptive_runs,
        )

    gate_results, metrics = build_gate_results(
        args=args,
        baseline_group=baseline_group,
        adaptive_group=adaptive_group,
        baseline_runs=baseline_runs,
        adaptive_runs=adaptive_runs,
        quality_baseline=quality_baseline,
        quality_adaptive=quality_adaptive,
    )

    print_run_table("Baseline", baseline_runs)
    print()
    print_run_table("Adaptive", adaptive_runs)
    print()
    print_group_summary(baseline_group)
    print_group_summary(adaptive_group)
    print()
    print("Derived deltas:")
    print(f"  power_reduction_pct: {metrics['power_reduction_pct']:.2f}%")
    print(f"  frame_proxy_reduction_pct: {metrics['frame_proxy_reduction_pct']:.2f}%")
    print(f"  thermal_slope_delta_c_per_min: {metrics['thermal_slope_delta_c_per_min']:.4f}")
    print(
        "  power_reduction_95CI_pct: "
        f"[{metrics['power_reduction_ci_lo_pct']:.2f}, {metrics['power_reduction_ci_hi_pct']:.2f}] "
        f"(median {metrics['power_reduction_ci_mid_pct']:.2f})"
    )
    print()
    print("Gate results:")
    for gate in gate_results:
        print(f"  [{gate.status}] {gate.name}: {gate.detail}")

    failed = [g for g in gate_results if g.status == "FAIL"]
    skipped = [g for g in gate_results if g.status == "SKIP"]

    if failed:
        verdict = "NO-GO"
        exit_code = 2
    elif skipped:
        verdict = "GO (PRELIMINARY / EXPLORATORY)"
        exit_code = 0
    else:
        verdict = "GO"
        exit_code = 0

    print()
    print(f"Overall verdict: {verdict}")

    if args.output_json is not None:
        payload = {
            "verdict": verdict,
            "exploratory": args.exploratory,
            "baseline_runs": [asdict(r) for r in baseline_runs],
            "adaptive_runs": [asdict(r) for r in adaptive_runs],
            "baseline_group": asdict(baseline_group),
            "adaptive_group": asdict(adaptive_group),
            "derived_metrics": metrics,
            "gates": [asdict(g) for g in gate_results],
        }
        args.output_json.parent.mkdir(parents=True, exist_ok=True)
        with args.output_json.open("w", encoding="utf-8") as f:
            json.dump(payload, f, indent=2)
        print(f"JSON report: {args.output_json}")

    return exit_code


if __name__ == "__main__":
    raise SystemExit(main())
