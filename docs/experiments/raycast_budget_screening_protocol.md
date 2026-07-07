# Raycast Budget Screening Protocol

Purpose: define the first actuator screen for `raycast_budget` using a stressor that isolates ray/query workload before relying on noisy whole-device power comparisons.

Primary decision metric is now runtime efficiency signal, not power alone.
In practice, this means:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `timewarp_gpu_us_mean`
4. `cpu_util_pct_mean`
5. `gpu_util_pct_mean`

`power_w_mean` remains secondary.

## 1) Why `raycast_budget` first

This is the best first actuator because:

1. Unity explicitly ties ray interactor quality to raycast count:
   - higher `sampleFrequency` for curved rays means more segments and more ray casts
2. Our current study scene already contains ray-based interactors
3. We already have a reusable frontal-wall stressor in:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/InteractorLoadSweepSpawner.cs`

This does **not** prove power savings in advance.
It only makes `raycast_budget` the strongest first candidate for workload-sensitivity screening.

## 2) Scope of the v1 actuator

The first screen should be narrow and controllable.

Actuator scope for v1:

1. manage `UnityEngine.XR.Interaction.Toolkit.Interactors.XRRayInteractor`
2. do **not** manage `XRGazeInteractor` in v1
3. primary runtime knob:
   - `sampleFrequency`

Rationale:

1. `sampleFrequency` is directly documented as a cost/quality lever for `XRRayInteractor`
2. it is simpler and cleaner than combining multiple ray knobs at once
3. it avoids conflating hand/controller ray behavior with gaze ray behavior

## 3) Stress Scene

Use:

- `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/RaycastBudgetStress.unity`

Why this dedicated scene:

1. it keeps the XR rig, interaction manager, and event system
2. it removes table/manipulation clutter from the study scene
3. it isolates frontal ray/query load better than `SandBox_LoadSweep.unity`
4. it uses the same reusable wall generator

The wall generator already exists in:

- `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/InteractorLoadSweepSpawner.cs`

Current wall generation behavior:

1. vertical wall in front of the user/table
2. root local center:
   - `volumeCenterLocal = (0.0, 0.55, 0.7)`
3. spacing:
   - `(0.06, 0.06, 0.06)`
4. collider radius:
   - `0.02`
5. available counts:
   - `10 / 20 / 50 / 100 / 500 / 1000`

Current dedicated-scene setup:

1. `Table` disabled
2. `TableHandle` disabled
3. `LoadSweep_Manager` added with `InteractorLoadSweepSpawner`
4. default wall settings:
   - `interactablePreset = 500`
   - `volumeCenterLocal = (0.0, 0.75, 1.1)`
   - `spacing = (0.05, 0.05, 0.05)`
   - `colliderRadius = 0.018`

## 4) Completed First Screen

Completed A-B-A runs:
1. `20260325_subject01_raycaststress_raycastbudget_high_trial02`
2. `20260325_subject01_raycaststress_raycastbudget_low_trial02`
3. `20260325_subject01_raycaststress_raycastbudget_high_trial03`

Completed operator behavior:
1. face the frontal wall
2. hold a steady neutral pose
3. minimize head and hand motion
4. let the `60s` timer complete

Observed result:
1. `LOW` (`sampleFrequency=2`) produced a small reduction in workload proxies relative to the bracketing `HIGH` runs (`sampleFrequency=50`)
2. strongest repeatable improvement was in `app_gpu_us_mean`
3. `frame_proxy_us_mean` also improved slightly
4. whole-run power did not show a stable improvement

Interpretation:
1. `raycast_budget` is a weak but real runtime-efficiency actuator
2. it remains a candidate
3. it should not be treated as a strong whole-device power actuator

## 5) Screening Structure

The screen has two stages.

### Stage A: Stressor Sensitivity

Goal:
show that ray-heavy frontal density actually moves runtime workload proxies.

Conditions:

1. `wall_count = 0`
2. `wall_count = 500`
3. `wall_count = 1000`

Actuator:

1. `raycast_budget OFF`

Interpretation:

1. if `500` or `1000` frontal targets do not move CPU/frame metrics, then `raycast_budget` is probably too weak to pursue

### Stage B: Oracle A/B

Goal:
show that aggressively lowering ray query cost recovers some of the stress penalty.

Hold constant:

1. same wall count
2. same scene
3. same trial behavior
4. same detector

Vary:

1. `raycast_budget HIGH`
2. `raycast_budget LOW`

Recommended wall count for Stage B:

1. use the smallest count that already showed a measurable stress response in Stage A
2. likely `500`, else `1000`

## 6) Oracle Profiles

These are screening profiles, not final governor settings.

### High Budget

Use current/default ray quality:

1. `raycast_idle_hz = 72`
2. `raycast_approach_hz = 72`
3. `raycast_active_hz = 72`

Implementation note:

1. for `XRRayInteractor`, v1 should map Hz to an effective `sampleFrequency`
2. keep all other ray parameters fixed

### Low Budget

Aggressive screen:

1. `raycast_idle_hz = 12`
2. `raycast_approach_hz = 30`
3. `raycast_active_hz = 72`

For the first oracle screen, predictor-driven switching is **not** required.
It is acceptable to force the low budget profile for the entire run to test actuator leverage.

## 7) Operator Task For Current Stress Screen

Current standard task:
1. launch the dedicated stress scene
2. face the invisible frontal wall
3. keep a steady neutral pose for `60s`
4. wait for the timer HUD to report `Capture complete`

Why this simpler task was used:
1. it keeps the scene in a steady-state regime
2. it avoids mixing ray-budget changes with task-motion variability
3. it is easier to compare across repeated `HIGH / LOW / HIGH` runs

Future variant:
1. if needed, a more aggressive sweep/hover task can be added later
2. but that is not the method used for the current recorded result

## 8) Metrics To Compare

Primary screening metrics:

1. `frame_proxy_us_mean`
2. `frame_proxy_us_p95`
3. `cpu_util_pct_mean`
4. `app_gpu_us_mean`
5. `gpu_util_pct_mean`

Secondary metrics:

1. `power_w_mean`
2. `temp_c_mean`
3. `thermal_slope_c_per_min`

Quality guard metrics:

1. `quality_failure_count`
2. `quality_error_rate_pct`
3. `quality_attempts_total`

## 9) Pass / Fail Rules

### Stage A pass

Keep `raycast_budget` if:

1. frontal wall density produces a clear workload increase relative to `wall_count = 0`
2. the increase is visible in at least one of:
   - `frame_proxy_us_mean`
   - `cpu_util_pct_mean`
   - `app_gpu_us_mean`

Practical heuristic:

1. if all three metrics remain effectively flat across `0 -> 500 -> 1000`, drop or deprioritize `raycast_budget`

### Stage B pass

Keep `raycast_budget` as a real candidate if:

1. low-budget oracle reduces the workload metrics under the same wall load
2. quality does not collapse

Practical heuristic:

1. if aggressive low-budget control does not recover any measurable runtime cost under the stressor, drop it

## 10) Thermal Control

Do not rely on isolated single-run power means.

Use either:

1. `A-B-A`
   - `High budget`
   - `Low budget`
   - `High budget`

or

2. in-run matched blocks if/when the actuator supports runtime toggling

Decision priority:

1. workload proxies first
2. power second

## 11) Current Scene Observations

From Unity MCP inspection of the study scene:

1. there is at least one `XRRayInteractor` used for teleport-style ray interaction
2. that interactor currently uses:
   - `lineType = Projectile`
   - `sampleFrequency = 50`
   - `maxRaycastDistance = 30`

This strengthens the case that ray-sampling cost is a real, controllable workload in the project.

## 12) Status

Current status:
1. this first raycast-budget screen has been completed
2. the dedicated scene, timer, actuator, and summarizer are in place
3. next action should be a move to the next actuator, not more power-only raycast runs unless a specific follow-up question arises

1. `RaycastBudgetActuator` (new runtime component)
   - discovers managed `XRRayInteractor` components
   - excludes `XRGazeInteractor`
   - applies per-state effective ray budget via `sampleFrequency`

2. oracle override mode
   - force `HIGH` or `LOW` profile regardless of predictor state

3. log output
   - `GOV_ACTUATOR,event=raycast_budget_heartbeat`
   - include observed profile and managed count

## 12) Decision

Proceed with `raycast_budget` if and only if:

1. Stage A shows frontal ray-load sensitivity
2. Stage B shows recoverable runtime savings

If either fails, move to:

1. `hand_visual_policy`

## 13) Actual-Study Evaluation

The dedicated stress scene is only the screening step.
Actual-study evaluation should happen only in a scene where ray-based aiming is part of the real task.

Recommended actual-study comparison:
1. `StaticHigh`
2. `StaticLow`
3. `Auto`

Meaning:
1. `StaticHigh`
   - full ray budget for the whole run
2. `StaticLow`
   - reduced ray budget for the whole run
3. `Auto`
   - intent-driven switching between low and high

Recommended actual-study task structure:
1. idle while facing distant targets
2. aim at distant targets
3. dwell or hover on them
4. perform actual ray-based selections
5. return to idle

Why:
1. this exercises the exact workload the actuator controls
2. it gives usable quality measures such as missed acquisition, hover latency, and selection failure

Decision rule in the actual study:
1. `StaticLow` is the lower-bound quality control
2. `StaticHigh` is the upper-bound quality reference
3. `Auto` should preserve most of `StaticHigh` quality while recovering part of the runtime-efficiency gain seen in screening
