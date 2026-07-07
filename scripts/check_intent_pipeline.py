#!/usr/bin/env python3
"""Quick integrity checks for intent-signal + state-transition logging.

Checks a single run's logcat and reports PASS/WARN/FAIL for:
  - TRIAL_MARKER phase lifecycle
  - TRIAL_HAND_METRIC presence + required governor fields
  - intent/speed value sanity
  - GOV_MODE_CHANGE init/transition logging
"""

from __future__ import annotations

import argparse
import re
import sys
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
from statistics import median
from typing import Dict, Iterable, List, Optional, Tuple


TRIAL_MARKER_TOKEN = "TRIAL_MARKER,"
TRIAL_HAND_METRIC_TOKEN = "TRIAL_HAND_METRIC,"
TRIAL_HAND_FEATURE_TOKEN = "TRIAL_HAND_FEATURE,"
GOV_MODE_CHANGE_TOKEN = "GOV_MODE_CHANGE,"

VALID_STATES = {"Idle", "Approach", "Active"}


@dataclass(frozen=True)
class CheckOutcome:
    name: str
    status: str  # PASS | WARN | FAIL
    detail: str


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Run quick pass/fail checks for the intent-governor logging pipeline."
    )
    parser.add_argument("run_id", help="Run ID (matches logs/logcat/<run_id>.log).")
    parser.add_argument(
        "--logcat",
        type=Path,
        default=None,
        help="Optional explicit path to logcat file.",
    )
    parser.add_argument(
        "--min-transitions",
        type=int,
        default=1,
        help="Expected minimum number of GOV_MODE_CHANGE transition events (default: 1).",
    )
    parser.add_argument(
        "--allow-zero-transitions",
        action="store_true",
        help="Do not fail if no transition events are present.",
    )
    parser.add_argument(
        "--min-active-phase-speed-mps",
        type=float,
        default=0.05,
        help="Warn if Reach/Interaction median instant speed is below this threshold.",
    )
    return parser.parse_args()


def parse_payload(payload: str) -> Dict[str, str]:
    parsed: Dict[str, str] = {}
    for token in payload.split(","):
        if "=" not in token:
            continue
        key, value = token.split("=", 1)
        parsed[key.strip()] = value.strip()
    return parsed


def parse_float(value: Optional[str]) -> Optional[float]:
    if value is None:
        return None
    text = value.strip()
    if not text:
        return None
    try:
        return float(text)
    except ValueError:
        return None


def parse_int(value: Optional[str]) -> Optional[int]:
    if value is None:
        return None
    text = value.strip()
    if not text:
        return None
    try:
        return int(text)
    except ValueError:
        try:
            return int(float(text))
        except ValueError:
            return None


def status_priority(status: str) -> int:
    order = {"PASS": 0, "WARN": 1, "FAIL": 2}
    return order.get(status, 2)


def main() -> int:
    args = parse_args()
    root_dir = Path(__file__).resolve().parents[1]
    logcat_path = args.logcat or (root_dir / "logs" / "logcat" / f"{args.run_id}.log")

    if not logcat_path.exists():
        print(f"FAIL: logcat not found: {logcat_path}", file=sys.stderr)
        return 2

    marker_rows: List[Dict[str, str]] = []
    hand_rows: List[Dict[str, str]] = []
    hand_feature_rows: List[Dict[str, str]] = []
    gov_rows: List[Dict[str, str]] = []

    with logcat_path.open("r", encoding="utf-8", errors="replace") as f:
        for line in f:
            marker_idx = line.find(TRIAL_MARKER_TOKEN)
            if marker_idx >= 0:
                marker_rows.append(parse_payload(line[marker_idx + len(TRIAL_MARKER_TOKEN) :].strip()))
                continue

            hand_idx = line.find(TRIAL_HAND_METRIC_TOKEN)
            if hand_idx >= 0:
                hand_rows.append(parse_payload(line[hand_idx + len(TRIAL_HAND_METRIC_TOKEN) :].strip()))
                continue

            hand_feature_idx = line.find(TRIAL_HAND_FEATURE_TOKEN)
            if hand_feature_idx >= 0:
                hand_feature_rows.append(parse_payload(line[hand_feature_idx + len(TRIAL_HAND_FEATURE_TOKEN) :].strip()))
                continue

            gov_idx = line.find(GOV_MODE_CHANGE_TOKEN)
            if gov_idx >= 0:
                gov_rows.append(parse_payload(line[gov_idx + len(GOV_MODE_CHANGE_TOKEN) :].strip()))

    outcomes: List[CheckOutcome] = []

    # 1) Marker lifecycle sanity.
    marker_events = Counter((row.get("event") or "none") for row in marker_rows)
    required_marker_events = ["trial_start", "phase_start", "phase_end", "trial_end"]
    missing_marker = [event for event in required_marker_events if marker_events[event] <= 0]
    if missing_marker:
        outcomes.append(
            CheckOutcome(
                name="marker_lifecycle",
                status="FAIL",
                detail=f"Missing required TRIAL_MARKER events: {missing_marker}",
            )
        )
    else:
        outcomes.append(
            CheckOutcome(
                name="marker_lifecycle",
                status="PASS",
                detail=(
                    f"markers={len(marker_rows)} "
                    f"(trial_start={marker_events['trial_start']}, phase_start={marker_events['phase_start']}, "
                    f"phase_end={marker_events['phase_end']}, trial_end={marker_events['trial_end']})"
                ),
            )
        )

    # 2) Hand metric presence + required fields.
    if not hand_rows:
        outcomes.append(
            CheckOutcome(
                name="hand_metric_presence",
                status="FAIL",
                detail="No TRIAL_HAND_METRIC rows found.",
            )
        )
    else:
        outcomes.append(
            CheckOutcome(
                name="hand_metric_presence",
                status="PASS",
                detail=f"TRIAL_HAND_METRIC rows={len(hand_rows)}",
            )
        )

    required_hand_fields = {
        "governor_state",
        "left_intent_proxy",
        "right_intent_proxy",
        "max_intent_proxy",
        "instant_max_speed_mps",
        "instant_max_intent_proxy",
    }
    missing_field_count = 0
    for row in hand_rows:
        for key in required_hand_fields:
            if key not in row:
                missing_field_count += 1
    if missing_field_count > 0:
        outcomes.append(
            CheckOutcome(
                name="hand_metric_fields",
                status="FAIL",
                detail=f"Missing required intent/governor fields in {missing_field_count} row-key checks.",
            )
        )
    else:
        outcomes.append(
            CheckOutcome(
                name="hand_metric_fields",
                status="PASS",
                detail=f"All required intent/governor fields present ({sorted(required_hand_fields)}).",
            )
        )

    companion_feature_fields = {
        "left_speed_mps",
        "right_speed_mps",
        "left_interaction_evidence",
        "right_interaction_evidence",
        "left_target_stability_seconds",
        "right_target_stability_seconds",
    }
    if not hand_feature_rows:
        outcomes.append(
            CheckOutcome(
                name="hand_feature_companion",
                status="WARN",
                detail="No TRIAL_HAND_FEATURE rows found. Extended predictor features may be missing or logcat-truncated.",
            )
        )
    else:
        missing_companion_count = 0
        for row in hand_feature_rows:
            for key in companion_feature_fields:
                if key not in row:
                    missing_companion_count += 1

        if missing_companion_count > 0:
            outcomes.append(
                CheckOutcome(
                    name="hand_feature_companion",
                    status="WARN",
                    detail=(
                        f"TRIAL_HAND_FEATURE rows={len(hand_feature_rows)}, "
                        f"missing field checks={missing_companion_count}"
                    ),
                )
            )
        else:
            outcomes.append(
                CheckOutcome(
                    name="hand_feature_companion",
                    status="PASS",
                    detail=f"TRIAL_HAND_FEATURE rows={len(hand_feature_rows)} with required extended feature fields present.",
                )
            )

    # 3) Value sanity checks.
    max_intent_values = [parse_float(row.get("max_intent_proxy")) for row in hand_rows]
    inst_intent_values = [parse_float(row.get("instant_max_intent_proxy")) for row in hand_rows]
    inst_speed_values = [parse_float(row.get("instant_max_speed_mps")) for row in hand_rows]
    governor_states = [row.get("governor_state", "none") for row in hand_rows]

    invalid_intent = [
        value
        for value in max_intent_values + inst_intent_values
        if value is not None and (value < -1e-5 or value > 1.00001)
    ]
    invalid_speed = [value for value in inst_speed_values if value is not None and value < -1e-6]
    invalid_states = sorted({state for state in governor_states if state not in VALID_STATES})

    if invalid_intent or invalid_speed or invalid_states:
        outcomes.append(
            CheckOutcome(
                name="signal_value_sanity",
                status="FAIL",
                detail=(
                    f"invalid_intent_count={len(invalid_intent)}, "
                    f"invalid_speed_count={len(invalid_speed)}, "
                    f"invalid_states={invalid_states}"
                ),
            )
        )
    else:
        intent_vals = [v for v in max_intent_values if v is not None]
        speed_vals = [v for v in inst_speed_values if v is not None]
        outcomes.append(
            CheckOutcome(
                name="signal_value_sanity",
                status="PASS",
                detail=(
                    f"intent_range=[{min(intent_vals):.4f}, {max(intent_vals):.4f}] "
                    f"speed_range=[{min(speed_vals):.4f}, {max(speed_vals):.4f}]"
                    if intent_vals and speed_vals
                    else "Values parsed but ranges unavailable."
                ),
            )
        )

    # 4) Active-phase motion sanity (warning only).
    active_phase_speeds = [
        parse_float(row.get("instant_max_speed_mps"))
        for row in hand_rows
        if (row.get("phase") or "") in {"Reach", "Interaction"}
    ]
    active_phase_speeds = [value for value in active_phase_speeds if value is not None]
    if active_phase_speeds:
        active_median = median(active_phase_speeds)
        if active_median < args.min_active_phase_speed_mps:
            outcomes.append(
                CheckOutcome(
                    name="active_phase_motion_signal",
                    status="WARN",
                    detail=(
                        f"Median active-phase speed={active_median:.4f} m/s < "
                        f"{args.min_active_phase_speed_mps:.4f} m/s threshold."
                    ),
                )
            )
        else:
            outcomes.append(
                CheckOutcome(
                    name="active_phase_motion_signal",
                    status="PASS",
                    detail=f"Median active-phase speed={active_median:.4f} m/s",
                )
            )
    else:
        outcomes.append(
            CheckOutcome(
                name="active_phase_motion_signal",
                status="WARN",
                detail="No Reach/Interaction hand-metric rows found.",
            )
        )

    # 5) Governor mode logs.
    if not gov_rows:
        outcomes.append(
            CheckOutcome(
                name="governor_mode_logs",
                status="FAIL",
                detail="No GOV_MODE_CHANGE rows found.",
            )
        )
    else:
        gov_event_counts = Counter((row.get("event") or "none") for row in gov_rows)
        has_init = gov_event_counts["init"] > 0
        transitions = [row for row in gov_rows if (row.get("event") or "") == "transition"]
        transition_count = len(transitions)

        if not has_init:
            outcomes.append(
                CheckOutcome(
                    name="governor_init_event",
                    status="FAIL",
                    detail="Missing GOV_MODE_CHANGE init event.",
                )
            )
        else:
            outcomes.append(
                CheckOutcome(
                    name="governor_init_event",
                    status="PASS",
                    detail=f"init_events={gov_event_counts['init']}",
                )
            )

        transition_min_required = 0 if args.allow_zero_transitions else max(0, args.min_transitions)
        if transition_count < transition_min_required:
            outcomes.append(
                CheckOutcome(
                    name="governor_transition_events",
                    status="FAIL",
                    detail=f"transition_events={transition_count}, required>={transition_min_required}",
                )
            )
        else:
            outcomes.append(
                CheckOutcome(
                    name="governor_transition_events",
                    status="PASS",
                    detail=f"transition_events={transition_count}",
                )
            )

        # Validate from/to state values and monotonic elapsed_ms.
        invalid_from_to = 0
        elapsed_values: List[int] = []
        for row in transitions:
            from_state = row.get("from")
            to_state = row.get("to")
            if from_state not in VALID_STATES or to_state not in VALID_STATES:
                invalid_from_to += 1
            elapsed = parse_int(row.get("elapsed_ms"))
            if elapsed is not None:
                elapsed_values.append(elapsed)

        if invalid_from_to > 0:
            outcomes.append(
                CheckOutcome(
                    name="governor_transition_state_values",
                    status="FAIL",
                    detail=f"Invalid from/to states found in {invalid_from_to} transition rows.",
                )
            )
        else:
            outcomes.append(
                CheckOutcome(
                    name="governor_transition_state_values",
                    status="PASS",
                    detail="All transition from/to states valid.",
                )
            )

        monotonic_ok = all(b >= a for a, b in zip(elapsed_values, elapsed_values[1:]))
        if elapsed_values and not monotonic_ok:
            outcomes.append(
                CheckOutcome(
                    name="governor_transition_time_order",
                    status="WARN",
                    detail="Transition elapsed_ms values are not monotonic (log ordering issue).",
                )
            )
        else:
            outcomes.append(
                CheckOutcome(
                    name="governor_transition_time_order",
                    status="PASS",
                    detail="Transition elapsed_ms ordering is monotonic.",
                )
            )

    print(f"Run: {args.run_id}")
    print(f"Logcat: {logcat_path}")
    print()
    print("Intent Pipeline Checks:")
    for outcome in outcomes:
        print(f"  [{outcome.status}] {outcome.name}: {outcome.detail}")

    worst = max((status_priority(outcome.status) for outcome in outcomes), default=0)
    if worst >= status_priority("FAIL"):
        verdict = "NO-GO"
        code = 2
    elif worst >= status_priority("WARN"):
        verdict = "GO (WITH WARNINGS)"
        code = 0
    else:
        verdict = "GO"
        code = 0

    print()
    print(f"Overall: {verdict}")
    return code


if __name__ == "__main__":
    raise SystemExit(main())
