#!/usr/bin/env python3
"""Train a LightGBM multiclass baseline on the intent training table."""

from __future__ import annotations

import argparse
import csv
import importlib.util
import json
from collections import Counter
from pathlib import Path
from typing import List

import numpy as np
from lightgbm import Booster, LGBMClassifier


ROOT_DIR = Path("/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project")
DEFAULT_INPUT = ROOT_DIR / "analysis" / "intent_model" / "training_table_v3_relabeled_labeled.csv"
DEFAULT_OUTPUT_DIR = ROOT_DIR / "analysis" / "intent_model" / "lightgbm_baseline_v1"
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
    parser = argparse.ArgumentParser(
        description="Train a multiclass LightGBM intent baseline with leave-one-run-out evaluation."
    )
    parser.add_argument("--input", type=Path, default=DEFAULT_INPUT, help="Combined labeled training dataset CSV.")
    parser.add_argument("--output-dir", type=Path, default=DEFAULT_OUTPUT_DIR, help="Directory for outputs.")
    parser.add_argument(
        "--feature-mode",
        choices=["instantaneous", "temporal"],
        default="temporal",
        help="Use current-sample features only or add rolling temporal-window features.",
    )
    parser.add_argument(
        "--temporal-windows-ms",
        default="300,600,1000",
        help="Comma-separated lookback windows for temporal features when --feature-mode=temporal.",
    )
    parser.add_argument("--exclude-target-stability", action="store_true", help="Drop target stability features.")
    parser.add_argument("--exclude-head-motion", action="store_true", help="Drop head-motion features.")
    parser.add_argument("--bootstrap-samples", type=int, default=200, help="Bootstrap resamples for 95% confidence intervals.")
    parser.add_argument("--n-estimators", type=int, default=300, help="Number of boosting rounds.")
    parser.add_argument("--learning-rate", type=float, default=0.05, help="Learning rate.")
    parser.add_argument("--num-leaves", type=int, default=31, help="LightGBM num_leaves.")
    parser.add_argument("--min-child-samples", type=int, default=20, help="Minimum child samples.")
    parser.add_argument("--subsample", type=float, default=0.9, help="Bagging fraction.")
    parser.add_argument("--colsample-bytree", type=float, default=0.9, help="Feature fraction.")
    parser.add_argument("--reg-alpha", type=float, default=0.0, help="L1 regularization.")
    parser.add_argument("--reg-lambda", type=float, default=0.0, help="L2 regularization.")
    parser.add_argument("--n-jobs", type=int, default=1, help="LightGBM worker threads.")
    parser.add_argument("--random-state", type=int, default=42, help="Random seed.")
    return parser.parse_args()


def write_csv(path: Path, rows: List[dict], fieldnames: List[str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)


def make_model(args: argparse.Namespace) -> LGBMClassifier:
    return LGBMClassifier(
        objective="multiclass",
        num_class=len(helpers.LABELS),
        class_weight="balanced",
        n_estimators=args.n_estimators,
        learning_rate=args.learning_rate,
        num_leaves=args.num_leaves,
        min_child_samples=args.min_child_samples,
        subsample=args.subsample,
        colsample_bytree=args.colsample_bytree,
        reg_alpha=args.reg_alpha,
        reg_lambda=args.reg_lambda,
        random_state=args.random_state,
        n_jobs=args.n_jobs,
        verbosity=-1,
    )


DECISION_CODE = {
    "<=": 0,
    "<": 1,
    ">": 2,
    ">=": 3,
}


def flatten_tree(root: dict) -> dict:
    is_leaf: List[int] = []
    feature_index: List[int] = []
    threshold: List[float] = []
    left_child: List[int] = []
    right_child: List[int] = []
    leaf_value: List[float] = []
    decision_code: List[int] = []

    def visit(node: dict) -> int:
        index = len(is_leaf)
        is_leaf.append(0)
        feature_index.append(-1)
        threshold.append(0.0)
        left_child.append(-1)
        right_child.append(-1)
        leaf_value.append(0.0)
        decision_code.append(0)

        if "leaf_value" in node:
            is_leaf[index] = 1
            leaf_value[index] = float(node["leaf_value"])
            return index

        feature_index[index] = int(node["split_feature"])
        threshold[index] = float(node["threshold"])
        decision_code[index] = DECISION_CODE.get(str(node.get("decision_type", "<=")), 0)
        left_child[index] = visit(node["left_child"])
        right_child[index] = visit(node["right_child"])
        return index

    visit(root)
    return {
        "node_count": len(is_leaf),
        "is_leaf": is_leaf,
        "feature_index": feature_index,
        "threshold": threshold,
        "left_child": left_child,
        "right_child": right_child,
        "leaf_value": leaf_value,
        "decision_code": decision_code,
    }


def build_export_artifacts(booster: Booster, feature_names: List[str], args: argparse.Namespace, rows: List[dict], labeled_rows_by_run: dict, temporal_windows_ms: List[int]) -> tuple[dict, dict]:
    dump = booster.dump_model()
    tree_info = dump.get("tree_info", [])
    flat_trees = []
    num_classes = len(helpers.LABELS)
    for tree_index, info in enumerate(tree_info):
        flat_tree = flatten_tree(info["tree_structure"])
        flat_trees.append(
            {
                "tree_index": int(info.get("tree_index", tree_index)),
                "class_index": int(tree_index % num_classes),
                "class_label": helpers.LABELS[int(tree_index % num_classes)],
                "shrinkage": float(info.get("shrinkage", 1.0)),
                **flat_tree,
            }
        )

    metadata = {
        "labels": helpers.LABELS,
        "feature_names": feature_names,
        "feature_mode": args.feature_mode,
        "temporal_windows_ms": temporal_windows_ms,
        "training_rows": len(rows),
        "runs": sorted(labeled_rows_by_run),
        "params": {
            "n_estimators": args.n_estimators,
            "learning_rate": args.learning_rate,
            "num_leaves": args.num_leaves,
            "min_child_samples": args.min_child_samples,
            "subsample": args.subsample,
            "colsample_bytree": args.colsample_bytree,
            "reg_alpha": args.reg_alpha,
            "reg_lambda": args.reg_lambda,
            "n_jobs": args.n_jobs,
            "random_state": args.random_state,
        },
        "booster_metadata": {
            "num_trees": len(tree_info),
            "num_tree_per_iteration": int(dump.get("num_tree_per_iteration", num_classes)),
            "max_feature_idx": int(dump.get("max_feature_idx", len(feature_names) - 1)),
            "objective": dump.get("objective", "multiclass"),
        },
    }

    unity_artifact = {
        **metadata,
        "trees": flat_trees,
    }

    model_artifact = {
        **metadata,
        "feature_importances_gain": [
            {"feature": name, "importance_gain": float(score)}
            for name, score in sorted(
                zip(feature_names, booster.feature_importance(importance_type="gain")),
                key=lambda item: item[1],
                reverse=True,
            )
        ],
    }
    return model_artifact, unity_artifact


def main() -> None:
    args = parse_args()
    args.output_dir.mkdir(parents=True, exist_ok=True)

    all_rows = helpers.load_rows(args.input)
    temporal_windows_ms = helpers.parse_temporal_windows(args.temporal_windows_ms)
    base_feature_names = [
        name for name in helpers.ALL_FEATURE_NAMES if not (args.exclude_target_stability and name == "max_target_stability_seconds")
    ]
    base_feature_names = helpers.filter_feature_names(base_feature_names, args.exclude_head_motion)
    feature_names = helpers.build_feature_names(base_feature_names, args.feature_mode, temporal_windows_ms)
    feature_names = helpers.filter_feature_names(feature_names, args.exclude_head_motion)

    context_rows_by_run = helpers.rows_grouped_by_run(all_rows)
    rows = [row for row in all_rows if row.get("weak_label") in helpers.LABEL_TO_INDEX]
    labeled_rows_by_run = helpers.rows_grouped_by_run(rows)
    feature_cache = helpers.precompute_feature_cache(
        rows,
        rows_by_run=context_rows_by_run,
        base_feature_names=base_feature_names,
        feature_names=feature_names,
        feature_mode=args.feature_mode,
        temporal_windows_ms=temporal_windows_ms,
    )

    prediction_rows: List[dict] = []
    fold_rows: List[dict] = []

    for held_out_run in sorted(labeled_rows_by_run):
        test_rows = labeled_rows_by_run[held_out_run]
        train_rows = [row for row in rows if row["run_id"] != held_out_run]

        x_train = np.asarray([feature_cache[id(row)] for row in train_rows], dtype=np.float32)
        y_train = np.asarray([helpers.LABEL_TO_INDEX[row["weak_label"]] for row in train_rows], dtype=np.int32)
        x_test = np.asarray([feature_cache[id(row)] for row in test_rows], dtype=np.float32)

        model = make_model(args)
        model.fit(x_train, y_train)

        pred_idx = model.predict(x_test)
        probabilities = model.predict_proba(x_test)
        predicted = [helpers.LABELS[int(idx)] for idx in pred_idx]
        truth = [row["weak_label"] for row in test_rows]
        heuristic = [helpers.heuristic_prediction(row) for row in test_rows]

        learned_metrics = helpers.metrics_from_predictions(truth, predicted)
        heuristic_metrics = helpers.metrics_from_predictions(truth, heuristic)

        fold_rows.append(
            {
                "held_out_run": held_out_run,
                "test_rows": len(test_rows),
                "learned_accuracy": f"{learned_metrics['accuracy']:.4f}",
                "learned_macro_f1": f"{learned_metrics['macro_f1']:.4f}",
                "heuristic_accuracy": f"{heuristic_metrics['accuracy']:.4f}",
                "heuristic_macro_f1": f"{heuristic_metrics['macro_f1']:.4f}",
            }
        )

        for row, guess, heuristic_guess, probs in zip(test_rows, predicted, heuristic, probabilities):
            prediction_rows.append(
                {
                    "run_id": row["run_id"],
                    "phase": row["phase"],
                    "weak_label": row["weak_label"],
                    "predicted_label": guess,
                    "heuristic_label": heuristic_guess,
                    "prob_idle": f"{float(probs[0]):.6f}",
                    "prob_approach": f"{float(probs[1]):.6f}",
                    "prob_active": f"{float(probs[2]):.6f}",
                    "max_speed_mps": row["max_speed_mps"],
                    "max_intent_proxy": row["max_intent_proxy"],
                    "governor_state": row["governor_state"],
                }
            )

    learned_truth = [row["weak_label"] for row in prediction_rows]
    learned_predicted = [row["predicted_label"] for row in prediction_rows]
    heuristic_predicted = [row["heuristic_label"] for row in prediction_rows]

    aggregate_learned = helpers.metrics_from_predictions(learned_truth, learned_predicted)
    aggregate_heuristic = helpers.metrics_from_predictions(learned_truth, heuristic_predicted)
    aggregate_learned_bootstrap = helpers.bootstrap_metric_summary(
        learned_truth,
        learned_predicted,
        samples=args.bootstrap_samples,
        seed=args.random_state,
    )
    aggregate_heuristic_bootstrap = helpers.bootstrap_metric_summary(
        learned_truth,
        heuristic_predicted,
        samples=args.bootstrap_samples,
        seed=args.random_state + 1,
    )
    fold_learned_summary = helpers.fold_metric_summary(fold_rows, learned=True)
    fold_heuristic_summary = helpers.fold_metric_summary(fold_rows, learned=False)

    x_full = np.asarray([feature_cache[id(row)] for row in rows], dtype=np.float32)
    y_full = np.asarray([helpers.LABEL_TO_INDEX[row["weak_label"]] for row in rows], dtype=np.int32)
    full_model = make_model(args)
    full_model.fit(x_full, y_full)
    booster = full_model.booster_

    model_artifact, unity_artifact = build_export_artifacts(
        booster=booster,
        feature_names=feature_names,
        args=args,
        rows=rows,
        labeled_rows_by_run=labeled_rows_by_run,
        temporal_windows_ms=temporal_windows_ms,
    )

    summary = {
        "dataset_rows": len(rows),
        "dataset_label_counts": dict(Counter(row["weak_label"] for row in rows)),
        "folds": fold_rows,
        "aggregate_learned": aggregate_learned,
        "aggregate_heuristic": aggregate_heuristic,
        "aggregate_learned_bootstrap": aggregate_learned_bootstrap,
        "aggregate_heuristic_bootstrap": aggregate_heuristic_bootstrap,
        "fold_learned_summary": fold_learned_summary,
        "fold_heuristic_summary": fold_heuristic_summary,
        "feature_names": feature_names,
        "feature_mode": args.feature_mode,
        "temporal_windows_ms": temporal_windows_ms,
        "bootstrap_samples": args.bootstrap_samples,
        "model_type": "LightGBM",
    }

    write_csv(
        args.output_dir / "fold_metrics.csv",
        fold_rows,
        ["held_out_run", "test_rows", "learned_accuracy", "learned_macro_f1", "heuristic_accuracy", "heuristic_macro_f1"],
    )
    write_csv(
        args.output_dir / "predictions.csv",
        prediction_rows,
        ["run_id", "phase", "weak_label", "predicted_label", "heuristic_label", "prob_idle", "prob_approach", "prob_active", "max_speed_mps", "max_intent_proxy", "governor_state"],
    )
    (args.output_dir / "summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    (args.output_dir / "model.json").write_text(json.dumps(model_artifact, indent=2), encoding="utf-8")
    (args.output_dir / "booster_dump.json").write_text(json.dumps(booster.dump_model(), indent=2), encoding="utf-8")
    (args.output_dir / "unity_model.json").write_text(json.dumps(unity_artifact, indent=2), encoding="utf-8")
    booster.save_model(str(args.output_dir / "booster.txt"))

    print(f"input={args.input}")
    print(f"dataset_rows={len(rows)}")
    print(f"output_dir={args.output_dir}")
    print(f"feature_mode={args.feature_mode}")
    print(f"aggregate_learned_accuracy={aggregate_learned['accuracy']:.4f}")
    print(f"aggregate_learned_macro_f1={aggregate_learned['macro_f1']:.4f}")
    print(f"aggregate_learned_accuracy_ci95=[{aggregate_learned_bootstrap['ci95_accuracy_low']:.4f}, {aggregate_learned_bootstrap['ci95_accuracy_high']:.4f}]")
    print(f"aggregate_learned_macro_f1_ci95=[{aggregate_learned_bootstrap['ci95_macro_f1_low']:.4f}, {aggregate_learned_bootstrap['ci95_macro_f1_high']:.4f}]")
    print(f"aggregate_heuristic_accuracy={aggregate_heuristic['accuracy']:.4f}")
    print(f"aggregate_heuristic_macro_f1={aggregate_heuristic['macro_f1']:.4f}")


if __name__ == "__main__":
    main()
