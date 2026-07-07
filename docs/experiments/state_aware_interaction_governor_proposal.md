# State-Aware Interaction Governor Proposal

## 1) Objective
Preserve the original project goal from `original_project_plan.txt`: reduce mobile XR power/thermal load while maintaining interaction quality, by adapting interaction-system workload based on user state and predicted intent.

## 2) Why This Revision Is Needed
From our current baseline runs, toggling Quest hand-tracking frequency alone (LOW vs HIGH) did not create a strong, reliable separation in measured telemetry. That makes the current single-knob actuator weak for causal validation.

This does not invalidate the project goal. It means we need:
- A more controllable actuator set.
- A clearer measurement design with stronger observability.

## 3) Proposed System: State-Aware Interaction Governor

### 3.1 Runtime States (scene-agnostic)
- `Idle_OnScreen`: hands visible, no interaction intent.
- `Idle_Peripheral`: hands not central to current task.
- `Approach/Reach`: movement toward interaction targets.
- `Active_Manipulation`: grab/poke/rotate/snap or dense interaction.

### 3.2 Governor Policy
For each state, apply a policy profile to interaction subsystems:
- Hand visual pipeline quality/update policy.
- Ray interactor availability/update rate.
- Hand-mesh/joint processing detail when not behavior-critical.
- Optional smoothing/filter strength in low-intent states.

Use hysteresis + minimum dwell times to prevent mode thrashing.

### 3.3 Why This Is More General
This acts at capability/profile level, not per specific test object. Any scene using XRI/Meta interaction layers can inherit policy behavior through shared interactors/providers.

## 4) Measurement and Validation Design

### 4.1 Primary Outcomes
- Power: `power_wattage`, current, thermal trend.
- Performance: FPS, app GPU/CPU time, dropped/repeated frames.
- Interaction quality proxies: completion count, error count, task latency.

### 4.2 Required Logging
- Keep OVR Metrics CSV.
- Keep trial phase markers.
- Keep hand-state telemetry (already added) as validity/support metric, not sole proof.
- Add governor mode-change logs with timestamps and reason codes.

### 4.3 Trial Structure
- Fixed scripted phases with explicit transitions.
- Warmup and transition buffers logged explicitly.
- Multiple repetitions per condition; randomized condition order where feasible.

## 5) Prior Work Positioning
Closest prior work suggests this is in adaptive systems optimization, but your contribution can be distinct by combining interaction-state governance with XR quality constraints:
- Energy/performance XR pipeline optimization (e.g., EVR, YORO, foveated rendering literature).
- Interaction-aware scheduling/DVFS on mobile systems.
- Intent prediction and gaze/hand intention work in XR.
- Hand-tracking accuracy/latency characterization work.

Proposed novelty target:
1. Scene-agnostic state abstraction for XR interaction workload control.
2. Runtime governor with robust hysteresis/dwell safety.
3. End-to-end evaluation linking policy state, interaction behavior, and power/perf metrics.

## 6) Implementation Plan (Immediate)

### Step A: Formalize controllable knobs
- Define a `GovernorProfile` ScriptableObject with per-state settings.
- Attach profile application at shared interactor/provider level.

### Step B: Instrumentation completion
- Add `GOV_MODE_CHANGE` logs.
- Add per-phase interaction counters (successes/failures/completions).

### Step C: Verification loop
- Run A/B sanity checks on one knob at a time to confirm measurable actuation.
- Only then run full baseline/adaptive comparisons.

## 7) Risks and Mitigations
- Risk: weak actuation effect.
  - Mitigation: multi-knob policy profiles + A/B per knob.
- Risk: measurement noise.
  - Mitigation: strict run protocol, controlled lighting, repeated trials, artifact QC.
- Risk: user-visible quality regressions.
  - Mitigation: conservative hysteresis, cap aggressiveness, rollback on quality threshold breach.

## 8) Acceptance Criteria for This Proposal
- At least one governor policy dimension shows statistically consistent directional impact on power/perf metrics.
- Interaction task quality remains within predefined tolerance.
- Policy transitions are explainable from logs and reproducible across repeated runs.

## 9) Next Deliverables
1. `GovernorProfile` schema draft + default profiles.
2. Mode-transition logger + analysis script support.
3. Updated experiment protocol doc with exact run order and QC checklist.

## 10) Related Work Matrix (Prior Art vs Our Gap)

| Work | What was adapted/optimized | Efficiency target | Reported outcome | Direct energy measured? | Relevance to this project |
| --- | --- | --- | --- | --- | --- |
| EVR, ISCA 2019 ([DOI](https://doi.org/10.1145/3307650.3322264), [PDF](https://horizon-lab.org/pubs/isca19-evr.pdf)) | VR video pipeline: semantic-aware pre-rendering + hardware acceleration for projective transforms | Rendering/device energy | Up to 58% VR rendering energy reduction and up to 42% device-level energy savings (paper abstract) | Yes | Strong proof that software/system-level adaptation can deliver measurable XR energy savings without firmware changes |
| Context-Aware Online Adaptation of MR Interfaces, UIST 2019 ([DOI](https://doi.org/10.1145/3332165.3347945), [project page](https://augmented-perception.org/publications/2019-compMR.html)) | Online UI adaptation (what/where/how much to show) based on context/cognitive load | Interaction overhead and user burden | 36% fewer secondary-task interactions (project report) | No | Shows context-driven adaptation improves interaction efficiency; supports state-aware governor logic |
| You Only Render Once (YORO), MobiSys 2025 ([DOI](https://doi.org/10.1145/3711875.3729133), [PDF](https://xyzhang.ucsd.edu/papers/Xingyu.Chen_MobiSys25_YORO.pdf)) | Rendering architecture: binocular generation from one render pass | Computation + power + thermal | Reports 27% average power savings and 115.2% frame-rate increase (paper text) | Yes | Confirms major gains can come from controllable software pipeline knobs |
| Gaze-Based Interaction Intention Recognition in VR, Electronics 2022 ([DOI](https://doi.org/10.3390/electronics11101647), [article](https://www.mdpi.com/2079-9292/11/10/1647)) | Intent prediction from gaze + hand-eye coordination | Predictive interaction timing/accuracy | F1 up to 0.943 for onset prediction | No | Validates intent prediction as a practical trigger signal for adaptive behavior |
| GazeIntent, PACM HCI/ETRA 2024 ([DOI](https://doi.org/10.1145/3655600), [open record](https://vtechworks.lib.vt.edu/items/0fd1dacf-5329-4ee5-9c7e-69e2659b7d87)) | Real-time intent model to adapt dwell-time thresholds | Selection speed/usability | F1 = 0.94 model; personalized mode preferred by 63% of users | No | Direct precedent for intent-driven runtime parameter adaptation in VR interaction |
| Manual-Free Gaze Interaction via Bayesian Intention Prediction, TVCG 2025 ([DOI](https://doi.org/10.1109/TVCG.2025.3615198), [PubMed](https://pubmed.ncbi.nlm.nih.gov/41021964/)) | Implicit selection-intent prediction from gaze only | Input friction and manual action removal | Real-time implicit-intent pipeline validated in user studies | No | Supports replacing explicit control with probabilistic intent signals in an adaptive governor |
| Quest hand-tracking measurement framework, Behavior Research Methods 2024 ([DOI](https://doi.org/10.3758/s13428-022-02051-8), [Springer](https://link.springer.com/article/10.3758/s13428-022-02051-8)) | Measurement methodology for accuracy/latency/error | Reliability of tracking metrics | Quest 2 example: 1.1 cm fingertip error, 9.6° joint-angle error, 45 ms delay | No (measurement paper) | Important for our evaluation design: metric validity and interpretation limits |

## 11) Interpretation for Our Direction

- Prior work strongly supports optimization by adaptive software/system control in XR.
- Intent prediction work is mature for interaction adaptation, but power-centric validation is still limited.
- This leaves a concrete gap aligned with our project: intent/state-aware adaptation with explicit power/performance/quality tradeoff evaluation on standalone XR.

## 12) Report-Ready Related Work Paragraph

Recent XR efficiency work shows that substantial gains can be achieved through runtime software adaptation, without firmware modification. EVR demonstrates large rendering and device-level energy savings through semantic-aware video processing [1], while YORO reports power and frame-rate improvements via single-render binocular synthesis [2]. In parallel, context-aware MR interface adaptation has shown measurable reductions in interaction overhead [3]. For intent modeling, gaze-centric methods consistently achieve strong onset-prediction performance and enable real-time interaction adaptation [4][5][6], but most do not directly quantify energy impact. Measurement-focused studies on Quest hand tracking also highlight the importance of interpreting tracking telemetry cautiously due to error and latency characteristics [7]. Therefore, the key open opportunity is a state/intent-aware governor that explicitly links adaptation policy to power, thermal, and interaction-quality outcomes on standalone XR.

### References

[1] EVR (ISCA 2019), DOI: [10.1145/3307650.3322264](https://doi.org/10.1145/3307650.3322264), PDF: [horizon-lab.org/pubs/isca19-evr.pdf](https://horizon-lab.org/pubs/isca19-evr.pdf)  
[2] You Only Render Once (MobiSys 2025), DOI: [10.1145/3711875.3729133](https://doi.org/10.1145/3711875.3729133), PDF: [xyzhang.ucsd.edu/papers/Xingyu.Chen_MobiSys25_YORO.pdf](https://xyzhang.ucsd.edu/papers/Xingyu.Chen_MobiSys25_YORO.pdf)  
[3] Context-Aware Online Adaptation of MR Interfaces (UIST 2019), DOI: [10.1145/3332165.3347945](https://doi.org/10.1145/3332165.3347945), page: [augmented-perception.org/publications/2019-compMR.html](https://augmented-perception.org/publications/2019-compMR.html)  
[4] Gaze-Based Interaction Intention Recognition in VR (Electronics 2022), DOI: [10.3390/electronics11101647](https://doi.org/10.3390/electronics11101647), article: [mdpi.com/2079-9292/11/10/1647](https://www.mdpi.com/2079-9292/11/10/1647)  
[5] GazeIntent (PACM HCI/ETRA 2024), DOI: [10.1145/3655600](https://doi.org/10.1145/3655600), open record: [vtechworks.lib.vt.edu/items/0fd1dacf-5329-4ee5-9c7e-69e2659b7d87](https://vtechworks.lib.vt.edu/items/0fd1dacf-5329-4ee5-9c7e-69e2659b7d87)  
[6] Manual-Free Gaze Interaction via Bayesian Intention Prediction (TVCG 2025), DOI: [10.1109/TVCG.2025.3615198](https://doi.org/10.1109/TVCG.2025.3615198), PubMed: [pubmed.ncbi.nlm.nih.gov/41021964](https://pubmed.ncbi.nlm.nih.gov/41021964/)  
[7] Quest hand-tracking measurement framework (Behavior Research Methods 2024), DOI: [10.3758/s13428-022-02051-8](https://doi.org/10.3758/s13428-022-02051-8), Springer: [link.springer.com/article/10.3758/s13428-022-02051-8](https://link.springer.com/article/10.3758/s13428-022-02051-8)  

## 13) Incorporated From Original Project Plan

The following original-plan elements are now explicitly preserved in this revised direction:

1. Intent features remain velocity + proximity + attention saliency (not velocity-only).
2. Perception transparency remains a hard constraint via Weber-style jitter thresholds from ISMAR-derived constants.
3. Objective framing remains thermal headroom + stable rendering, not battery-only.
4. Task progression remains baseline -> interceptor -> prediction integration -> evaluation.
5. Data backbone remains Golden Set 21-joint telemetry for Idle/Reach/Interaction.
6. Predictor path remains two-stage:
   - Stage A: distance/velocity regression trigger baseline (Zeng-style).
   - Stage B: efficient sequence model upgrade (Mamba/SSM-style, HandMCM-inspired).

## 14) Updated Technical Spine Mapping

Original pillar -> Governor implementation mapping:

- Spatial saliency -> Per-hand target saliency score (distance + gaze/head alignment + peripheral weighting) used in intent score.
- Perceptual jitter -> Policy gate that limits aggressive downshifts when motion is above perceptual concealment thresholds.
- Energy modeling -> Explicit decomposition in analysis: firmware base load vs app/render controllable load.
- Intent prediction -> Runtime `intent_score` and state classifier (`Idle`, `Approach`, `Active`).
- Attention states -> On-screen/peripheral intent states using gaze/head/target context.
- Efficient modeling -> Deployable predictor options prioritized by cost:
  1) rule regression baseline,
  2) gradient-boosted model,
  3) Mamba/SSM model when data scale is sufficient.

## 15) Phase-Aligned Execution (Re-grounded)

### Phase I (keep as-is, already in progress)
- Benchmark and Golden Set capture.
- Lock data schema and QC.

### Phase II (interceptor hardening)
- Finalize scene-agnostic governor interfaces:
  - target registry,
  - intent feature extractor,
  - policy applier.
- Keep velocity/distance trigger as deterministic baseline.

### Phase III (prediction integration)
- Train predictor using Golden Set + scripted recordings.
- Integrate model inference with hysteresis/dwell guardrails.
- Keep deterministic fallback when model confidence is low.

### Phase IV (evaluation)
- Compare three conditions:
  - Static low-cost mode,
  - Static high-fidelity mode,
  - Intent-governor mode.
- Report tradeoff curves: power/thermal/perf vs interaction quality.

## 16) Immediate Additions To Current Plan

1. Add saliency features to logging now (gaze alignment, nearest target distance, approach trend).
2. Add perceptual safety gate constants to governor config (derived from ISMAR calibration docs).
3. Add firmware-vs-app load interpretation note in milestone reporting to avoid overclaiming.
4. Prepare predictor ladder in advance:
   - v1 rule trigger,
   - v2 LightGBM,
   - v3 Mamba/SSM (if dataset scale/support is adequate).
