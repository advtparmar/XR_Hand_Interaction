#!/usr/bin/env python3
"""Validate intent-signal behavior and state-transition quality for a run.

This script is stricter than check_intent_pipeline.py:
- It verifies that intent features are present in TRIAL_HAND_METRIC rows.
- It checks whether active phases (Reach/Interaction) show stronger intent than idle phases.
- It checks governor-state alignment with phase semantics.
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass
from pathlib import Path
from statistics import median
from typing import Dict, List, Optional, Sequence, Tuple


TRIAL_HAND_METRIC_TOKEN = "TRIAL_HAND_METRIC,"

IDLE_STATES = {"Idle_OnScreen", "Idle_Peripheral"}
ACTIVE_STATES = {"Reach", "Interaction"}
VALID_GOVERNOR_STATES = {"Idle", "Approach", "Active"}


@dataclass(frozen=True)
class Outcome:
    name: str
    status: str  # PASS | WARN | FAIL
    detail: str


@dataclass(frozen=True)
class Sample:
    phase: str
    intent: float
    speed: float
    governor_state: str


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Validate intent behavior and state transitions for one run."
    )
    parser.add_argument("run_id", help="Run ID (matches logs/logcat/<run_id>.log).")
    parser.add_argument(
        "--logcat",
        type=Path,
        default=None,
        help="Optional explicit path to logcat file.",
    )
    parser.add_argument(
        "--min-active-idle-intent-delta",
        type=float,
        default=0.05,
        help="Minimum median(active intent - idle intent) target.",
    )
    parser.add_argument(
        "--min-active-idle-speed-delta-mps",
        type=float,
        default=0.05,
        help="Minimum median(active speed - idle speed) target (m/s).",
    )
    parser.add_argument(
        "--min-idle-idle-state-ratio",
        type=float,
        default=0.50,
        help="Minimum fraction of Idle governor state during idle phases.",
    )
    parser.add_argument(
        "--min-active-nonidle-state-ratio",
        type=float,
        default=0.60,
        help="Minimum fraction of Approach/Active states during active phases.",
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


def parse_float(value: Optional[str], default: float = 0.0) -> float:
    if value is None:
        return default
    text = value.strip()
    if not text:
        return default
    try:
        return float(text)
    except ValueError:
        return default


def phase_bucket(phase_name: str) -> str:
    if phase_name in IDLE_STATES:
        return "idle"
    if phase_name in ACTIVE_STATES:
        return "active"
    name = phase_name.lower()
    if "idle" in name:
        return "idle"
    if "reach" in name or "interaction" in name:
        return "active"
    return "other"


def summarize_median(values: Sequence[float]) -> float:
    return median(values) if values else 0.0


def status_rank(status: str) -> int:
    order = {"PASS": 0, "WARN": 1, "FAIL": 2}
    return order.get(status, 2)


def main() -> int:
    args = parse_args()
    root_dir = Path(__file__).resolve().parents[1]
    logcat_path = args.logcat or (root_dir / "logs" / "logcat" / f"{args.run_id}.log")

    if not logcat_path.exists():
        print(f"FAIL: logcat not found: {logcat_path}")
        return 2

    rows: List[Dict[str, str]] = []
    with logcat_path.open("r", encoding="utf-8", errors="replace") as f:
        for line in f:
            idx = line.find(TRIAL_HAND_METRIC_TOKEN)
            if idx < 0:
                continue
            payload = line[idx + len(TRIAL_HAND_METRIC_TOKEN) :].strip()
            row = parse_payload(payload)
            if row.get("event") not in {"sample", None, ""}:
                continue
            rows.append(row)

    outcomes: List[Outcome] = []

    if not rows:
        outcomes.append(Outcome("hand_metric_rows", "FAIL", "No TRIAL_HAND_METRIC rows found."))
        print_results(args.run_id, logcat_path, outcomes)
        return 2

    outcomes.append(Outcome("hand_metric_rows", "PASS", f"rows={len(rows)}"))

    required_fields = {"max_intent_proxy", "governor_state"}
    missing_count = 0
    for row in rows:
        for key in required_fields:
            if key not in row:
                missing_count += 1
    if missing_count > 0:
        outcomes.append(
            Outcome(
                "required_fields",
                "FAIL",
                f"Missing required fields in {missing_count} row-key checks (expected {sorted(required_fields)}).",
            )
        )
        print_results(args.run_id, logcat_path, outcomes)
        return 2

    outcomes.append(Outcome("required_fields", "PASS", f"present={sorted(required_fields)}"))

    samples: List[Sample] = []
    for row in rows:
        phase = row.get("phase", "none")
        intent = parse_float(row.get("instant_max_intent_proxy"), default=parse_float(row.get("max_intent_proxy"), default=0.0))
        speed = parse_float(row.get("instant_max_speed_mps"), default=0.0)

        # Backward compatibility for runs without instant speed field.
        if "instant_max_speed_mps" not in row:
            left_speed = parse_float(row.get("left_speed_mps"), default=0.0)
            right_speed = parse_float(row.get("right_speed_mps"), default=0.0)
            speed = max(left_speed, right_speed)

        governor_state = row.get("governor_state", "none")
        samples.append(Sample(phase=phase, intent=intent, speed=speed, governor_state=governor_state))

    invalid_states = sorted({s.governor_state for s in samples if s.governor_state not in VALID_GOVERNOR_STATES})
    if invalid_states:
        outcomes.append(Outcome("governor_state_values", "FAIL", f"Invalid states: {invalid_states}"))
    else:
        outcomes.append(Outcome("governor_state_values", "PASS", "All governor_state values valid."))

    idle = [s for s in samples if phase_bucket(s.phase) == "idle"]
    active = [s for s in samples if phase_bucket(s.phase) == "active"]

    if not idle or not active:
        outcomes.append(
            Outcome(
                "phase_coverage",
                "FAIL",
                f"Need both idle and active samples. idle={len(idle)}, active={len(active)}",
            )
        )
        print_results(args.run_id, logcat_path, outcomes)
        return 2

    outcomes.append(Outcome("phase_coverage", "PASS", f"idle={len(idle)}, active={len(active)}"))

    idle_intent_median = summarize_median([s.intent for s in idle])
    active_intent_median = summarize_median([s.intent for s in active])
    intent_delta = active_intent_median - idle_intent_median

    if intent_delta >= args.min_active_idle_intent_delta:
        outcomes.append(
            Outcome(
                "intent_separation",
                "PASS",
                f"active-idle median intent delta={intent_delta:.4f}",
            )
        )
    elif intent_delta > 0.0:
        outcomes.append(
            Outcome(
                "intent_separation",
                "WARN",
                f"active-idle median intent delta={intent_delta:.4f} (below target {args.min_active_idle_intent_delta:.4f})",
            )
        )
    else:
        outcomes.append(
            Outcome(
                "intent_separation",
                "FAIL",
                f"active-idle median intent delta={intent_delta:.4f} (expected > 0)",
            )
        )

    idle_speed_median = summarize_median([s.speed for s in idle])
    active_speed_median = summarize_median([s.speed for s in active])
    speed_delta = active_speed_median - idle_speed_median

    if speed_delta >= args.min_active_idle_speed_delta_mps:
        outcomes.append(
            Outcome(
                "speed_separation",
                "PASS",
                f"active-idle median speed delta={speed_delta:.4f} m/s",
            )
        )
    elif speed_delta > 0.0:
        outcomes.append(
            Outcome(
                "speed_separation",
                "WARN",
                f"active-idle median speed delta={speed_delta:.4f} m/s (below target {args.min_active_idle_speed_delta_mps:.4f})",
            )
        )
    else:
        outcomes.append(
            Outcome(
                "speed_separation",
                "FAIL",
                f"active-idle median speed delta={speed_delta:.4f} m/s (expected > 0)",
            )
        )

    idle_idle_ratio = (
        sum(1 for s in idle if s.governor_state == "Idle") / len(idle)
        if idle else 0.0
    )
    active_non_idle_ratio = (
        sum(1 for s in active if s.governor_state in {"Approach", "Active"}) / len(active)
        if active else 0.0
    )

    if idle_idle_ratio >= args.min_idle_idle_state_ratio:
        outcomes.append(Outcome("idle_state_alignment", "PASS", f"idle_idle_ratio={idle_idle_ratio:.3f}"))
    else:
        outcomes.append(
            Outcome(
                "idle_state_alignment",
                "WARN",
                f"idle_idle_ratio={idle_idle_ratio:.3f} (target >= {args.min_idle_idle_state_ratio:.3f})",
            )
        )

    if active_non_idle_ratio >= args.min_active_nonidle_state_ratio:
        outcomes.append(Outcome("active_state_alignment", "PASS", f"active_nonidle_ratio={active_non_idle_ratio:.3f}"))
    else:
        outcomes.append(
            Outcome(
                "active_state_alignment",
                "WARN",
                f"active_nonidle_ratio={active_non_idle_ratio:.3f} (target >= {args.min_active_nonidle_state_ratio:.3f})",
            )
        )

    transition_count = 0
    previous_state: Optional[str] = None
    for sample in samples:
        if previous_state is not None and sample.governor_state != previous_state:
            transition_count += 1
        previous_state = sample.governor_state

    if transition_count > 0:
        outcomes.append(Outcome("state_transition_presence", "PASS", f"transitions={transition_count}"))
    else:
        outcomes.append(Outcome("state_transition_presence", "FAIL", "No state transitions observed."))

    print_results(args.run_id, logcat_path, outcomes)
    worst = max((status_rank(o.status) for o in outcomes), default=0)
    return 2 if worst >= status_rank("FAIL") else 0


def print_results(run_id: str, logcat_path: Path, outcomes: Sequence[Outcome]) -> None:
    print(f"Run: {run_id}")
    print(f"Logcat: {logcat_path}")
    print()
    print("Intent Behavior Validation:")
    for outcome in outcomes:
        print(f"  [{outcome.status}] {outcome.name}: {outcome.detail}")

    worst = max((status_rank(o.status) for o in outcomes), default=0)
    if worst >= status_rank("FAIL"):
        verdict = "NO-GO"
    elif worst >= status_rank("WARN"):
        verdict = "GO (WITH WARNINGS)"
    else:
        verdict = "GO"
    print()
    print(f"Overall: {verdict}")


if __name__ == "__main__":
    raise SystemExit(main())

