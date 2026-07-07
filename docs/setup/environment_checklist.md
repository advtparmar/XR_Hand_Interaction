# Environment Checklist (Quest 3 + Unity + Logging)

Complete this checklist before starting Objective 1 and Objective 2 runs.

## A) Quest 3 Developer Connectivity

- [ ] Meta developer organization is active.
- [ ] Quest 3 Developer Mode is enabled in Meta Horizon app.
- [x] USB debugging prompt accepted on headset.
- [x] `adb devices` shows one stable `device` entry.
- [x] Wired USB connection validated (wireless ADB optional later).

## B) Unity + Android Toolchain

- [x] Unity LTS installed with Android Build Support.
- [x] Android SDK/NDK/OpenJDK paths resolve correctly in Unity Preferences.
- [ ] Project opens with no package resolution errors.
- [x] Target platform switched to Android.
- [x] Scripting backend is `IL2CPP` and architecture is `ARM64`.

## C) XR/Hand Tracking Stack

- [x] XR Plugin Management installed and enabled.
- [x] OpenXR plugin installed and enabled for Android.
- [x] Input System package enabled and active.
- [x] XR Interaction Toolkit installed.
- [x] XR Hands package (`com.unity.xr.hands`) installed.
- [x] XR Device Simulator is available for desktop dry-runs.
- [x] Meta XR package installed and configured.
- [x] Hand tracking features are enabled in project settings.
- [x] `Assets/Oculus/OculusProjectConfig.asset` has `handTrackingSupport` set to `1` or `2` (not `0`).
- [x] OpenXR Android feature group has both `MetaXRFeature Android` and `MetaQuestFeature Android` enabled.
- [x] Interaction rig strategy is pinned for the experiment block (recommended: `GameObject > Interaction SDK > Add UnityXR Interaction Rig`).

## D) Logging + Profiling Pipeline

- [x] OVR Metrics Tool installed on Quest and export path confirmed.
- [x] `scripts/run_start.sh` and `scripts/run_stop.sh` tested end-to-end.
- [x] `scripts/pull_logs.sh` can pull OVR metrics artifacts.
- [ ] Unity logcat capture and device profiler attach tested.
- [x] Standard run ID naming is adopted: `YYYYMMDD_subject_scene_mode_trial`.
- [x] OVR metrics export works for the selected rig path; this capture is app/scene-rig independent and must stay enabled in every trial.

## E) Data Pipeline (Golden Set)

- [ ] CSV schema finalized at `data/golden_set/schema/golden_set_schema.json`.
- [ ] One sample CSV validates using `scripts/validate_golden_set.py`.
- [ ] `data/golden_set/README.md` collection protocol reviewed.
- [ ] Trial metadata strategy defined (`logs/runs/run_manifest.csv`).

## F) Control Variables (For Reproducibility)

- [ ] Baseline scene fixed for all benchmark runs.
- [ ] Behavioral script fixed (idle/reach/interaction protocol).
- [ ] Battery start range defined (example: 70-85%).
- [ ] Thermal start condition defined (cool start/wait period).
- [ ] Session duration per trial defined.

## Dry-Run Notes (2026-02-23)

- Run IDs used: `20260223_codex_sandbox_dryrun_t01`, `20260223_subject01_sandbox_shortcap_trial01`.
- `run_start.sh` and `run_stop.sh` succeeded and produced logcat/run metadata files.
- OVR capture source path confirmed: `/sdcard/Android/data/com.oculus.ovrmonitormetricsservice/files/CapturedMetrics`.
- `pull_logs.sh` now defaults to this confirmed source path.
