# Metrics Glossary

Purpose: define the variables used in the Quest stress-screen summaries and full trial analysis so future chats and reports can interpret them consistently.

Primary source scripts:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_raycast_stress_run.py`
2. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_hand_visual_stress_run.py`
3. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/extract_phase_metrics.py`
4. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/extract_quality_metrics.py`

## Conventions

1. `mean`
   - average over the run or phase
2. `median`
   - middle value; more resistant to spikes than the mean
3. `IQR`
   - interquartile range, equal to `Q3 - Q1`; shows the spread of the middle 50% of samples and is less sensitive to outliers
4. `mean_ci95_low` / `mean_ci95_high`
   - 95% confidence interval for the run or phase mean
5. `p95`
   - 95th percentile; useful for spikes or tail behavior
6. `delta`
   - end minus start over the run
7. `mode`
   - most common observed value

## Core Runtime Metrics

| Variable | Meaning | What it implies |
| --- | --- | --- |
| `power_w_mean` | Mean device power draw in watts | Lower is better, but use only as a secondary metric because it is temperature-sensitive |
| `power_w_p95` | 95th percentile power draw | Lower means fewer high-power spikes |
| `power_current_mean` | Mean power current | Another power proxy; same caveat as `power_w_mean` |
| `battery_current_ma_mean` | Mean battery current in milliamps | Higher generally means more load |
| `frame_proxy_us_mean` | Mean of `app_gpu_us + timewarp_gpu_us` | Primary overall runtime-cost proxy; lower is better |
| `frame_proxy_us_p95` | 95th percentile of frame proxy | Captures worst-case rendering/compositor bursts |
| `app_gpu_us_mean` | Mean app GPU time per frame in microseconds | Primary app-side graphics cost metric; lower is better |
| `timewarp_gpu_us_mean` | Mean compositor/timewarp GPU time in microseconds | Shows post-render/compositor cost; lower is usually better |
| `fps_mean` | Mean frame rate | Should remain stable; drops indicate real performance harm |
| `display_refresh_hz_mean` | Mean display refresh rate | Mostly a comparability check across runs |
| `cpu_util_pct_mean` | Mean CPU utilization percentage | Lower means less CPU-side work |
| `gpu_util_pct_mean` | Mean GPU utilization percentage | Lower means less GPU-side work |
| `temp_c_mean` | Mean device or battery temperature in Celsius | Used to judge whether runs are thermally comparable |
| `temp_c_delta` | Change in temperature over the run | Positive means the device heated during capture |
| `thermal_slope_c_per_min` | Heating rate in Celsius per minute | Helps identify thermal drift |
| `early_frame_count_delta` | Change in early frame count | Diagnostic timing field; not a primary efficiency metric |
| `stale_frame_count_delta` | Change in stale frame count | Higher can indicate pipeline timing issues |
| `skipped_frames_delta` | Change in skipped frames | Higher is bad |
| `max_repeated_frames_max` | Maximum repeated frames observed | Higher suggests visual pipeline instability |
| `hand_tracking_fps_mean` | Mean hand-tracking update rate reported by OVR | Confirms hand tracking stayed stable across conditions |
| `hand_tracking_frames_dropped_delta` | Change in dropped hand-tracking frames | Higher is bad |

## Raycast-Specific Verification Metrics

| Variable | Meaning | What it implies |
| --- | --- | --- |
| `raycast_apply_events` | Number of `raycast_budget_apply` events | Confirms the actuator actually ran |
| `raycast_heartbeat_events` | Number of `raycast_budget_heartbeat` events | Confirms sustained runtime operation |
| `raycast_managed_count_max` | Maximum number of governed rays | Should match the expected ray count |
| `raycast_average_sample_frequency_mean` | Mean applied `sampleFrequency` across governed rays | Confirms the actual ray budget during the run |
| `raycast_target_sample_frequency_mode` | Most common target `sampleFrequency` | Quick check that `HIGH` or `LOW` was really active |
| `raycast_modes_seen` | Set of actuator modes observed in logcat | Confirms `ForceHigh`, `ForceLow`, or `Auto` |
| `load_sweep_generated_count` | Number of generated frontal stress targets | Confirms stressor size |
| `load_sweep_interaction_layer_name` | XRI interaction layer used by the generated targets | Confirms the governed rays could actually query the wall |

## Hand-Visual-Specific Verification Metrics

| Variable | Meaning | What it implies |
| --- | --- | --- |
| `hand_visual_apply_events` | Number of `hand_visual_policy_apply` events | Confirms the actuator actually ran |
| `hand_visual_heartbeat_events` | Number of `hand_visual_policy_heartbeat` events | Confirms sustained runtime operation |
| `hand_visual_managed_visualizer_count_max` | Maximum governed `HandVisualizer` count | Should match the expected visualizer count |
| `hand_visual_managed_aux_renderer_count_max` | Maximum governed auxiliary renderer count | Confirms pinch-pointer control set |
| `hand_visual_draw_mesh_enabled_count_mode` | Most common number of visualizers with meshes enabled | Confirms mesh visibility policy actually held |
| `hand_visual_aux_renderer_enabled_count_mode` | Most common number of auxiliary renderers enabled | Confirms pointer visibility policy actually held |
| `hand_visual_target_draw_meshes_mode` | Most common target mesh state | Confirms `ForceFull` versus `ForceMinimal` |
| `hand_visual_target_show_auxiliary_mode` | Most common target auxiliary-renderer state | Confirms `ForceFull` versus `ForceMinimal` |
| `hand_visual_modes_seen` | Set of actuator modes observed in logcat | Confirms `ForceFull`, `ForceMinimal`, or `Auto` |

## Full Trial Intent and Phase Metrics

These appear in the per-sample and per-phase outputs produced by:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/extract_phase_metrics.py`

| Variable | Meaning | What it implies |
| --- | --- | --- |
| `phase` | Scripted task segment: `Idle_OnScreen`, `Idle_Peripheral`, `Reach`, `Interaction` | Which benchmark segment the sample belongs to |
| `governor_state` | Runtime governor state: `Idle`, `Approach`, `Active` | What the intent detector believed at that moment |
| `instant_max_speed_mps` | Maximum hand speed across both hands at that instant | Basic movement intensity |
| `instant_max_intent_proxy` | Current heuristic intent score | Higher means the detector thinks interaction is more likely |
| `left_speed_mps`, `right_speed_mps` | Per-hand linear speed | Identifies which hand is active |
| `left_nearest_distance_m`, `right_nearest_distance_m` | Distance from hand to closest interactable | Lower means the hand is nearer a target |
| `left_approach_rate_mps`, `right_approach_rate_mps` | Closing speed toward the current nearest target | Positive means the hand is moving toward a target |
| `left_gaze_alignment`, `right_gaze_alignment` | Hand/view alignment proxy | Higher means the hand/target is more aligned with the headset view direction |
| `left_interaction_evidence`, `right_interaction_evidence` | Pinch-based interaction evidence | Higher means more explicit interaction-like behavior |
| `left_target_stability_seconds`, `right_target_stability_seconds` | Duration for which the same target stayed nearest | Intended target-commitment proxy; currently lower-trust than the other features |

## Full Trial Quality Metrics

These are produced by:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/extract_quality_metrics.py`

| Variable | Meaning | What it implies |
| --- | --- | --- |
| `attempts_total` | Number of task attempts logged | Total trial workload |
| `completion_count` | Successful task completions | Task success |
| `failure_count` | Failed attempts | Quality loss |
| `error_rate_pct` | Failure rate as a percentage | Lower is better |
| `unique_targets_touched` | Count of distinct targets used | Task/scene coverage |
| `unique_interactors_used` | Count of distinct interaction pathways used | Breadth of interaction behavior |
| `hover_*`, `select_*`, `grab_*`, `poke_*`, `snap_*` counts | Event-family totals | Which interaction families were actually exercised |

## Recommended Reading Order

For actuator screening:
1. check actuator verification fields first
2. compare `frame_proxy_us_mean`, `app_gpu_us_mean`, `cpu_util_pct_mean`, and `gpu_util_pct_mean`
3. inspect `fps_mean`
4. only then interpret `power_w_mean`
5. always compare `temp_c_mean` before making any power claim

For full study runs:
1. verify phase segmentation and quality counts
2. inspect `governor_state` distribution within each phase
3. interpret the feature fields that drove those states
