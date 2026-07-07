# Intent Decision Model Specification

Purpose: replace the current hand-tuned intent heuristic with a defensible prediction-and-decision framework that can be calibrated and later learned from data.

## 1. Problem Definition

The model is **not** trying to read user intent in the psychological sense.

The model is trying to estimate:

1. the near-future need for high-cost interaction support
2. from observable XR telemetry
3. so the runtime can choose an actuator setting that reduces efficiency cost without causing task failures

This is a **decision support** problem, not a mind-reading problem.

## 2. Decision Target

At each time step `t`, estimate one of three runtime states:

1. `Idle`
   - low near-future need for full interaction support
2. `Approach`
   - increasing likelihood that interaction support will be needed soon
3. `Active`
   - interaction support is needed now

Equivalent probabilistic form:

1. estimate `P(Idle | x_t)`
2. estimate `P(Approach | x_t)`
3. estimate `P(Active | x_t)`

where `x_t` is the current feature vector or short temporal window.

## 3. Why Three States

Three states are justified because the actuator problem is not binary.

1. `Idle` supports aggressive downshifts
2. `Approach` supports early ramp-up before visible failure
3. `Active` protects interaction quality during actual use

This structure is already consistent with the project’s actuator logic and hysteresis design.

## 4. Theoretical Basis

The model should be justified as a combination of:

1. **Bayesian state estimation**
   - latent interaction-demand state inferred from noisy observations
2. **Decision theory**
   - choose an action that balances efficiency savings against expected quality loss
3. **Control theory**
   - use hysteresis, dwell, and debounce to prevent unstable switching under noisy estimates

In compact form:

`action_t = argmin_a E[cost_runtime(a) + lambda * cost_quality(a, state_t) + gamma * cost_switch(a, a_{t-1})]`

This means:

1. the predictor estimates the state
2. the policy chooses the actuator action
3. the stability logic prevents chatter

## 5. Predictor-Policy Separation

The system should be split into two layers.

### 5.1 State Estimator

Input:
1. motion features
2. target features
3. view-alignment features
4. interaction evidence

Output:
1. state probabilities, or
2. a calibrated state score converted into `Idle / Approach / Active`

### 5.2 Decision Policy

Consumes the estimator output and applies:
1. entry thresholds
2. exit thresholds
3. dwell
4. debounce
5. actuator-specific safety rules

This separation matters because:
1. the estimator can later be replaced
2. the policy remains explicit and auditable
3. actuator behavior does not depend on opaque end-to-end control

## 6. Feature Rationale

The state estimator may use:

1. hand speed
2. target nearness
3. approach rate
4. hand-view alignment
5. interaction evidence
6. short-horizon target consistency

These are defensible because they are observable proxies for:

1. movement intensity
2. target commitment
3. imminent contact
4. task relevance
5. explicit interaction onset

The model should avoid claiming that any single feature is “true intent.”

## 7. Current Heuristic Status

The current model in `/Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/unity/Hand Tracking/Assets/Scripts/TrialProtocolRunner.cs` is a **v0 heuristic baseline**.

It is acceptable for:
1. actuator screening
2. instrumentation verification
3. bootstrapping labels and policy integration

It is **not** the final defended model because:
1. feature weights are hand-chosen
2. thresholds are engineering priors
3. current `Auto` results show idle false positives

## 8. Recommended Model Ladder

Use a staged model ladder instead of jumping directly to a black-box controller.

### Stage A: Transparent Baselines

1. heuristic score + hysteresis
2. logistic regression

Purpose:
1. provide a simple interpretable baseline
2. test whether the feature set is fundamentally informative

### Stage B: Main Learned Model

1. gradient-boosted trees such as LightGBM or XGBoost

Why:
1. strong on tabular features
2. captures nonlinear interactions
3. more defensible than arbitrary hand weights
4. easier to interpret than deep sequence models at this stage

### Stage C: Temporal Refinement

1. HMM or temporal smoothing on top of the classifier
2. later, sequence models only if dataset scale justifies them

This means the likely replacement path is:

1. replace the current score with a learned classifier
2. keep the explicit policy layer

## 9. Labeling Strategy

The model needs labels that match the runtime decision target.

Use weak supervision first:

1. `Idle`
   - clean windows from `Idle_OnScreen` and `Idle_Peripheral`
2. `Approach`
   - reach windows and pre-contact windows before explicit interaction events
3. `Active`
   - windows overlapping actual interaction evidence or selection/grab/poke events

Important:
1. labels should be defined in terms of **interaction support demand**
2. not just trial phase names

## 10. How To Fix The Current Model

The current issue is clear:

1. `Idle -> Approach` entry is too eager
2. `Auto` therefore spends too much idle time in non-idle states
3. hand-visual `Auto` remains too close to `StaticHigh`

Fix path:

1. formalize the model target using this document
2. keep the current heuristic only as the baseline comparator
3. derive labeled windows from existing calibration and real-task logs
4. train and compare:
   - heuristic baseline
   - logistic regression
   - boosted-tree classifier
5. keep hysteresis and dwell in the policy layer
6. rerun `hand_visual_policy Auto` using the improved estimator

## 11. Evaluation Criteria

Evaluate the estimator on:

1. idle false-positive rate
2. active false-negative rate
3. transition latency
4. state stability
5. phase-aligned state occupancy

Evaluate the full governor on:

1. runtime efficiency signals
2. quality metrics
3. whether `Auto` recovers some of the `StaticLow` gain without paying the full quality cost

## 12. Immediate Decision

Project direction:

1. yes, the current heuristic should be replaced as the final model
2. no, the policy layer should not become a black-box controller
3. the correct design is:
   - learned state estimator
   - explicit decision policy
   - explicit stability guards

This gives the strongest theoretical backing while staying implementable in the current project.
