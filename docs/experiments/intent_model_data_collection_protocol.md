# Intent Model Data Collection Protocol

Purpose: collect clean training data for the learned `Idle / Approach / Active` baseline without confounding the behavior with adaptive actuator changes.

## Scene And Runtime Configuration

Use:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Samples/XR Interaction Toolkit/3.4.0/Hands Interaction Demo/SandBox.unity`

Required scene settings:
1. `Study_Manager -> TrialProtocolRunner.conditionLabel = intent_model_dataset`
2. `Study_Manager -> HandVisualPolicyActuator.controlMode = ForceFull`
3. `Study_Manager -> TrialProtocolRunner.enableTrainingFeatureExport = true`
4. `Study_Manager -> TrialProtocolRunner.trainingFeatureExportIntervalSeconds = 0.1`

Why:
1. training data should reflect natural task behavior
2. adaptive hand hiding should not change how the subject performs the task
3. the model needs high-rate features, not only 1 Hz summaries

## What Gets Logged

Standard outputs:
1. `TRIAL_MARKER`
2. `TRIAL_HAND_METRIC`
3. `TRIAL_HAND_FEATURE`
4. `TRIAL_QUALITY`

New model-training output:
1. `TRIAL_HAND_TRAIN`
   - emitted at `10 Hz`
   - contains instantaneous per-hand feature values and current governor state

Per-run extracted training table:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/runs/<run_id>.training_table.csv`

## Operator Instructions

Do the normal 4-phase task exactly as scripted.

### `Idle_OnScreen`
1. look at the on-screen marker
2. keep hands on the intended markers
3. minimize finger motion

### `Idle_Peripheral`
1. look at the yellow focus marker
2. keep hands on the side markers
3. minimize finger motion

### `Reach`
1. use the intended reach-and-return motion
2. keep the rhythm deliberate and repeatable
3. do not add extra exploratory gestures

### `Interaction`
1. perform the normal loop order
2. do not intentionally speed up or slow down to “help the model”
3. behave naturally and consistently

## Initial Dataset Plan

Collect at least `4` runs first:

1. `20260402_subject01_sandbox_intentmodel_trial01`
2. `20260402_subject01_sandbox_intentmodel_trial02`
3. `20260402_subject01_sandbox_intentmodel_trial03`
4. `20260402_subject01_sandbox_intentmodel_trial04`

That is enough for:
1. verifying `TRIAL_HAND_TRAIN` integrity
2. generating the first weak-label training table
3. training the first logistic-regression baseline

It is **not** enough for a final subject-independent claim.

## Run Helper

Use:
1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_intent_model_dataset.sh`

The helper:
1. starts/stops logcat capture
2. pulls OVR metrics
3. runs phase + quality extraction
4. runs intent pipeline checks
5. exports a per-run weak-label training table

## After Four Runs

1. concatenate the run tables into one dataset
2. inspect label balance
3. train logistic regression
4. train LightGBM
5. compare against the heuristic baseline
