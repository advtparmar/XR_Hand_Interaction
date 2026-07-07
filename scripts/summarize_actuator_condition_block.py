#!/usr/bin/env python3
"""Summarize repeated actuator runs by condition from actuator_results_matrix.csv.

This is intended for report tables after a condition has multiple accepted runs.
It summarizes run-level metric means across repeats and estimates condition-level
95% CIs by bootstrapping the run-level values. With n=3 this is intentionally
conservative: it documents uncertainty rather than claiming high precision.
"""

from __future__ import annotations

import argparse
import csv
import random
import statistics
from pathlib import Path
from typing import Dict, Iterable, List, Sequence


DEFAULT_METRICS = [
    "frame_proxy_us_mean",
    "app_gpu_us_mean",
    "timewarp_gpu_us_mean",
    "cpu_util_pct_mean",
    "gpu_util_pct_mean",
    "fps_mean",
    "power_w_mean",
    "temp_c_mean",
]


CONDITION_COLUMNS = [
    "block_name",
    "condition",
    "metric",
    "n",
    "mean",
    "median",
    "iqr",
    "min",
    "max",
    "ci95_low",
    "ci95_high",
    "run_ids",
]


DELTA_COLUMNS = [
    "block_name",
    "comparison",
    "baseline_condition",
    "comparison_condition",
    "metric",
    "baseline_mean",
    "comparison_mean",
    "delta_abs",
    "delta_pct",
    "ci95_delta_abs_low",
    "ci95_delta_abs_high",
    "ci95_delta_pct_low",
    "ci95_delta_pct_high",
]


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--matrix",
        type=Path,
        default=Path("docs/experiments/actuator_results_matrix.csv"),
        help="Input actuator run-level matrix.",
    )
    parser.add_argument("--block-name", required=True)
    parser.add_argument(
        "--condition",
        action="append",
        default=[],
        metavar="NAME=RUN_ID,RUN_ID",
        help="Condition name mapped to comma-separated run IDs. Repeat for each condition.",
    )
    parser.add_argument(
        "--delta",
        action="append",
        default=[],
        metavar="BASELINE:COMPARISON",
        help="Condition delta to compute. Repeat as needed.",
    )
    parser.add_argument(
        "--metrics",
        default=",".join(DEFAULT_METRICS),
        help="Comma-separated matrix metric columns to summarize.",
    )
    parser.add_argument("--output-summary", type=Path, required=True)
    parser.add_argument("--output-deltas", type=Path, required=True)
    parser.add_argument("--output-md", type=Path)
    parser.add_argument("--bootstrap-samples", type=int, default=5000)
    parser.add_argument("--seed", type=int, default=20260407)
    return parser.parse_args()


def parse_condition_specs(specs: Sequence[str]) -> Dict[str, List[str]]:
    result: Dict[str, List[str]] = {}
    for spec in specs:
        if "=" not in spec:
            raise SystemExit(f"Invalid --condition {spec!r}; expected NAME=RUN_ID,RUN_ID")
        name, raw_run_ids = spec.split("=", 1)
        name = name.strip()
        run_ids = [value.strip() for value in raw_run_ids.split(",") if value.strip()]
        if not name or not run_ids:
            raise SystemExit(f"Invalid --condition {spec!r}; condition and run IDs are required")
        result[name] = run_ids
    if not result:
        raise SystemExit("At least one --condition is required")
    return result


def parse_delta_specs(specs: Sequence[str]) -> List[tuple[str, str]]:
    result: List[tuple[str, str]] = []
    for spec in specs:
        if ":" not in spec:
            raise SystemExit(f"Invalid --delta {spec!r}; expected BASELINE:COMPARISON")
        left, right = spec.split(":", 1)
        result.append((left.strip(), right.strip()))
    return result


def read_matrix(path: Path) -> Dict[str, dict]:
    with path.open(newline="") as handle:
        reader = csv.DictReader(handle)
        rows = {row["run_id"]: row for row in reader if row.get("run_id")}
    return rows


def to_float(value: str | None) -> float | None:
    if value is None or value == "":
        return None
    try:
        return float(value)
    except ValueError:
        return None


def quantile(sorted_values: Sequence[float], q: float) -> float:
    if not sorted_values:
        return 0.0
    if len(sorted_values) == 1:
        return sorted_values[0]
    pos = q * (len(sorted_values) - 1)
    low = int(pos)
    high = min(low + 1, len(sorted_values) - 1)
    frac = pos - low
    return sorted_values[low] * (1.0 - frac) + sorted_values[high] * frac


def iqr(values: Sequence[float]) -> float:
    sorted_values = sorted(values)
    return quantile(sorted_values, 0.75) - quantile(sorted_values, 0.25)


def bootstrap_mean_ci(values: Sequence[float], samples: int, rng: random.Random) -> tuple[float, float]:
    if not values:
        return 0.0, 0.0
    if len(values) == 1 or samples <= 0:
        return values[0], values[0]
    draws: List[float] = []
    n = len(values)
    for _ in range(samples):
        total = 0.0
        for _ in range(n):
            total += values[rng.randrange(n)]
        draws.append(total / n)
    draws.sort()
    return quantile(draws, 0.025), quantile(draws, 0.975)


def bootstrap_delta_ci(
    baseline: Sequence[float],
    comparison: Sequence[float],
    samples: int,
    rng: random.Random,
) -> tuple[float, float, float, float]:
    if not baseline or not comparison:
        return 0.0, 0.0, 0.0, 0.0
    if samples <= 0:
        base_mean = statistics.mean(baseline)
        comp_mean = statistics.mean(comparison)
        delta = comp_mean - base_mean
        pct = delta / base_mean * 100.0 if base_mean else 0.0
        return delta, delta, pct, pct
    delta_abs: List[float] = []
    delta_pct: List[float] = []
    for _ in range(samples):
        base_draw = [baseline[rng.randrange(len(baseline))] for _ in range(len(baseline))]
        comp_draw = [comparison[rng.randrange(len(comparison))] for _ in range(len(comparison))]
        base_mean = statistics.mean(base_draw)
        comp_mean = statistics.mean(comp_draw)
        delta = comp_mean - base_mean
        delta_abs.append(delta)
        delta_pct.append(delta / base_mean * 100.0 if base_mean else 0.0)
    delta_abs.sort()
    delta_pct.sort()
    return (
        quantile(delta_abs, 0.025),
        quantile(delta_abs, 0.975),
        quantile(delta_pct, 0.025),
        quantile(delta_pct, 0.975),
    )


def fmt(value: float | None, digits: int = 3) -> str:
    if value is None:
        return ""
    return f"{value:.{digits}f}"


def values_for(rows_by_id: Dict[str, dict], run_ids: Sequence[str], metric: str) -> List[float]:
    values: List[float] = []
    for run_id in run_ids:
        row = rows_by_id.get(run_id)
        if row is None:
            continue
        value = to_float(row.get(metric))
        if value is not None:
            values.append(value)
    return values


def write_csv(path: Path, fieldnames: Sequence[str], rows: Iterable[dict]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        for row in rows:
            writer.writerow(row)


def write_markdown(path: Path, summary_rows: Sequence[dict], delta_rows: Sequence[dict]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    metrics = ["frame_proxy_us_mean", "app_gpu_us_mean", "cpu_util_pct_mean", "gpu_util_pct_mean", "power_w_mean", "temp_c_mean"]
    conditions = []
    for row in summary_rows:
        if row["condition"] not in conditions:
            conditions.append(row["condition"])

    lines = [
        "# Hand-Visual Real-Task Condition Summary",
        "",
        "This table summarizes accepted run-level repeats. Confidence intervals are bootstrapped over run-level means, so with `n=3` they should be read as uncertainty documentation rather than high-precision estimates.",
        "",
        "## Condition Summary",
        "",
        "| Condition | Metric | n | Mean | Median | IQR | 95% CI | Runs |",
        "| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |",
    ]
    for condition in conditions:
        for row in summary_rows:
            if row["condition"] != condition or row["metric"] not in metrics:
                continue
            lines.append(
                f"| `{row['condition']}` | `{row['metric']}` | {row['n']} | {row['mean']} | {row['median']} | {row['iqr']} | [{row['ci95_low']}, {row['ci95_high']}] | `{row['run_ids']}` |"
            )

    lines.extend([
        "",
        "## Deltas",
        "",
        "| Comparison | Metric | Baseline Mean | Comparison Mean | Delta | Delta % | Delta 95% CI | Delta % 95% CI |",
        "| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |",
    ])
    for row in delta_rows:
        if row["metric"] not in metrics:
            continue
        lines.append(
            f"| `{row['comparison']}` | `{row['metric']}` | {row['baseline_mean']} | {row['comparison_mean']} | {row['delta_abs']} | {row['delta_pct']} | [{row['ci95_delta_abs_low']}, {row['ci95_delta_abs_high']}] | [{row['ci95_delta_pct_low']}, {row['ci95_delta_pct_high']}] |"
        )
    lines.append("")
    path.write_text("\n".join(lines))


def main() -> int:
    args = parse_args()
    conditions = parse_condition_specs(args.condition)
    deltas = parse_delta_specs(args.delta)
    metrics = [metric.strip() for metric in args.metrics.split(",") if metric.strip()]
    rows_by_id = read_matrix(args.matrix)
    rng = random.Random(args.seed)

    missing = [run_id for run_ids in conditions.values() for run_id in run_ids if run_id not in rows_by_id]
    if missing:
        raise SystemExit("Missing matrix rows for run IDs: " + ", ".join(missing))

    summary_rows: List[dict] = []
    for condition, run_ids in conditions.items():
        for metric in metrics:
            values = values_for(rows_by_id, run_ids, metric)
            if not values:
                continue
            ci_low, ci_high = bootstrap_mean_ci(values, args.bootstrap_samples, rng)
            summary_rows.append({
                "block_name": args.block_name,
                "condition": condition,
                "metric": metric,
                "n": str(len(values)),
                "mean": fmt(statistics.mean(values)),
                "median": fmt(statistics.median(values)),
                "iqr": fmt(iqr(values)),
                "min": fmt(min(values)),
                "max": fmt(max(values)),
                "ci95_low": fmt(ci_low),
                "ci95_high": fmt(ci_high),
                "run_ids": ";".join(run_ids),
            })

    delta_rows: List[dict] = []
    for baseline, comparison in deltas:
        if baseline not in conditions:
            raise SystemExit(f"Unknown baseline condition in --delta: {baseline}")
        if comparison not in conditions:
            raise SystemExit(f"Unknown comparison condition in --delta: {comparison}")
        comparison_name = f"{comparison}_vs_{baseline}"
        for metric in metrics:
            baseline_values = values_for(rows_by_id, conditions[baseline], metric)
            comparison_values = values_for(rows_by_id, conditions[comparison], metric)
            if not baseline_values or not comparison_values:
                continue
            baseline_mean = statistics.mean(baseline_values)
            comparison_mean = statistics.mean(comparison_values)
            delta_abs = comparison_mean - baseline_mean
            delta_pct = delta_abs / baseline_mean * 100.0 if baseline_mean else 0.0
            delta_low, delta_high, pct_low, pct_high = bootstrap_delta_ci(
                baseline_values,
                comparison_values,
                args.bootstrap_samples,
                rng,
            )
            delta_rows.append({
                "block_name": args.block_name,
                "comparison": comparison_name,
                "baseline_condition": baseline,
                "comparison_condition": comparison,
                "metric": metric,
                "baseline_mean": fmt(baseline_mean),
                "comparison_mean": fmt(comparison_mean),
                "delta_abs": fmt(delta_abs),
                "delta_pct": fmt(delta_pct),
                "ci95_delta_abs_low": fmt(delta_low),
                "ci95_delta_abs_high": fmt(delta_high),
                "ci95_delta_pct_low": fmt(pct_low),
                "ci95_delta_pct_high": fmt(pct_high),
            })

    write_csv(args.output_summary, CONDITION_COLUMNS, summary_rows)
    write_csv(args.output_deltas, DELTA_COLUMNS, delta_rows)
    if args.output_md:
        write_markdown(args.output_md, summary_rows, delta_rows)

    print(f"summary_rows={len(summary_rows)} output={args.output_summary}")
    print(f"delta_rows={len(delta_rows)} output={args.output_deltas}")
    if args.output_md:
        print(f"markdown={args.output_md}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
