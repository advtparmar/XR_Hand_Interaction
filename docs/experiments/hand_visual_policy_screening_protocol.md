# Hand Visual Policy Screening Protocol

Purpose: define the second actuator screen for `hand_visual_policy` using a stressor that isolates hand rendering cost before relying on noisy whole-device power comparisons.

Primary decision metric is runtime efficiency signal, not power alone.
Use:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `timewarp_gpu_us_mean`
4. `gpu_util_pct_mean`
5. `cpu_util_pct_mean`

`power_w_mean` remains secondary.

## 1) Why `hand_visual_policy` next

This is the next actuator because:
1. hand meshes are always present in the actual interaction experience
2. the cost is mostly GPU-facing, which is easier to screen than subtle query-side CPU changes
3. the workload can be isolated with a simple operator task: keep both hands visible for a fixed interval

## 2) Scope of the v1 actuator

Actuator scope for v1:
1. control `UnityEngine.XR.Hands.Samples.VisualizerSample.HandVisualizer.drawMeshes`
2. optionally control auxiliary pinch-pointer renderers
3. do not touch hand-tracking firmware or joint providers

Implementation:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/HandVisualPolicyActuator.cs`

Current policy mapping:
1. `ForceMinimal`
   - `drawMeshes = false`
   - auxiliary pinch-pointer renderers off
2. `ForceFull`
   - `drawMeshes = true`
   - auxiliary pinch-pointer renderers on
3. `Auto`
   - `Idle -> minimal`
   - `Approach -> full`
   - `Active -> full`

## 3) Stress Scene

Use:
- `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/HandVisualStress.unity`

Why this dedicated scene:
1. it keeps the XR rig, hand visualizer, interaction manager, and event system
2. it removes the ray-wall stressor and table clutter
3. it isolates hand-visual cost better than the study scene

Scene facts:
1. `Table` disabled
2. `TableHandle` disabled
3. manager object contains:
   - `RaycastStressTimer`
   - `HandVisualPolicyActuator`
4. timer title:
   - `Hand Visual Stress`

## 4) Operator Task

Steady-state task:
1. open the dedicated hand-visual stress scene
2. hold both hands centered and clearly visible in front of the headset
3. keep fingers open and hands roughly still
4. wait for the `60s` timer to report `Capture complete`

Reason:
1. this maximizes visible hand pixels
2. it removes task variability from the first screen
3. it isolates the rendering-policy difference

## 5) Screening Structure

### Stage A: Oracle A/B

Compare:
1. `ForceFull`
2. `ForceMinimal`
3. `ForceFull` again

Hold constant:
1. same scene
2. same operator pose
3. same duration
4. same headset position

This is the same `A-B-A` logic used for the raycast screen.

## 6) Metrics To Compare

Primary:
1. `frame_proxy_us_mean`
2. `frame_proxy_us_p95`
3. `app_gpu_us_mean`
4. `timewarp_gpu_us_mean`
5. `gpu_util_pct_mean`

Secondary:
1. `power_w_mean`
2. `temp_c_mean`
3. `thermal_slope_c_per_min`

Quality guard:
1. `fps_mean`
2. visible hand continuity

## 7) Pass / Fail Rule

Keep `hand_visual_policy` if `ForceMinimal` produces a clear change in at least one primary metric relative to the bracketing `ForceFull` runs.

Practical heuristic:
1. if `app_gpu_us_mean` and `frame_proxy_us_mean` both stay effectively flat, deprioritize
2. if GPU-facing metrics move while FPS and hand continuity remain acceptable, keep it

## 8) Run Tooling

Start/stop wrapper:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_hand_visual_policy_screen.sh`

Whole-run summary:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_hand_visual_stress_run.py`

Summary output:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/summaries/<run_id>.hand_visual_stress_summary.csv`

## 9) Completed First Screen

Accepted A-B-A runs:
1. `20260325_subject01_handvisualstress_handvisualpolicy_full_trial01`
2. `20260325_subject01_handvisualstress_handvisualpolicy_minimal_trial02`
3. `20260325_subject01_handvisualstress_handvisualpolicy_full_trial02`

Rejected run:
1. `20260325_subject01_handvisualstress_handvisualpolicy_minimal_trial01`
2. reason:
   - aborted early after the operator realized the hands would not remain visible
   - no timer-complete event
   - only `38` OVR rows vs `68-75` in the accepted runs

Validated setup facts:
1. all accepted runs managed `1` hand visualizer and `2` auxiliary pinch-pointer renderers
2. `ForceFull` runs held:
   - `drawMeshes=True`
   - `auxiliary=True`
3. `ForceMinimal` run held:
   - `drawMeshes=False`
   - `auxiliary=False`

Observed result using the bracketing full-run average vs the accepted minimal run:
1. `frame_proxy_us_mean`
   - `2823.559 -> 2534.773`
   - `-10.23%`
2. `app_gpu_us_mean`
   - `1668.191 -> 1296.613`
   - `-22.27%`
3. `gpu_util_pct_mean`
   - `21.675 -> 19.587`
   - `-9.63%`
4. `cpu_util_pct_mean`
   - `21.047 -> 20.627`
   - `-2.00%`
5. `power_w_mean`
   - `5957.748 -> 5788.707`
   - `-2.84%`
6. `fps_mean`
   - effectively unchanged
7. `temp_c_mean`
   - effectively matched across the A-B-A bracket

Interpretation:
1. `hand_visual_policy` is a strong positive runtime-efficiency actuator
2. this is a much clearer signal than `raycast_budget`
3. it should stay near the top of the actuator priority list
