#!/usr/bin/env python3
"""Validate that unity_model.json reproduces booster predictions."""

from __future__ import annotations

import argparse
import csv
import importlib.util
import json
import math
from pathlib import Path
from typing import List, Sequence

import numpy as np
from lightgbm import Booster

ROOT_DIR = Path('/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project')
DEFAULT_MODEL_DIR = ROOT_DIR / 'analysis' / 'intent_model' / 'lightgbm_baseline_v1_relabeled_temporal'
DEFAULT_INPUT_DIR = ROOT_DIR / 'analysis' / 'intent_model' / 'runs'
DEFAULT_OUTPUT = ROOT_DIR / 'analysis' / 'intent_model' / 'lightgbm_unity_export_validation.json'
LOGREG_SCRIPT = ROOT_DIR / 'scripts' / 'train_intent_logreg_baseline.py'


def load_logreg_helpers():
    spec = importlib.util.spec_from_file_location('intent_logreg_helpers', LOGREG_SCRIPT)
    if spec is None or spec.loader is None:
        raise ImportError(f'Unable to load helper module from {LOGREG_SCRIPT}')
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


helpers = load_logreg_helpers()


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description='Validate exported unity_model.json against the native booster.')
    parser.add_argument('--model-dir', type=Path, default=DEFAULT_MODEL_DIR)
    parser.add_argument('--input-dir', type=Path, default=DEFAULT_INPUT_DIR)
    parser.add_argument('--max-rows', type=int, default=1000)
    parser.add_argument('--output', type=Path, default=DEFAULT_OUTPUT)
    return parser.parse_args()


def infer_base_feature_names(feature_names: Sequence[str]) -> List[str]:
    return [name for name in helpers.ALL_FEATURE_NAMES if name in feature_names]


def eval_tree(tree: dict, features: Sequence[float]) -> float:
    node_count = int(tree['node_count'])
    node_index = 0
    safety = 0
    while 0 <= node_index < node_count and safety < node_count + 1:
        if int(tree['is_leaf'][node_index]) != 0:
            return float(tree['leaf_value'][node_index])

        feature_index = int(tree['feature_index'][node_index])
        threshold = float(tree['threshold'][node_index])
        decision_code = int(tree['decision_code'][node_index])
        value = float(features[feature_index])
        if decision_code == 0:
            go_left = value <= threshold
        elif decision_code == 1:
            go_left = value < threshold
        elif decision_code == 2:
            go_left = value > threshold
        elif decision_code == 3:
            go_left = value >= threshold
        else:
            raise ValueError(f'Unsupported decision_code: {decision_code}')
        node_index = int(tree['left_child'][node_index] if go_left else tree['right_child'][node_index])
        safety += 1

    return 0.0


def softmax(values: Sequence[float]) -> List[float]:
    max_value = max(values)
    exps = [math.exp(value - max_value) for value in values]
    total = sum(exps)
    return [value / total for value in exps]


def evaluate_unity_export(unity_model: dict, features: Sequence[float]) -> List[float]:
    scores = [0.0 for _ in unity_model['labels']]
    for tree in unity_model['trees']:
        class_index = int(tree['class_index'])
        # LightGBM dump_model leaf_value is already shrinkage-scaled.
        value = eval_tree(tree, features)
        scores[class_index] += value
    return softmax(scores)


def load_rows(input_dir: Path) -> List[dict]:
    rows: List[dict] = []
    for path in sorted(input_dir.glob('*.training_table.csv')):
        with path.open(newline='', encoding='utf-8') as handle:
            rows.extend(list(csv.DictReader(handle)))
    if not rows:
        raise FileNotFoundError(f'No training-table CSVs found in {input_dir}')
    return rows


def main() -> None:
    args = parse_args()
    booster = Booster(model_file=str(args.model_dir / 'booster.txt'))
    unity_model = json.loads((args.model_dir / 'unity_model.json').read_text(encoding='utf-8'))
    model_meta = json.loads((args.model_dir / 'model.json').read_text(encoding='utf-8'))

    rows = load_rows(args.input_dir)
    rows = rows[: max(1, args.max_rows)]
    rows_by_run = helpers.rows_grouped_by_run(rows)
    base_feature_names = infer_base_feature_names(model_meta['feature_names'])
    feature_cache = helpers.precompute_feature_cache(
        rows,
        rows_by_run=rows_by_run,
        base_feature_names=base_feature_names,
        feature_names=model_meta['feature_names'],
        feature_mode=model_meta['feature_mode'],
        temporal_windows_ms=model_meta['temporal_windows_ms'],
    )
    x = np.asarray([feature_cache[id(row)] for row in rows], dtype=np.float32)
    booster_probs = booster.predict(x)

    max_abs_diff = 0.0
    mean_abs_diff = 0.0
    agreement = 0
    for row, native_probs in zip(rows, booster_probs):
        unity_probs = evaluate_unity_export(unity_model, feature_cache[id(row)])
        max_abs_diff = max(max_abs_diff, max(abs(a - b) for a, b in zip(unity_probs, native_probs)))
        mean_abs_diff += sum(abs(a - b) for a, b in zip(unity_probs, native_probs)) / len(unity_probs)
        agreement += int(int(np.argmax(unity_probs)) == int(np.argmax(native_probs)))

    mean_abs_diff /= len(rows)
    result = {
        'model_dir': str(args.model_dir),
        'input_dir': str(args.input_dir),
        'rows_checked': len(rows),
        'max_abs_probability_diff': max_abs_diff,
        'mean_abs_probability_diff': mean_abs_diff,
        'top1_agreement': agreement / len(rows),
    }
    args.output.write_text(json.dumps(result, indent=2), encoding='utf-8')
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    main()
