# Report Experiment Checklist

Purpose: define exactly which experiments and datasets should appear in the final report, what status each one is currently in, how many more runs are needed, and which report table/figure each item supports.

## Status Legend

1. `done`
   - enough evidence to include in the report in its current role
2. `usable but thin`
   - valid evidence exists, but repeat count or condition coverage is still light for a strong main claim
3. `missing`
   - not yet run, or not yet run in the correct final form
4. `optional future`
   - useful if time permits, but not required for a defensible report

## Core Report Structure

Minimum report sections and their evidence sources:

1. `Problem and motivation`
   - no new experiment needed
   - supports introduction and objective framing
2. `Actuator screening`
   - uses dedicated stress-screen results
   - supports the candidate-selection logic
3. `Intent model dataset and labeling`
   - uses the 8-run dataset and relabeling pipeline
   - supports the prediction-problem formulation
4. `Model comparison`
   - uses heuristic, logistic, and LightGBM results
   - supports estimator selection
5. `Real-task actuator evaluation`
   - uses `StaticHigh / StaticLow / Auto`
   - supports the main project claim
6. `Failure analysis and limitations`
   - uses rejected actuators, eager-idle `Auto`, thermal confounds, and label caveats

## Required Report Tables and Figures

Recommended minimum set:

1. `Table 1: Actuator candidates and rationale`
   - source: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/docs/experiments/actuator_screening_matrix.md`
2. `Table 2: Stress-screen summary by actuator`
   - source: accepted stress-screen runs and summaries
3. `Table 3: Intent dataset summary`
   - source: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table_v3_relabeled_labeled.csv`
4. `Table 4: Model comparison`
   - heuristic vs logistic vs LightGBM
5. `Table 5: Real-task hand-visual results`
   - `StaticHigh / StaticLow / Auto`
6. `Figure 1: System pipeline`
   - sensors/features -> estimator -> policy -> actuators
7. `Figure 2: Actuator screening ranking`
   - bar chart or summary chart
8. `Figure 3: Model confusion matrices`
   - at minimum logistic vs LightGBM
9. `Figure 4: Real-task runtime metrics with spread`
   - `frame_proxy_us`, `app_gpu_us`, `cpu_util_pct`, `gpu_util_pct`, `power_w`
10. `Figure 5: Auto state occupancy / transition behavior`
   - especially for `Idle` over-eagerness versus corrected model behavior

## Experiment Checklist

| Experiment | Purpose | Current status | Completed evidence | Minimum still needed | Supports |
| --- | --- | --- | --- | --- | --- |
| `A1. Raycast budget stress screen` | Screen `raycast_budget` as a candidate actuator | `done` | `20260325_subject01_raycaststress_raycastbudget_high_trial02`, `20260325_subject01_raycaststress_raycastbudget_low_trial02`, `20260325_subject01_raycaststress_raycastbudget_high_trial03` | `0` if kept only as screening evidence | `Table 2`, actuator-screening narrative |
| `A2. Hand visual stress screen` | Screen `hand_visual_policy` under maximal hand-visual cost | `done` | `20260325_subject01_handvisualstress_handvisualpolicy_full_trial01`, `20260325_subject01_handvisualstress_handvisualpolicy_minimal_trial02`, `20260325_subject01_handvisualstress_handvisualpolicy_full_trial02` | `0` if kept only as screening evidence | `Table 2`, actuator-screening narrative |
| `A3. Interactor enable-profile stress screen` | Screen `interactor_enable_profile` | `done` | `20260325_subject01_interactorprofilestress_enableprofile_full_trial01`, `20260325_subject01_interactorprofilestress_enableprofile_reduced_trial01`, `20260325_subject01_interactorprofilestress_enableprofile_full_trial02` | `0` if kept only as screening evidence | `Table 2`, actuator-screening narrative |
| `A4. Interactor query-cadence stress screen` | Screen `interactor_query_cadence` | `done` | `20260402_subject01_querycadencestress_full_trial03`, `20260402_subject01_querycadencestress_reduced_trial02`, `20260402_subject01_querycadencestress_full_trial05` | `0` if kept only as screening evidence | `Table 2`, actuator-screening narrative |
| `A5. Hover-visual-refresh stress screen` | Test whether hover visual churn is a real efficiency lever | `done` | `20260330_subject01_hovervisualstress_hoverrefresh_full_trial05`, `20260330_subject01_hovervisualstress_hoverrefresh_reduced_trial06`, `20260330_subject01_hovervisualstress_hoverrefresh_full_trial07` | `0` | `Table 2`, negative-results section |
| `A6. Smoothing-filter stress screen` | Test whether smoothing is an efficiency lever | `done` | `20260402_subject01_smoothingfilterstress_strong_trial01`, `20260402_subject01_smoothingfilterstress_minimal_trial01`, `20260402_subject01_smoothingfilterstress_strong_trial02` | `0` | `Table 2`, negative-results section |
| `B1. Hand-visual real-task static bracket` | Validate the strongest actuator in the real task scene | `done` | Main matched set: `20260402_subject01_sandbox_handvisualpolicy_statichigh_trial02`, `20260407_subject01_sandbox_handvisualpolicy_statichigh_trial03`, `20260407_subject01_sandbox_handvisualpolicy_statichigh_trial04`, `20260402_subject01_sandbox_handvisualpolicy_staticlow_trial01`, `20260407_subject01_sandbox_handvisualpolicy_staticlow_trial02`, `20260407_subject01_sandbox_handvisualpolicy_staticlow_trial03`; cool `StaticHigh trial01` retained only as a secondary/excluded run | `0` | `Table 5`, real-task results |
| `B2. Hand-visual real-task auto with heuristic` | Show why the heuristic estimator is not good enough | `done` as failure analysis | `20260402_subject01_sandbox_handvisualpolicy_auto_trial01` | `0` if used only as a failure-analysis example | failure-analysis section, `Figure 5` |
| `B3. Hand-visual real-task auto with LightGBM` | Main adaptive evaluation for the top actuator | `done` | `20260407_subject01_sandbox_handvisualpolicy_lightgbmauto_trial03`, `20260407_subject01_sandbox_handvisualpolicy_lightgbmauto_trial04`, `20260407_subject01_sandbox_handvisualpolicy_lightgbmauto_trial05` | `0` | `Table 5`, `Figure 4`, `Figure 5`, main claim |
| `B4. Raycast-budget real-task evaluation` | Second kept actuator in the real task scene | `ready to run` | Scene now has `RaycastBudgetActuator` on `Study_Manager`; helper exists at `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/on_run_raycast_budget_realtask.sh`; first condition staged as `StaticHigh` | ideally `3 x StaticHigh`, `3 x StaticLow`, `3 x Auto` | second real-task result table or appendix |
| `B5. Interactor-enable-profile real-task evaluation` | Third actuator if time permits | `missing` | `none` | optional full bracket: `3 x StaticHigh`, `3 x StaticLow`, `3 x Auto` | optional secondary results |
| `C1. Initial 4-run intent dataset` | First weak-label dataset for baseline bring-up | `done` | `20260402_subject01_sandbox_intentmodel_trial01-04` | `0` | dataset-construction narrative |
| `C2. Head-motion 4-run extension` | Expand dataset and activate head-motion fields | `done` | `20260403_subject01_sandbox_intentmodel_headmotion_trial01-04` | `0` | dataset-construction narrative |
| `C3. Relabeled dataset branch` | Improve weak-label quality before final model selection | `done` | `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table_v3_relabeled_labeled.csv` | `0` | `Table 3`, model-method section |
| `D1. Heuristic baseline` | Incumbent estimator reference | `done` | existing log-derived evaluation | `0` | `Table 4` |
| `D2. Logistic baseline progression` | Show improvement from instantaneous to temporal and relabeled variants | `done` | `v2`, `v3`, `v4`, `v5`, `v6`, `v7`, `v8` model outputs | `0` | `Table 4`, model-selection narrative |
| `D3. Head-motion ablation` | Test whether head motion helps | `done` | `v6` with and without head-motion features | `0` | `Table 4`, ablation paragraph |
| `D4. LightGBM baseline` | Final offline estimator comparison | `done` | `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/` | `0` | `Table 4`, main model-selection result |
| `E1. Offline replay with deployable LightGBM policy` | Verify exported-model behavior before live Unity integration | `done` | `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/replay_lightgbm_v1_allruns/` | `0` | methods / deployment-readiness subsection |
| `E2. Live Unity LightGBM integration check` | Verify estimator inference and state output on-device | `done` | Shadow checks: `20260406_subject01_sandbox_lightgbmshadow_trial02`, `20260407_subject01_sandbox_lightgbmshadow_trial03`; controlled handoff validated by `hand_visual_policy_lightgbm_auto` runs | `0` | implementation section |

## Minimum Run Targets For Strong Report Claims

If a result is part of the **main claim**, use at least:

1. `3` accepted runs per condition
2. condition-level reporting with:
   - mean
   - median
   - IQR
   - 95% CI

This minimum should apply to:

1. `hand_visual_policy` real-task `StaticHigh`
2. `hand_visual_policy` real-task `StaticLow`
3. `hand_visual_policy` real-task `Auto` with LightGBM
4. `raycast_budget` real-task conditions if it is promoted into the main results

For stress screens and rejected actuators, the current accepted A-B-A screens are sufficient as **screening evidence**, but they should not be oversold as final quantitative conclusions.

## Current Best Path To A Complete Report

If the goal is a defensible 10-page report without unnecessary extra work, the shortest good path is:

1. keep all completed stress screens as the actuator-screening section
2. keep the current model-comparison section through LightGBM
3. use the completed `hand_visual_policy StaticHigh / StaticLow / LightGBM Auto` block as the primary real-task result
4. run the second real-task actuator:
   - `raycast_budget`
5. if time remains, run a combined-policy experiment:
   - `hand_visual_policy + raycast_budget`

## Optional Future Experiments

These would strengthen the report, but they are not required for a solid submission:

1. `combined actuator policy`
   - example: `hand_visual_policy + raycast_budget`
2. `multi-participant dataset extension`
3. `cross-scene generalization`
4. `feature-group ablation`
   - remove gaze-alignment, interaction-recency, asymmetry groups
5. `deployment cost experiment`
   - inference overhead of logistic vs LightGBM in Unity
6. `online heuristic vs LightGBM auto comparison`
7. `thermal robustness / hot-headset repeatability`

## Immediate Next Actions

1. run the prepared `raycast_budget StaticHigh` real-task condition
2. complete `raycast_budget StaticLow` and `raycast_budget LightGBM Auto` if the first condition validates
3. summarize the raycast block with `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/summarize_actuator_condition_block.py`
4. decide whether the final report includes raycast as a second main actuator or leaves it as a secondary/appendix result
