# Task 1-2 Pipeline Runbook

This runbook standardizes capture of:

- Unity/device logcat
- OVR metrics exports
- Golden Set hand telemetry CSVs

## 1) Pre-run

1. Fill/pin versions in `docs/setup/versions.md`.
2. Complete `docs/setup/environment_checklist.md`.
3. Choose a run ID:

```bash
RUN_ID="$(date +%Y%m%d)_subject01_sceneA_baseline_trial01"
```

## 2) Start Logging Session

```bash
./scripts/run_start.sh "$RUN_ID"
```

This does:

- Verifies ADB + connected device
- Clears logcat buffer
- Starts background logcat capture at `logs/logcat/<run_id>.log`
- Writes run metadata and appends to `logs/runs/run_manifest.csv`

### Optional: Single-Command Timed Run (Recommended for Precision)

Use this instead of steps 2-5 when you want fixed-duration capture with less operator timing drift.

```bash
./scripts/run_trial.sh "$RUN_ID" 120 \
  com.DefaultCompany.HandTracking \
  com.unity3d.player.UnityPlayerActivity
```

This writes `logs/runs/<run_id>.trial_timing.csv` with wrapper-level boundaries.

## 3) Execute Trial

1. Launch Unity build / experiment scene on Quest.
2. Run the protocol for baseline or test condition.
3. Export OVR metrics from device if applicable.

Compatibility note:
- OVR metrics export/collection is independent of whether the scene uses an OVR interaction rig or an XRI rig.
- For consistency with prior project baselines, keep one rig strategy for a full experiment block and avoid mid-block rig changes.
- For precise phase segmentation, use Unity `TRIAL_MARKER` log lines from `Assets/Scripts/TrialProtocolRunner.cs`.

## 4) Stop Logging Session

```bash
./scripts/run_stop.sh "$RUN_ID"
```

## 5) Pull OVR Metrics Logs

Default source directory on device can be overridden if needed.

```bash
./scripts/pull_logs.sh "$RUN_ID"
# or:
./scripts/pull_logs.sh "$RUN_ID" "/sdcard/Android/data/com.oculus.ovrmonitormetricsservice/files/CapturedMetrics"
```

## 6) Validate Golden Set CSV

```bash
python3 scripts/validate_golden_set.py data/golden_set/<your_file>.csv
```

Optional explicit schema:

```bash
python3 scripts/validate_golden_set.py \
  data/golden_set/<your_file>.csv \
  --schema data/golden_set/schema/golden_set_schema.json
```

## 7) Archive Notes

For each run, capture:

- condition (`baseline`, `60hz`, `interceptor_15hz`, etc.)
- scene/task script
- battery start/end
- any anomalies (tracking loss, user interruptions, thermal warnings)

Keep this in `docs/experiments/` alongside generated reports.

## 8) Marker Alignment for Analysis

Use these two sources together:

1. Wrapper timing markers:
- `logs/runs/<run_id>.trial_timing.csv`

2. In-app phase markers:
- `TRIAL_MARKER` lines inside `logs/logcat/<run_id>.log`

Quick extraction:

```bash
rg "TRIAL_MARKER" "logs/logcat/<run_id>.log"
```
