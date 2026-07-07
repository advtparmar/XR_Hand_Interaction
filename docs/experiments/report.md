# Intent Governor Progress Report

Last updated: 2026-04-02

## Current Objective
Pivot from "firmware hand-tracking frequency only" to an app-side, intent-driven governor that reduces measurable runtime efficiency cost while preserving interaction quality.

Primary outcome signals are now:
1. `frame_proxy_us_mean`
2. `app_gpu_us_mean`
3. `timewarp_gpu_us_mean`
4. `cpu_util_pct_mean`
5. `gpu_util_pct_mean`

`power_w_mean` is now treated as a secondary confirmation metric because Quest thermal drift is large enough to bury small app-side effects.

## What Is Implemented
1. Intent signal extraction and logging exists in:
   - `unity/Hand Tracking/Assets/Scripts/TrialProtocolRunner.cs`
2. Metrics extraction pipeline includes intent-feature fields:
   - `scripts/extract_phase_metrics.py`
3. Acceptance gate evaluator is in place (exploratory + strict):
   - `scripts/evaluate_acceptance_gates.py`
4. Pre-flight go/no-go checklist exists:
   - `docs/experiments/intent_governor_preflight_checklist.md`
5. Actuator screening order and stressor-based early-drop rules now exist:
   - `docs/experiments/actuator_screening_matrix.md`
6. Dedicated first-actuator runbook now exists for the `raycast_budget` screen:
   - `docs/experiments/raycast_budget_screening_protocol.md`
7. Dedicated `raycast_budget` stress scene now exists:
   - `unity/Hand Tracking/Assets/RaycastBudgetStress.unity`
8. First `raycast_budget` oracle actuator now exists:
   - `unity/Hand Tracking/Assets/Scripts/RaycastBudgetActuator.cs`
9. Whole-run stress summarizer now exists for non-phase stress runs:
   - `scripts/summarize_raycast_stress_run.py`
10. Stress-run wrapper script now exists:
   - `scripts/on_run_raycast_budget_screen.sh`
11. Dedicated second-actuator runbook now exists for the `hand_visual_policy` screen:
   - `docs/experiments/hand_visual_policy_screening_protocol.md`
12. Dedicated `hand_visual_policy` stress scene now exists:
   - `unity/Hand Tracking/Assets/HandVisualStress.unity`
13. Second oracle actuator now exists:
   - `unity/Hand Tracking/Assets/Scripts/HandVisualPolicyActuator.cs`
14. Whole-run stress summarizer now exists for hand-visual runs:
   - `scripts/summarize_hand_visual_stress_run.py`
15. Hand-visual stress-run wrapper script now exists:
   - `scripts/on_run_hand_visual_policy_screen.sh`
16. Central metrics glossary now exists:
   - `docs/experiments/metrics_glossary.md`
17. Dedicated third-actuator runbook now exists for the `interactor_enable_profile` screen:
   - `docs/experiments/interactor_enable_profile_screening_protocol.md`
18. Dedicated `interactor_enable_profile` stress scene now exists:
   - `unity/Hand Tracking/Assets/InteractorProfileStress.unity`
19. Third oracle actuator now exists:
   - `unity/Hand Tracking/Assets/Scripts/InteractorEnableProfileActuator.cs`
20. Procedural interactor-panel stressor now exists:
   - `unity/Hand Tracking/Assets/Scripts/InteractorProfileStressSpawner.cs`
21. Whole-run stress summarizer now exists for interactor-enable-profile runs:
   - `scripts/summarize_interactor_profile_stress_run.py`
22. Interactor-enable-profile stress-run wrapper script now exists:
   - `scripts/on_run_interactor_enable_profile_screen.sh`
23. Dedicated fourth-actuator runbook now exists for the `hover_visual_refresh` screen:
   - `docs/experiments/hover_visual_refresh_screening_protocol.md`
24. Dedicated `hover_visual_refresh` stress scene now exists:
   - `unity/Hand Tracking/Assets/HoverVisualStress.unity`
25. Fourth oracle actuator now exists:
   - `unity/Hand Tracking/Assets/Scripts/HoverVisualRefreshActuator.cs`
26. Procedural hover-target stressor now exists:
   - `unity/Hand Tracking/Assets/Scripts/HoverVisualStressSpawner.cs`
   - `unity/Hand Tracking/Assets/Scripts/HoverVisualTarget.cs`
27. Whole-run stress summarizer now exists for hover-visual-refresh runs:
   - `scripts/summarize_hover_visual_stress_run.py`
28. Hover-visual-refresh stress-run wrapper script now exists:
   - `scripts/on_run_hover_visual_refresh_screen.sh`
29. Dedicated fifth-actuator runbook now exists for the `interactor_query_cadence` screen:
   - `docs/experiments/interactor_query_cadence_screening_protocol.md`
30. Whole-run stress summarizer now exists for interactor-query-cadence runs:
   - `scripts/summarize_query_cadence_stress_run.py`
31. Interactor-query-cadence stress-run wrapper script now exists:
   - `scripts/on_run_interactor_query_cadence_screen.sh`
32. Dedicated sixth-actuator runbook now exists for the `smoothing_filter_strength` screen:
   - `docs/experiments/smoothing_filter_strength_screening_protocol.md`
33. Whole-run stress summarizer now exists for smoothing-filter runs:
   - `scripts/summarize_smoothing_filter_stress_run.py`
34. Smoothing-filter stress-run wrapper script now exists:
   - `scripts/on_run_smoothing_filter_strength_screen.sh`
35. First real-task actuator runbook now exists for `hand_visual_policy` in the study scene:
   - `docs/experiments/hand_visual_policy_realtask_protocol.md`
36. First real-task run helper now exists:
   - `scripts/on_run_hand_visual_policy_realtask.sh`
37. Formal estimator/policy model specification now exists:
   - `docs/experiments/intent_decision_model_spec.md`
38. Model-selection and baseline bring-up plan now exists:
   - `docs/experiments/intent_model_selection_and_baseline_plan.md`
39. High-rate training feature export now exists in the study-scene runtime:
   - `unity/Hand Tracking/Assets/Scripts/TrialProtocolRunner.cs`
40. First weak-label training-table extractor now exists:
   - `scripts/extract_intent_training_table.py`
41. Combined intent-dataset builder now exists:
   - `scripts/build_intent_training_dataset.py`
42. Dependency-free multiclass logistic-regression baseline trainer now exists:
   - `scripts/train_intent_logreg_baseline.py`
43. Concrete report experiment checklist now exists:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/report_experiment_checklist.md`

## New Work Completed In This Update
1. Added runtime intent state machine in `TrialProtocolRunner`:
   - States: `Idle`, `Approach`, `Active`
   - Hysteresis thresholds on intent/speed
   - Debounce + minimum dwell enforcement
   - Optional perceptual downshift gate via `PerceptualSafetyConfig`
2. Added transition/heartbeat logging:
   - `GOV_MODE_CHANGE,event=...`
3. Added current governor state + instant signal snapshot into `TRIAL_HAND_METRIC` rows:
   - `governor_state`
   - `instant_max_speed_mps`
   - `instant_max_intent_proxy`
4. Added scene-agnostic interaction quality instrumentation:
   - `unity/Hand Tracking/Assets/Scripts/InteractionQualityLogger.cs`
   - Auto-attached from `TrialProtocolRunner` when enabled (`enableQualityEventLog`)
   - Emits `TRIAL_QUALITY` events for attempt start/end/abort and interaction events
5. Added quality extraction pipeline:
   - `scripts/extract_quality_metrics.py`
   - Outputs run + phase quality CSVs in `logs/segments/<run_id>/`
6. Wired matrix updater to auto-run quality extraction and ingest quality metrics:
   - `scripts/update_actuator_results_matrix.py`
   - Adds quality integrity/coverage columns to actuator matrix
7. Expanded quality/matrix telemetry for future actuator blocks:
   - scene complexity and interaction load fields (interactable count, target coverage, event mix, normalized event/attempt rates)
8. Expanded matrix schema to store planned actuator configuration variables directly from `--actuator-profile`:
   - query/hover/raycast cadence
   - interactor enable profile (near/far/poke/socket by state)
   - hand visual / joint detail profiles
   - smoothing strength by state
9. Began predictor-feature rebuild for scene-agnostic intent calibration:
   - hand motion now converts through tracking space instead of the HMD transform
   - `TRIAL_HAND_METRIC` now logs explicit interaction evidence (`max pinch strength`) and target-stability duration
   - nearness contribution is motion-gated to reduce false `Approach` bias in dense scenes
   - extraction pipeline (`scripts/extract_phase_metrics.py`) now preserves these new fields in per-sample and per-phase outputs
10. Split extended hand-feature logging into a companion `TRIAL_HAND_FEATURE` stream to avoid Android logcat truncation of long `TRIAL_HAND_METRIC` rows.
11. Added a dedicated stress-scene timer HUD:
   - `unity/Hand Tracking/Assets/Scripts/RaycastStressTimer.cs`

## Raycast Budget Screen Result

Completed runs:
1. `20260325_subject01_raycaststress_raycastbudget_high_trial02`
2. `20260325_subject01_raycaststress_raycastbudget_low_trial02`
3. `20260325_subject01_raycaststress_raycastbudget_high_trial03`

Validated setup facts:
1. all three runs generated `500` frontal wall targets on XRI interaction layer `Teleport`
2. all three runs governed exactly `2` non-gaze `XRRayInteractor` rays
3. `HIGH` runs held `sampleFrequency=50`
4. `LOW` run held `sampleFrequency=2`
5. the timer completed normally in every run
6. the selected OVR CSV in each run folder matched the run window, not an older capture

Observed result:
1. `LOW` produced a small reduction in workload proxies relative to the bracketing `HIGH` runs
2. strongest repeatable signal was in `app_gpu_us_mean`
3. `frame_proxy_us_mean` also improved slightly
4. `cpu_util_pct_mean` and `gpu_util_pct_mean` stayed nearly flat
5. whole-run power did not show a stable win

Interpretation:
1. `raycast_budget` is a weak but real runtime-efficiency actuator
2. it should remain in the candidate set
3. it should not be treated as a strong standalone power-saving actuator
4. this result supports the decision to evaluate actuators on runtime efficiency signals first, power second

## Hand Visual Policy Screen Result

Accepted runs:
1. `20260325_subject01_handvisualstress_handvisualpolicy_full_trial01`
2. `20260325_subject01_handvisualstress_handvisualpolicy_minimal_trial02`
3. `20260325_subject01_handvisualstress_handvisualpolicy_full_trial02`

Rejected run:
1. `20260325_subject01_handvisualstress_handvisualpolicy_minimal_trial01`
2. reason:
   - aborted early
   - no timer-complete event
   - not used in the A-B-A comparison

Validated setup facts:
1. all accepted runs governed `1` hand visualizer and `2` auxiliary pinch-pointer renderers
2. full runs held:
   - `drawMeshes=True`
   - `auxiliary=True`
3. minimal run held:
   - `drawMeshes=False`
   - `auxiliary=False`

Observed result using the bracketing full-run average vs the accepted minimal run:
1. `frame_proxy_us_mean`: `-10.23%`
2. `app_gpu_us_mean`: `-22.27%`
3. `gpu_util_pct_mean`: `-9.63%`
4. `cpu_util_pct_mean`: `-2.00%`
5. `power_w_mean`: `-2.84%`
6. `fps_mean`: effectively unchanged
7. `temp_c_mean`: effectively matched across the A-B-A bracket

Interpretation:
1. `hand_visual_policy` is currently the strongest screened actuator
2. unlike `raycast_budget`, the efficiency signal is clear even before leaning on whole-device power
3. it should remain near the top of the actuator queue

## Interactor Enable Profile Screen Result

Accepted runs:
1. `20260325_subject01_interactorprofilestress_enableprofile_full_trial01`
2. `20260325_subject01_interactorprofilestress_enableprofile_reduced_trial01`
3. `20260325_subject01_interactorprofilestress_enableprofile_full_trial02`

Validated setup facts:
1. all accepted runs generated `168` panel targets
2. all accepted runs managed `8` interactor components
3. runtime `ForceFull` breakdown:
   - `NearFar = 4 enabled`
   - `Poke = 4 enabled`
   - `Gaze = 0 enabled`
4. runtime `ForceReduced` breakdown:
   - `NearFar = 0 enabled`
   - `Poke = 0 enabled`
   - `Gaze = 0 enabled`

Important caveat:
1. the current screen did not actually include an active governed gaze interactor at runtime
2. interpret this result as `NearFar + Poke` reduction, not a full three-family result

Observed result using the bracketing full-run average vs the reduced run:
1. `frame_proxy_us_mean`: `-1.65%`
2. `cpu_util_pct_mean`: `-5.78%`
3. `gpu_util_pct_mean`: `-2.44%`
4. `timewarp_gpu_us_mean`: `-5.96%`
5. `app_gpu_us_mean`: `+0.44%`
6. `power_w_mean`: `-1.02%`
7. `temp_c_mean`: effectively matched

Interpretation:
1. `interactor_enable_profile` is a weak positive actuator
2. the signal is mainly CPU-side
3. it is clearly weaker than `hand_visual_policy`
4. it should remain in the candidate set, but not as a lead actuator

## Hover Visual Refresh Status

Accepted runs:
1. `20260330_subject01_hovervisualstress_hoverrefresh_full_trial05`
2. `20260330_subject01_hovervisualstress_hoverrefresh_reduced_trial06`
3. `20260330_subject01_hovervisualstress_hoverrefresh_full_trial07`

Rejected runs:
1. `20260330_subject01_hovervisualstress_hoverrefresh_reduced_trial03`
2. `20260330_subject01_hovervisualstress_hoverrefresh_reduced_trial04`
3. reason:
   - incomplete timer/log capture before the no-stacktrace logging fix
   - not used in the final A-B-A interpretation

Validated setup facts:
1. all accepted runs generated `168` hover targets
2. full runs held:
   - `target_refresh_interval_ms=0.0`
3. reduced run held:
   - `target_refresh_interval_ms=120.0`

## Intent Model Dataset Status

Collected runs:
1. `20260402_subject01_sandbox_intentmodel_trial01`
2. `20260402_subject01_sandbox_intentmodel_trial02`
3. `20260402_subject01_sandbox_intentmodel_trial03`
4. `20260402_subject01_sandbox_intentmodel_trial04`

Validated facts:
1. all four runs passed `check_intent_pipeline.py`
2. all four runs passed `validate_intent_state_behavior.py`
3. all four runs passed quality extraction with zero failures
4. each run produced a per-run training table in:
   - `analysis/intent_model/runs/`

Aggregate dataset:
1. total rows: `4863`
2. labeled rows: `4458`
3. label counts:
   - `Idle = 2344`
   - `Approach = 1694`
   - `Active = 420`
   - `Unlabeled = 405`
4. phase alignment is correct:
   - idle phases map to `Idle`
   - reach maps to `Approach`
   - interaction contributes `Approach`, `Active`, and `Unlabeled`

## First Logistic Baseline Status

Dataset artifacts:
1. full combined table:
   - `analysis/intent_model/training_table_v1.csv`
2. labeled-only table:
   - `analysis/intent_model/training_table_v1_labeled.csv`

Initial model bring-up:
1. a first logistic baseline including `target_stability` was trained successfully
2. it scored strongly, but `target_stability` dominated the learned weights
3. because `target_stability` is already treated as semantically weak in the runtime heuristic, that version is not the defensible primary baseline

Defensible baseline:
1. a second logistic baseline excluding `target_stability` was trained and evaluated with leave-one-run-out splits
2. artifacts are in:
   - `analysis/intent_model/logreg_baseline_v2_nostability/`

Observed result for the no-stability baseline:
1. aggregate accuracy: `0.8320`
2. aggregate macro F1: `0.8046`
3. incumbent heuristic accuracy: `0.5498`
4. incumbent heuristic macro F1: `0.5024`

Interpretation:
1. the learned logistic baseline is already materially better than the current heuristic on the weak-label dataset
2. the current heuristic remains useful as an engineering baseline, but it is no longer the strongest estimator on the collected data
3. the next model step should be a stronger tabular learner such as `LightGBM` once dependencies are available

Temporal follow-up:
1. the logistic trainer now supports temporal-window features directly
2. the first temporal no-stability baseline was trained on the full combined table using `300 / 600 / 1000 ms` lookback windows
3. artifacts are in:
   - `analysis/intent_model/logreg_baseline_v3_temporal_nostability/`

Observed result for the temporal no-stability baseline:
1. aggregate accuracy: `0.8717`
2. aggregate macro F1: `0.8372`
3. this improves on the instantaneous no-stability baseline:
   - accuracy: `0.8320 -> 0.8717`
   - macro F1: `0.8046 -> 0.8372`
4. the main gain is reduced `Approach -> Idle` collapse during `Reach`

Interpretation:
1. temporal context is materially useful even for the simple logistic baseline
2. this aligns with prior logistic-regression intent literature, which typically used short temporal windows rather than purely instantaneous features
3. the strongest defensible baseline so far is now the temporal no-stability logistic model, not the instantaneous version

Expanded feature-block follow-up:
1. the runtime export now includes head-motion features for future dataset runs:
   - `head_linear_speed_mps`
   - `head_angular_speed_dps`
2. the extractor and trainer now support a broader feature set including:
   - cross-hand asymmetry
   - target-distance asymmetry
   - interaction recency
   - target recency
   - speed variance and slope
   - recent positive-approach ratios
   - temporal interaction persistence
   - temporal head-motion windows
3. new instantaneous no-stability baseline with expanded feature blocks:
   - `analysis/intent_model/logreg_baseline_v4_nostability_featureblocks/`
   - accuracy: `0.8896`
   - macro F1: `0.8508`
4. new temporal no-stability baseline with expanded feature blocks:
   - `analysis/intent_model/logreg_baseline_v5_temporal_nostability_featureblocks/`
   - accuracy: `0.9201`
   - macro F1: `0.8886`
5. this improves on the earlier temporal no-stability baseline:
   - accuracy: `0.8717 -> 0.9201`
   - macro F1: `0.8372 -> 0.8886`
6. important caveat:
   - the current four-run dataset was collected before head motion was added to `TRIAL_HAND_TRAIN`
   - so head-motion features are implemented for future runs, but effectively zero in the current training table

Eight-run head-motion follow-up:
1. four additional dataset runs were collected with active head-motion export:
   - `20260403_subject01_sandbox_intentmodel_headmotion_trial01`
   - `20260403_subject01_sandbox_intentmodel_headmotion_trial02`
   - `20260403_subject01_sandbox_intentmodel_headmotion_trial03`
   - `20260403_subject01_sandbox_intentmodel_headmotion_trial04`
2. the combined labeled training table now contains:
   - rows: `8929`
   - `Idle = 4687`
   - `Approach = 3355`
   - `Active = 887`
3. because the environment still has no `numpy`, `sklearn`, `lightgbm`, or `xgboost`, the pure-Python logistic trainer was rerun with a reduced but matched configuration for tractable iteration:
   - epochs: `20`
   - bootstrap samples: `100`
4. the eight-run temporal no-stability logistic baseline with the expanded feature blocks and head-motion support is now:
   - `analysis/intent_model/logreg_baseline_v6_temporal_nostability_featureblocks_headmotion_e20_b100_opt2/`
   - accuracy: `0.8939`
   - macro F1: `0.8487`
   - accuracy 95% CI: `[0.8880, 0.8996]`
   - macro F1 95% CI: `[0.8398, 0.8580]`
   - median fold accuracy: `0.8916`
   - median fold macro F1: `0.8469`
5. compared with the heuristic on the same eight-run table:
   - heuristic accuracy: `0.5509`
   - heuristic macro F1: `0.5084`
6. class F1 for the eight-run learned baseline:
   - `Idle = 0.9545`
   - `Approach = 0.8608`
   - `Active = 0.7307`
7. main residual errors in the eight-run learned baseline remain:
   - `Interaction: Approach -> Active = 392`
   - `Reach: Approach -> Idle = 218`
   - `Idle_Peripheral: Idle -> Approach = 125`
8. matched head-motion ablation result:
   - `analysis/intent_model/logreg_baseline_v6_temporal_nostability_featureblocks_nohead_e20_b100_opt2/`
   - accuracy: `0.8939`
   - macro F1: `0.8486`
9. interpretation:
   - the additional four runs improved dataset coverage and made the head-motion fields real
   - under the current feature set and weak labels, head motion does not yet provide a meaningful aggregate gain
   - the strongest practical signal is still coming from the temporal hand-target-interaction features rather than head motion

Weak-label tightening follow-up:
1. the extractor was tightened in `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/extract_intent_training_table.py` in two places:
   - late pre-attempt `Interaction` rows inside `250 ms` of `attempt_start` are now labeled `Active`
   - low-motion `Reach` boundary rows below `0.03 m/s` are now removed from `Approach` and marked `Unlabeled`
2. this relabeled dataset branch is preserved separately:
   - per-run tables: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/runs_relabeled_v3/`
   - combined table: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table_v3_relabeled.csv`
   - labeled table: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table_v3_relabeled_labeled.csv`
3. resulting label counts are:
   - `Idle = 4687`
   - `Approach = 2665`
   - `Active = 1209`
4. the relabeled temporal logistic baseline is now:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/logreg_baseline_v8_temporal_nostability_featureblocks_relabeledreach_e20_b100/`
   - accuracy: `0.9074`
   - macro F1: `0.8710`
   - accuracy 95% CI: `[0.9019, 0.9121]`
   - macro F1 95% CI: `[0.8632, 0.8781]`
   - median fold accuracy: `0.9100`
   - median fold macro F1: `0.8735`
5. compared with the earlier eight-run baseline:
   - accuracy: `0.8939 -> 0.9074`
   - macro F1: `0.8487 -> 0.8710`
   - `Active` F1: `0.7307 -> 0.7816`
6. the main remaining errors are now:
   - `Interaction: Approach -> Active = 393`
   - `Idle_Peripheral: Idle -> Approach = 90`
   - `Reach: Approach -> Idle = 84`
7. interpretation:
   - label quality was a real bottleneck
   - tightening the weak labels improved the offline baseline more than the added head-motion features did
   - the next model step should build on the relabeled table, not the earlier weaker labels

LightGBM baseline bring-up:
1. a workspace-local ML environment was created at:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/.venv-intent-ml-ssp/`
2. it uses the existing `python 3.10` scientific stack from the local `data_science` conda environment via `--system-site-packages`
3. `lightgbm 4.6.0` was installed there and a dedicated trainer was added:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/train_intent_lightgbm_baseline.py`
4. because the prebuilt wheel uses OpenMP, the training command had to run outside the sandbox with conservative runtime settings:
   - `OMP_NUM_THREADS=1`
   - `LIBOMP_USE_HIDDEN_HELPER_TASK=0`
   - `KMP_USE_SHM=0`
5. the trained LightGBM baseline is:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/`
   - dataset: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table_v3_relabeled_labeled.csv`
6. observed LightGBM result:
   - accuracy: `0.9519`
   - macro F1: `0.9290`
   - accuracy 95% CI: `[0.9471, 0.9557]`
   - macro F1 95% CI: `[0.9215, 0.9348]`
   - median fold accuracy: `0.9511`
   - median fold macro F1: `0.9333`
7. class F1:
   - `Idle = 0.9859`
   - `Approach = 0.9284`
   - `Active = 0.8726`
8. compared with the current best logistic baseline:
   - accuracy: `0.9074 -> 0.9519`
   - macro F1: `0.8710 -> 0.9290`
   - `Active` F1: `0.7816 -> 0.8726`
9. main remaining LightGBM errors are still semantically plausible:
   - `Interaction: Approach -> Active = 133`
   - `Interaction: Active -> Approach = 125`
   - `Idle_Peripheral: Idle -> Approach = 53`
   - `Reach: Approach -> Idle = 42`
10. highest-gain LightGBM features are still dominated by temporal hand-target-interaction signals:
    - `speed_abs_diff_mean_w1000`
    - `interaction_max_w1000`
    - `speed_balance_mean_w1000`
    - `time_since_interaction_ms`
    - `max_interaction_evidence`
11. conclusion:
    - LightGBM is now the strongest offline model in the project by a clear margin
    - the next transition should be from offline evaluation to deployable inference design, not more baseline searching
12. deployable LightGBM artifacts now exist in the trained-model directory:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/booster.txt`
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/booster_dump.json`
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/unity_model.json`
13. an offline replay script now exists:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/replay_intent_lightgbm_predictions.py`
14. replay over the eight dataset runs was executed and written to:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/replay_lightgbm_v1_allruns/`
15. replay result:
    - `Idle_OnScreen`
      - LightGBM: `Idle 1.000`, `Approach 0.000`, `Active 0.000`
      - heuristic: `Idle 0.680`, `Approach 0.320`, `Active 0.000`
      - average transitions per run: `0.00` vs `31.25`
    - `Idle_Peripheral`
      - LightGBM: `Idle 0.9996`, `Approach 0.0004`, `Active 0.0000`
      - heuristic: `Idle 0.5222`, `Approach 0.4184`, `Active 0.0594`
      - average transitions per run: `0.12` vs `42.75`
    - `Reach`
      - LightGBM: `Idle 0.0413`, `Approach 0.9464`, `Active 0.0123`
      - heuristic: `Idle 0.1091`, `Approach 0.5266`, `Active 0.3643`
      - average transitions per run: `4.00` vs `50.38`
    - `Interaction`
      - LightGBM: `Idle 0.0528`, `Approach 0.3347`, `Active 0.6125`
      - heuristic: `Idle 0.0333`, `Approach 0.3569`, `Active 0.6098`
      - average transitions per run: `50.12` vs `36.00`
16. replay interpretation:
    - the model fixes the idle eagerness problem that blocked the heuristic `Auto` run
    - it keeps `Reach` predominantly in `Approach` instead of over-escalating to `Active`
    - `Interaction` occupancy remains close to the heuristic, which is the desired behavior
17. immediate next step after replay:
    - integrate the exported `unity_model.json` into a Unity shadow-inference path before using it to drive actuators live
4. the final stressor uses procedural hover targets because the earlier XRIT sample-affordance prefab path emitted runtime exceptions and was rejected

Observed result using the bracketing full-run average vs the reduced run:
1. `frame_proxy_us_mean`: `+1.45%`
2. `app_gpu_us_mean`: `-0.41%`
3. `timewarp_gpu_us_mean`: `+5.41%`
4. `cpu_util_pct_mean`: `-0.19%`
5. `gpu_util_pct_mean`: `+0.80%`
6. reduced run hover engagement was lighter:
   - `hovered_target_count_mean`: `1.810 -> 1.549`

Interpretation:
1. `hover_visual_refresh` is weak to negative
2. there is no clear runtime-efficiency win in the accepted A-B-A set
3. it should be treated as a low-priority or reject candidate

## Interactor Query Cadence Screen Result

Accepted runs:
1. `20260402_subject01_querycadencestress_full_trial03`
2. `20260402_subject01_querycadencestress_reduced_trial02`
3. `20260402_subject01_querycadencestress_full_trial05`

Validated setup facts:
1. all accepted runs generated `168` panel targets
2. all accepted runs managed `11` discovered interactors
3. full runs held:
   - `queryIdleHz = 90`
   - `queryApproachHz = 90`
   - `queryActiveHz = 90`
4. reduced run held:
   - `queryIdleHz = 12`
   - `queryApproachHz = 12`
   - `queryActiveHz = 12`

Important caveats:
1. auto-discovery still governed `11` interactors, broader than the ideal minimal set
2. `bypass_selecting_count` stayed high (`4-5`), so some interactors remained enabled and diluted the cadence effect
3. the fairest comparison is `reduced_trial02` vs `full_trial05`, because those two runs are temperature-matched

Observed result in the matched comparison (`reduced_trial02` vs `full_trial05`):
1. `frame_proxy_us_mean`: `-1.52%`
2. `app_gpu_us_mean`: `-2.64%`
3. `cpu_util_pct_mean`: `-2.22%`
4. `gpu_util_pct_mean`: `-0.27%`
5. `power_w_mean`: `-10.10%`
6. `timewarp_gpu_us_mean`: `+1.14%`

Interpretation:
1. `interactor_query_cadence` is a weak positive actuator
2. the effect is smaller and less reliable than `hand_visual_policy`
3. it remains a candidate, but not a lead one

## Smoothing Filter Strength Screen Result

Accepted runs:
1. `20260402_subject01_smoothingfilterstress_strong_trial01`
2. `20260402_subject01_smoothingfilterstress_minimal_trial01`
3. `20260402_subject01_smoothingfilterstress_strong_trial02`

Validated setup facts:
1. all accepted runs used the dedicated empty-scene hand-motion stressor
2. strong runs held:
   - `mode = ForceStrong`
   - smoothing processor enabled
3. minimal run held:
   - `mode = ForceMinimal`
   - smoothing processor disabled
4. accepted summaries were regenerated after PID-scoped log filtering so `modes_seen` now reflects only the active run window

Observed result using the bracketing strong-run average vs the minimal run:
1. `frame_proxy_us_mean`: `-0.39%`
2. `app_gpu_us_mean`: `-1.80%`
3. `timewarp_gpu_us_mean`: `+1.84%`
4. `cpu_util_pct_mean`: `+0.80%`
5. `gpu_util_pct_mean`: `-0.17%`
6. `power_w_mean`: `+1.91%`

Interpretation:
1. `smoothing_filter_strength` is a reject or non-useful efficiency actuator
2. changes are small and mixed
3. it is better treated as a latency/feel knob than a runtime-efficiency lever

## Screened Actuator Ranking

Current ranking from strongest to weakest practical signal:
1. `hand_visual_policy`
2. `raycast_budget`
3. `interactor_enable_profile`
4. `interactor_query_cadence`
5. `hover_visual_refresh`
6. `smoothing_filter_strength`

## Hand-Visual Real-Task LightGBM Result

Current frozen report artifacts:

1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/hand_visual_policy_realtask_lightgbm_summary.md`
2. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/hand_visual_policy_realtask_lightgbm_condition_summary.csv`
3. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/hand_visual_policy_realtask_lightgbm_condition_deltas.csv`

Accepted main-condition runs:

1. `StaticHigh`
   - `20260402_subject01_sandbox_handvisualpolicy_statichigh_trial02`
   - `20260407_subject01_sandbox_handvisualpolicy_statichigh_trial03`
   - `20260407_subject01_sandbox_handvisualpolicy_statichigh_trial04`
2. `StaticLow`
   - `20260402_subject01_sandbox_handvisualpolicy_staticlow_trial01`
   - `20260407_subject01_sandbox_handvisualpolicy_staticlow_trial02`
   - `20260407_subject01_sandbox_handvisualpolicy_staticlow_trial03`
3. `LightGBM Auto`
   - `20260407_subject01_sandbox_handvisualpolicy_lightgbmauto_trial03`
   - `20260407_subject01_sandbox_handvisualpolicy_lightgbmauto_trial04`
   - `20260407_subject01_sandbox_handvisualpolicy_lightgbmauto_trial05`

Excluded from the main matched set:

1. `20260402_subject01_sandbox_handvisualpolicy_statichigh_trial01`
   - valid run, but too cool relative to the later matched block

Condition-level result, using run-level repeats:

1. `StaticLow vs StaticHigh`
   - `frame_proxy_us_mean`: `-6.862%`
   - `app_gpu_us_mean`: `-8.970%`
   - `gpu_util_pct_mean`: `-6.728%`
   - `cpu_util_pct_mean`: `-0.652%`
   - `power_w_mean`: `-1.493%`
2. `LightGBM Auto vs StaticHigh`
   - `frame_proxy_us_mean`: `-3.747%`
   - `app_gpu_us_mean`: `-4.660%`
   - `gpu_util_pct_mean`: `-3.895%`
   - `cpu_util_pct_mean`: `+0.677%`
   - `power_w_mean`: `+2.384%`

Interpretation:

1. `StaticLow` gives the strongest runtime-efficiency gain.
2. `LightGBM Auto` recovers a meaningful portion of the frame/GPU gain while preserving quality.
3. CPU and power are not clean wins for `LightGBM Auto`; power remains noisy and should not be the headline metric.
4. The LightGBM policy fixes the heuristic `Auto` failure mode where idle phases left `Idle` too eagerly.

Thermal caveats:

1. The main comparison uses `StaticHigh trial02/03/04`, not the cool `StaticHigh trial01`.
2. `StaticLow trial03` warmed during the run and should be noted when discussing power.

## Raycast-Budget Real-Task Prep

Current prepared files:

1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/raycast_budget_realtask_protocol.md`
2. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_raycast_budget_realtask.sh`

Current prepared scene setup:

1. `RaycastBudgetActuator` is attached to `Study_Manager`.
2. `HandVisualPolicyActuator.controlMode = ForceFull` so raycast-budget runs do not mix in hand-visual savings.
3. `RaycastBudgetActuator.controlMode = ForceHigh` is staged for the first `StaticHigh` run.
4. `RaycastBudgetActuator` auto-discovers non-gaze `XRRayInteractor` components; current scene has two governed teleport ray interactors and one excluded gaze interactor.
5. `TrialProtocolRunner.governorStateSource = ExternalLightGbm` remains available for the `Auto` raycast condition.

## Important Clarification
Intent extraction, LightGBM inference, and at least one real actuator handoff are now present.
`hand_visual_policy` has completed a reportable real-task block. `raycast_budget` is staged next but still needs real-task runs.

## Validation Status
1. Unity script validation:
   - `TrialProtocolRunner.cs`: compiles clean
   - `InteractionQualityLogger.cs`: compiles clean
   - `PerceptualSafetyConfig.cs`: compiles clean
2. Existing historical log files in `logs/logcat/` were generated before this state-machine update, so they do not yet prove `GOV_MODE_CHANGE` output from the new build.

## Known Gaps / Risks
1. Need one fresh Quest run to confirm:
   - `GOV_MODE_CHANGE` transition lines appear in logcat
   - `TRIAL_HAND_METRIC` includes new governor fields
2. Condition labels in some prior runs appear inconsistent (example: high run file still logs `condition=baseline_low`); this must be corrected before formal comparisons.
3. No actuator has yet been validated as a strong whole-device power lever; current evidence supports workload-proxy evaluation first.
4. Historical runs collected before quality logger integration will report `quality_status=NO_DATA` (expected).
5. The new predictor feature set changes the meaning of `intent_proxy`; thresholds must be recalibrated before any new actuator A/B conclusion is treated as valid.
6. Whole-run mean power is not reliable enough as the primary actuator screen under Quest thermal drift; use stressor sensitivity + runtime workload proxies first.
7. `raycast_budget` has been screened only in oracle mode so far, not predictor-driven `AUTO`
8. `joint_processing_detail` remains unscreened by choice; broad screening stops here because the remaining implementation cost is not justified by expected leverage

## Immediate Next Steps (Execution Order)
1. Treat the hand-visual real-task LightGBM block as frozen unless a specific replication question comes up.
2. Run `raycast_budget` real-task evaluation next:
   - `StaticHigh`
   - `StaticLow`
   - `LightGBM Auto`
3. Keep hand visuals fixed at `ForceFull` during raycast-budget runs.
4. If raycast-budget produces a clean real-task signal, consider a combined-policy run:
   - `hand_visual_policy + raycast_budget`
5. If raycast-budget is weak in the real task, keep it as screening evidence and make the report focus on `hand_visual_policy` as the primary evaluated actuator.

## Handoff Notes For Future Chats
1. Primary scene currently references `TrialProtocolRunner` on `Study_Manager` in:
   - `unity/Hand Tracking/Assets/Samples/XR Interaction Toolkit/3.4.0/Hands Interaction Demo/SandBox.unity`
2. Canonical planning docs:
   - `original_project_plan.txt` (now includes "Addendum (2026-03-21): Intent Signal + State Transition Baseline")
   - `docs/experiments/state_aware_interaction_governor_proposal.md`
   - `docs/experiments/intent_governor_preflight_checklist.md`
   - `docs/experiments/intent_pipeline_component_tests.md`
3. Quick verification script:
   - `scripts/check_intent_pipeline.py <run_id>`
4. This file (`docs/experiments/report.md`) should be updated at each milestone or architectural change before switching chat context.
5. Dedicated raycast stress outputs are whole-run summaries in:
   - `logs/summaries/<run_id>.raycast_stress_summary.csv`
6. Dedicated hand-visual stress outputs are whole-run summaries in:
   - `logs/summaries/<run_id>.hand_visual_stress_summary.csv`
7. Metric definitions and interpretation live in:
   - `docs/experiments/metrics_glossary.md`
8. Dedicated interactor-enable-profile stress outputs are whole-run summaries in:
   - `logs/summaries/<run_id>.interactor_profile_stress_summary.csv`
9. Dedicated smoothing-filter stress outputs are whole-run summaries in:
   - `logs/summaries/<run_id>.smoothing_filter_stress_summary.csv`
10. Stress summarizers now scope Unity lines to the active run PID before deriving `modes_seen` and other actuator-state fields.

## Intent Logic Provenance
Current implementation is a deterministic heuristic baseline, not an arbitrary rule set.

Sources used:
1. Project plan constraints and feature spine (`original_project_plan.txt`):
   - velocity + proximity + attention/saliency style features
   - hysteresis/dwell protections
   - perception-safe transitions as a hard guardrail
2. Prior work influence (already documented in `state_aware_interaction_governor_proposal.md`):
   - VR intention recognition from gaze/hand coordination (feature validity)
   - gaze-intent real-time adaptation papers (state-triggered policy adaptation concept)
   - context-aware XR adaptation literature (runtime policy switching justification)

What is borrowed vs original:
1. Borrowed conceptually:
   - using motion/attention features for intent estimation
   - using thresholded state transitions with hysteresis/debounce
2. Original to this implementation:
   - exact weighted intent proxy formula and threshold values currently in `TrialProtocolRunner`
   - integration path into this Unity scene and logging pipeline (`TRIAL_HAND_METRIC`, `GOV_MODE_CHANGE`)

Interpretation:
- Treat this as a baseline "v1 intent detector" for controllable experiments.
- It is designed to be replaceable later by a learned model while keeping the same state/governor interfaces.
