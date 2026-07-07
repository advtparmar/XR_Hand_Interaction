# Actuator Screening Matrix

Purpose: define how each actuator is screened before spending more Quest runs on noisy whole-device power comparisons.

This matrix is for **Stage 1 actuator screening**, not final adaptive evaluation.
The goal is to answer:

1. Does the actuator touch a workload that is measurably expensive?
2. Can we amplify that workload with a stressor?
3. Does aggressive oracle control move runtime efficiency signals before we even ask about power?

If the answer to (1)-(3) is "no", the actuator should be deprioritized or dropped.

## Screening Order

Priority is based on two constraints:

1. likely to affect measurable runtime efficiency signals
2. easy to stress-test in a controlled way

| Priority | Actuator | Why first / later | Stress-test readiness | Current status |
| --- | --- | --- | --- | --- |
| 1 | `raycast_budget` | Most likely to move user-side CPU/query work; clean stressor available | High | `screened: weak positive` |
| 2 | `hand_visual_policy` | Likely to move GPU/frame cost; stressor is simple | High | `screened: strong positive` |
| 3 | `interactor_query_cadence` | Already implemented, but early evidence suggests weak leverage unless stressor is improved | High | `screened: weak positive` |
| 4 | `interactor_enable_profile` | Could matter if many interactor families are active simultaneously | High | `screened: weak positive` |
| 5 | `hover_visual_refresh` | Object-side visual work may move GPU/frame metrics if hover churn is dense | High | `screened: low priority / reject` |
| 6 | `joint_processing_detail` | Plausible CPU effect, but app-side controllable work is still unclear | Low | `unscreened by choice` |
| 7 | `smoothing_filter_strength` | Likely weakest direct energy lever; more of a latency/quality knob | Low | `screened: low priority / reject` |

## Actuator-Specific Screens

### 1) `raycast_budget`

Controlled workload:
1. ray interactor updates
2. speculative overlap / candidate checks
3. collider traversal in the user-facing interaction volume

Amplified stressor:
1. a dense wall of colliders/interactables placed directly in front of the table, inside the likely hand/ray path
2. at least `100 / 500 / 1000` candidate colliders available in the same frontal workspace

Oracle screen:
1. `raycast_idle_hz=12`
2. `raycast_approach_hz=30`
3. `raycast_active_hz=72`
4. compare to `72 / 72 / 72`

Primary screening metrics:
1. `frame_proxy_us_mean`
2. `cpu_util_pct_mean`
3. `app_gpu_us_mean`
4. `quality_attempts_total`
5. `quality_failure_count`

Early drop rule:
1. If dense frontal load does not measurably increase `frame_proxy_us_mean` or `cpu_util_pct_mean`, drop or deprioritize.
2. If aggressive oracle throttling does not recover any of those metrics, drop.

Recommendation:
1. `Completed first screen`
2. Detailed runbook:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/raycast_budget_screening_protocol.md`
3. Current interpretation:
   - keep as a candidate because workload proxies moved
   - treat as weak for power

### 2) `hand_visual_policy`

Controlled workload:
1. hand mesh rendering
2. material/shader cost
3. visible hand update/render complexity

Amplified stressor:
1. both hands visible for the full protocol
2. exaggerated "full" visual profile versus simplified or hidden idle profile
3. if available, add outline/ghost/proxy effects only in the heavy profile

Oracle screen:
1. heavy profile in all states vs simplified idle profile and full active profile
2. compare `full/full/full` to `off-or-simplified/simplified/full`

Primary screening metrics:
1. `gpu_util_pct_mean`
2. `app_gpu_us_mean`
3. `frame_proxy_us_mean`
4. `fps_mean`
5. `quality_error_rate_pct`

Early drop rule:
1. If full-vs-simplified visuals do not move GPU/frame metrics, deprioritize.

Recommendation:
1. `Second`
2. Detailed runbook:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/hand_visual_policy_screening_protocol.md`
3. Current interpretation:
   - keep as a priority actuator because GPU/frame signals moved clearly under a clean A-B-A screen
   - stronger than `raycast_budget` so far

### 3) `interactor_query_cadence`

Controlled workload:
1. governed interactor component update/query frequency

Amplified stressor:
1. many governed interactors
2. many nearby candidate targets in the actual query region
3. candidate objects must be in front of the user, not behind or outside the likely path

Oracle screen:
1. reduced condition:
   - `queryIdleHz = 12`
   - `queryApproachHz = 12`
   - `queryActiveHz = 12`
2. compare to full condition:
   - `queryIdleHz = 90`
   - `queryApproachHz = 90`
   - `queryActiveHz = 90`

Primary screening metrics:
1. `frame_proxy_us_mean`
2. `cpu_util_pct_mean`
3. `quality_attempts_total`
4. `quality_failure_count`

Current evidence:
1. accepted bracket:
   - `20260402_subject01_querycadencestress_full_trial03`
   - `20260402_subject01_querycadencestress_reduced_trial02`
   - `20260402_subject01_querycadencestress_full_trial05`
2. temperature-matched comparison (`reduced_trial02` vs `full_trial05`) showed:
   - `frame_proxy_us_mean`: `-1.52%`
   - `app_gpu_us_mean`: `-2.64%`
   - `cpu_util_pct_mean`: `-2.22%`
3. effect remains diluted by high `bypass_selecting_count` and broad interactor auto-discovery
4. treat this actuator as a weak positive, not a lead candidate

Early drop rule:
1. If a corrected frontal query stressor still fails to move CPU/frame metrics, drop.

Recommendation:
1. `Completed`
2. Detailed runbook:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/interactor_query_cadence_screening_protocol.md`

### 4) `interactor_enable_profile`

Controlled workload:
1. active interactor families: near, far, poke, socket
2. family-specific candidate processing

Amplified stressor:
1. scene with many usable elements of each family active at once
2. interactor families distributed in the same reachable region

Oracle screen:
1. `all families enabled`
2. compare against `idle disables poke/socket/far` while active keeps all enabled

Primary screening metrics:
1. `cpu_util_pct_mean`
2. `frame_proxy_us_mean`
3. `quality_unique_interactors_used`
4. `quality_failure_count`

Early drop rule:
1. If enabling/disabling families under heavy family density does not move runtime proxies, deprioritize.

Recommendation:
1. `Fourth`
2. Detailed runbook:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/interactor_enable_profile_screening_protocol.md`
3. Current interpretation:
   - keep as a candidate, but weaker than `hand_visual_policy`
   - current screen covered `NearFar` and `Poke` only; active `Gaze` was not present at runtime

### 5) `hover_visual_refresh`

Controlled workload:
1. hover indicator visual refresh/update cost

Amplified stressor:
1. dedicated `HoverVisualStress.unity` scene
2. `168` hoverable buttons in a frontal wall
3. sustained hand sweep across the wall without deliberate selection

Oracle screen:
1. `ForceReduced`: hover refresh interval `120 ms`
2. `ForceFull`: hover refresh interval `0 ms`

Primary screening metrics:
1. `gpu_util_pct_mean`
2. `frame_proxy_us_mean`
3. `app_gpu_us_mean`
4. `cpu_util_pct_mean`

Early drop rule:
1. If a hover-heavy scene does not move GPU/frame metrics, deprioritize.

Recommendation:
1. `Completed`
2. Detailed runbook:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/hover_visual_refresh_screening_protocol.md`
3. Current interpretation:
   - accepted A-B-A did not produce a meaningful runtime-efficiency improvement
   - reduced run also had lighter hover engagement
   - treat as low priority / reject

### 6) `joint_processing_detail`

Controlled workload:
1. any app-side joint-detail processing beyond the base firmware stream

Amplified stressor:
1. both hands active continuously
2. maximum app-side joint processing path enabled

Oracle screen:
1. high-detail processing in all states vs reduced detail in idle/approach

Primary screening metrics:
1. `cpu_util_pct_mean`
2. `frame_proxy_us_mean`
3. `quality_success_rate_pct`

Early drop rule:
1. If the app-side detail level does not measurably move CPU/frame metrics, drop.

Recommendation:
1. `Not screened`
2. broad screening stops before this actuator unless a clear app-side joint-processing knob is identified

### 7) `smoothing_filter_strength`

Controlled workload:
1. app-side smoothing/filter computation
2. latency-accuracy tradeoff

Amplified stressor:
1. two-hand continuous motion task
2. strong smoothing vs weak smoothing

Oracle screen:
1. compare strong smoothing in all states against minimal smoothing

Primary screening metrics:
1. `quality_interaction_latency_ms`
2. `cpu_util_pct_mean`
3. `frame_proxy_us_mean`

Early drop rule:
1. If stronger smoothing only changes latency/feel but not runtime cost, deprioritize it as an energy actuator.

Recommendation:
1. `Completed`
2. accepted bracket:
   - `20260402_subject01_smoothingfilterstress_strong_trial01`
   - `20260402_subject01_smoothingfilterstress_minimal_trial01`
   - `20260402_subject01_smoothingfilterstress_strong_trial02`
3. current interpretation:
   - no meaningful runtime-efficiency improvement
   - reject as an efficiency actuator

## Screening Decision Rules

For each actuator:

1. `Stressor sensitivity`
   - amplify the workload the actuator is supposed to control
   - if runtime proxies do not move, actuator is weak

2. `Oracle A/B`
   - hold the intent detector fixed
   - force actuator `OFF` vs aggressive `ON`
   - use the same scene and task

3. `Thermal robustness`
   - prefer `A-B-A` sequencing or in-run toggles
   - compare workload proxies first, power second

4. `Keep / drop`
   - keep if runtime efficiency signals move and quality remains acceptable
   - drop if neither workload proxies nor power move under aggressive settings

## Immediate Execution Order

1. Broad screening is complete enough to stop
2. Freeze the kept actuator set:
   - `hand_visual_policy`
   - `raycast_budget`
   - `interactor_enable_profile`
   - optional fourth: `interactor_query_cadence`
3. Move into real-task `StaticHigh / StaticLow / Auto` evaluation starting with `hand_visual_policy`

## Notes

1. The current intent detector is frozen for screening and uses `intentWeightStability = 0`.
2. Screening is about actuator leverage, not final adaptive behavior.
3. Do not use whole-run power mean as the primary decision metric; use runtime efficiency signals first.
