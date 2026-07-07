# Scripts

## Logging Session Control

- `run_start.sh [run_id]`
  - Starts logcat capture for a run.
  - Writes metadata to `logs/runs/`.
- `run_stop.sh <run_id>`
  - Stops logcat capture for the specified run.
- `pull_logs.sh <run_id> [device_source_dir]`
  - Pulls OVR metrics artifacts from the Quest device into `logs/ovr_metrics/<run_id>/`.
- `run_trial.sh <run_id> <duration_sec> [package_name] [activity_name] [device_source_dir]`
  - Runs an end-to-end timed trial wrapper:
    - starts logging
    - launches app
    - waits fixed duration
    - stops logging
    - pulls OVR metrics
  - Writes timing markers to `logs/runs/<run_id>.trial_timing.csv`.

## Golden Set Validation

- `validate_golden_set.py <csv_path> [--schema <schema_path>]`
  - Validates CSV schema, required fields, allowed labels, and numeric columns.

## OVR Metrics Phase Extraction

- `extract_phase_metrics.py <run_id> [--metrics-csv <path>] [--include-buffers]`
  - Segments OVR metrics rows using Unity `TRIAL_MARKER` phase windows from `logs/logcat/<run_id>.log`.
  - Parses Unity `TRIAL_HAND_METRIC` rows (if present) for per-second app-side hand telemetry.
  - Includes scene-agnostic intent features in telemetry outputs: hand speed, nearest interactable distance, approach rate, gaze alignment, and intent proxy.
  - Includes governor fields when present: `governor_state`, `instant_max_speed_mps`, `instant_max_intent_proxy`.
  - Auto-selects the best matching metrics CSV from `logs/ovr_metrics/<run_id>/raw_device_pull/CapturedMetrics/` if `--metrics-csv` is omitted.
  - Writes outputs under `logs/segments/<run_id>/`:
    - `<run_id>.phase_windows.csv`
    - `<run_id>.metrics_segmented.csv`
    - `<run_id>.hand_telemetry.csv`
    - `<run_id>.hand_telemetry_summary.csv`
    - one CSV per phase (`phase_00_*.csv`, etc.)
  - Transition buffers (`phase_buffer_start/end`) are excluded by default.
    Use `--include-buffers` to include transition windows.
- `extract_quality_metrics.py <run_id>`
  - Parses scene-agnostic `TRIAL_QUALITY` logcat rows emitted by `InteractionQualityLogger`.
  - Uses run timing (`logs/runs/<run_id>.trial_timing.csv`) when available to filter out stale sessions in the same logcat file.
  - Writes outputs under `logs/segments/<run_id>/`:
    - `<run_id>.quality_events.csv`
    - `<run_id>.quality_phase_summary.csv`
    - `<run_id>.quality_summary.csv`
  - Provides completion/failure/latency/error metrics plus complexity/load metrics:
    - discovered interactable count
    - unique targets/interactors used
    - event mix counts (attempt/select/activate/deactivate/hover)
    - normalized rates (events/min, attempts/min, attempts/interactable)
  - Ready for matrix ingestion and acceptance-gate quality checks.
- `compare_hand_telemetry.py <run_a> <run_b> [--label-a low] [--label-b high]`
  - Compares extracted hand telemetry summaries between two runs.
  - Reports per-phase and weighted-overall deltas in effective hand sample Hz and tracking ratios.
- `evaluate_acceptance_gates.py --baseline-runs <...> --adaptive-runs <...> [--quality-csv <path>]`
  - Evaluates go/no-go acceptance gates for intent-governor experiments using segmented OVR metrics.
  - Computes run-level and group-level deltas for:
    - mean `power_wattage`
    - frame-time proxy (`app_gpu_time_microseconds + timewarp_gpu_time_microseconds`)
    - thermal trend slope from `battery_temperature_celcius`
  - Applies thresholds aligned with `docs/experiments/intent_governor_preflight_checklist.md`.
  - Supports:
    - strict mode (formal gate evaluation),
    - exploratory mode (`--exploratory`) for early characterization before full sample size/quality instrumentation.
  - Quality CSV can be either:
    - manual custom file, or
    - concatenated rows from `<run_id>.quality_summary.csv` outputs.
- `check_intent_pipeline.py <run_id> [--allow-zero-transitions]`
  - Fast integrity checks on one run's logcat for:
    - TRIAL marker lifecycle presence
    - intent/governor fields in `TRIAL_HAND_METRIC`
    - value sanity (intent in [0,1], non-negative speed)
    - `GOV_MODE_CHANGE` init/transition logs and state validity
  - Returns pass/warn/fail style output for quick smoke validation before deeper analysis.
- `validate_intent_state_behavior.py <run_id>`
  - Behavioral validation for intent prediction quality (not just field presence).
  - Checks:
    - active-vs-idle intent separation
    - active-vs-idle speed separation
    - governor state alignment (`Idle` in idle phases, non-idle in active phases)
    - state-transition presence
  - Use this as the "intent prediction works" gate before actuator experiments.
- `update_actuator_results_matrix.py <run_id> ... [--condition-label-override <label>]`
  - Upserts run/phase matrix rows with strict integrity checks.
  - `--condition-label-override` is useful when Unity runtime metadata label is stale and you want the intended condition name in the matrix.
  - Auto-ingests quality complexity/load fields so future actuator comparisons can be normalized across different scene complexity.
  - Parses `--actuator-profile` key/value settings into explicit matrix columns (for example query cadence, hover cadence, interactor enable profile, smoothing strength).
  - Profile format example:
    - `query_idle_hz=12;query_approach_hz=30;query_active_hz=60;near_idle_enabled=false;near_active_enabled=true`

## Typical Sequence

```bash
RUN_ID="$(date +%Y%m%d)_subject01_sceneA_baseline_trial01"
./scripts/run_start.sh "$RUN_ID"
# run headset trial + export OVR metrics
./scripts/run_stop.sh "$RUN_ID"
./scripts/pull_logs.sh "$RUN_ID"
python3 scripts/validate_golden_set.py data/golden_set/<file>.csv
```

## Precise Trial Timing Sequence

Use the timed wrapper to avoid manual timing drift:

```bash
RUN_ID="$(date +%Y%m%d)_subject01_sandbox_baseline_low_trial01"
./scripts/run_trial.sh "$RUN_ID" 120 \
  com.DefaultCompany.HandTracking \
  com.unity3d.player.UnityPlayerActivity
```

Pair this with Unity in-app phase markers from `Assets/Scripts/TrialProtocolRunner.cs`.
Those markers are emitted to logcat with `TRIAL_MARKER` so analysis can use exact phase boundaries inside the trial capture window.

Then extract phase data from OVR metrics:

```bash
python3 scripts/extract_phase_metrics.py "$RUN_ID"
```

If hand telemetry instrumentation is enabled in Unity, compare LOW vs HIGH runs:

```bash
python3 scripts/compare_hand_telemetry.py \
  20260305_subject01_sandbox_baseline_low_trial01 \
  20260305_subject01_sandbox_baseline_high_trial01 \
  --label-a low --label-b high
```

Evaluate acceptance gates in exploratory mode (recommended first pass):

```bash
python3 scripts/evaluate_acceptance_gates.py \
  --baseline-runs 20260304_subject01_sandbox_baseline_low_trial01 20260304_subject01_sandbox_baseline_low_trial02 \
  --adaptive-runs 20260305_subject01_sandbox_manipcheck_low_trial01 20260305_subject01_sandbox_manipcheck_high_trial01 \
  --exploratory
```

Evaluate in strict mode (formal go/no-go):

```bash
python3 scripts/evaluate_acceptance_gates.py \
  --baseline-runs <6+ baseline run IDs> \
  --adaptive-runs <6+ adaptive run IDs> \
  --quality-csv logs/analysis/quality_metrics.csv
```

`quality_metrics.csv` schema:
- `run_id`
- `task_completion_time_ms`
- `interaction_latency_ms`
- `error_rate_pct`
