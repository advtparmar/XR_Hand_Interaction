# Intent Model Selection And Baseline Plan

Purpose: define the model families justified by prior work, explain which one should become the project baseline, and specify the concrete steps needed to get that baseline running.

## 1. Why This Document Is Needed

The current heuristic governor in `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/TrialProtocolRunner.cs` was sufficient for:

1. actuator screening
2. logging verification
3. proving that some actuators have leverage

It is not sufficient as the final defended intent model because:

1. its weights are hand-chosen
2. its thresholds are engineering priors
3. `Auto` already showed a concrete failure mode:
   - idle false positives
   - over-eager exits from `Idle`

## 2. Related Work: What Models Recent Papers Use

### 2.1 Simple interpretable baselines

Common older and still-useful baselines:

1. logistic regression
2. random forest
3. SVM

These are typically used to show whether the feature space is informative at all.

### 2.2 Strong tabular models

For XR intent recognition from hand/gaze/tabular features, the strongest practical family in the directly relevant literature is:

1. gradient-boosted decision trees
   - GBDT
   - LightGBM
   - XGBoost

Why:

1. they capture nonlinear feature interactions well
2. they work strongly on small-to-medium tabular datasets
3. they are easier to defend than arbitrary heuristic weights
4. they are easier to deploy than heavy sequence models

Relevant sources:

1. Chen and Hou 2022 compared `LR`, `RF`, `GBDT`, and `SVM` for VR interaction-intention recognition and reported the best result for `GBDT`.
   - [Gaze-Based Interaction Intention Recognition in Virtual Reality](https://www.mdpi.com/2079-9292/11/10/1647)
2. Isomoto et al. 2022 compared `SVM`, `RF`, `LR`, and `LightGBM` for gaze-only intent prediction and selected `LightGBM`.
   - [Dwell Selection with ML-Based Intent Prediction Using Only Gaze Data](https://www.iplab.cs.tsukuba.ac.jp/paper/journal/isomoto_imwut2022.pdf)

### 2.3 Temporal models

Recent work increasingly uses temporal sequence models:

1. `LSTM`
   - `GazeIntent` (2024) used a 5-layer LSTM to adapt dwell time in VR from gaze time series.
   - [GazeIntent: Adapting Dwell-time Selection in VR Interaction with Real-time Intent Modeling](https://vtechworks.lib.vt.edu/bitstreams/34911297-0de3-49df-a190-c07e770e69f7/download)
2. `Bayesian probabilistic models`
   - Jo et al. (2025) used Bayesian intention probabilities in a real-time XR selection pipeline.
   - [Manual-Free Gaze Interaction via Bayesian-Based Implicit Intention Prediction](https://pubmed.ncbi.nlm.nih.gov/41021964/)
3. `CNN / CNN-LSTM / Transformer-style models`
   - Mohammadzadeh et al. (2025) used deep temporal models for VR-based intention recognition in HRI.
   - [Neural-Network-Driven Intention Recognition for Enhanced Human–Robot Interaction: A Virtual-Reality-Driven Approach](https://www.mdpi.com/2075-1702/13/5/414)
4. `Graph / hierarchical forecasting`
   - very recent preprint work uses scene-aware temporal graph models for situated VR interaction forecasting.
   - [Seeing My Future: Predicting Situated Interaction Behavior in Virtual Reality](https://xy02-05.github.io/Seeing_My_Future/)

## 3. Model Decision For This Project

### 3.1 What we should use now

The recommended ladder is:

1. `Heuristic baseline`
   - keep only as a reference
2. `Logistic regression`
   - first learned baseline
3. `LightGBM` or `XGBoost`
   - main model candidate
4. `Temporal post-filter`
   - HMM or probability smoothing on top if needed

### 3.2 What we should not use first

Do **not** start with:

1. LSTM
2. Transformer
3. GCN
4. end-to-end RL or black-box policy learning

Reason:

1. the current dataset is too small for that to be the most defensible first step
2. our features are already tabular and interpretable
3. deployment and debugging are easier with logistic regression + boosted trees
4. the actuator experiments need a model we can analyze when it fails

### 3.3 Final decision

The first real learned baseline should be:

1. `multiclass logistic regression`
2. `multiclass LightGBM`

on the same feature table and label definition.

That gives:

1. a simple baseline
2. a strong practical model
3. a clear justification for why the heuristic is being replaced

## 4. The Immediate Blocker

The current logged hand telemetry is too coarse for a good runtime predictor.

Current study-scene setting in `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Samples/XR Interaction Toolkit/3.4.0/Hands Interaction Demo/SandBox.unity`:

1. `handTelemetryIntervalSeconds = 1.0`

That is acceptable for coarse summaries.
It is **not** good enough for:

1. transition timing analysis
2. near-future prediction
3. a responsive learned model

So the first technical fix before baseline training is:

1. add a higher-rate feature export path
2. target roughly `10 Hz` for training traces
3. keep the coarse summary logs if needed, but do not train the model from `1 Hz` samples

## 5. Baseline Definition

The baseline model task should be:

1. predict `Idle / Approach / Active`
2. from a short-horizon feature window
3. where the label is defined by interaction-support demand, not just phase name

Recommended feature table:

1. speed
2. nearest distance
3. approach rate
4. hand-view alignment
5. interaction evidence
6. short-horizon target-consistency feature
7. optionally short rolling summaries:
   - mean
   - max
   - slope
   - variance

Recommended label construction:

1. `Idle`
   - clean windows from `Idle_OnScreen` and `Idle_Peripheral`
   - exclude transition buffers and noisy segments
2. `Approach`
   - reach windows and short pre-contact windows before explicit interactions
3. `Active`
   - windows overlapping real interaction evidence:
     - select
     - grab
     - poke
     - snap
     - strong pinch/contact

## 6. Concrete Bring-Up Plan

### Step 0: Freeze the current heuristic as a comparator

Do not keep moving the heuristic while building the learned baseline.

Use it only as:

1. the incumbent baseline
2. a source of failure cases
3. a comparator for the first learned model

### Step 1: Increase training-trace rate

Implement a dedicated higher-rate export path.

Required output:

1. one row per window or sample
2. run ID
3. phase
4. timestamp
5. feature columns
6. label columns

Target:

1. `10 Hz` export for model training

### Step 2: Build the training-table generator

Create an offline script that:

1. reads run logs / extracted CSVs
2. joins hand features with quality events and phase markers
3. emits a single training table

Suggested output path:

1. `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table.csv`

### Step 3: Define train/validation/test splits

Do not random-shuffle windows across the whole file.

Use:

1. leave-one-run-out first
2. later leave-one-subject-out when more participants exist

Reason:

1. random row mixing will overstate performance

### Step 4: Train two baseline models

Train:

1. multiclass logistic regression
2. multiclass LightGBM

Evaluate both on the same held-out runs.

Status:

1. the first multiclass logistic baseline is now running from:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/train_intent_logreg_baseline.py`
2. the combined dataset builder is now running from:
   - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/build_intent_training_dataset.py`
3. the defensible current result is the no-stability logistic baseline:
   - dataset rows: `4458` labeled
   - leave-one-run-out accuracy: `0.8320`
   - leave-one-run-out macro F1: `0.8046`
4. the incumbent heuristic on the same labeled rows scored:
   - accuracy: `0.5498`
   - macro F1: `0.5024`
5. a higher-scoring logistic variant that included `target_stability` was also trained, but it should not be treated as the primary baseline because that feature is already considered semantically weak in the project runtime
6. the same trainer now also supports temporal-window features over the `10 Hz` trace
7. the first temporal no-stability logistic baseline used `300 / 600 / 1000 ms` lookback windows on the full combined table and achieved:
   - accuracy: `0.8717`
   - macro F1: `0.8372`
8. this outperforms the instantaneous no-stability logistic baseline:
   - accuracy: `0.8320`
   - macro F1: `0.8046`
9. conclusion:
   - temporal context should be part of the baseline feature design
   - purely instantaneous logistic features are too weak a reference point
10. the trainer and extractor were then extended with additional feature blocks:
    - cross-hand asymmetry
    - target-distance asymmetry
    - interaction recency
    - target recency
    - speed variance and slope
    - approach-ratio windows
    - temporal interaction persistence
    - head-motion features for future runs
11. with those blocks, the expanded no-stability baselines scored:
    - instantaneous: accuracy `0.8896`, macro F1 `0.8508`
    - temporal: accuracy `0.9201`, macro F1 `0.8886`
12. important caveat:
    - the current four-run dataset predates the head-motion export fields
    - so the head-motion features are now implemented, but they will only become active after recollecting dataset runs
13. after recollecting four additional runs with active head-motion export, the combined labeled dataset grew to `8929` rows:
    - `Idle = 4687`
    - `Approach = 3355`
    - `Active = 887`
14. the eight-run temporal no-stability logistic baseline was retrained in the pure-Python environment with a reduced matched configuration (`20` epochs, `100` bootstrap samples) to keep iteration time tractable:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/logreg_baseline_v6_temporal_nostability_featureblocks_headmotion_e20_b100_opt2/`
    - accuracy: `0.8939`
    - macro F1: `0.8487`
    - accuracy 95% CI: `[0.8880, 0.8996]`
    - macro F1 95% CI: `[0.8398, 0.8580]`
    - median fold accuracy: `0.8916`
    - median fold macro F1: `0.8469`
15. the heuristic on the same eight-run table remains far weaker:
    - accuracy: `0.5509`
    - macro F1: `0.5084`
16. a matched no-head-motion ablation was also trained:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/logreg_baseline_v6_temporal_nostability_featureblocks_nohead_e20_b100_opt2/`
    - accuracy: `0.8939`
    - macro F1: `0.8486`
17. current interpretation:
    - temporal hand-target-interaction features remain the dominant signal
    - head-motion export is now working, but it does not yet add a meaningful aggregate benefit under the present labels and model class
    - the next model step should focus more on label quality and richer temporal hand-side features than on head motion alone
18. weak-label quality was then tightened directly in the extractor:
    - late pre-attempt `Interaction` rows inside `250 ms` of `attempt_start` are now labeled `Active`
    - low-motion `Reach` boundary rows below `0.03 m/s` are dropped from `Approach` and marked `Unlabeled`
19. the resulting relabeled eight-run dataset is:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table_v3_relabeled_labeled.csv`
    - `Idle = 4687`
    - `Approach = 2665`
    - `Active = 1209`
20. the relabeled temporal logistic baseline is now the strongest current offline baseline:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/logreg_baseline_v8_temporal_nostability_featureblocks_relabeledreach_e20_b100/`
    - accuracy: `0.9074`
    - macro F1: `0.8710`
    - accuracy 95% CI: `[0.9019, 0.9121]`
    - macro F1 95% CI: `[0.8632, 0.8781]`
    - median fold accuracy: `0.9100`
    - median fold macro F1: `0.8735`
21. compared with the earlier eight-run baseline:
    - accuracy: `0.8939 -> 0.9074`
    - macro F1: `0.8487 -> 0.8710`
    - `Active` F1: `0.7307 -> 0.7816`
22. practical implication:
    - improving weak labels is currently higher leverage than adding more raw feature families
    - the next non-logistic model should be trained on this relabeled table, not the earlier weaker labels
23. environment status for the next model:
    - `pip` is available locally
    - `numpy`, `pandas`, `sklearn`, `lightgbm`, and `xgboost` are still absent
    - no cached wheels for those packages were found locally
24. so `LightGBM` bring-up is blocked on installing an actual ML stack, not on data preparation
25. `LightGBM` bring-up is now complete:
    - workspace-local environment: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/.venv-intent-ml-ssp/`
    - trainer: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/train_intent_lightgbm_baseline.py`
    - dataset: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/training_table_v3_relabeled_labeled.csv`
    - output: `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/lightgbm_baseline_v1_relabeled_temporal/`
26. the LightGBM training command required running outside the sandbox because the OpenMP runtime in the wheel needed OS shared-memory primitives during training
27. the actual successful run used conservative runtime settings:
    - `OMP_NUM_THREADS=1`
    - `LIBOMP_USE_HIDDEN_HELPER_TASK=0`
    - `KMP_USE_SHM=0`
28. LightGBM result on the relabeled eight-run table:
    - accuracy: `0.9519`
    - macro F1: `0.9290`
    - accuracy 95% CI: `[0.9471, 0.9557]`
    - macro F1 95% CI: `[0.9215, 0.9348]`
    - median fold accuracy: `0.9511`
    - median fold macro F1: `0.9333`
29. per-class F1:
    - `Idle = 0.9859`
    - `Approach = 0.9284`
    - `Active = 0.8726`
30. compared with the current best logistic baseline:
    - accuracy: `0.9074 -> 0.9519`
    - macro F1: `0.8710 -> 0.9290`
    - `Active` F1: `0.7816 -> 0.8726`
31. this is now the strongest offline estimator in the project and should be treated as the main model candidate moving forward
32. deployable model artifacts now exist alongside the summary outputs:
    - `booster.txt`
    - `booster_dump.json`
    - `unity_model.json`
33. offline replay is now implemented through:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/replay_intent_lightgbm_predictions.py`
34. replay output for the eight dataset runs is:
    - `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/analysis/intent_model/replay_lightgbm_v1_allruns/`
35. replay confirmed the critical qualitative behavior we needed before Unity integration:
    - `Idle_OnScreen`: `Idle 1.000` for LightGBM vs `0.680` for the heuristic
    - `Idle_Peripheral`: `Idle 0.9996` for LightGBM vs `0.5222` for the heuristic
    - `Reach`: `Approach 0.9464` for LightGBM vs `0.5266` for the heuristic
    - `Interaction`: LightGBM occupancy stayed close to the heuristic and remained mostly `Active`
36. replay also reduced state chatter sharply:
    - `Idle_OnScreen` average transitions per run: `0.00` vs `31.25`
    - `Idle_Peripheral` average transitions per run: `0.12` vs `42.75`
37. this is strong enough to justify a Unity shadow-inference smoke test as the next engineering step

### Step 5: Measure the right model metrics

Primary model metrics:

1. macro F1
2. per-class precision/recall
3. idle false-positive rate
4. active false-negative rate
5. transition latency
6. calibration of predicted probabilities

Runtime-facing metrics:

1. phase-aligned state occupancy
2. number of spurious `Idle -> Approach` flips in idle phases

### Step 6: Keep the policy explicit

Do not directly map model output to actuator changes without guardrails.

Use:

1. probability-to-state mapping
2. hysteresis
3. dwell
4. debounce

This is where the current policy logic stays useful.

### Step 7: Re-run the strongest actuator first

After the learned baseline is working offline, rerun:

1. `hand_visual_policy Auto`

Reason:

1. it is the clearest actuator
2. it already exposed the heuristic failure mode
3. it is the best place to verify that the learned model actually fixes idle eagerness

## 7. Deliverables

The minimum deliverables for baseline bring-up are:

1. higher-rate feature export
2. training-table generator
3. logistic-regression baseline
4. LightGBM baseline
5. offline evaluation note
6. one updated `Auto` run on `hand_visual_policy`

## 8. Immediate Execution Order

1. add high-rate feature export for model training
2. generate the first labeled training table from existing runs
3. train logistic regression
4. train LightGBM
5. compare against the heuristic baseline
6. choose the first deployable estimator
7. rerun `hand_visual_policy Auto`

## 9. Practical Conclusion

The defensible first learned baseline for this project is **not** an LSTM or Transformer.

It is:

1. `logistic regression` as the simple baseline
2. `LightGBM` as the main baseline candidate

with the existing explicit policy layer retained on top.
