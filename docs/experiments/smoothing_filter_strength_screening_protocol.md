# Smoothing Filter Strength Screening Protocol

Purpose: screen `smoothing_filter_strength` under a controlled two-hand motion workload before deciding whether it deserves real-task evaluation.

Primary outcome is runtime efficiency signal, not power alone.
Use:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `cpu_util_pct_mean`
4. `gpu_util_pct_mean`

## 1) Why this actuator

This actuator changes whether an app-side XR Hands root-pose smoothing post-processor is active.
It is primarily a stability/latency knob, so expected efficiency gains are small.

Implementation:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/HandsSmoothingPostProcessor.cs`
2. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/SmoothingFilterStrengthActuator.cs`

## 2) Stress Scene

Use:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/SmoothingFilterStress.unity`

Reason:
1. it keeps both hands visible
2. it avoids object-heavy interaction confounds
3. it isolates continuous two-hand motion while the smoothing processor is active

Manager components of interest:
1. `RaycastStressTimer`
2. `HandVisualPolicyActuator` kept fixed in `ForceFull`
3. `HandsSmoothingPostProcessor`
4. `SmoothingFilterStrengthActuator` under test

## 3) Oracle Conditions

### Strong
1. `controlMode = ForceStrong`
2. processor enabled
3. `filterMinCutoff = 0.1`
4. `filterBeta = 0.2`

### Minimal
1. `controlMode = ForceMinimal`
2. processor disabled

## 4) Operator Task

Steady-state task:
1. keep both hands visible in front of the headset
2. perform broad continuous left-right and up-down sweeps
3. maintain moderate motion for the full timer window
4. do not deliberately interact with scene objects
5. stop only after `Capture complete`

The intent is to maximize tracked hand motion while keeping scene complexity low.

## 5) Screening Structure

Use A-B-A:
1. `Strong`
2. `Minimal`
3. `Strong`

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
1. `smoothing_filter_managed_processor_count_max`
2. `smoothing_filter_enabled_processor_count_mode`
3. `smoothing_filter_target_processor_enabled_mode`
4. `smoothing_filter_target_filter_min_cutoff_mode`
5. `smoothing_filter_target_filter_beta_mode`

## 7) Pass / Fail Rule

Keep `smoothing_filter_strength` only if the minimal condition produces a clear workload change under matched thermal conditions.

Practical rule:
1. if `frame_proxy_us_mean`, `app_gpu_us_mean`, and `cpu_util_pct_mean` stay effectively flat, drop or deprioritize
2. if the only effect is behavioral/latency feel, treat it as a quality knob rather than an efficiency actuator

## 8) Run Tooling

Wrapper:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_smoothing_filter_strength_screen.sh`

Whole-run summary:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_smoothing_filter_stress_run.py`

Summary output:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/summaries/<run_id>.smoothing_filter_stress_summary.csv`
