# Hand Visual Policy Real-Task Protocol

Purpose: move `hand_visual_policy` from stress-screen evidence into the actual 4-phase study task in `SandBox.unity`.

Scene:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Samples/XR Interaction Toolkit/3.4.0/Hands Interaction Demo/SandBox.unity`

Actuator target:
1. `Study_Manager -> HandVisualPolicyActuator`

Control conditions:
1. `StaticHigh`
   - `controlMode = ForceFull`
   - keep the serialized per-state mapping unchanged; `ForceFull` overrides it at runtime
2. `StaticLow`
   - `controlMode = ForceMinimal`
   - keep the serialized per-state mapping unchanged; `ForceMinimal` overrides it at runtime
3. `Auto`
   - `controlMode = Auto`
   - use the serialized state mapping:
     - `Idle`: meshes off
     - `Approach`: meshes on
     - `Active`: meshes on

Scene-specific note:
1. `SandBox.unity` currently auto-discovers the main `HandVisualizer`
2. the stress-scene auxiliary pinch-pointer renderers are not expected to be a major part of this study-scene evaluation

Recommended run order:
1. `StaticHigh`
2. `StaticLow`
3. `StaticHigh`
4. `Auto`

Why this order:
1. `StaticHigh / StaticLow / StaticHigh` gives the same thermal bracket used in stress screening
2. `Auto` then answers whether the predictor recovers some of the `StaticLow` efficiency gain without the full quality penalty

Operator behavior:
1. run the normal 4-phase protocol unchanged
2. do not change your task behavior to compensate for hidden hands
3. if `StaticLow` becomes unusable, keep the run and let quality metrics show the failure rather than improvising a new task

Evaluation focus:
1. runtime efficiency signals:
   - `frame_proxy_us_mean`
   - `app_gpu_us_mean`
   - `cpu_util_pct_mean`
   - `gpu_util_pct_mean`
2. task quality:
   - `quality_error_rate_pct`
   - `quality_completion_count`
   - `quality_interaction_latency_ms`
   - `quality_task_completion_time_ms`
3. intent behavior:
   - `governor_state` distribution by phase
   - `instant_max_intent_proxy_mean`

Interpretation rules:
1. `StaticLow` is a lower-bound quality control, not the desired final policy
2. `Auto` is only a win if it keeps most of `StaticHigh` quality while recovering some of the efficiency gain seen in `StaticLow`
3. if `StaticLow` causes severe task failure, the actuator is still useful, but the low profile must be softened before final evaluation

Helper script:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_hand_visual_policy_realtask.sh`
