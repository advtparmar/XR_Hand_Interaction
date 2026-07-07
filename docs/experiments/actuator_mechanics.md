# Actuator Mechanics Reference

Purpose: single source of truth for how each actuator works at runtime, what settings control it, and how to verify it.

## Conventions

1. State source: `TrialProtocolRunner.CurrentGovernorState` (`Idle`, `Approach`, `Active`).
2. `cfg_*` columns in the matrix are configured setpoints, not guaranteed observed behavior.
3. If an actuator is marked `Planned`, matrix config can still be recorded, but runtime effect is not active yet.

## Actuator Change Log

Use this table to track exactly what changed, when, and which run validated it.

| Date (UTC) | Actuator | Change Summary | Files | Validation Run ID | Status |
| --- | --- | --- | --- | --- | --- |
| 2026-03-22 | `interactor_query_cadence` | Added runtime cadence actuator with Idle/Approach/Active state mapping, selection bypass, heartbeat logs, and optional auto-discovery of interactors. | `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/InteractorQueryCadenceActuator.cs`, `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_intentgov_trial02.sh` | `20260322_subject01_sandbox_querycadence_trial01` | validated |

Update rule:

1. Every actuator logic change gets one new row before data collection.
2. Replace `pending` with actual run ID after first successful run.
3. Do not overwrite old rows; append only for auditability.

## Actuator Index

1. `interactor_query_cadence`
2. `hover_visual_refresh`
3. `raycast_budget`
4. `interactor_enable_profile`
5. `hand_visual_policy`
6. `joint_processing_detail`
7. `smoothing_filter_strength`

## 1) `interactor_query_cadence`

Status: `Implemented (v1)`

Runtime mechanism:

1. Component: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/InteractorQueryCadenceActuator.cs`
2. Reads current governor state from `TrialProtocolRunner`.
3. Maps state to target cadence:
   - Idle -> `queryIdleHz`
   - Approach -> `queryApproachHz`
   - Active -> `queryActiveHz`
4. Applies cadence by pulsing governed interactor components `enabled=true` for `pulseOnTimeSeconds`, then disabling between pulses.
5. Safety bypass: if a component appears to be actively selecting (`hasSelection`/similar), it stays enabled.

Primary settings:

1. `queryIdleHz`, `queryApproachHz`, `queryActiveHz`
2. `pulseOnTimeSeconds`
3. `bypassWhenInteractorSelecting`
4. `governedInteractors` (manual list) or `autoDiscoverInteractorsIfListEmpty`

Matrix config fields:

1. `cfg_query_idle_hz`
2. `cfg_query_approach_hz`
3. `cfg_query_active_hz`

Runtime verification:

1. Log contains `GOV_ACTUATOR,event=actuator_init` with `managed_count>0`.
2. Log contains `GOV_ACTUATOR,event=query_cadence_heartbeat`.
3. Target Hz changes with phase/state transitions.

Known limitations:

1. v1 uses component enable/disable pulses (coarse control).
2. It does not modify Meta firmware hand tracking pipeline.
3. Observed cadence is currently log-based, not yet merged into dedicated `obs_query_*` matrix columns.

## 2) `hover_visual_refresh`

Status: `implemented; real-task evaluation staged`

Runtime mechanism:

1. Reduce visual hover update rate in low-intent states.
2. Keep full update rate in `Active`.
3. Preserve interaction correctness; only visual refresh should be throttled.

Primary settings:

1. `hover_idle_hz`
2. `hover_approach_hz`
3. `hover_active_hz`

Matrix config fields:

1. `cfg_hover_idle_hz`
2. `cfg_hover_approach_hz`
3. `cfg_hover_active_hz`

Validation focus:

1. `quality_event_hover_enter_per_min`, `quality_event_hover_exit_per_min`
2. `quality_interaction_latency_ms`
3. `quality_error_rate_pct`

## 3) `raycast_budget`

Status: `Planned`

Runtime mechanism (planned):

1. Change `XRRayInteractor.sampleFrequency` by governor state.
2. Exclude `XRGazeInteractor` from the governed ray set.
3. Keep the highest sample frequency in `Active`.

Current study-scene setup:

1. `RaycastBudgetActuator` is attached to `Study_Manager` in `SandBox.unity`.
2. It auto-discovers non-gaze `XRRayInteractor` components.
3. The real-task helper is:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_raycast_budget_realtask.sh`

Primary settings:

1. `raycast_idle_hz` / effective idle sample frequency
2. `raycast_approach_hz` / effective approach sample frequency
3. `raycast_active_hz` / effective active sample frequency

Matrix config fields:

1. `cfg_raycast_idle_hz`
2. `cfg_raycast_approach_hz`
3. `cfg_raycast_active_hz`

Validation focus:

1. `cpu_util_pct_mean`
2. `gpu_util_pct_mean`
3. `quality_attempts_per_min`
4. `quality_events_per_min`

## 4) `interactor_enable_profile`

Status: `Planned`

Runtime mechanism (planned):

1. Enable/disable interactor families by state instead of pulse cadence.
2. Example profile:
   - Idle: socket/poke disabled, ray optional.
   - Approach: gradually enable likely-needed families.
   - Active: all relevant families enabled.

Primary settings:

1. `near_*_enabled`
2. `far_*_enabled`
3. `poke_*_enabled`
4. `socket_*_enabled`

Matrix config fields:

1. `cfg_near_idle_enabled`, `cfg_near_approach_enabled`, `cfg_near_active_enabled`
2. `cfg_far_idle_enabled`, `cfg_far_approach_enabled`, `cfg_far_active_enabled`
3. `cfg_poke_idle_enabled`, `cfg_poke_approach_enabled`, `cfg_poke_active_enabled`
4. `cfg_socket_idle_enabled`, `cfg_socket_approach_enabled`, `cfg_socket_active_enabled`

Validation focus:

1. `quality_unique_interactors_used`
2. `quality_attempts_total`
3. `quality_completion_count`
4. `quality_failure_count`

## 5) `hand_visual_policy`

Status: `Planned`

Runtime mechanism (planned):

1. Change hand visual complexity by state (for example mesh/off, simplified visual, full visual).
2. Maintain perception quality in active interactions.

Primary settings:

1. `hand_visual_idle_profile`
2. `hand_visual_approach_profile`
3. `hand_visual_active_profile`

Matrix config fields:

1. `cfg_hand_visual_idle_profile`
2. `cfg_hand_visual_approach_profile`
3. `cfg_hand_visual_active_profile`

Validation focus:

1. `frame_proxy_us_mean`
2. `fps_mean`
3. `quality_error_rate_pct`
4. `quality_target_coverage_ratio`

## 6) `joint_processing_detail`

Status: `Planned`

Runtime mechanism (planned):

1. Reduce non-critical joint/processing detail in low-intent states.
2. Restore full detail in active states.

Primary settings:

1. `joint_detail_idle_profile`
2. `joint_detail_approach_profile`
3. `joint_detail_active_profile`

Matrix config fields:

1. `cfg_joint_detail_idle_profile`
2. `cfg_joint_detail_approach_profile`
3. `cfg_joint_detail_active_profile`

Validation focus:

1. `cpu_util_pct_mean`
2. `quality_interaction_latency_ms`
3. `quality_success_rate_pct`

## 7) `smoothing_filter_strength`

Status: `Planned`

Runtime mechanism (planned):

1. Change smoothing/filter strength by state.
2. Stronger smoothing in idle-like states; lower smoothing in active manipulation.

Primary settings:

1. `smoothing_idle_strength`
2. `smoothing_approach_strength`
3. `smoothing_active_strength`

Matrix config fields:

1. `cfg_smoothing_idle_strength`
2. `cfg_smoothing_approach_strength`
3. `cfg_smoothing_active_strength`

Validation focus:

1. `quality_interaction_latency_ms`
2. `quality_error_rate_pct`
3. `check_transition_events`
4. `behavior_transition_events`

## Per-Actuator Test Pattern

1. Select exactly one actuator for the run.
2. Keep all other actuator controls fixed/off.
3. Run trial protocol.
4. Update matrix with explicit `--actuator-name` and `--actuator-profile`.
5. Verify:
   - Pipeline integrity pass
   - Behavior integrity pass
   - Expected runtime log evidence for that actuator
6. Compare to baseline and previous actuator runs.
