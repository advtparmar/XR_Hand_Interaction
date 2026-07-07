#!/usr/bin/env python3
"""Train a dependency-free multiclass logistic baseline for intent state estimation."""

from __future__ import annotations

import argparse
import csv
import json
import math
import random
from collections import Counter, defaultdict, deque
from pathlib import Path
from typing import Dict, Iterable, List, Sequence, Tuple


ROOT_DIR = Path("/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project")
DEFAULT_INPUT = ROOT_DIR / "analysis" / "intent_model" / "training_table_v1_labeled.csv"
DEFAULT_OUTPUT_DIR = ROOT_DIR / "analysis" / "intent_model" / "logreg_baseline_v1"
LABELS = ["Idle", "Approach", "Active"]
LABEL_TO_INDEX = {label: idx for idx, label in enumerate(LABELS)}

# Keep the baseline tied to the raw feature family, not the current heuristic outputs.
ALL_FEATURE_NAMES = [
    "tracked_fraction",
    "target_fraction",
    "both_tracked_flag",
    "both_has_target_flag",
    "max_speed_mps",
    "speed_abs_diff_mps",
    "speed_balance",
    "min_nearest_target_distance_m",
    "mean_nearest_target_distance_m",
    "target_distance_abs_diff_m",
    "max_positive_approach_rate_mps",
    "min_approach_rate_mps",
    "approach_rate_abs_diff_mps",
    "max_hand_gaze_alignment",
    "max_target_gaze_alignment",
    "max_interaction_evidence",
    "max_target_stability_seconds",
    "head_linear_speed_mps",
    "head_angular_speed_dps",
    "time_since_any_target_ms",
    "time_since_interaction_ms",
]


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Train a multiclass logistic-regression intent baseline with leave-one-run-out evaluation."
    )
    parser.add_argument(
        "--input",
        type=Path,
        default=DEFAULT_INPUT,
        help="Combined labeled training dataset CSV.",
    )
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=DEFAULT_OUTPUT_DIR,
        help="Directory for metrics, predictions, and trained model artifacts.",
    )
    parser.add_argument("--epochs", type=int, default=350, help="Full-batch gradient descent epochs.")
    parser.add_argument("--learning-rate", type=float, default=0.25, help="Gradient descent learning rate.")
    parser.add_argument("--l2", type=float, default=1e-3, help="L2 regularization weight.")
    parser.add_argument(
        "--exclude-target-stability",
        action="store_true",
        help="Drop max_target_stability_seconds from the feature set.",
    )
    parser.add_argument(
        "--exclude-head-motion",
        action="store_true",
        help="Drop instantaneous and temporal head-motion features from the feature set.",
    )
    parser.add_argument(
        "--feature-mode",
        choices=["instantaneous", "temporal"],
        default="instantaneous",
        help="Use current-sample features only or add rolling temporal-window features.",
    )
    parser.add_argument(
        "--temporal-windows-ms",
        default="300,600,1000",
        help="Comma-separated lookback windows for temporal features when --feature-mode=temporal.",
    )
    parser.add_argument(
        "--bootstrap-samples",
        type=int,
        default=500,
        help="Bootstrap resamples for 95%% confidence intervals over held-out predictions.",
    )
    return parser.parse_args()


def clamp_nonnegative(value: float) -> float:
    return value if value > 0.0 else 0.0


def parse_float(row: dict, key: str) -> float:
    value = row.get(key, "0")
    try:
        return float(value)
    except ValueError:
        return 0.0


def parse_int(row: dict, key: str) -> int:
    value = row.get(key, "0")
    try:
        return int(value)
    except ValueError:
        return 0


def row_to_feature_map(row: dict) -> Dict[str, float]:
    left_tracked = parse_int(row, "left_tracked")
    right_tracked = parse_int(row, "right_tracked")
    left_has_target = parse_int(row, "left_has_target")
    right_has_target = parse_int(row, "right_has_target")
    left_speed = parse_float(row, "left_speed_mps")
    right_speed = parse_float(row, "right_speed_mps")
    left_distance = parse_float(row, "left_nearest_target_distance_m")
    right_distance = parse_float(row, "right_nearest_target_distance_m")
    left_approach = parse_float(row, "left_approach_rate_mps")
    right_approach = parse_float(row, "right_approach_rate_mps")
    left_hand_gaze = parse_float(row, "left_hand_gaze_alignment")
    right_hand_gaze = parse_float(row, "right_hand_gaze_alignment")
    left_target_gaze = parse_float(row, "left_target_gaze_alignment")
    right_target_gaze = parse_float(row, "right_target_gaze_alignment")
    left_interaction = parse_float(row, "left_interaction_evidence")
    right_interaction = parse_float(row, "right_interaction_evidence")
    left_stability = parse_float(row, "left_target_stability_seconds")
    right_stability = parse_float(row, "right_target_stability_seconds")
    max_speed = parse_float(row, "max_speed_mps")
    head_linear_speed = parse_float(row, "head_linear_speed_mps")
    head_angular_speed = parse_float(row, "head_angular_speed_dps")

    tracked_fraction = 0.5 * (left_tracked + right_tracked)
    target_fraction = 0.5 * (left_has_target + right_has_target)
    min_distance = min(
        left_distance if left_has_target else 2.0,
        right_distance if right_has_target else 2.0,
    )
    mean_distance = 0.5 * (
        (left_distance if left_has_target else 2.0) +
        (right_distance if right_has_target else 2.0)
    )
    speed_abs_diff = abs(left_speed - right_speed)
    speed_balance = speed_abs_diff / max(left_speed + right_speed, 1e-4)
    target_distance_abs_diff = abs(
        (left_distance if left_has_target else 2.0) -
        (right_distance if right_has_target else 2.0)
    )
    approach_rate_abs_diff = abs(left_approach - right_approach)
    max_interaction = max(left_interaction, right_interaction)

    return {
        "left_tracked": float(left_tracked),
        "right_tracked": float(right_tracked),
        "left_has_target": float(left_has_target),
        "right_has_target": float(right_has_target),
        "left_speed_mps": left_speed,
        "right_speed_mps": right_speed,
        "left_nearest_target_distance_m": left_distance if left_has_target else 2.0,
        "right_nearest_target_distance_m": right_distance if right_has_target else 2.0,
        "left_approach_rate_mps": left_approach,
        "right_approach_rate_mps": right_approach,
        "left_hand_gaze_alignment": left_hand_gaze,
        "right_hand_gaze_alignment": right_hand_gaze,
        "left_target_gaze_alignment": left_target_gaze,
        "right_target_gaze_alignment": right_target_gaze,
        "left_interaction_evidence": left_interaction,
        "right_interaction_evidence": right_interaction,
        "tracked_fraction": tracked_fraction,
        "target_fraction": target_fraction,
        "both_tracked_flag": 1.0 if left_tracked and right_tracked else 0.0,
        "both_has_target_flag": 1.0 if left_has_target and right_has_target else 0.0,
        "max_speed_mps": max_speed,
        "speed_abs_diff_mps": speed_abs_diff,
        "speed_balance": speed_balance,
        "min_nearest_target_distance_m": min_distance,
        "mean_nearest_target_distance_m": mean_distance,
        "target_distance_abs_diff_m": target_distance_abs_diff,
        "max_positive_approach_rate_mps": max(clamp_nonnegative(left_approach), clamp_nonnegative(right_approach)),
        "min_approach_rate_mps": min(left_approach, right_approach),
        "approach_rate_abs_diff_mps": approach_rate_abs_diff,
        "max_hand_gaze_alignment": max(left_hand_gaze, right_hand_gaze),
        "max_target_gaze_alignment": max(left_target_gaze, right_target_gaze),
        "max_interaction_evidence": max_interaction,
        "max_target_stability_seconds": max(left_stability, right_stability),
        "head_linear_speed_mps": head_linear_speed,
        "head_angular_speed_dps": head_angular_speed,
    }


def row_to_features(row: dict, feature_names: Sequence[str]) -> List[float]:
    feature_map = row_to_feature_map(row)
    return [feature_map[name] for name in feature_names]


def feature_map_to_vector(feature_map: Dict[str, float], feature_names: Sequence[str]) -> List[float]:
    return [feature_map[name] for name in feature_names]


def load_rows(path: Path) -> List[dict]:
    if not path.exists():
        raise FileNotFoundError(f"Dataset not found: {path}")
    with path.open(newline="", encoding="utf-8") as handle:
        reader = csv.DictReader(handle)
        rows = list(reader)
    if not rows:
        raise ValueError(f"No rows found in {path}")
    return rows


def parse_temporal_windows(raw: str) -> List[int]:
    windows: List[int] = []
    for token in raw.split(","):
        token = token.strip()
        if not token:
            continue
        windows.append(int(token))
    windows = sorted(set(window for window in windows if window > 0))
    if not windows:
        raise ValueError("At least one positive temporal window is required.")
    return windows


def mean_of(items: Sequence[dict], key: str) -> float:
    return sum(item[key] for item in items) / len(items) if items else 0.0


def max_of(items: Sequence[dict], key: str) -> float:
    return max((item[key] for item in items), default=0.0)


def min_of(items: Sequence[dict], key: str) -> float:
    return min((item[key] for item in items), default=0.0)


def std_of(items: Sequence[dict], key: str) -> float:
    if not items:
        return 0.0
    values = [item[key] for item in items]
    avg = sum(values) / len(values)
    variance = sum((value - avg) ** 2 for value in values) / len(values)
    return math.sqrt(variance)


def positive_ratio_of(items: Sequence[dict], key: str, threshold: float) -> float:
    if not items:
        return 0.0
    hits = sum(1 for item in items if item[key] > threshold)
    return hits / len(items)


def slope_of(items: Sequence[dict], value_key: str, time_key: str = "mono_ms") -> float:
    if len(items) < 2:
        return 0.0
    first = items[0]
    last = items[-1]
    delta_time_ms = last[time_key] - first[time_key]
    if delta_time_ms <= 0:
        return 0.0
    return (last[value_key] - first[value_key]) / (delta_time_ms / 1000.0)


def build_feature_map(
    row: dict,
    rows_by_run: Dict[str, List[dict]],
    base_feature_names: Sequence[str],
    feature_mode: str,
    temporal_windows_ms: Sequence[int],
) -> Dict[str, float]:
    current_mono = parse_int(row, "mono_ms")
    run_rows = rows_by_run[row["run_id"]]
    window_items: List[dict] = []
    last_any_target_mono: int | None = None
    last_interaction_mono: int | None = None

    for candidate in run_rows:
        candidate_mono = parse_int(candidate, "mono_ms")
        if candidate_mono > current_mono:
            break
        candidate_features = row_to_feature_map(candidate)
        candidate_features["mono_ms"] = float(candidate_mono)
        window_items.append(candidate_features)
        if candidate_features["target_fraction"] > 0.0:
            last_any_target_mono = candidate_mono
        if candidate_features["max_interaction_evidence"] > 0.05:
            last_interaction_mono = candidate_mono

    instantaneous = window_items[-1]
    feature_map = dict(instantaneous)
    feature_map["time_since_any_target_ms"] = (
        float(current_mono - last_any_target_mono) if last_any_target_mono is not None else 5000.0
    )
    feature_map["time_since_interaction_ms"] = (
        float(current_mono - last_interaction_mono) if last_interaction_mono is not None else 5000.0
    )

    if feature_mode != "temporal":
        return {name: feature_map[name] for name in base_feature_names}

    for window_ms in temporal_windows_ms:
        lookback_start = current_mono - window_ms
        selected = [candidate for candidate in window_items if candidate["mono_ms"] >= lookback_start]

        suffix = f"w{window_ms}"
        feature_map[f"tracked_fraction_mean_{suffix}"] = mean_of(selected, "tracked_fraction")
        feature_map[f"target_fraction_mean_{suffix}"] = mean_of(selected, "target_fraction")
        feature_map[f"both_tracked_ratio_{suffix}"] = mean_of(selected, "both_tracked_flag")
        feature_map[f"both_target_ratio_{suffix}"] = mean_of(selected, "both_has_target_flag")
        feature_map[f"speed_mean_{suffix}"] = mean_of(selected, "max_speed_mps")
        feature_map[f"speed_max_{suffix}"] = max_of(selected, "max_speed_mps")
        feature_map[f"speed_std_{suffix}"] = std_of(selected, "max_speed_mps")
        feature_map[f"speed_slope_{suffix}"] = slope_of(selected, "max_speed_mps")
        feature_map[f"speed_abs_diff_mean_{suffix}"] = mean_of(selected, "speed_abs_diff_mps")
        feature_map[f"speed_balance_mean_{suffix}"] = mean_of(selected, "speed_balance")
        feature_map[f"approach_pos_mean_{suffix}"] = mean_of(selected, "max_positive_approach_rate_mps")
        feature_map[f"approach_pos_max_{suffix}"] = max_of(selected, "max_positive_approach_rate_mps")
        feature_map[f"approach_abs_diff_mean_{suffix}"] = mean_of(selected, "approach_rate_abs_diff_mps")
        feature_map[f"approach_pos_ratio_{suffix}"] = positive_ratio_of(selected, "max_positive_approach_rate_mps", 0.01)
        feature_map[f"interaction_mean_{suffix}"] = mean_of(selected, "max_interaction_evidence")
        feature_map[f"interaction_max_{suffix}"] = max_of(selected, "max_interaction_evidence")
        feature_map[f"interaction_active_ratio_{suffix}"] = positive_ratio_of(selected, "max_interaction_evidence", 0.25)
        feature_map[f"hand_gaze_mean_{suffix}"] = mean_of(selected, "max_hand_gaze_alignment")
        feature_map[f"target_gaze_mean_{suffix}"] = mean_of(selected, "max_target_gaze_alignment")
        feature_map[f"distance_min_{suffix}"] = min_of(selected, "min_nearest_target_distance_m")
        feature_map[f"distance_mean_{suffix}"] = mean_of(selected, "mean_nearest_target_distance_m")
        feature_map[f"head_linear_mean_{suffix}"] = mean_of(selected, "head_linear_speed_mps")
        feature_map[f"head_linear_max_{suffix}"] = max_of(selected, "head_linear_speed_mps")
        feature_map[f"head_angular_mean_{suffix}"] = mean_of(selected, "head_angular_speed_dps")
        feature_map[f"head_angular_max_{suffix}"] = max_of(selected, "head_angular_speed_dps")
        feature_map[f"target_recency_ms_{suffix}"] = (
            float(
                current_mono - max(
                    (int(item["mono_ms"]) for item in selected if item["target_fraction"] > 0.0),
                    default=lookback_start,
                )
            )
            if selected
            else float(window_ms)
        )
        feature_map[f"interaction_recency_ms_{suffix}"] = (
            float(
                current_mono - max(
                    (int(item["mono_ms"]) for item in selected if item["max_interaction_evidence"] > 0.05),
                    default=lookback_start,
                )
            )
            if selected
            else float(window_ms)
        )

    return feature_map


def build_feature_names(base_feature_names: Sequence[str], feature_mode: str, temporal_windows_ms: Sequence[int]) -> List[str]:
    feature_names = list(base_feature_names)
    if feature_mode != "temporal":
        return feature_names
    for window_ms in temporal_windows_ms:
        suffix = f"w{window_ms}"
        feature_names.extend(
            [
                f"tracked_fraction_mean_{suffix}",
                f"target_fraction_mean_{suffix}",
                f"both_tracked_ratio_{suffix}",
                f"both_target_ratio_{suffix}",
                f"speed_mean_{suffix}",
                f"speed_max_{suffix}",
                f"speed_std_{suffix}",
                f"speed_slope_{suffix}",
                f"speed_abs_diff_mean_{suffix}",
                f"speed_balance_mean_{suffix}",
                f"approach_pos_mean_{suffix}",
                f"approach_pos_max_{suffix}",
                f"approach_abs_diff_mean_{suffix}",
                f"approach_pos_ratio_{suffix}",
                f"interaction_mean_{suffix}",
                f"interaction_max_{suffix}",
                f"interaction_active_ratio_{suffix}",
                f"hand_gaze_mean_{suffix}",
                f"target_gaze_mean_{suffix}",
                f"distance_min_{suffix}",
                f"distance_mean_{suffix}",
                f"head_linear_mean_{suffix}",
                f"head_linear_max_{suffix}",
                f"head_angular_mean_{suffix}",
                f"head_angular_max_{suffix}",
                f"target_recency_ms_{suffix}",
                f"interaction_recency_ms_{suffix}",
            ]
        )
    return feature_names


def filter_feature_names(feature_names: Sequence[str], exclude_head_motion: bool) -> List[str]:
    if not exclude_head_motion:
        return list(feature_names)
    return [
        name
        for name in feature_names
        if not (
            name in {"head_linear_speed_mps", "head_angular_speed_dps"}
            or name.startswith("head_linear_")
            or name.startswith("head_angular_")
        )
    ]


def rows_grouped_by_run(rows: Sequence[dict]) -> Dict[str, List[dict]]:
    grouped: Dict[str, List[dict]] = defaultdict(list)
    for row in rows:
        grouped[row["run_id"]].append(row)
    for run_id in grouped:
        grouped[run_id].sort(key=lambda item: parse_int(item, "mono_ms"))
    return grouped


def precompute_feature_cache(
    rows: Sequence[dict],
    rows_by_run: Dict[str, List[dict]],
    base_feature_names: Sequence[str],
    feature_names: Sequence[str],
    feature_mode: str,
    temporal_windows_ms: Sequence[int],
) -> Dict[int, List[float]]:
    cache: Dict[int, List[float]] = {}
    max_window_ms = max(temporal_windows_ms) if feature_mode == "temporal" and temporal_windows_ms else 0

    for run_id, run_rows in rows_by_run.items():
        recent_items: deque[Dict[str, float]] = deque()
        row_index = {id(row): row for row in run_rows}
        last_any_target_mono: int | None = None
        last_interaction_mono: int | None = None

        for row in run_rows:
            current_mono = parse_int(row, "mono_ms")
            instantaneous = row_to_feature_map(row)
            instantaneous["mono_ms"] = float(current_mono)
            recent_items.append(instantaneous)

            while recent_items and current_mono - int(recent_items[0]["mono_ms"]) > max_window_ms:
                recent_items.popleft()

            if instantaneous["target_fraction"] > 0.0:
                last_any_target_mono = current_mono
            if instantaneous["max_interaction_evidence"] > 0.05:
                last_interaction_mono = current_mono

            feature_map = dict(instantaneous)
            feature_map["time_since_any_target_ms"] = (
                float(current_mono - last_any_target_mono) if last_any_target_mono is not None else 5000.0
            )
            feature_map["time_since_interaction_ms"] = (
                float(current_mono - last_interaction_mono) if last_interaction_mono is not None else 5000.0
            )

            if feature_mode == "temporal":
                recent_list = list(recent_items)
                for window_ms in temporal_windows_ms:
                    lookback_start = current_mono - window_ms
                    selected = [item for item in recent_list if item["mono_ms"] >= lookback_start]
                    suffix = f"w{window_ms}"
                    feature_map[f"tracked_fraction_mean_{suffix}"] = mean_of(selected, "tracked_fraction")
                    feature_map[f"target_fraction_mean_{suffix}"] = mean_of(selected, "target_fraction")
                    feature_map[f"both_tracked_ratio_{suffix}"] = mean_of(selected, "both_tracked_flag")
                    feature_map[f"both_target_ratio_{suffix}"] = mean_of(selected, "both_has_target_flag")
                    feature_map[f"speed_mean_{suffix}"] = mean_of(selected, "max_speed_mps")
                    feature_map[f"speed_max_{suffix}"] = max_of(selected, "max_speed_mps")
                    feature_map[f"speed_std_{suffix}"] = std_of(selected, "max_speed_mps")
                    feature_map[f"speed_slope_{suffix}"] = slope_of(selected, "max_speed_mps")
                    feature_map[f"speed_abs_diff_mean_{suffix}"] = mean_of(selected, "speed_abs_diff_mps")
                    feature_map[f"speed_balance_mean_{suffix}"] = mean_of(selected, "speed_balance")
                    feature_map[f"approach_pos_mean_{suffix}"] = mean_of(selected, "max_positive_approach_rate_mps")
                    feature_map[f"approach_pos_max_{suffix}"] = max_of(selected, "max_positive_approach_rate_mps")
                    feature_map[f"approach_abs_diff_mean_{suffix}"] = mean_of(selected, "approach_rate_abs_diff_mps")
                    feature_map[f"approach_pos_ratio_{suffix}"] = positive_ratio_of(selected, "max_positive_approach_rate_mps", 0.01)
                    feature_map[f"interaction_mean_{suffix}"] = mean_of(selected, "max_interaction_evidence")
                    feature_map[f"interaction_max_{suffix}"] = max_of(selected, "max_interaction_evidence")
                    feature_map[f"interaction_active_ratio_{suffix}"] = positive_ratio_of(selected, "max_interaction_evidence", 0.25)
                    feature_map[f"hand_gaze_mean_{suffix}"] = mean_of(selected, "max_hand_gaze_alignment")
                    feature_map[f"target_gaze_mean_{suffix}"] = mean_of(selected, "max_target_gaze_alignment")
                    feature_map[f"distance_min_{suffix}"] = min_of(selected, "min_nearest_target_distance_m")
                    feature_map[f"distance_mean_{suffix}"] = mean_of(selected, "mean_nearest_target_distance_m")
                    feature_map[f"head_linear_mean_{suffix}"] = mean_of(selected, "head_linear_speed_mps")
                    feature_map[f"head_linear_max_{suffix}"] = max_of(selected, "head_linear_speed_mps")
                    feature_map[f"head_angular_mean_{suffix}"] = mean_of(selected, "head_angular_speed_dps")
                    feature_map[f"head_angular_max_{suffix}"] = max_of(selected, "head_angular_speed_dps")
                    feature_map[f"target_recency_ms_{suffix}"] = (
                        float(
                            current_mono - max(
                                (int(item["mono_ms"]) for item in selected if item["target_fraction"] > 0.0),
                                default=lookback_start,
                            )
                        )
                        if selected
                        else float(window_ms)
                    )
                    feature_map[f"interaction_recency_ms_{suffix}"] = (
                        float(
                            current_mono - max(
                                (int(item["mono_ms"]) for item in selected if item["max_interaction_evidence"] > 0.05),
                                default=lookback_start,
                            )
                        )
                        if selected
                        else float(window_ms)
                    )

            if id(row) in row_index:
                cache[id(row)] = feature_map_to_vector(feature_map, feature_names)
    return cache


def mean(values: Sequence[float]) -> float:
    return sum(values) / len(values) if values else 0.0


def stdev(values: Sequence[float], avg: float) -> float:
    if not values:
        return 1.0
    variance = sum((value - avg) ** 2 for value in values) / len(values)
    std = math.sqrt(variance)
    return std if std > 1e-8 else 1.0


def compute_standardizer(samples: Sequence[List[float]]) -> Tuple[List[float], List[float]]:
    columns = list(zip(*samples))
    means = [mean(column) for column in columns]
    stds = [stdev(column, avg) for column, avg in zip(columns, means)]
    return means, stds


def standardize(samples: Sequence[List[float]], means: Sequence[float], stds: Sequence[float]) -> List[List[float]]:
    standardized: List[List[float]] = []
    for sample in samples:
        standardized.append([(value - avg) / std for value, avg, std in zip(sample, means, stds)])
    return standardized


def dot(left: Sequence[float], right: Sequence[float]) -> float:
    return sum(a * b for a, b in zip(left, right))


def softmax(logits: Sequence[float]) -> List[float]:
    max_logit = max(logits)
    exps = [math.exp(logit - max_logit) for logit in logits]
    total = sum(exps)
    return [value / total for value in exps]


class SoftmaxRegressor:
    def __init__(self, class_count: int, feature_count: int) -> None:
        self.class_count = class_count
        self.feature_count = feature_count
        self.weights = [[0.0 for _ in range(feature_count + 1)] for _ in range(class_count)]

    def predict_proba(self, sample: Sequence[float]) -> List[float]:
        extended = list(sample) + [1.0]
        logits = [dot(weight_row, extended) for weight_row in self.weights]
        return softmax(logits)

    def predict_index(self, sample: Sequence[float]) -> int:
        probabilities = self.predict_proba(sample)
        best_index = 0
        best_value = probabilities[0]
        for idx, value in enumerate(probabilities[1:], start=1):
            if value > best_value:
                best_index = idx
                best_value = value
        return best_index

    def train(
        self,
        samples: Sequence[List[float]],
        targets: Sequence[int],
        epochs: int,
        learning_rate: float,
        l2: float,
    ) -> None:
        class_counts = Counter(targets)
        total_rows = len(targets)
        class_weights = {
            idx: total_rows / (self.class_count * class_counts[idx]) for idx in range(self.class_count)
        }

        extended_samples = [list(sample) + [1.0] for sample in samples]

        for _ in range(epochs):
            gradients = [[0.0 for _ in range(self.feature_count + 1)] for _ in range(self.class_count)]

            for extended_sample, target in zip(extended_samples, targets):
                logits = [dot(weight_row, extended_sample) for weight_row in self.weights]
                probabilities = softmax(logits)
                sample_weight = class_weights[target]

                for class_index in range(self.class_count):
                    error = (probabilities[class_index] - (1.0 if class_index == target else 0.0)) * sample_weight
                    gradient_row = gradients[class_index]
                    for feature_index, feature_value in enumerate(extended_sample):
                        gradient_row[feature_index] += error * feature_value

            scale = 1.0 / len(samples)
            for class_index in range(self.class_count):
                for feature_index in range(self.feature_count):
                    gradients[class_index][feature_index] = (
                        gradients[class_index][feature_index] * scale
                        + l2 * self.weights[class_index][feature_index]
                    )
                gradients[class_index][self.feature_count] *= scale

            for class_index in range(self.class_count):
                for feature_index in range(self.feature_count + 1):
                    self.weights[class_index][feature_index] -= learning_rate * gradients[class_index][feature_index]


def confusion_counts(truth: Sequence[str], predicted: Sequence[str]) -> Dict[str, Dict[str, int]]:
    matrix = {label: {other: 0 for other in LABELS} for label in LABELS}
    for actual, guess in zip(truth, predicted):
        matrix[actual][guess] += 1
    return matrix


def precision_recall_f1(matrix: Dict[str, Dict[str, int]], label: str) -> Dict[str, float]:
    tp = matrix[label][label]
    fp = sum(matrix[other][label] for other in LABELS if other != label)
    fn = sum(matrix[label][other] for other in LABELS if other != label)
    precision = tp / (tp + fp) if tp + fp > 0 else 0.0
    recall = tp / (tp + fn) if tp + fn > 0 else 0.0
    f1 = (2.0 * precision * recall / (precision + recall)) if precision + recall > 0 else 0.0
    return {"precision": precision, "recall": recall, "f1": f1}


def metrics_from_predictions(truth: Sequence[str], predicted: Sequence[str]) -> Dict[str, object]:
    matrix = confusion_counts(truth, predicted)
    class_metrics = {label: precision_recall_f1(matrix, label) for label in LABELS}
    accuracy = sum(1 for actual, guess in zip(truth, predicted) if actual == guess) / len(truth)
    macro_f1 = sum(class_metrics[label]["f1"] for label in LABELS) / len(LABELS)
    return {
        "accuracy": accuracy,
        "macro_f1": macro_f1,
        "confusion_matrix": matrix,
        "class_metrics": class_metrics,
    }


def median(values: Sequence[float]) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    mid = len(ordered) // 2
    if len(ordered) % 2 == 1:
        return ordered[mid]
    return 0.5 * (ordered[mid - 1] + ordered[mid])


def quantile(values: Sequence[float], q: float) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    if len(ordered) == 1:
        return ordered[0]
    pos = q * (len(ordered) - 1)
    lo = int(math.floor(pos))
    hi = int(math.ceil(pos))
    if lo == hi:
        return ordered[lo]
    weight = pos - lo
    return ordered[lo] * (1.0 - weight) + ordered[hi] * weight


def bootstrap_metric_summary(
    truth: Sequence[str],
    predicted: Sequence[str],
    samples: int,
    seed: int = 42,
) -> Dict[str, float]:
    rng = random.Random(seed)
    paired = list(zip(truth, predicted))
    if not paired:
        return {
            "median_accuracy": 0.0,
            "median_macro_f1": 0.0,
            "ci95_accuracy_low": 0.0,
            "ci95_accuracy_high": 0.0,
            "ci95_macro_f1_low": 0.0,
            "ci95_macro_f1_high": 0.0,
        }

    accuracies: List[float] = []
    macro_f1s: List[float] = []
    sample_size = len(paired)
    for _ in range(samples):
        boot = [paired[rng.randrange(sample_size)] for _ in range(sample_size)]
        boot_truth = [item[0] for item in boot]
        boot_predicted = [item[1] for item in boot]
        metrics = metrics_from_predictions(boot_truth, boot_predicted)
        accuracies.append(float(metrics["accuracy"]))
        macro_f1s.append(float(metrics["macro_f1"]))

    return {
        "median_accuracy": median(accuracies),
        "median_macro_f1": median(macro_f1s),
        "ci95_accuracy_low": quantile(accuracies, 0.025),
        "ci95_accuracy_high": quantile(accuracies, 0.975),
        "ci95_macro_f1_low": quantile(macro_f1s, 0.025),
        "ci95_macro_f1_high": quantile(macro_f1s, 0.975),
    }


def fold_metric_summary(fold_rows: Sequence[dict], learned: bool) -> Dict[str, float]:
    accuracy_key = "learned_accuracy" if learned else "heuristic_accuracy"
    macro_f1_key = "learned_macro_f1" if learned else "heuristic_macro_f1"
    accuracies = [float(row[accuracy_key]) for row in fold_rows]
    macro_f1s = [float(row[macro_f1_key]) for row in fold_rows]
    return {
        "median_accuracy": median(accuracies),
        "median_macro_f1": median(macro_f1s),
        "min_accuracy": min(accuracies) if accuracies else 0.0,
        "max_accuracy": max(accuracies) if accuracies else 0.0,
        "min_macro_f1": min(macro_f1s) if macro_f1s else 0.0,
        "max_macro_f1": max(macro_f1s) if macro_f1s else 0.0,
    }


def heuristic_prediction(row: dict) -> str:
    state = row.get("governor_state", "Idle")
    return state if state in LABEL_TO_INDEX else "Idle"


def write_csv(path: Path, rows: Iterable[dict], fieldnames: Sequence[str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)


def train_full_model(
    rows: Sequence[dict],
    feature_cache: Dict[int, List[float]],
    feature_names: Sequence[str],
    epochs: int,
    learning_rate: float,
    l2: float,
) -> Tuple[SoftmaxRegressor, List[float], List[float]]:
    features = [feature_cache[id(row)] for row in rows]
    targets = [LABEL_TO_INDEX[row["weak_label"]] for row in rows]
    means, stds = compute_standardizer(features)
    standardized = standardize(features, means, stds)
    model = SoftmaxRegressor(class_count=len(LABELS), feature_count=len(feature_names))
    model.train(standardized, targets, epochs=epochs, learning_rate=learning_rate, l2=l2)
    return model, means, stds


def main() -> None:
    args = parse_args()
    all_rows = load_rows(args.input)
    args.output_dir.mkdir(parents=True, exist_ok=True)
    temporal_windows_ms = parse_temporal_windows(args.temporal_windows_ms)
    base_feature_names = [
        name for name in ALL_FEATURE_NAMES if not (args.exclude_target_stability and name == "max_target_stability_seconds")
    ]
    base_feature_names = filter_feature_names(base_feature_names, args.exclude_head_motion)
    feature_names = build_feature_names(base_feature_names, args.feature_mode, temporal_windows_ms)
    feature_names = filter_feature_names(feature_names, args.exclude_head_motion)
    context_rows_by_run = rows_grouped_by_run(all_rows)
    rows = [row for row in all_rows if row.get("weak_label") in LABEL_TO_INDEX]
    labeled_rows_by_run = rows_grouped_by_run(rows)
    feature_cache = precompute_feature_cache(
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

        model, means, stds = train_full_model(
            train_rows,
            feature_cache=feature_cache,
            feature_names=feature_names,
            epochs=args.epochs,
            learning_rate=args.learning_rate,
            l2=args.l2,
        )

        test_features = standardize([feature_cache[id(row)] for row in test_rows], means, stds)
        truth = [row["weak_label"] for row in test_rows]
        predicted = [LABELS[model.predict_index(sample)] for sample in test_features]
        heuristic = [heuristic_prediction(row) for row in test_rows]

        learned_metrics = metrics_from_predictions(truth, predicted)
        heuristic_metrics = metrics_from_predictions(truth, heuristic)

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

        for row, guess, heuristic_guess, sample in zip(test_rows, predicted, heuristic, test_features):
            probabilities = model.predict_proba(sample)
            prediction_rows.append(
                {
                    "run_id": row["run_id"],
                    "phase": row["phase"],
                    "weak_label": row["weak_label"],
                    "predicted_label": guess,
                    "heuristic_label": heuristic_guess,
                    "prob_idle": f"{probabilities[0]:.6f}",
                    "prob_approach": f"{probabilities[1]:.6f}",
                    "prob_active": f"{probabilities[2]:.6f}",
                    "max_speed_mps": row["max_speed_mps"],
                    "max_intent_proxy": row["max_intent_proxy"],
                    "governor_state": row["governor_state"],
                }
            )

    learned_truth = [row["weak_label"] for row in prediction_rows]
    learned_predicted = [row["predicted_label"] for row in prediction_rows]
    heuristic_predicted = [row["heuristic_label"] for row in prediction_rows]

    aggregate_learned = metrics_from_predictions(learned_truth, learned_predicted)
    aggregate_heuristic = metrics_from_predictions(learned_truth, heuristic_predicted)
    aggregate_learned_bootstrap = bootstrap_metric_summary(
        learned_truth,
        learned_predicted,
        samples=args.bootstrap_samples,
        seed=42,
    )
    aggregate_heuristic_bootstrap = bootstrap_metric_summary(
        learned_truth,
        heuristic_predicted,
        samples=args.bootstrap_samples,
        seed=43,
    )
    fold_learned_summary = fold_metric_summary(fold_rows, learned=True)
    fold_heuristic_summary = fold_metric_summary(fold_rows, learned=False)

    full_model, means, stds = train_full_model(
        rows,
        feature_cache=feature_cache,
        feature_names=feature_names,
        epochs=args.epochs,
        learning_rate=args.learning_rate,
        l2=args.l2,
    )

    model_artifact = {
        "feature_names": feature_names,
        "means": means,
        "stds": stds,
        "weights": full_model.weights,
        "labels": LABELS,
        "epochs": args.epochs,
        "learning_rate": args.learning_rate,
        "l2": args.l2,
        "feature_mode": args.feature_mode,
        "temporal_windows_ms": temporal_windows_ms,
        "training_rows": len(rows),
        "runs": sorted(labeled_rows_by_run),
    }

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
