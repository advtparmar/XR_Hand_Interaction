# Task 1-2 Implementation Handoff Plan

Source: `original_project_plan.txt` (Phase I and "First Action Requirements")

## Goal
Execute the first-order objectives for the Adaptive Hand-Tracking Governor and produce implementation-ready artifacts for Phase II.

## Scope (Task 1-2 Objectives)
1. Baseline benchmarking on Quest 3 using OVR Metrics Tool.
2. Golden Set CSV capture of 21-joint hand telemetry for Idle, Reach, Interaction.
3. Unity C# Frequency Interceptor prototype with software-defined frame skipping using XR Device Simulator.
4. Threshold calibration for speed-triggered switching using ISMAR 2025 perceptual constants.

## Recommended Execution Order

### 1) Startup and Environment Bring-up (Day 1)
- Confirm prerequisites:
  - Unity LTS project configured.
  - XR Plugin Management enabled.
  - Meta XR / Quest integration installed.
  - Quest 3 developer mode + ADB connectivity verified.
  - OVR Metrics Tool installed and log export path known.
- Create repo structure:
  - `data/golden_set/`
  - `logs/ovr_metrics/`
  - `scripts/unity/`
  - `analysis/`
  - `docs/experiments/`
- Define naming conventions for runs: `YYYYMMDD_subject_scene_mode_trial`.

Deliverable:
- Working environment with documented setup checklist and folder structure.

### 2) Objective 1: Baseline Benchmarking (Day 2-3)
- Design controlled runs for:
  - Baseline tracking mode.
  - Fixed 60 Hz tracking mode.
- Keep test conditions constant:
  - Scene, brightness, headset state-of-charge range, session duration, and user behavior script.
- Capture at minimum:
  - Power draw, thermal indicators, CPU/GPU clocks, frame timing, dropped frames.
- Export raw logs and summarize deltas in a comparison table.

Deliverable:
- `logs/ovr_metrics/` raw exports.
- `docs/experiments/baseline_benchmark_report.md` with measured deltas.

### 3) Objective 2: Golden Set Data Capture (Day 3-5)
- Record 21-joint `(x,y,z)` telemetry for each state:
  - Idle
  - Reach
  - Interaction
- Required CSV fields (minimum):
  - `timestamp_ms`
  - `session_id`
  - `subject_id`
  - `state_label`
  - `handedness`
  - `joint_name`
  - `x`, `y`, `z`
- Collect multiple trials per state under consistent scene/task settings.
- Run quality checks:
  - Missing joints
  - NaN/outlier coordinates
  - Label balance across states

Deliverable:
- Golden set CSV files in `data/golden_set/`.
- `data/golden_set/README.md` with schema and collection protocol.

### 4) Objective 3: Frequency Interceptor Prototype (Day 5-8)
- Implement Unity script in `scripts/unity/` that:
  - Intercepts hand-update loop.
  - Applies frame-skipping policy to emulate 15/30/60 Hz effective update behavior.
  - Exposes switching parameters (target rate, hysteresis, cooldown) via serialized fields.
- Validate using XR Device Simulator first, then headset smoke test.
- Add lightweight logging for mode transitions and applied effective rate.

Deliverable:
- Compilable C# interceptor script + demo scene.
- Short validation note with observed switching behavior.

### 5) Objective 4: Threshold Calibration (Day 8-10)
- Implement speed-based switching triggers from ISMAR 2025-derived constants.
- Add stability protections:
  - Hysteresis bands
  - Minimum dwell time per mode
  - Debounce on rapid crossings
- Tune on replayed Golden Set segments and live simulator runs.
- Record final constants and rationale.

Deliverable:
- `analysis/threshold_calibration.md` with chosen constants and tuning logic.
- Config artifact (JSON/ScriptableObject/constants file) used by interceptor.

### 6) Integration Checkpoint and Milestone Close (Day 11-14)
- Run end-to-end scenario:
  - Interceptor + calibrated thresholds + benchmarked workload.
- Verify:
  - Power/thermal improvement vs baseline.
  - No obvious user-visible instability during target interactions.

Deliverable:
- `docs/experiments/task1_2_milestone_report.md` with summary plots/tables and next risks.

## Acceptance Criteria (Must Pass)
1. Baseline benchmark logs are reproducible and include power + performance metrics.
2. Golden Set contains all 21 joints across Idle/Reach/Interaction with valid schema.
3. Frequency Interceptor switches effective update frequency programmatically.
4. Threshold switching is stable (no rapid oscillation) and documented.

## Handoff Checklist for Next Codex Session
1. Verify environment checklist and dependencies.
2. Scaffold missing directories/files from this plan.
3. Start with Objective 1 logging pipeline and Objective 2 CSV schema implementation.
4. Commit in small increments per objective with reproducible test notes.
