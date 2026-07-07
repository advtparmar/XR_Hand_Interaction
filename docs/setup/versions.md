# Tooling Versions (Pin Before Data Collection)

Use this file as the single source of truth for all versioned dependencies used in benchmark and telemetry runs.
Do not start formal Task 1/2 data collection until this table is filled and pinned.

| Component | Version (Pinned) | Notes |
| :--- | :--- | :--- |
| Unity Editor (LTS) | `2022.3.43f1` | From `unity/Hand Tracking/ProjectSettings/ProjectVersion.txt` |
| Android Build Support | `Installed (Unity AndroidPlayer module)` | Found under Unity `PlaybackEngines/AndroidPlayer` |
| Android SDK Platform | `android-34` | Installed platforms: `android-32`, `android-33`, `android-34` |
| Android NDK | `23.1.7779620` | From `PlaybackEngines/AndroidPlayer/NDK/source.properties` |
| OpenJDK | `11.0.14.1` | Unity-bundled Temurin OpenJDK |
| XR Plugin Management | `4.5.4` | From `packages-lock.json` |
| OpenXR Plugin | `1.12.1` | From `packages-lock.json` |
| XR Interaction Toolkit | `3.4.0` | From `packages-lock.json` |
| Input System | `1.8.1` | From `packages-lock.json` |
| Meta XR SDK / All-in-One SDK | `85.0.0` | `com.meta.xr.sdk.all` |
| Quest 3 OS Build | `Android 14 / UP1A.231005.007.A1 / 51764730129200520` | From `adb shell getprop` |
| OVR Metrics Tool Version | `85.1.0.0.25` | Package `com.oculus.ovrmonitormetricsservice` (also lists companion `1.0-stub`) |
| ADB Version | `32.0.0-8006631` | Unity-bundled `platform-tools/adb` |
| Python 3 (validator) | `3.13.0` | `python3 --version` |

## Session Baseline Capture

Record this once at the start of each experiment block.

- Date: `2026-02-23`
- Operator: `Codex (with user-driven headset steps)`
- Machine/OS: `macOS 15.6 (24G84)`
- Repo commit/tag: `N/A (workspace not initialized as a git repo at root)`
- Notes: `OpenXR Android render mode currently pinned to Multi-pass as a visual stability workaround.`
