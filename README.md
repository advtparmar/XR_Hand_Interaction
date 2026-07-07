# Intent-Governed Runtime Adaptation for Hand-Based XR Interaction

A closed-loop **runtime governor** for standalone XR (Meta Quest 3) that lowers the
per-frame cost of hand interaction *without degrading the interaction the user
actually cares about*. Not every moment of a hand interaction needs the same level
of support — idle, approach, and active manipulation place very different demands on
rendering, raycasting, and interaction subsystems. The governor estimates the
current **interaction-support demand** state (`Idle → Approach → Active`) every
100 ms and downshifts non-critical work when it is safe to do so, restoring full
support the moment interaction becomes likely.

> Non-thesis Master's project · COMP 992 · University of North Carolina at Chapel Hill
> Author: **Advait Parmar**

---

## Problem & approach

On a standalone headset, keeping every hand-interaction subsystem at full detail all
the time wastes GPU/CPU work, raises thermal load, and shortens battery life — yet
for much of a session the hand is idle or nowhere near an interactable. This project
asks whether a **learned interaction-demand predictor** can cut runtime cost while
preserving task quality, and which runtime "actuators" have enough leverage to be
worth adapting.

The system separates estimation from control:

![Estimator–policy–actuator pipeline](docs/figures/pipeline.svg)

Features combine instantaneous signals (hand speed, target nearness, approach
rate, gaze alignment) with `300 / 600 / 1000 ms` temporal windows. Three estimator
families were compared (heuristic, logistic regression, LightGBM). Actuators
consume only the **policy-filtered** state, so raw model output never drives
visible UI changes directly. Evaluation uses a repeatable **four-phase
protocol** (`Idle_OnScreen`, `Idle_Peripheral`, `Reach`, `Interaction`) on real
hardware, with OVR Metrics captures fed through a reproducible extraction →
acceptance-gate → results-matrix pipeline.

---

## Key results

![Estimator accuracy and combined adaptive-policy results](docs/figures/results.svg)

### 1. Learned estimator ≫ hand-tuned heuristic

Leave-one-run-out cross-validation on a single-participant, weakly-labeled 10 Hz
dataset (`Idle` / `Approach` / `Active`). **LightGBM was selected** for the runtime
governor — it wins on aggregate *and* on the deployment-critical transient states:

| Model | Accuracy | Macro-F1 | Approach F1 | Active F1 |
| --- | ---: | ---: | ---: | ---: |
| Heuristic (incumbent baseline) | 0.5653 | 0.5360 | 0.4140 | 0.4683 |
| Logistic regression (temporal) | 0.9074 | 0.8717 | 0.8602 | 0.7816 |
| **LightGBM (temporal)** | **0.9519** | **0.9285** | **0.9284** | **0.8726** |

The LightGBM model is exported to a flattened tree representation and evaluated
on-device in C# (`IntentLightGbmShadowPredictor.cs`), validated against the offline
model (`analysis/intent_model/lightgbm_unity_export_validation.json`).

### 2. Combined adaptive policy — the headline end-to-end result

On the controlled task, the **LightGBM-driven adaptive** three-actuator policy vs.
the combined high-support static baseline:

| Metric | Combined adaptive policy |
| --- | ---: |
| Frame proxy time | **−8.44%** |
| App GPU time | **−8.56%** |
| GPU utilization | **−7.87%** |
| Power (whole-device, noisy) | −2.92% |
| Completions per run | **+11.23%** |

Crucially, the aggressive *static-low* setting collapsed to zero attempts/zero
completions — it exists only as a lower-bound ablation. The adaptive policy recovers a
meaningful share of those efficiency gains **while keeping the task usable**, because
the estimator holds a non-idle state during active interaction.

### 3. Actuator screening — a few high-value control surfaces

Six actuators were screened in dedicated stress scenes (% delta of reduced vs. full;
negative = less runtime work):

| Actuator | Δ frame proxy | Δ app GPU | Δ CPU | Δ GPU | Δ power | Verdict |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| **Hand visual policy** | **−10.23%** | **−22.27%** | −2.00% | −9.63% | −2.84% | **Strong positive** |
| Raycast budget | −0.89% | −2.55% | −0.02% | −0.04% | +2.24% | Weak positive |
| Interactor enable profile | −1.65% | +0.44% | −5.78% | −2.44% | −1.02% | Weak positive |
| Interactor query cadence | −0.30% | −1.31% | −1.75% | +1.30% | −0.52% | Reject |
| Hover-visual refresh | +1.39% | +0.98% | +0.95% | +2.40% | +2.72% | Reject |
| Smoothing filter strength | −0.39% | −1.80% | +0.80% | −0.17% | +1.92% | Reject |

`hand_visual_policy` is the clear lead actuator; the governor prioritizes a small
number of high-leverage surfaces rather than treating every adjustable subsystem
equally. App-side proxies (frame proxy, app GPU, GPU util) are the reliable signals —
whole-device power is noisy under Quest thermal drift and is read only as
corroborating evidence.

---

## Repository layout

```
unity/Hand Tracking/          Unity project (Meta Quest 3 hand interaction)
  Assets/Scripts/             All custom C# — governor, actuators, loggers, predictor
  Assets/*.unity              Stress + study scenes (RaycastBudget, HandVisual, ...)
  ProjectSettings/, Packages/ Unity config & package manifest (reproducible)
scripts/                      Python + shell pipeline: extraction, training, gates
docs/experiments/            Protocols, metrics glossary, per-actuator results, matrix
docs/setup/                  Environment checklist, versions, runbook
analysis/intent_model/       Trained model artifacts, CV summaries, Unity export
data/golden_set/             Dataset schema & collection protocol
```

### Notable source files

| File | Role |
| --- | --- |
| `Assets/Scripts/TrialProtocolRunner.cs` | Runtime intent signal, state machine, telemetry export |
| `Assets/Scripts/HandVisualPolicyActuator.cs` | Lead actuator: per-state hand-visual detail |
| `Assets/Scripts/IntentLightGbmShadowPredictor.cs` | On-device LightGBM predictor (flattened-tree export) |
| `Assets/Scripts/InteractionQualityLogger.cs` | Scene-agnostic interaction-quality events |
| `scripts/train_intent_lightgbm_baseline.py` | Trainer + leave-one-run-out evaluation |
| `scripts/extract_phase_metrics.py` | OVR/telemetry → per-phase metrics |
| `scripts/evaluate_acceptance_gates.py` | Go/no-go acceptance gates |
| `scripts/update_actuator_results_matrix.py` | Upserts the comparable results matrix |

---

## Pipeline (per experimental run)

```
run trial on Quest 3  →  pull_logs.sh  →  extract_phase_metrics.py
                       →  extract_quality_metrics.py
                       →  evaluate_acceptance_gates.py
                       →  update_actuator_results_matrix.py
```

Full details in [`docs/setup/pipeline_runbook.md`](docs/setup/pipeline_runbook.md)
and [`docs/experiments/actuator_results_matrix.md`](docs/experiments/actuator_results_matrix.md).

## Reproducing

- **Unity:** open `unity/Hand Tracking/` with the Unity LTS version in
  `docs/setup/versions.md`; XR Plugin Management + Meta XR must be installed.
  Large third-party art packs (LeartesStudios, Chess Set, etc.) are **not**
  committed — re-import them from the Asset Store to restore the study scenes.
- **Analysis:** the trainers are dependency-light Python; see
  `docs/setup/environment_checklist.md`.

## Scope note

This repository contains the **project artifacts** (code, experiment protocols,
results, and model). The written report is intentionally excluded.
