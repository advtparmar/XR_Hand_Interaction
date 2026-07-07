# Interactor Query Cadence Screening Protocol

Purpose: screen `interactor_query_cadence` under a controlled interactor-heavy workload before deciding whether it deserves real-task evaluation.

Primary outcome is runtime efficiency signal, not power alone.
Use:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `cpu_util_pct_mean`
4. `gpu_util_pct_mean`

## 1) Why this actuator

This actuator gates how often governed interactor components are pulsed/enabled.
It is narrower than `interactor_enable_profile` because it keeps the same families present and only changes their effective query cadence.

Implementation:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/InteractorQueryCadenceActuator.cs`

## 2) Stress Scene

Use:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/InteractorProfileStress.unity`

Reason:
1. it already provides a dense frontal panel of `168` interactable buttons
2. it keeps the hand rig and interactor families in a real reachable workspace
3. it lets us reuse the same workload geometry as the `interactor_enable_profile` screen

Manager components of interest:
1. `RaycastStressTimer`
2. `InteractorProfileStressSpawner`
3. `InteractorEnableProfileActuator` kept fixed in `ForceFull`
4. `InteractorQueryCadenceActuator` under test

## 3) Oracle Conditions

Use equal cadence values across all states so the actuator behaves like a forced condition even without a `TrialProtocolRunner`.

### Full
1. `queryIdleHz = 90`
2. `queryApproachHz = 90`
3. `queryActiveHz = 90`

### Reduced
1. `queryIdleHz = 12`
2. `queryApproachHz = 12`
3. `queryActiveHz = 12`

Keep constant:
1. `pulseOnTimeSeconds = 0.012`
2. `bypassWhenInteractorSelecting = true`
3. `InteractorEnableProfileActuator.controlMode = ForceFull`

## 4) Operator Task

Steady-state task:
1. face the panel
2. keep both hands close enough that near-far/poke interactors have valid nearby targets
3. sweep slowly left-right and up-down
4. avoid deliberate pressing/grabbing
5. stop only after `Capture complete`

The intent is to keep interactor queries active, not to measure task success.

## 5) Screening Structure

Use A-B-A:
1. `Full`
2. `Reduced`
3. `Full`

## 6) Metrics To Compare

Primary:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `cpu_util_pct_mean`
4. `gpu_util_pct_mean`

Secondary:
1. `power_w_mean`
2. `temp_c_mean`

Verification:
1. `query_cadence_managed_count_max`
2. `query_cadence_observed_pulse_hz_mean`
3. `query_cadence_target_hz_mode`
4. `query_cadence_states_seen`
5. `stress_generated_count`

## 7) Pass / Fail Rule

Keep `interactor_query_cadence` only if the reduced cadence condition produces a clear workload change under matched thermal conditions.

Practical rule:
1. if `frame_proxy_us_mean`, `app_gpu_us_mean`, and `cpu_util_pct_mean` stay effectively flat, drop or deprioritize
2. if one of them moves clearly without introducing obvious interaction breakage, keep it as a weak positive

## 8) Run Tooling

Wrapper:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_interactor_query_cadence_screen.sh`

Whole-run summary:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_query_cadence_stress_run.py`

Summary output:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/summaries/<run_id>.query_cadence_stress_summary.csv`
