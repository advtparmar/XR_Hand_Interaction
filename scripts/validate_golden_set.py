#!/usr/bin/env python3
"""Validate Golden Set CSV files against project schema constraints."""

from __future__ import annotations

import argparse
import csv
import json
from pathlib import Path
from typing import Dict, Iterable, List, Set


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Validate Golden Set CSV telemetry.")
    parser.add_argument("csv_path", type=Path, help="Path to Golden Set CSV file")
    parser.add_argument(
        "--schema",
        type=Path,
        default=Path("data/golden_set/schema/golden_set_schema.json"),
        help="Path to schema JSON file",
    )
    return parser.parse_args()


def load_schema(schema_path: Path) -> Dict:
    if not schema_path.exists():
        raise FileNotFoundError(f"Schema file not found: {schema_path}")
    with schema_path.open("r", encoding="utf-8") as file:
        return json.load(file)


def is_number(value: str) -> bool:
    try:
        float(value)
        return True
    except ValueError:
        return False


def _check_required(
    row: Dict[str, str], required_columns: Iterable[str], line_no: int, errors: List[str]
) -> None:
    for col in required_columns:
        if col not in row:
            errors.append(f"line {line_no}: missing column '{col}' in row mapping")
            continue
        if row[col].strip() == "":
            errors.append(f"line {line_no}: empty required value for '{col}'")


def _check_allowed_values(
    row: Dict[str, str], allowed_values: Dict[str, Set[str]], line_no: int, errors: List[str]
) -> None:
    for col, allowed in allowed_values.items():
        value = row.get(col, "").strip()
        if value == "":
            continue
        if value not in allowed:
            sample = ", ".join(sorted(list(allowed))[:6])
            errors.append(
                f"line {line_no}: invalid '{col}' value '{value}'. "
                f"Expected one of: {sample}..."
            )


def _check_numeric(
    row: Dict[str, str], numeric_columns: Iterable[str], line_no: int, errors: List[str]
) -> None:
    for col in numeric_columns:
        value = row.get(col, "").strip()
        if value == "":
            continue
        if not is_number(value):
            errors.append(f"line {line_no}: '{col}' must be numeric, got '{value}'")


def validate_csv(csv_path: Path, schema: Dict) -> int:
    if not csv_path.exists():
        raise FileNotFoundError(f"CSV file not found: {csv_path}")

    required_columns = schema["required_columns"]
    numeric_columns = schema["numeric_columns"]
    state_allowed = set(schema["allowed_values"]["state_label"])
    handedness_allowed = set(schema["allowed_values"]["handedness"])
    joint_allowed = set(schema["joint_names"])
    allowed_values = {
        "state_label": state_allowed,
        "handedness": handedness_allowed,
        "joint_name": joint_allowed,
    }

    errors: List[str] = []
    seen_states: Set[str] = set()
    seen_joints: Set[str] = set()
    row_count = 0

    with csv_path.open("r", encoding="utf-8-sig", newline="") as file:
        reader = csv.DictReader(file)
        if reader.fieldnames is None:
            errors.append("CSV appears to have no header row.")
            print_errors(errors)
            return 1

        missing_header = [c for c in required_columns if c not in reader.fieldnames]
        if missing_header:
            errors.append("Missing required header columns: " + ", ".join(missing_header))

        for line_no, row in enumerate(reader, start=2):
            row_count += 1
            _check_required(row, required_columns, line_no, errors)
            _check_allowed_values(row, allowed_values, line_no, errors)
            _check_numeric(row, numeric_columns, line_no, errors)

            state = row.get("state_label", "").strip()
            joint = row.get("joint_name", "").strip()
            if state:
                seen_states.add(state)
            if joint:
                seen_joints.add(joint)

    print(f"Rows checked: {row_count}")
    print(f"States seen: {', '.join(sorted(seen_states)) if seen_states else '(none)'}")
    print(f"Unique joints seen: {len(seen_joints)}")

    missing_states = state_allowed - seen_states
    if missing_states:
        errors.append("Dataset missing expected states: " + ", ".join(sorted(missing_states)))

    missing_joints = joint_allowed - seen_joints
    if missing_joints:
        errors.append(
            "Dataset missing expected joint names: "
            + ", ".join(sorted(missing_joints))
        )

    if errors:
        print_errors(errors)
        return 1

    print("Validation passed.")
    return 0


def print_errors(errors: List[str]) -> None:
    print("Validation failed with the following issues:")
    for err in errors:
        print(f"- {err}")


def main() -> int:
    args = parse_args()
    schema = load_schema(args.schema)
    return validate_csv(args.csv_path, schema)


if __name__ == "__main__":
    raise SystemExit(main())
