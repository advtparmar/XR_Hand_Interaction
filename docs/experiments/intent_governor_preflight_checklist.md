# Intent Governor Pre-Flight Go/No-Go Checklist

Use this checklist before running any new adaptive-intent experiment block.

---

## A) Scope Lock (must pass)

- [ ] **Objective locked**: this run tests app-side intent-governor actuators (not firmware hand-tracking internals).
- [ ] **Single change policy**: only planned actuator(s) differ from baseline for this block.
- [ ] **Version lock**: Unity version, package versions, and script commit snapshot recorded.

If any item fails -> **NO-GO**.

---

## B) Runtime Actuator Control Sanity (must pass)

For each actuator under test (for example: ray query cadence, hover visual refresh, interactor enable profile):

- [ ] Can be switched at runtime (not editor-only).
- [ ] Emits timestamped state-change log entries with reason code.
- [ ] Has deterministic fallback to safe/full mode if predictor confidence is low.

If any actuator fails one item -> **NO-GO** for that actuator.

---

## C) Measurement Pipeline Integrity (must pass)

- [ ] `run_start.sh`/`run_stop.sh` produce expected run artifacts.
- [ ] OVR CSV pull succeeds for the run ID.
- [ ] Logcat contains phase markers and governor mode-change markers.
- [ ] Extraction script emits per-phase outputs without parse errors.
- [ ] 5-second transition buffers are handled correctly in analysis windows.
- [ ] Quick dry run confirms actuator-state columns appear in extracted data.

If any item fails -> **NO-GO**.

---

## D) Protocol Control (must pass)

- [ ] Headset brightness fixed for all compared runs.
- [ ] Room lighting condition fixed and noted (no dark-room warning episodes).
- [ ] Same app build used across compared runs.
- [ ] Scene layout/object transforms fixed for the full block.
- [ ] Same task order + timing used across compared runs.
- [ ] Device thermal/battery start condition recorded.

If any item fails -> **NO-GO** or restart block.

---

## E) Intent Signal Validity (must pass)

- [ ] During idle phases, intent proxy remains low/stable.
- [ ] During approach/manipulation phases, intent proxy rises consistently.
- [ ] No frequent mode thrashing (hysteresis/dwell works).
- [ ] Predictor uncertainty triggers safe behavior (fail-open).

If not satisfied -> **NO-GO** for adaptive comparison; fix signal model first.

---

## F) Minimal Success Criteria (define before run)

Fill these before collecting data:

- Power/perf improvement target: `>= 8% reduction in mean power_wattage (phase-weighted across active protocol), OR >= 5% reduction in app CPU+GPU frame-time proxy, with no thermal worsening trend`
- Maximum acceptable task quality regression: `<= 5% increase in median task completion time per phase; <= 100 ms increase in median interaction latency proxy`
- Maximum acceptable error/failure rate increase: `<= +2 percentage points absolute increase in interaction failure/error rate; no catastrophic interaction failures`
- Required number of valid runs per condition: `>= 6 valid runs/condition (same lighting + brightness + build), with condition order counterbalanced`
- Statistical acceptance gate: `95% CI for primary power delta excludes 0 in the expected direction, while quality/error deltas remain within limits above`

No pre-filled criteria -> **NO-GO**.

---

## G) Quick Go/No-Go Decision

Mark one:

- [ ] **GO**: all required sections passed.
- [ ] **NO-GO**: failed sections: `________________________`

Operator notes:

`________________________________________________________________`
`________________________________________________________________`
