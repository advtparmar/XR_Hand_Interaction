# Raycast-Budget Real-Task Protocol

Purpose: evaluate `raycast_budget` in the real `SandBox.unity` task after `hand_visual_policy` has been frozen as the primary actuator result.

## Scene

Use:

`/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Samples/XR Interaction Toolkit/3.4.0/Hands Interaction Demo/SandBox.unity`

Current prepared setup:

1. `Study_Manager -> RaycastBudgetActuator` is attached.
2. `RaycastBudgetActuator` auto-discovers non-gaze `XRRayInteractor` objects.
3. The scene currently has two governed teleport ray interactors and one excluded gaze interactor.
4. `HandVisualPolicyActuator.controlMode = ForceFull` to avoid confounding raycast-budget runs with hand-visual changes.
5. `TrialProtocolRunner.governorStateSource = ExternalLightGbm` remains enabled so the `Auto` condition can use the LightGBM governor.

## Conditions

Use the same 4-phase task as the hand-visual real-task block.

Profiles:

1. `StaticHigh`
   - `RaycastBudgetActuator.controlMode = ForceHigh`
   - effective sample frequency: `50`
2. `StaticLow`
   - `RaycastBudgetActuator.controlMode = ForceLow`
   - effective sample frequency: `2`
3. `LightGBM Auto`
   - `RaycastBudgetActuator.controlMode = Auto`
   - `Idle = 2`
   - `Approach = 20`
   - `Active = 50`

Keep hand visuals fixed:

1. `HandVisualPolicyActuator.controlMode = ForceFull`

## Helper

Use:

`/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_raycast_budget_realtask.sh`

The helper:

1. starts/stops log capture
2. pulls OVR metrics
3. extracts phase metrics
4. extracts quality metrics
5. runs intent pipeline validation
6. updates `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/actuator_results_matrix.csv`

## Run Count

Target for reportable real-task evidence:

1. `StaticHigh x3`
2. `StaticLow x3`
3. `LightGBM Auto x3`

If the first `StaticHigh` run does not show valid `GOV_ACTUATOR,event=raycast_budget_*` logs with `managed_count > 0`, stop and debug before collecting more runs.

## Temperature Discipline

Use the same range as the hand-visual block:

1. ideal start: about `37 C`
2. acceptable start: `36-38 C`
3. avoid starting at `39 C+`

Check:

```bash
adb shell dumpsys battery | grep -Ei "temperature|level|status|health|present"
```

Interpretation:

1. `temperature: 370` means `37.0 C`

## Analysis

After runs are collected, summarize using:

```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_actuator_condition_block.py \
  --block-name raycast_budget_realtask_lightgbm \
  --condition StaticHigh=<run1>,<run2>,<run3> \
  --condition StaticLow=<run1>,<run2>,<run3> \
  --condition LightGBMAuto=<run1>,<run2>,<run3> \
  --delta StaticHigh:StaticLow \
  --delta StaticHigh:LightGBMAuto \
  --delta StaticLow:LightGBMAuto \
  --output-summary /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/raycast_budget_realtask_lightgbm_condition_summary.csv \
  --output-deltas /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/raycast_budget_realtask_lightgbm_condition_deltas.csv \
  --output-md /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/raycast_budget_realtask_lightgbm_summary.md
```
