# Interactor Enable Profile Screening Protocol

Purpose: define the next actuator screen for `interactor_enable_profile` using a stressor that exercises real interactor families in the hand rig.

Primary decision metric is runtime efficiency signal, not power alone.
Use:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `cpu_util_pct_mean`
4. `gpu_util_pct_mean`

`power_w_mean` remains secondary.

## 1) Why this actuator

This actuator is broader than `raycast_budget`.
Instead of changing only one query-quality knob, it changes which user-side interactor families are active at all.

Current governed families:
1. `NearFarInteractor`
2. `XRPokeInteractor`
3. `XRGazeInteractor`

Implementation:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/InteractorEnableProfileActuator.cs`

## 2) Stress Scene

Use:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/InteractorProfileStress.unity`

Scene facts:
1. based on a clean XR rig scene
2. table disabled
3. manager contains:
   - `RaycastStressTimer`
   - `InteractorProfileStressSpawner`
   - `InteractorEnableProfileActuator`

Spawner:
1. file:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/InteractorProfileStressSpawner.cs`
2. generates visible `XRSimpleInteractable + XRPokeFilter` buttons
3. current grid:
   - `14 x 12 = 168` targets
4. panel center:
   - roughly `0.45 m` in front of the user
   - around chest/hand height

## 3) Oracle Profiles

### Full

Current `ForceFull` profile:
1. `NearFar = enabled`
2. `Poke = enabled`
3. `Gaze = enabled`

### Reduced

Current `ForceReduced` profile:
1. `NearFar = disabled`
2. `Poke = disabled`
3. `Gaze = enabled`

Reason:
1. this is aggressive enough to show family-level leverage
2. it still leaves one interactor family alive
3. it resembles a plausible low-intent policy more than “everything off”

## 4) Operator Task

Steady-state task:
1. face the generated button panel
2. hold both hands hovering a short distance in front of the panel
3. keep head centered and minimize motion
4. wait until the `60s` timer says `Capture complete`

Why:
1. keeps poke and near-far families in a region where they have valid targets
2. avoids task variability in the first screen
3. isolates family-enable cost better than the full study scene

## 5) Screening Structure

Use an A-B-A bracket:
1. `ForceFull`
2. `ForceReduced`
3. `ForceFull`

Hold constant:
1. same scene
2. same pose
3. same duration
4. same headset position

## 6) Metrics To Compare

Primary:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `cpu_util_pct_mean`
4. `gpu_util_pct_mean`

Secondary:
1. `power_w_mean`
2. `temp_c_mean`
3. `thermal_slope_c_per_min`

Verification:
1. `enable_profile_managed_count_max`
2. `enable_profile_nearfar_enabled_mode`
3. `enable_profile_poke_enabled_mode`
4. `enable_profile_gaze_enabled_mode`
5. `stress_generated_count`

## 7) Pass / Fail Rule

Keep `interactor_enable_profile` if `ForceReduced` produces a clear change in at least one primary metric relative to the bracketing `ForceFull` runs.

Practical heuristic:
1. if `frame_proxy_us_mean`, `app_gpu_us_mean`, and `cpu_util_pct_mean` all stay effectively flat, deprioritize
2. if at least one of those moves clearly without quality collapse, keep it

## 8) Run Tooling

Wrapper:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_interactor_enable_profile_screen.sh`

Whole-run summary:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_interactor_profile_stress_run.py`

Summary output:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/summaries/<run_id>.interactor_profile_stress_summary.csv`

## 9) Completed First Screen

Accepted A-B-A runs:
1. `20260325_subject01_interactorprofilestress_enableprofile_full_trial01`
2. `20260325_subject01_interactorprofilestress_enableprofile_reduced_trial01`
3. `20260325_subject01_interactorprofilestress_enableprofile_full_trial02`

Validated setup facts:
1. all accepted runs generated `168` panel targets
2. all accepted runs managed `8` interactor components total
3. runtime breakdown in `ForceFull`:
   - `NearFar = 4 enabled`
   - `Poke = 4 enabled`
   - `Gaze = 0 enabled`
4. runtime breakdown in `ForceReduced`:
   - `NearFar = 0 enabled`
   - `Poke = 0 enabled`
   - `Gaze = 0 enabled`

Important caveat:
1. although the actuator supports a gaze family, no active governed gaze interactor was present at runtime in this screen
2. this result should therefore be interpreted as `disable NearFar + Poke`, not a full three-family screen

Observed result using the bracketing full-run average vs the reduced run:
1. `frame_proxy_us_mean`
   - `3487.361 -> 3429.708`
   - `-1.65%`
2. `cpu_util_pct_mean`
   - `28.035 -> 26.415`
   - `-5.78%`
3. `gpu_util_pct_mean`
   - `26.303 -> 25.662`
   - `-2.44%`
4. `timewarp_gpu_us_mean`
   - `1140.928 -> 1072.892`
   - `-5.96%`
5. `app_gpu_us_mean`
   - `2346.433 -> 2356.815`
   - `+0.44%`
6. `power_w_mean`
   - `6383.307 -> 6318.354`
   - `-1.02%`
7. `temp_c_mean`
   - effectively matched across the A-B-A bracket

Interpretation:
1. `interactor_enable_profile` is a weak positive actuator
2. the clearest signal is CPU-side, not app-GPU-side
3. it is weaker than `hand_visual_policy`
4. keep it in the candidate set, but not as a lead actuator
