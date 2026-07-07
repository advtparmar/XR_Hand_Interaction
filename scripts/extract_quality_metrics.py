#!/usr/bin/env python3
"""Extract TRIAL_QUALITY interaction-quality metrics from logcat for one run.

Outputs under logs/segments/<run_id>/:
  - <run_id>.quality_events.csv
  - <run_id>.quality_phase_summary.csv
  - <run_id>.quality_summary.csv

This extractor filters events to the run trial window when timing artifacts are
available, which reduces mismatches caused by leftover app sessions in logcat.
"""

from __future__ import annotations

import argparse
import csv
import re
from collections import Counter
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from statistics import mean, median
from typing import Dict, Iterable, List, Optional, Sequence, Tuple


TRIAL_QUALITY_TOKEN = "TRIAL_QUALITY,"
DISCOVERY_COUNT_RE = re.compile(r"count\s*=\s*(\d+)")


@dataclass(frozen=True)
class QualityEvent:
    utc_ms: int
    mono_ms: int
    elapsed_ms: int
    event: str
    protocol: str
    participant: str
    condition: str
    session_id: str
    phase: str
    phase_index: int
    governor_state: str
    target: str
    interactor: str
    success: int
    latency_ms: int
    error_code: str
    active_attempts: int
    quality_version: str


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description=(
            "Parse TRIAL_QUALITY rows from logcat and produce run + phase quality summaries."
        )
    )
    parser.add_argument("run_id", help="Run ID (logs/logcat/<run_id>.log).")
    parser.add_argument(
        "--logcat",
        type=Path,
        default=None,
        help="Optional explicit logcat path. Default: logs/logcat/<run_id>.log",
    )
    parser.add_argument(
        "--timing-csv",
        type=Path,
        default=None,
        help="Optional explicit timing CSV path. Default: logs/runs/<run_id>.trial_timing.csv",
    )
    parser.add_argument(
        "--runinfo",
        type=Path,
        default=None,
        help="Optional explicit runinfo path. Default: logs/runs/<run_id>.runinfo",
    )
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=None,
        help="Optional output dir. Default: logs/segments/<run_id>",
    )
    parser.add_argument(
        "--strict",
        action="store_true",
        help="Return non-zero if no TRIAL_QUALITY events are matched in the run window.",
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


def parse_int(value: Optional[str], default: int = 0) -> int:
    if value is None:
        return default
    text = value.strip()
    if not text:
        return default
    try:
        return int(text)
    except ValueError:
        try:
            return int(float(text))
        except ValueError:
            return default


def parse_float(value: Optional[str]) -> Optional[float]:
    if value is None:
        return None
    text = value.strip()
    if not text:
        return None
    try:
        out = float(text)
    except ValueError:
        return None
    if out != out:
        return None
    return out


def parse_timing_window_ms(timing_csv: Path) -> Tuple[int, int]:
    if not timing_csv.exists():
        raise FileNotFoundError(f"Timing CSV not found: {timing_csv}")

    by_event: Dict[str, int] = {}
    with timing_csv.open("r", encoding="utf-8", newline="") as f:
        reader = csv.DictReader(f)
        for row in reader:
            event = (row.get("event") or "").strip()
            epoch_ms_raw = (row.get("epoch_ms") or "").strip()
            if not event or not epoch_ms_raw:
                continue
            try:
                by_event[event] = int(epoch_ms_raw)
            except ValueError:
                continue

    start_ms = by_event.get("trial_sleep_start") or by_event.get("wrapper_start")
    end_ms = by_event.get("trial_sleep_end") or by_event.get("wrapper_end")
    if start_ms is None or end_ms is None:
        raise ValueError(
            "Could not determine trial window from timing CSV "
            "(need trial_sleep_start/trial_sleep_end or wrapper_start/wrapper_end)."
        )
    if end_ms <= start_ms:
        raise ValueError(f"Invalid timing window: start={start_ms}, end={end_ms}")
    return start_ms, end_ms


def parse_runinfo_window_ms(runinfo_path: Path) -> Tuple[int, int]:
    if not runinfo_path.exists():
        raise FileNotFoundError(f"Runinfo file not found: {runinfo_path}")

    values: Dict[str, str] = {}
    with runinfo_path.open("r", encoding="utf-8") as f:
        for line in f:
            text = line.strip()
            if not text or "=" not in text:
                continue
            key, value = text.split("=", 1)
            values[key.strip()] = value.strip()

    start_utc = values.get("start_utc")
    end_utc = values.get("end_utc")
    if not start_utc or not end_utc:
        raise ValueError(f"runinfo missing start_utc/end_utc: {runinfo_path}")

    start_ms = int(datetime.fromisoformat(start_utc.replace("Z", "+00:00")).timestamp() * 1000)
    end_ms = int(datetime.fromisoformat(end_utc.replace("Z", "+00:00")).timestamp() * 1000)
    if end_ms <= start_ms:
        raise ValueError(f"Invalid runinfo window: start={start_ms}, end={end_ms}")
    return start_ms, end_ms


def resolve_trial_window_ms(
    timing_csv: Path, runinfo_path: Path
) -> Tuple[Optional[Tuple[int, int]], str]:
    try:
        return parse_timing_window_ms(timing_csv), "trial_timing_csv"
    except Exception:
        pass

    try:
        return parse_runinfo_window_ms(runinfo_path), "runinfo"
    except Exception:
        pass

    return None, "none"


def utc_iso(epoch_ms: int) -> str:
    return datetime.fromtimestamp(epoch_ms / 1000.0, tz=timezone.utc).isoformat().replace("+00:00", "Z")


def percentile(values: Sequence[int], p: float) -> Optional[float]:
    if not values:
        return None
    arr = sorted(values)
    idx = int(round((len(arr) - 1) * p))
    return float(arr[idx])


def fmt(value: Optional[float], digits: int = 3) -> str:
    if value is None:
        return ""
    return f"{value:.{digits}f}"


def parse_quality_events(
    logcat_path: Path,
    trial_window: Optional[Tuple[int, int]],
) -> Tuple[List[QualityEvent], int, int]:
    if not logcat_path.exists():
        raise FileNotFoundError(f"Logcat not found: {logcat_path}")

    parse_error_count = 0
    filtered_outside_window = 0
    events: List[QualityEvent] = []

    start_ms = trial_window[0] if trial_window else None
    end_ms = trial_window[1] if trial_window else None

    with logcat_path.open("r", encoding="utf-8", errors="replace") as f:
        for line in f:
            idx = line.find(TRIAL_QUALITY_TOKEN)
            if idx < 0:
                continue

            kv = parse_payload(line[idx + len(TRIAL_QUALITY_TOKEN) :].strip())
            utc_ms = parse_int(kv.get("utc_ms"), default=-1)
            if utc_ms < 0:
                parse_error_count += 1
                continue

            if start_ms is not None and end_ms is not None and not (start_ms <= utc_ms <= end_ms):
                filtered_outside_window += 1
                continue

            events.append(
                QualityEvent(
                    utc_ms=utc_ms,
                    mono_ms=parse_int(kv.get("mono_ms"), default=0),
                    elapsed_ms=parse_int(kv.get("elapsed_ms"), default=0),
                    event=(kv.get("event") or "none").strip() or "none",
                    protocol=(kv.get("protocol") or "none").strip() or "none",
                    participant=(kv.get("participant") or "none").strip() or "none",
                    condition=(kv.get("condition") or "none").strip() or "none",
                    session_id=(kv.get("session_id") or "none").strip() or "none",
                    phase=(kv.get("phase") or "none").strip() or "none",
                    phase_index=parse_int(kv.get("phase_index"), default=-1),
                    governor_state=(kv.get("governor_state") or "none").strip() or "none",
                    target=(kv.get("target") or "none").strip() or "none",
                    interactor=(kv.get("interactor") or "none").strip() or "none",
                    success=parse_int(kv.get("success"), default=-1),
                    latency_ms=parse_int(kv.get("latency_ms"), default=-1),
                    error_code=(kv.get("error_code") or "none").strip() or "none",
                    active_attempts=parse_int(kv.get("active_attempts"), default=0),
                    quality_version=(kv.get("quality_version") or "none").strip() or "none",
                )
            )

    events.sort(key=lambda item: (item.utc_ms, item.event))
    return events, filtered_outside_window, parse_error_count


def safe_latency_list(events: Iterable[QualityEvent]) -> List[int]:
    out: List[int] = []
    for ev in events:
        if ev.latency_ms >= 0:
            out.append(ev.latency_ms)
    return out


def parse_discovery_count(error_code: str) -> Optional[int]:
    if not error_code:
        return None
    match = DISCOVERY_COUNT_RE.search(error_code)
    if not match:
        return None
    try:
        return int(match.group(1))
    except ValueError:
        return None


def aggregate_quality(events: Sequence[QualityEvent]) -> Dict[str, str]:
    event_counter = Counter(ev.event for ev in events)

    completion_events = [ev for ev in events if ev.event == "attempt_end" and ev.success == 1]
    failed_attempt_end = [ev for ev in events if ev.event == "attempt_end" and ev.success == 0]
    abort_events = [ev for ev in events if ev.event == "attempt_abort"]
    failure_events = failed_attempt_end + abort_events

    attempt_events = [ev for ev in events if ev.event in ("attempt_start", "attempt_end", "attempt_abort")]
    touched_targets = {
        ev.target for ev in attempt_events
        if ev.target and ev.target != "none"
    }
    used_interactors = {
        ev.interactor for ev in attempt_events
        if ev.interactor and ev.interactor != "none"
    }
    sessions = {
        ev.session_id for ev in events
        if ev.session_id and ev.session_id != "none"
    }

    discovered_counts = [
        parse_discovery_count(ev.error_code)
        for ev in events
        if ev.event == "discovery_summary"
    ]
    discovered_counts_clean = [v for v in discovered_counts if v is not None and v >= 0]
    discovered_interactable_count = max(discovered_counts_clean) if discovered_counts_clean else 0

    completion_latencies = safe_latency_list(completion_events)
    attempts_total = len(completion_events) + len(failure_events)
    completion_count = len(completion_events)
    failure_count = len(failure_events)

    success_rate = (100.0 * completion_count / attempts_total) if attempts_total > 0 else 0.0
    error_rate = (100.0 * failure_count / attempts_total) if attempts_total > 0 else 0.0
    target_coverage_ratio = (
        (len(touched_targets) / discovered_interactable_count)
        if discovered_interactable_count > 0 else 0.0
    )

    return {
        "quality_events_total": str(len(events)),
        "completion_count": str(completion_count),
        "failure_count": str(failure_count),
        "attempts_total": str(attempts_total),
        "success_rate_pct": f"{success_rate:.3f}",
        "error_rate_pct": f"{error_rate:.3f}",
        "task_completion_time_ms": fmt(float(median(completion_latencies)) if completion_latencies else None, 3),
        "interaction_latency_ms": fmt(mean(completion_latencies) if completion_latencies else None, 3),
        "interaction_latency_p95_ms": fmt(percentile(completion_latencies, 0.95), 3),
        "abort_count": str(len(abort_events)),
        "timeout_count": str(sum(1 for ev in failure_events if ev.error_code == "timeout")),
        "no_start_count": str(sum(1 for ev in failed_attempt_end if ev.error_code == "no_start")),
        "active_attempts_max": str(max((ev.active_attempts for ev in events), default=0)),
        "discovered_interactable_count": str(discovered_interactable_count),
        "unique_targets_touched": str(len(touched_targets)),
        "unique_interactors_used": str(len(used_interactors)),
        "target_coverage_ratio": f"{target_coverage_ratio:.4f}",
        "session_count": str(len(sessions)),
        "discovery_events_count": str(event_counter.get("discovery_summary", 0)),
        "event_attempt_start_count": str(event_counter.get("attempt_start", 0)),
        "event_attempt_end_count": str(event_counter.get("attempt_end", 0)),
        "event_attempt_abort_count": str(event_counter.get("attempt_abort", 0)),
        "event_select_enter_count": str(event_counter.get("select_enter", 0)),
        "event_select_exit_count": str(event_counter.get("select_exit", 0)),
        "event_activate_count": str(event_counter.get("activate", 0)),
        "event_deactivate_count": str(event_counter.get("deactivate", 0)),
        "event_hover_enter_count": str(event_counter.get("hover_enter", 0)),
        "event_hover_exit_count": str(event_counter.get("hover_exit", 0)),
    }


def aggregate_by_phase(events: Sequence[QualityEvent]) -> List[Dict[str, str]]:
    grouped: Dict[Tuple[int, str], List[QualityEvent]] = {}
    for ev in events:
        key = (ev.phase_index, ev.phase)
        grouped.setdefault(key, []).append(ev)

    rows: List[Dict[str, str]] = []
    for (phase_index, phase_name), phase_events in sorted(grouped.items(), key=lambda kv: kv[0][0]):
        agg = aggregate_quality(phase_events)
        rows.append(
            {
                "phase_index": str(phase_index),
                "phase_name": phase_name,
                **agg,
            }
        )
    return rows


def write_events_csv(path: Path, run_id: str, events: Sequence[QualityEvent]) -> None:
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(
            [
                "run_id",
                "utc_iso",
                "utc_ms",
                "mono_ms",
                "elapsed_ms",
                "event",
                "protocol",
                "participant",
                "condition",
                "session_id",
                "phase",
                "phase_index",
                "governor_state",
                "target",
                "interactor",
                "success",
                "latency_ms",
                "error_code",
                "active_attempts",
                "quality_version",
            ]
        )
        for ev in events:
            writer.writerow(
                [
                    run_id,
                    utc_iso(ev.utc_ms),
                    ev.utc_ms,
                    ev.mono_ms,
                    ev.elapsed_ms,
                    ev.event,
                    ev.protocol,
                    ev.participant,
                    ev.condition,
                    ev.session_id,
                    ev.phase,
                    ev.phase_index,
                    ev.governor_state,
                    ev.target,
                    ev.interactor,
                    ev.success,
                    ev.latency_ms,
                    ev.error_code,
                    ev.active_attempts,
                    ev.quality_version,
                ]
            )


def write_phase_summary_csv(path: Path, run_id: str, rows: Sequence[Dict[str, str]]) -> None:
    columns = [
        "run_id",
        "phase_index",
        "phase_name",
        "quality_events_total",
        "attempts_total",
        "completion_count",
        "failure_count",
        "success_rate_pct",
        "error_rate_pct",
        "discovered_interactable_count",
        "unique_targets_touched",
        "unique_interactors_used",
        "target_coverage_ratio",
        "session_count",
        "discovery_events_count",
        "event_attempt_start_count",
        "event_attempt_end_count",
        "event_attempt_abort_count",
        "event_select_enter_count",
        "event_select_exit_count",
        "event_activate_count",
        "event_deactivate_count",
        "event_hover_enter_count",
        "event_hover_exit_count",
        "task_completion_time_ms",
        "interaction_latency_ms",
        "interaction_latency_p95_ms",
        "abort_count",
        "timeout_count",
        "no_start_count",
        "active_attempts_max",
    ]
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=columns)
        writer.writeheader()
        for row in rows:
            writer.writerow({"run_id": run_id, **{col: row.get(col, "") for col in columns if col != "run_id"}})


def write_run_summary_csv(path: Path, row: Dict[str, str]) -> None:
    columns = [
        "run_id",
        "status",
        "window_source",
        "window_start_ms",
        "window_end_ms",
        "window_duration_ms",
        "quality_events_total",
        "attempts_total",
        "completion_count",
        "failure_count",
        "success_rate_pct",
        "error_rate_pct",
        "discovered_interactable_count",
        "unique_targets_touched",
        "unique_interactors_used",
        "target_coverage_ratio",
        "events_per_min",
        "attempts_per_min",
        "attempts_per_interactable",
        "event_attempt_start_per_min",
        "event_attempt_end_per_min",
        "event_attempt_abort_per_min",
        "event_select_enter_per_min",
        "event_select_exit_per_min",
        "event_activate_per_min",
        "event_deactivate_per_min",
        "event_hover_enter_per_min",
        "event_hover_exit_per_min",
        "session_count",
        "discovery_events_count",
        "event_attempt_start_count",
        "event_attempt_end_count",
        "event_attempt_abort_count",
        "event_select_enter_count",
        "event_select_exit_count",
        "event_activate_count",
        "event_deactivate_count",
        "event_hover_enter_count",
        "event_hover_exit_count",
        "task_completion_time_ms",
        "interaction_latency_ms",
        "interaction_latency_p95_ms",
        "abort_count",
        "timeout_count",
        "no_start_count",
        "active_attempts_max",
        "phase_coverage_count",
        "phase_with_attempts_count",
        "filtered_outside_window_count",
        "parse_error_count",
        "updated_utc",
    ]
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=columns)
        writer.writeheader()
        writer.writerow({col: row.get(col, "") for col in columns})


def main() -> int:
    args = parse_args()
    project_root = Path(__file__).resolve().parents[1]
    run_id = args.run_id.strip()

    logcat_path = args.logcat or (project_root / "logs" / "logcat" / f"{run_id}.log")
    timing_csv = args.timing_csv or (project_root / "logs" / "runs" / f"{run_id}.trial_timing.csv")
    runinfo_path = args.runinfo or (project_root / "logs" / "runs" / f"{run_id}.runinfo")
    output_dir = args.output_dir or (project_root / "logs" / "segments" / run_id)
    output_dir.mkdir(parents=True, exist_ok=True)

    trial_window, window_source = resolve_trial_window_ms(timing_csv, runinfo_path)
    events, filtered_outside_window, parse_error_count = parse_quality_events(logcat_path, trial_window)

    run_agg = aggregate_quality(events)
    phase_rows = aggregate_by_phase(events)
    phase_coverage = sorted({row["phase_index"] for row in phase_rows if row.get("phase_index", "").lstrip("-").isdigit()})
    phase_with_attempts = [row for row in phase_rows if parse_int(row.get("attempts_total"), default=0) > 0]

    now_iso = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    window_start = trial_window[0] if trial_window else ""
    window_end = trial_window[1] if trial_window else ""
    window_duration = (trial_window[1] - trial_window[0]) if trial_window else ""
    window_minutes = (window_duration / 60000.0) if isinstance(window_duration, int) and window_duration > 0 else 0.0

    attempts_total = parse_int(run_agg.get("attempts_total"), default=0)
    quality_events_total = parse_int(run_agg.get("quality_events_total"), default=0)
    discovered_interactable_count = parse_int(run_agg.get("discovered_interactable_count"), default=0)
    event_attempt_start_count = parse_int(run_agg.get("event_attempt_start_count"), default=0)
    event_attempt_end_count = parse_int(run_agg.get("event_attempt_end_count"), default=0)
    event_attempt_abort_count = parse_int(run_agg.get("event_attempt_abort_count"), default=0)
    event_select_enter_count = parse_int(run_agg.get("event_select_enter_count"), default=0)
    event_select_exit_count = parse_int(run_agg.get("event_select_exit_count"), default=0)
    event_activate_count = parse_int(run_agg.get("event_activate_count"), default=0)
    event_deactivate_count = parse_int(run_agg.get("event_deactivate_count"), default=0)
    event_hover_enter_count = parse_int(run_agg.get("event_hover_enter_count"), default=0)
    event_hover_exit_count = parse_int(run_agg.get("event_hover_exit_count"), default=0)

    events_per_min = (quality_events_total / window_minutes) if window_minutes > 0 else 0.0
    attempts_per_min = (attempts_total / window_minutes) if window_minutes > 0 else 0.0
    attempts_per_interactable = (
        (attempts_total / discovered_interactable_count)
        if discovered_interactable_count > 0 else 0.0
    )
    event_attempt_start_per_min = (event_attempt_start_count / window_minutes) if window_minutes > 0 else 0.0
    event_attempt_end_per_min = (event_attempt_end_count / window_minutes) if window_minutes > 0 else 0.0
    event_attempt_abort_per_min = (event_attempt_abort_count / window_minutes) if window_minutes > 0 else 0.0
    event_select_enter_per_min = (event_select_enter_count / window_minutes) if window_minutes > 0 else 0.0
    event_select_exit_per_min = (event_select_exit_count / window_minutes) if window_minutes > 0 else 0.0
    event_activate_per_min = (event_activate_count / window_minutes) if window_minutes > 0 else 0.0
    event_deactivate_per_min = (event_deactivate_count / window_minutes) if window_minutes > 0 else 0.0
    event_hover_enter_per_min = (event_hover_enter_count / window_minutes) if window_minutes > 0 else 0.0
    event_hover_exit_per_min = (event_hover_exit_count / window_minutes) if window_minutes > 0 else 0.0

    if len(events) == 0:
        status = "NO_DATA"
    elif parse_error_count > 0:
        status = "WARN"
    else:
        status = "PASS"

    summary_row = {
        "run_id": run_id,
        "status": status,
        "window_source": window_source,
        "window_start_ms": str(window_start),
        "window_end_ms": str(window_end),
        "window_duration_ms": str(window_duration),
        **run_agg,
        "events_per_min": f"{events_per_min:.4f}",
        "attempts_per_min": f"{attempts_per_min:.4f}",
        "attempts_per_interactable": f"{attempts_per_interactable:.4f}",
        "event_attempt_start_per_min": f"{event_attempt_start_per_min:.4f}",
        "event_attempt_end_per_min": f"{event_attempt_end_per_min:.4f}",
        "event_attempt_abort_per_min": f"{event_attempt_abort_per_min:.4f}",
        "event_select_enter_per_min": f"{event_select_enter_per_min:.4f}",
        "event_select_exit_per_min": f"{event_select_exit_per_min:.4f}",
        "event_activate_per_min": f"{event_activate_per_min:.4f}",
        "event_deactivate_per_min": f"{event_deactivate_per_min:.4f}",
        "event_hover_enter_per_min": f"{event_hover_enter_per_min:.4f}",
        "event_hover_exit_per_min": f"{event_hover_exit_per_min:.4f}",
        "phase_coverage_count": str(len(phase_coverage)),
        "phase_with_attempts_count": str(len(phase_with_attempts)),
        "filtered_outside_window_count": str(filtered_outside_window),
        "parse_error_count": str(parse_error_count),
        "updated_utc": now_iso,
    }

    events_csv = output_dir / f"{run_id}.quality_events.csv"
    phase_csv = output_dir / f"{run_id}.quality_phase_summary.csv"
    summary_csv = output_dir / f"{run_id}.quality_summary.csv"

    write_events_csv(events_csv, run_id, events)
    write_phase_summary_csv(phase_csv, run_id, phase_rows)
    write_run_summary_csv(summary_csv, summary_row)

    print(f"Run ID: {run_id}")
    print(f"Logcat: {logcat_path}")
    if trial_window:
        print(
            "Trial window: "
            f"{trial_window[0]} -> {trial_window[1]} ({window_source}, {trial_window[1] - trial_window[0]} ms)"
        )
    else:
        print("Trial window: not available (using all TRIAL_QUALITY rows).")
    print(f"TRIAL_QUALITY rows matched: {len(events)}")
    print(f"Filtered outside run window: {filtered_outside_window}")
    print(f"Parse errors: {parse_error_count}")
    print(f"Summary status: {status}")
    print(f"Wrote: {events_csv}")
    print(f"Wrote: {phase_csv}")
    print(f"Wrote: {summary_csv}")

    if args.strict and len(events) == 0:
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
