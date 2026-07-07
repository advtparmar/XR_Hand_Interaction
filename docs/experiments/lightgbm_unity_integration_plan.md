# LightGBM Unity Integration Plan

## Goal

Move from offline LightGBM evaluation to live Unity inference without immediately risking the actuator pipeline.

Primary model artifacts:

1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/booster.txt`
2. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/booster_dump.json`
3. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/unity_model.json`

Replay evidence:

1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/replay_lightgbm_v1_allruns/summary.json`
2. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/replay_lightgbm_v1_allruns/run_phase_summary.csv`

## Why Shadow Mode First

The replay result is strong, but live integration still has two separate risks:

1. feature parity risk
   - Unity must construct the exact same feature vector and temporal windows used offline
2. inference/runtime risk
   - tree evaluation, JSON loading, and per-sample logging must not destabilize the study scene

So the first Unity step should be a shadow predictor, not a direct live actuator swap.

## Recommended Integration Sequence

### 1. Shadow inference

Add a Unity component that:

1. loads `unity_model.json`
2. reconstructs the same temporal feature vector used offline
3. predicts `Idle / Approach / Active` at the same `10 Hz` cadence as `TRIAL_HAND_TRAIN`
4. logs:
   - predicted state
   - per-class probabilities
   - current heuristic state
5. does **not** change any actuator behavior yet

Implementation note:

1. The Unity export should use a flattened tree representation, not deeply nested recursive JSON.
2. Each tree should be stored as fixed arrays for:
   - `is_leaf`
   - `feature_index`
   - `threshold`
   - `left_child`
   - `right_child`
   - `leaf_value`
   - `decision_code`
3. Unity should evaluate nodes iteratively by index.

This avoids the recursive JSON parsing fragility that produced uniform probabilities in the first shadow smoke test.

Important implementation detail:

1. LightGBM `dump_model` leaf values are already shrinkage-scaled.
2. The Unity evaluator must sum `leaf_value` directly.
3. Multiplying by the exported tree `shrinkage` again preserves many argmax decisions but makes probabilities severely underconfident.

Offline validation after this fix:

1. `top1_agreement = 1.0`
2. `mean_abs_probability_diff = 7.1369e-07`
3. `max_abs_probability_diff = 0.0011`

Validation artifact:

1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_unity_export_validation.json`

Acceptance target:

1. idle phases remain almost entirely `Idle`
2. reach phase remains predominantly `Approach`
3. no runaway allocations or frame-time spikes

### 2. Shadow-on-device smoke test

Run one dataset-style trial in:

1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Samples/XR Interaction Toolkit/3.4.0/Hands Interaction Demo/SandBox.unity`

Confirm:

1. model output appears in logcat
2. predicted state occupancy broadly matches the replay summary
3. the existing heuristic state is still available for comparison

### 3. Controlled actuator handoff

Only after the shadow run looks correct:

1. allow `TrialProtocolRunner` to source governor state from the LightGBM predictor
2. keep the heuristic path available behind a toggle
3. preserve explicit dwell / debounce / hysteresis controls

Implementation status:

1. `TrialProtocolRunner` now exposes a governor source toggle:
   - `Heuristic`
   - `ExternalLightGbm`
2. `IntentLightGbmShadowPredictor` now has a filtered output mode:
   - `ShadowOnly`
   - `PublishFilteredState`
3. The published LightGBM control state uses:
   - 4-sample prediction history
   - probability thresholds
   - 150 ms debounce
   - 500 ms minimum dwell
4. `HandVisualPolicyActuator` remains unchanged and continues to read `TrialProtocolRunner.CurrentGovernorState`.

Current saved scene state for the first controlled LightGBM Auto run:

1. `TrialProtocolRunner.conditionLabel = hand_visual_policy_lightgbm_auto`
2. `TrialProtocolRunner.governorStateSource = ExternalLightGbm`
3. `IntentLightGbmShadowPredictor.outputMode = PublishFilteredState`
4. `HandVisualPolicyActuator.controlMode = Auto`
5. `HandVisualPolicyActuator.emitActuatorLogs = true`

Prior-work-backed policy note:

1. Do not let raw per-sample model argmax directly drive the actuator.
2. Use the model as a state estimator and keep the control policy explicit.
3. Aggregate several recent predictions before policy changes.
4. Apply thresholds / dwell / hysteresis after model inference, not inside the model itself.

This matches the deployment pattern used by GazeIntent, which thresholds recent model outputs and maps them to a separate control parameter instead of directly allowing unconstrained per-sample switching.

### 4. First live adaptive block

Use `hand_visual_policy` first.

Target run set:

1. top up `StaticHigh` to `n=3`
2. top up `StaticLow` to `n=3`
3. collect `Auto x3` with LightGBM

## Acceptance Criteria Before Live Auto

1. feature order in Unity matches `unity_model.json`
2. temporal windows match `300 / 600 / 1000 ms`
3. idle chatter is not reintroduced in the shadow logs
4. on-device inference overhead is negligible at `10 Hz`
5. actuator policy still uses explicit state-to-action mapping

## What Not To Do

1. do not embed Python in Unity
2. do not call native LightGBM directly on-device as the first deployment path
3. do not remove the heuristic path until the shadow model is validated

The simplest defensible deployment path is:

1. export LightGBM trees offline
2. evaluate them in C# from `unity_model.json`
3. keep the policy layer explicit
