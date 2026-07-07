# Hover Visual Refresh Screening Protocol

Purpose: screen whether object-side hover-indicator refresh is a meaningful runtime-efficiency lever before spending more time on real-task `Auto` tests.

This is a Stage 1 actuator screen, not a final adaptive evaluation.

## Actuator Definition

`hover_visual_refresh` controls how often hover indicator visuals on interactable objects refresh while the user is hovering near them.

Current implementation:
1. scene: `Assets/HoverVisualStress.unity`
2. spawner: `Assets/Scripts/HoverVisualStressSpawner.cs`
3. target visual: `Assets/Scripts/HoverVisualTarget.cs`
4. actuator: `Assets/Scripts/HoverVisualRefreshActuator.cs`

Important design note:
1. the original XR Interaction Toolkit affordance-prefab path was tested first
2. it emitted runtime exceptions in this project setup
3. the screen therefore uses a clean in-project hover visual target instead, so the stress workload is valid and controllable

## Stressor

The scene spawns:
1. `14 x 12 = 168` hoverable buttons
2. in a frontal wall in front of the user
3. each with a local color/scale/pulse hover visual

The stressor is:
1. sustained near-hover
2. repeated sweeping motion across the wall
3. enough hover churn to keep many hover targets updating

## Modes

Current oracle modes:
1. `ForceFull`
   - target refresh interval `0 ms`
2. `ForceReduced`
   - target refresh interval `120 ms`
3. `Auto`
   - defined for later, not used in this screen

Current planned state mapping:
1. `Idle -> 120 ms`
2. `Approach -> 0 ms`
3. `Active -> 0 ms`

## Metrics

Primary screening metrics:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `gpu_util_pct_mean`
4. `cpu_util_pct_mean`

Secondary:
1. `power_w_mean`

Verification fields:
1. `hover_visual_managed_target_count_max`
2. `hover_visual_hovered_target_count_mean`
3. `hover_visual_target_refresh_interval_ms_mode`
4. `stress_generated_count`

## Operator Behavior

For each run:
1. face the button wall
2. keep both hands close enough to trigger hover
3. slowly sweep left-right and up-down across the wall
4. do not deliberately press/select
5. continue until the timer says `Capture complete`

## Screening Sequence

Use `A-B-A`:
1. `ForceFull`
2. `ForceReduced`
3. `ForceFull`

Decision rule:
1. if reduced refresh does not move workload proxies at all, drop or deprioritize the actuator
2. if it moves workload proxies with acceptable usability, keep it in the candidate set

## Run Wrapper

Use:
- `scripts/on_run_hover_visual_refresh_screen.sh`
