#!/usr/bin/env python3
"""Replay a trained LightGBM intent model over recorded hand-telemetry tables."""

from __future__ import annotations

import argparse
import csv
import importlib.util
import json
from collections import Counter, defaultdict
from pathlib import Path
from typing import Dict, Iterable, List, Sequence

import numpy as np
from lightgbm import Booster

ROOT_DIR = Path("/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project")
DEFAULT_MODEL_DIR = ROOT_DIR / "analysis" / "intent_model" / "lightgbm_baseline_v1_relabeled_temporal"
DEFAULT_INPUT_DIR = ROOT_DIR / "analysis" / "intent_model" / "runs"
DEFAULT_OUTPUT_DIR = ROOT_DIR / "analysis" / "intent_model" / "replay_lightgbm_v1"
LOGREG_SCRIPT = ROOT_DIR / "scripts" / "train_intent_logreg_baseline.py"


def load_logreg_helpers():
    spec = importlib.util.spec_from_file_location("intent_logreg_helpers", LOGREG_SCRIPT)
    if spec is None or spec.loader is None:
        raise ImportError(f"Unable to load helper module from {LOGREG_SCRIPT}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


helpers = load_logreg_helpers()


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Replay LightGBM predictions over recorded training-table CSVs.")
    parser.add_argument("--model-dir", type=Path, default=DEFAULT_MODEL_DIR, help="Directory containing booster.txt and model.json.")
    parser.add_argument("inputs", nargs="*", help="Run-table CSVs or directories. Defaults to analysis/intent_model/runs.")
    parser.add_argument("--output-dir", type=Path, default=DEFAULT_OUTPUT_DIR, help="Directory for replay outputs.")
    return parser.parse_args()


def load_model_metadata(model_dir: Path) -> dict:
    model_json = model_dir / "model.json"
    booster_txt = model_dir / "booster.txt"
    if not model_json.exists():
        raise FileNotFoundError(f"Model metadata missing: {model_json}")
    if not booster_txt.exists():
        raise FileNotFoundError(f"Booster artifact missing: {booster_txt}")
    return json.loads(model_json.read_text(encoding="utf-8"))


def resolve_inputs(raw_inputs: Sequence[str]) -> List[Path]:
    if not raw_inputs:
        return sorted(DEFAULT_INPUT_DIR.glob("*.training_table.csv"))
    resolved: List[Path] = []
    for token in raw_inputs:
        path = Path(token)
        if path.is_dir():
            resolved.extend(sorted(path.glob("*.training_table.csv")))
        elif path.is_file():
            resolved.append(path)
        else:
            raise FileNotFoundError(f"Input path not found: {path}")
    if not resolved:
        raise FileNotFoundError("No replay input CSVs found.")
    return resolved


def write_csv(path: Path, rows: Iterable[dict], fieldnames: Sequence[str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)


def infer_base_feature_names(feature_names: Sequence[str]) -> List[str]:
    return [name for name in helpers.ALL_FEATURE_NAMES if name in feature_names]


def occupancy_rows(run_id: str, phase: str, counter: Counter, total: int, prefix: str) -> List[dict]:
    rows = []
    for label in helpers.LABELS:
        count = int(counter.get(label, 0))
        rows.append(
            {
                "run_id": run_id,
                "phase": phase,
                "source": prefix,
                "state": label,
                "count": count,
                "ratio": f"{(count / total) if total else 0.0:.6f}",
            }
        )
    return rows


def transition_count(labels: Sequence[str]) -> int:
    if len(labels) < 2:
        return 0
    return sum(1 for prev, curr in zip(labels, labels[1:]) if curr != prev)


def main() -> None:
    args = parse_args()
    args.output_dir.mkdir(parents=True, exist_ok=True)

    model_meta = load_model_metadata(args.model_dir)
    booster = Booster(model_file=str(args.model_dir / "booster.txt"))

    feature_names = model_meta["feature_names"]
    feature_mode = model_meta["feature_mode"]
    temporal_windows_ms = model_meta.get("temporal_windows_ms", [])
    base_feature_names = infer_base_feature_names(feature_names)

    input_paths = resolve_inputs(args.inputs)
    all_rows: List[dict] = []
    for path in input_paths:
        with path.open(newline="", encoding="utf-8") as handle:
            reader = csv.DictReader(handle)
            rows = list(reader)
            if not rows:
                continue
            all_rows.extend(rows)

    rows_by_run = helpers.rows_grouped_by_run(all_rows)
    feature_cache = helpers.precompute_feature_cache(
        all_rows,
        rows_by_run=rows_by_run,
        base_feature_names=base_feature_names,
        feature_names=feature_names,
        feature_mode=feature_mode,
        temporal_windows_ms=temporal_windows_ms,
    )

    prediction_rows: List[dict] = []
    occupancy_summary_rows: List[dict] = []
    run_summaries: List[dict] = []
    aggregate_phase_model: Dict[str, Counter] = defaultdict(Counter)
    aggregate_phase_heuristic: Dict[str, Counter] = defaultdict(Counter)
    aggregate_phase_total: Counter = Counter()

    for run_id in sorted(rows_by_run):
        run_rows = rows_by_run[run_id]
        features = np.asarray([feature_cache[id(row)] for row in run_rows], dtype=np.float32)
        probabilities = booster.predict(features)
        if len(probabilities.shape) == 1:
            raise ValueError("Expected multiclass probabilities from booster.predict().")

        model_labels: List[str] = []
        heuristic_labels: List[str] = []

        for row, probs in zip(run_rows, probabilities):
            class_index = int(np.argmax(probs))
            predicted = model_meta["labels"][class_index]
            heuristic = helpers.heuristic_prediction(row)
            model_labels.append(predicted)
            heuristic_labels.append(heuristic)

            prediction_rows.append(
                {
                    "run_id": run_id,
                    "phase": row.get("phase", "unknown"),
                    "mono_ms": row.get("mono_ms", "0"),
                    "governor_state": row.get("governor_state", "Idle"),
                    "predicted_label": predicted,
                    "prob_idle": f"{float(probs[0]):.6f}",
                    "prob_approach": f"{float(probs[1]):.6f}",
                    "prob_active": f"{float(probs[2]):.6f}",
                    "max_speed_mps": row.get("max_speed_mps", "0"),
                    "max_interaction_evidence": row.get("left_interaction_evidence", "0"),
                    "weak_label": row.get("weak_label", ""),
                }
            )

        run_phase_model: Dict[str, Counter] = defaultdict(Counter)
        run_phase_heuristic: Dict[str, Counter] = defaultdict(Counter)
        run_phase_rows: Dict[str, List[str]] = defaultdict(list)
        run_phase_rows_heuristic: Dict[str, List[str]] = defaultdict(list)

        for row, predicted, heuristic in zip(run_rows, model_labels, heuristic_labels):
            phase = row.get("phase", "unknown")
            run_phase_model[phase][predicted] += 1
            run_phase_heuristic[phase][heuristic] += 1
            run_phase_rows[phase].append(predicted)
            run_phase_rows_heuristic[phase].append(heuristic)
            aggregate_phase_model[phase][predicted] += 1
            aggregate_phase_heuristic[phase][heuristic] += 1
            aggregate_phase_total[phase] += 1

        for phase in sorted(run_phase_model):
            total = sum(run_phase_model[phase].values())
            occupancy_summary_rows.extend(occupancy_rows(run_id, phase, run_phase_model[phase], total, "lightgbm"))
            occupancy_summary_rows.extend(occupancy_rows(run_id, phase, run_phase_heuristic[phase], total, "heuristic"))
            run_summaries.append(
                {
                    "run_id": run_id,
                    "phase": phase,
                    "rows": total,
                    "lightgbm_idle_ratio": round(run_phase_model[phase]["Idle"] / total, 6) if total else 0.0,
                    "lightgbm_approach_ratio": round(run_phase_model[phase]["Approach"] / total, 6) if total else 0.0,
                    "lightgbm_active_ratio": round(run_phase_model[phase]["Active"] / total, 6) if total else 0.0,
                    "heuristic_idle_ratio": round(run_phase_heuristic[phase]["Idle"] / total, 6) if total else 0.0,
                    "heuristic_approach_ratio": round(run_phase_heuristic[phase]["Approach"] / total, 6) if total else 0.0,
                    "heuristic_active_ratio": round(run_phase_heuristic[phase]["Active"] / total, 6) if total else 0.0,
                    "lightgbm_transition_count": transition_count(run_phase_rows[phase]),
                    "heuristic_transition_count": transition_count(run_phase_rows_heuristic[phase]),
                }
            )

    aggregate_summary = []
    for phase in sorted(aggregate_phase_model):
        total = int(aggregate_phase_total[phase])
        aggregate_summary.append(
            {
                "phase": phase,
                "rows": total,
                "lightgbm": {label: round(aggregate_phase_model[phase][label] / total, 6) if total else 0.0 for label in helpers.LABELS},
                "heuristic": {label: round(aggregate_phase_heuristic[phase][label] / total, 6) if total else 0.0 for label in helpers.LABELS},
            }
        )

    write_csv(
        args.output_dir / "predictions.csv",
        prediction_rows,
        ["run_id", "phase", "mono_ms", "governor_state", "predicted_label", "prob_idle", "prob_approach", "prob_active", "max_speed_mps", "max_interaction_evidence", "weak_label"],
    )
    write_csv(
        args.output_dir / "phase_occupancy.csv",
        occupancy_summary_rows,
        ["run_id", "phase", "source", "state", "count", "ratio"],
    )
    write_csv(
        args.output_dir / "run_phase_summary.csv",
        run_summaries,
        [
            "run_id",
            "phase",
            "rows",
            "lightgbm_idle_ratio",
            "lightgbm_approach_ratio",
            "lightgbm_active_ratio",
            "heuristic_idle_ratio",
            "heuristic_approach_ratio",
            "heuristic_active_ratio",
            "lightgbm_transition_count",
            "heuristic_transition_count",
        ],
    )
    (args.output_dir / "summary.json").write_text(
        json.dumps(
            {
                "model_dir": str(args.model_dir),
                "input_paths": [str(path) for path in input_paths],
                "feature_mode": feature_mode,
                "temporal_windows_ms": temporal_windows_ms,
                "aggregate_phase_summary": aggregate_summary,
            },
            indent=2,
        ),
        encoding="utf-8",
    )

    print(f"model_dir={args.model_dir}")
    print(f"input_count={len(input_paths)}")
    print(f"output_dir={args.output_dir}")
    for item in aggregate_summary:
        print(f"phase={item['phase']},lightgbm={item['lightgbm']},heuristic={item['heuristic']}")


if __name__ == "__main__":
    main()
