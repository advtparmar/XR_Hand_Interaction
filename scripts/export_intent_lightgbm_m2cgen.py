#!/usr/bin/env python3
"""Train the intent LightGBM model and export it to C# via m2cgen."""

from __future__ import annotations

import argparse
import importlib.util
import json
from pathlib import Path

import m2cgen as m2c
import numpy as np
from lightgbm import LGBMClassifier

ROOT_DIR = Path('/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project')
DEFAULT_INPUT = ROOT_DIR / 'analysis' / 'intent_model' / 'training_table_v3_relabeled_labeled.csv'
DEFAULT_OUTPUT_DIR = ROOT_DIR / 'analysis' / 'intent_model' / 'm2cgen_lightgbm_export_v1'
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
    parser = argparse.ArgumentParser(description='Export the intent LightGBM model to C# using m2cgen.')
    parser.add_argument('--input', type=Path, default=DEFAULT_INPUT)
    parser.add_argument('--output-dir', type=Path, default=DEFAULT_OUTPUT_DIR)
    parser.add_argument('--feature-mode', choices=['instantaneous', 'temporal'], default='temporal')
    parser.add_argument('--temporal-windows-ms', default='300,600,1000')
    parser.add_argument('--exclude-target-stability', action='store_true', default=True)
    parser.add_argument('--exclude-head-motion', action='store_true', default=False)
    parser.add_argument('--n-estimators', type=int, default=300)
    parser.add_argument('--learning-rate', type=float, default=0.05)
    parser.add_argument('--num-leaves', type=int, default=31)
    parser.add_argument('--min-child-samples', type=int, default=20)
    parser.add_argument('--subsample', type=float, default=0.9)
    parser.add_argument('--colsample-bytree', type=float, default=0.9)
    parser.add_argument('--reg-alpha', type=float, default=0.0)
    parser.add_argument('--reg-lambda', type=float, default=0.0)
    parser.add_argument('--n-jobs', type=int, default=1)
    parser.add_argument('--random-state', type=int, default=42)
    return parser.parse_args()


def main() -> None:
    args = parse_args()
    args.output_dir.mkdir(parents=True, exist_ok=True)

    all_rows = helpers.load_rows(args.input)
    temporal_windows_ms = helpers.parse_temporal_windows(args.temporal_windows_ms)
    base_feature_names = [
        name for name in helpers.ALL_FEATURE_NAMES if not (args.exclude_target_stability and name == 'max_target_stability_seconds')
    ]
    base_feature_names = helpers.filter_feature_names(base_feature_names, args.exclude_head_motion)
    feature_names = helpers.build_feature_names(base_feature_names, args.feature_mode, temporal_windows_ms)
    feature_names = helpers.filter_feature_names(feature_names, args.exclude_head_motion)

    context_rows_by_run = helpers.rows_grouped_by_run(all_rows)
    rows = [row for row in all_rows if row.get('weak_label') in helpers.LABEL_TO_INDEX]
    feature_cache = helpers.precompute_feature_cache(
        rows,
        rows_by_run=context_rows_by_run,
        base_feature_names=base_feature_names,
        feature_names=feature_names,
        feature_mode=args.feature_mode,
        temporal_windows_ms=temporal_windows_ms,
    )

    x_full = np.asarray([feature_cache[id(row)] for row in rows], dtype=np.float32)
    y_full = np.asarray([helpers.LABEL_TO_INDEX[row['weak_label']] for row in rows], dtype=np.int32)

    model = LGBMClassifier(
        objective='multiclass',
        num_class=len(helpers.LABELS),
        class_weight='balanced',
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
    model.fit(x_full, y_full)

    code = m2c.export_to_c_sharp(model, class_name='IntentLightGbmModel', namespace='IntentModel.Generated')
    out_cs = args.output_dir / 'IntentLightGbmModel.cs'
    out_cs.write_text(code, encoding='utf-8')

    metadata = {
        'input': str(args.input),
        'output_cs': str(out_cs),
        'feature_count': len(feature_names),
        'training_rows': len(rows),
        'labels': helpers.LABELS,
        'feature_names': feature_names,
        'feature_mode': args.feature_mode,
        'temporal_windows_ms': temporal_windows_ms,
        'code_bytes': out_cs.stat().st_size,
        'code_lines': sum(1 for _ in out_cs.open('r', encoding='utf-8')),
    }
    (args.output_dir / 'summary.json').write_text(json.dumps(metadata, indent=2), encoding='utf-8')

    print(json.dumps(metadata, indent=2))


if __name__ == '__main__':
    main()
