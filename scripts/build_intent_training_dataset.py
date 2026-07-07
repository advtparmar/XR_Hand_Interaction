#!/usr/bin/env python3
"""Combine per-run intent training tables into a single dataset."""

from __future__ import annotations

import argparse
import csv
from collections import Counter
from pathlib import Path
from typing import Iterable, List


ROOT_DIR = Path("/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project")
RUNS_DIR = ROOT_DIR / "analysis" / "intent_model" / "runs"
DEFAULT_OUTPUT = ROOT_DIR / "analysis" / "intent_model" / "training_table_v1.csv"
DEFAULT_LABELED_OUTPUT = ROOT_DIR / "analysis" / "intent_model" / "training_table_v1_labeled.csv"


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Combine per-run intent training tables into one dataset."
    )
    parser.add_argument(
        "inputs",
        nargs="*",
        help="Optional list of per-run training table CSVs. Defaults to analysis/intent_model/runs/*.training_table.csv",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=DEFAULT_OUTPUT,
        help="Output CSV path for the full combined table.",
    )
    parser.add_argument(
        "--labeled-output",
        type=Path,
        default=DEFAULT_LABELED_OUTPUT,
        help="Output CSV path for the labeled-only table.",
    )
    return parser.parse_args()


def resolve_inputs(raw_inputs: List[str]) -> List[Path]:
    if raw_inputs:
        paths = [Path(item) for item in raw_inputs]
    else:
        paths = sorted(RUNS_DIR.glob("*.training_table.csv"))

    if not paths:
        raise FileNotFoundError(f"No training tables found under {RUNS_DIR}")

    missing = [str(path) for path in paths if not path.exists()]
    if missing:
        raise FileNotFoundError(f"Missing input files: {missing}")

    return paths


def read_rows(paths: Iterable[Path]) -> List[dict]:
    rows: List[dict] = []
    union_header: List[str] = []
    seen_columns = set()

    for path in paths:
        with path.open(newline="", encoding="utf-8") as handle:
            reader = csv.DictReader(handle)
            header = reader.fieldnames or []
            for column in header:
                if column not in seen_columns:
                    union_header.append(column)
                    seen_columns.add(column)
            for row in reader:
                rows.append(row)

    if not union_header:
        raise ValueError("No readable CSV headers found.")

    return rows


def write_rows(path: Path, rows: List[dict], fieldnames: List[str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)


def main() -> None:
    args = parse_args()
    input_paths = resolve_inputs(args.inputs)
    rows = read_rows(input_paths)
    fieldnames: List[str] = []
    seen_columns = set()
    for row in rows:
        for column in row.keys():
            if column not in seen_columns:
                fieldnames.append(column)
                seen_columns.add(column)

    normalized_rows: List[dict] = []
    for row in rows:
        normalized = {column: row.get(column, "") for column in fieldnames}
        normalized_rows.append(normalized)

    labeled_rows = [row for row in normalized_rows if row.get("weak_label") in {"Idle", "Approach", "Active"}]

    write_rows(args.output, normalized_rows, fieldnames)
    write_rows(args.labeled_output, labeled_rows, fieldnames)

    label_counts = Counter(row.get("weak_label", "none") for row in normalized_rows)
    print(f"inputs={len(input_paths)}")
    print(f"combined_rows={len(normalized_rows)}")
    print(f"labeled_rows={len(labeled_rows)}")
    print(f"output={args.output}")
    print(f"labeled_output={args.labeled_output}")
    print(f"label_counts={dict(label_counts)}")


if __name__ == "__main__":
    main()
