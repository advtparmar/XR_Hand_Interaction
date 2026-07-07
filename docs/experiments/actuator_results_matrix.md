# Actuator Results Matrix

Purpose: keep one consistent, comparable record of all actuator-by-actuator runs.

Detailed runtime behavior for each actuator is documented in:

- `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/actuator_mechanics.md`

## Files

1. Run-level matrix:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/actuator_results_matrix.csv`
2. Phase-level matrix:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/actuator_phase_matrix.csv`

Both matrices now record spread/uncertainty fields for the core OVR metrics:

- `*_median`
- `*_iqr`
- `*_mean_ci95_low`
- `*_mean_ci95_high`

Current core metrics with these extra fields:

- `power_w`
- `frame_proxy_us`
- `app_gpu_us`
- `cpu_util_pct`
- `gpu_util_pct`
- `temp_c`
- `fps`

## Update Command

After each run has completed and logs are pulled/extracted:

```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/update_actuator_results_matrix.py <run_id> \
  --condition-group <baseline|adaptive|test> \
  --condition-label-override "<optional_explicit_label>" \
  --actuator-name "<name>" \
  --actuator-profile "<settings>" \
  --notes "<optional notes>"
```

Multiple run IDs can be updated in one call:

```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/update_actuator_results_matrix.py <run_id_1> <run_id_2> ...
```

Optional quality merge (if you have manual quality metrics CSV with `run_id`):

```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/update_actuator_results_matrix.py <run_id> \
  --quality-csv /absolute/path/to/quality_metrics.csv
```

Quality metrics are auto-extracted from `TRIAL_QUALITY` logcat rows when matrix updater runs:

- `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/extract_quality_metrics.py`

If needed for debugging, skip auto extraction and only ingest existing/manual quality files:

```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/update_actuator_results_matrix.py <run_id> \
  --skip-auto-quality-extract
```

The script upserts rows by `run_id` (safe to re-run) and **fails closed** on integrity mismatches by default.
Use `--allow-integrity-fail` only for exploratory/debug cases.

If your Unity `conditionLabel` metadata is stale, use `--condition-label-override` to store the intended label in the matrix without rebuilding/rerunning.

## Recommended Naming for Current Work

- Baseline (no actuator): `--actuator-name "none"`
- Query cadence actuator: `--actuator-name "interactor_query_cadence"`
- Example profile: `--actuator-profile "idle=12hz;approach=30hz;active=60hz"`

## Planned Actuators and Matrix Variables

| Actuator | Purpose | Configuration variables stored in matrix | Key analysis variables (already in matrix) |
| --- | --- | --- | --- |
| `interactor_query_cadence` | Reduce query workload in low-intent states | `cfg_query_idle_hz`, `cfg_query_approach_hz`, `cfg_query_active_hz` | `power_w_mean`, `frame_proxy_us_mean`, `quality_attempts_per_min`, `quality_event_select_enter_per_min` |
| `hover_visual_refresh` | Lower visual-hover update cost when idle | `cfg_hover_idle_hz`, `cfg_hover_approach_hz`, `cfg_hover_active_hz` | `quality_event_hover_enter_per_min`, `quality_event_hover_exit_per_min`, `quality_interaction_latency_ms`, `quality_error_rate_pct` |
| `raycast_budget` | Throttle expensive ray/speculative overlap checks | `cfg_raycast_idle_hz`, `cfg_raycast_approach_hz`, `cfg_raycast_active_hz` | `cpu_util_pct_mean`, `gpu_util_pct_mean`, `quality_attempts_per_min`, `quality_events_per_min` |
| `interactor_enable_profile` | Enable only required interactors per state | `cfg_near_*_enabled`, `cfg_far_*_enabled`, `cfg_poke_*_enabled`, `cfg_socket_*_enabled` | `quality_unique_interactors_used`, `quality_attempts_total`, `quality_completion_count`, `quality_failure_count` |
| `hand_visual_policy` | Adjust hand visual/render detail by state | `cfg_hand_visual_idle_profile`, `cfg_hand_visual_approach_profile`, `cfg_hand_visual_active_profile` | `frame_proxy_us_mean`, `fps_mean`, `quality_error_rate_pct`, `quality_target_coverage_ratio` |
| `joint_processing_detail` | Adjust non-critical joint/processing detail by state | `cfg_joint_detail_idle_profile`, `cfg_joint_detail_approach_profile`, `cfg_joint_detail_active_profile` | `cpu_util_pct_mean`, `quality_interaction_latency_ms`, `quality_success_rate_pct` |
| `smoothing_filter_strength` | Tune filter aggressiveness by state | `cfg_smoothing_idle_strength`, `cfg_smoothing_approach_strength`, `cfg_smoothing_active_strength` | `quality_interaction_latency_ms`, `quality_error_rate_pct`, `check_transition_events`, `behavior_transition_events` |

`--actuator-profile` can now be a semicolon-delimited key/value list and is parsed into these columns.
Example:
`query_idle_hz=12;query_approach_hz=30;query_active_hz=60;near_idle_enabled=false;near_active_enabled=true`

## Primary Compare Columns (Run-Level)

Use these first for A/B decisions:

1. `check_pipeline_overall`
2. `behavior_overall`
3. `power_w_mean`
4. `frame_proxy_us_mean`
5. `frame_proxy_us_p95`
6. `app_gpu_us_mean` and `timewarp_gpu_us_mean`
7. `fps_mean`
8. `cpu_util_pct_mean` and `gpu_util_pct_mean`
9. `temp_c_mean`, `temp_c_delta`, `thermal_slope_c_per_min`
10. `stale_frame_count_delta`, `skipped_frames_delta`, `max_repeated_frames_max`
11. `idle_idle_ratio`, `active_nonidle_ratio`
12. `intent_delta`, `speed_delta_mps`
13. `quality_status`, `quality_attempts_total`, `quality_error_rate_pct`, `quality_interaction_latency_ms`
14. `data_integrity_status`, `data_integrity_notes`

## New Complexity/Load Columns

These are now auto-populated from `TRIAL_QUALITY` extraction and are useful for cross-scene and future-actuator normalization:

1. `quality_discovered_interactable_count`
2. `quality_unique_targets_touched`
3. `quality_unique_interactors_used`
4. `quality_target_coverage_ratio`
5. `quality_events_per_min`
6. `quality_attempts_per_min`
7. `quality_attempts_per_interactable`
8. `quality_event_attempt_*`, `quality_event_select_*`, `quality_event_activate_count`, `quality_event_deactivate_count`
9. `quality_phase_coverage_count`, `quality_phase_with_attempts_count`

## Phase-Level Use

Use `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/actuator_phase_matrix.csv` to inspect where gains/regressions occur:

1. Idle phases (`phase_index=0,1`) for governor downshift behavior.
2. Active phases (`phase_index=2,3`) for quality/performance risk.
3. Per-phase dropped-frame deltas and frame proxy to localize regressions.
