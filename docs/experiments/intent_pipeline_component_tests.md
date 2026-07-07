# Intent Pipeline Component Tests

Purpose: fast pass/fail validation of each implemented component before running larger experiments.

---

## 0) Precondition

- Build + run latest Unity app once on Quest.
- Capture one run using standard pipeline (`run_start.sh` -> trial -> `run_stop.sh` -> `pull_logs.sh`).

---

## 1) Marker Lifecycle

Component:
- Trial protocol emits phase/trial markers.

Command:
```bash
rg -n "TRIAL_MARKER" /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/logcat/<run_id>.log | head -n 20
```

Pass criteria:
- Contains `trial_start`, `phase_start`, `phase_end`, `trial_end`.

---

## 2) Intent Signal Extraction

Component:
- `TRIAL_HAND_METRIC` includes intent fields.

Command:
```bash
rg -n "TRIAL_HAND_METRIC.*left_intent_proxy=.*max_intent_proxy=" /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/logcat/<run_id>.log | head -n 5
```

Pass criteria:
- Rows exist and include:
  - `left_intent_proxy`
  - `right_intent_proxy`
  - `max_intent_proxy`

---

## 3) Runtime State Transitions

Component:
- Governor state machine emits mode logs.

Command:
```bash
rg -n "GOV_MODE_CHANGE" /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/logcat/<run_id>.log | head -n 20
```

Pass criteria:
- At least one `event=init`.
- At least one `event=transition` (unless explicitly running an idle-only check).
- `from`/`to` states are within `Idle|Approach|Active`.

---

## 4) Combined Fast Checker (recommended)

Component:
- End-to-end integrity check for markers + signals + transitions + sanity ranges.

Command:
```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/check_intent_pipeline.py <run_id>
```

Optional idle-only mode (allow zero transitions):
```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/check_intent_pipeline.py <run_id> --allow-zero-transitions
```

Pass criteria:
- Overall verdict is `GO` or `GO (WITH WARNINGS)`.
- No `FAIL` lines.

---

## 5) Intent Behavior Validation (required before actuator work)

Component:
- Intent detection quality and state behavior quality.

Command:
```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/validate_intent_state_behavior.py <run_id>
```

Pass criteria:
- `intent_separation` is `PASS` or at worst `WARN`.
- `speed_separation` is `PASS` or at worst `WARN`.
- `state_transition_presence` is `PASS`.
- Overall verdict is not `NO-GO`.

---

## 6) Parser Compatibility Check

Component:
- Extraction script parses new governor fields.

Commands:
```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/extract_phase_metrics.py <run_id>
head -n 1 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/logs/segments/<run_id>/<run_id>.hand_telemetry.csv
```

Pass criteria:
- Header includes:
  - `governor_state`
  - `instant_max_speed_mps`
  - `instant_max_intent_proxy`

---

## 7) Acceptance Gate Dry-Run

Component:
- Run-level acceptance evaluator works on current artifacts.

Command:
```bash
python3 /Users/advaitparmar/Desktop/Masters/Sem4/Sem_Project/scripts/evaluate_acceptance_gates.py \
  --baseline-runs <baseline_run_ids...> \
  --adaptive-runs <adaptive_run_ids...> \
  --exploratory
```

Pass criteria:
- Script completes and prints gate outcomes.
- Use strict mode later only after quality CSV + required run counts are ready.

---

## 8) Quick Failure Triage

- No `TRIAL_HAND_METRIC` rows:
  - Check `TrialProtocolRunner` is present and enabled in scene.
- No `GOV_MODE_CHANGE` rows:
  - Confirm `enableIntentStateMachine=true` on `Study_Manager`.
- Missing governor columns in extracted CSV:
  - Rebuild app and rerun capture (older build may still be installed/running).
- Condition labels incorrect:
  - Fix `conditionLabel` in `TrialProtocolRunner` inspector before each run.
