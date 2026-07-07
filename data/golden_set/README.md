# Golden Set Data Protocol

This folder stores CSV telemetry for the 21-joint Golden Set used in Task 1-2.

## Required CSV Columns

- `timestamp_ms`
- `session_id`
- `subject_id`
- `state_label` (`Idle`, `Reach`, `Interaction`)
- `handedness` (`Left`, `Right`)
- `joint_name`
- `x`
- `y`
- `z`

Schema source:

- `data/golden_set/schema/golden_set_schema.json`

## File Naming

Use consistent names tied to run IDs:

`<run_id>_golden_set.csv`

Example:

`20260216_subject01_sceneA_baseline_trial01_golden_set.csv`

## Validation

Run validator before committing or using data for calibration:

```bash
python3 scripts/validate_golden_set.py data/golden_set/<file>.csv
```

To use a non-default schema path:

```bash
python3 scripts/validate_golden_set.py \
  data/golden_set/<file>.csv \
  --schema data/golden_set/schema/golden_set_schema.json
```
