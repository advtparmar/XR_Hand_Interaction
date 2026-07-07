using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class TrialPhase
{
    public string phaseName = "Idle_OnScreen";
    [Min(0.1f)]
    public float durationSeconds = 30f;
    [TextArea]
    public string instruction = "";
}

public class TrialProtocolRunner : MonoBehaviour
{
    [Serializable]
    public struct IntentFeatureObservation
    {
        public long MonoMs;
        public long ElapsedMs;
        public bool LeftTracked;
        public bool RightTracked;
        public bool LeftHasTarget;
        public bool RightHasTarget;
        public float LeftSpeedMps;
        public float RightSpeedMps;
        public float MaxSpeedMps;
        public float LeftNearestTargetDistanceM;
        public float RightNearestTargetDistanceM;
        public float LeftApproachRateMps;
        public float RightApproachRateMps;
        public float LeftHandGazeAlignment;
        public float RightHandGazeAlignment;
        public float LeftTargetGazeAlignment;
        public float RightTargetGazeAlignment;
        public float LeftInteractionEvidence;
        public float RightInteractionEvidence;
        public float LeftTargetStabilitySeconds;
        public float RightTargetStabilitySeconds;
        public float LeftIntentProxy;
        public float RightIntentProxy;
        public float MaxIntentProxy;
        public float HeadLinearSpeedMps;
        public float HeadAngularSpeedDps;
    }

    private enum IntentRuntimeState
    {
        Idle = 0,
        Approach = 1,
        Active = 2,
    }

    private enum GovernorStateSource
    {
        Heuristic = 0,
        ExternalLightGbm = 1,
    }

    private struct TargetFeatureSample
    {
        public Collider Collider;
        public Vector3 NearestPointWorld;
        public float DistanceMeters;
        public float HeadAlignment;
    }

    [Header("Protocol Metadata")]
    [SerializeField] private string protocolId = "benchmark_v1";
    [SerializeField] private string participantId = "subject01";
    [SerializeField] private string conditionLabel = "baseline_low";

    [Header("Execution")]
    [SerializeField] private bool autoStartOnPlay = true;
    [SerializeField] private float startupDelaySeconds = 5f;
    [SerializeField] private bool runIdleOnly = false;
    [SerializeField] private bool freeRoamMode = false;
    [SerializeField] private string freeRoamPhaseName = "FreeRoam";
    [SerializeField, Min(0f)] private float betweenPhaseBufferSeconds = 5f;
    [SerializeField] private bool enableCalibrationControls = true;
    [SerializeField] private TrialPhase[] phases =
    {
        new TrialPhase { phaseName = "Idle_OnScreen", durationSeconds = 30f, instruction = "Task 1: Look at yellow marker. Keep both hands on cyan markers and hold still." },
        new TrialPhase { phaseName = "Idle_Peripheral", durationSeconds = 30f, instruction = "Task 2: Look at yellow marker. Keep both hands on purple side markers and hold still." },
        new TrialPhase { phaseName = "Reach", durationSeconds = 30f, instruction = "Task 3: Reach-and-return at a 3 second rhythm (1 full cycle per 3s)." },
        new TrialPhase { phaseName = "Interaction", durationSeconds = 30f, instruction = "Task 4: For 30s, complete as many full loops as possible: L checkerboard -> L poke -> R grab -> R snap in/out." },
    };

    [Header("In-Headset HUD")]
    [SerializeField] private bool showInHeadsetHud = true;
    [SerializeField] private Vector3 hudLocalPosition = new Vector3(0f, -0.1f, 0.65f);
    [SerializeField, Range(0.0005f, 0.02f)] private float hudCharacterSize = 0.0035f;
    [SerializeField] private int hudFontSize = 72;
    [SerializeField] private Color hudColor = Color.white;
    [SerializeField] private bool showLiveTaskPrompts = true;
    [SerializeField, Min(0.1f)] private float reachCycleSeconds = 3f;
    [SerializeField, Min(0.1f)] private float interactionCycleSeconds = 6f;
    [SerializeField, Min(1)] private int interactionCycleCount = 5;

    [Header("Instrumentation")]
    [SerializeField] private bool enableHandTelemetryLog = true;
    [SerializeField, Min(0.25f)] private float handTelemetryIntervalSeconds = 1f;
    [SerializeField] private bool enableQualityEventLog = true;

    [Header("Training Feature Export")]
    [SerializeField] private bool enableTrainingFeatureExport = false;
    [SerializeField, Min(0.05f)] private float trainingFeatureExportIntervalSeconds = 0.1f;

    [Header("Post-Protocol Observation")]
    [SerializeField] private bool continueIntentSignalsAfterProtocolComplete = false;

    [Header("Intent Signal Logging")]
    [SerializeField] private bool enableIntentSignalLog = true;
    [SerializeField] private Transform trackingSpaceOverride;
    [SerializeField, Min(0.5f)] private float targetRegistryRefreshSeconds = 2f;
    [SerializeField, Min(0.2f)] private float targetQueryMaxDistanceMeters = 2.0f;
    [SerializeField, Min(0.05f)] private float intentSpeedNormalizeMps = 1.0f;
    [SerializeField, Min(0.05f)] private float intentApproachNormalizeMps = 0.5f;
    [SerializeField, Min(0.05f)] private float targetStabilityNormalizeSeconds = 0.75f;
    [SerializeField, Min(0.01f)] private float distanceFeatureGateSpeedMps = 0.05f;
    [SerializeField, Range(0f, 1f)] private float idleNearnessAttenuation = 0.25f;
    [SerializeField, Range(0f, 1f)] private float intentWeightSpeed = 0.45f;
    [SerializeField, Range(0f, 1f)] private float intentWeightDistance = 0.25f;
    [SerializeField, Range(0f, 1f)] private float intentWeightApproach = 0.15f;
    [SerializeField, Range(0f, 1f)] private float intentWeightGaze = 0.15f;
    [SerializeField, Range(0f, 1f)] private float intentWeightInteraction = 0.10f;
    [SerializeField, Range(0f, 1f)] private float intentWeightStability = 0.0f;

    [Header("Intent State Machine")]
    [SerializeField] private bool enableIntentStateMachine = true;
    [SerializeField] private GovernorStateSource governorStateSource = GovernorStateSource.Heuristic;
    [SerializeField] private PerceptualSafetyConfig perceptualSafetyConfig;
    [SerializeField, Range(0f, 1f)] private float idleToApproachIntentEntry = 0.32f;
    [SerializeField, Range(0f, 1f)] private float approachToIdleIntentExit = 0.23f;
    [SerializeField, Range(0f, 1f)] private float approachToActiveIntentEntry = 0.55f;
    [SerializeField, Range(0f, 1f)] private float activeToApproachIntentExit = 0.40f;
    [SerializeField, Min(0f)] private float fallbackIdleToApproachSpeedMps = 0.22f;
    [SerializeField, Min(0f)] private float fallbackApproachToIdleSpeedMps = 0.12f;
    [SerializeField, Min(0f)] private float fallbackApproachToActiveSpeedMps = 0.35f;
    [SerializeField, Min(0f)] private float fallbackActiveToApproachSpeedMps = 0.24f;
    [SerializeField, Min(0f)] private float fallbackDebounceMs = 150f;
    [SerializeField, Min(0f)] private float fallbackMinDwellMs = 500f;
    [SerializeField] private bool emitGovernorHeartbeats = false;
    [SerializeField, Min(0.2f)] private float governorHeartbeatIntervalSeconds = 1f;

    private Coroutine _runningRoutine;
    private bool _isRunning;
    private double _protocolStartRealtime;
    private Camera _mainCamera;
    private Transform _hudTransform;
    private TextMesh _hudText;
    private int _lastPhaseHudSecond = int.MinValue;
    private int _lastPhaseHudIndex = int.MinValue;
    private string _lastPhaseCue = string.Empty;
    private int _activePhaseCount;

    private string _telemetryIntervalType = "none";
    private string _telemetryPhaseName = "none";
    private int _telemetryPhaseIndex = -1;
    private bool _telemetryWindowInitialized;
    private double _telemetryWindowStartRealtime;
    private int _telemetryFrameCount;
    private int _telemetryLeftGetStateSuccessFrames;
    private int _telemetryRightGetStateSuccessFrames;
    private int _telemetryLeftTrackedFrames;
    private int _telemetryRightTrackedFrames;
    private int _telemetryBothTrackedFrames;
    private int _telemetryLeftSampleUpdates;
    private int _telemetryRightSampleUpdates;
    private bool _telemetryHasLastLeftSampleTimestamp;
    private bool _telemetryHasLastRightSampleTimestamp;
    private double _telemetryLastLeftSampleTimestamp;
    private double _telemetryLastRightSampleTimestamp;
    private OVRPlugin.HandState _telemetryLeftState;
    private OVRPlugin.HandState _telemetryRightState;
    private readonly List<Collider> _intentTargetColliders = new List<Collider>();
    private double _lastTargetRegistryRefreshRealtime;

    private bool _telemetryHasLastLeftRootPose;
    private bool _telemetryHasLastRightRootPose;
    private bool _telemetryHasLastHeadPose;
    private Vector3 _telemetryLastLeftRootPoseWorld;
    private Vector3 _telemetryLastRightRootPoseWorld;
    private Vector3 _telemetryLastHeadPositionWorld;
    private Quaternion _telemetryLastHeadRotationWorld;
    private double _telemetryLastLeftRootPoseSampleTimestamp;
    private double _telemetryLastRightRootPoseSampleTimestamp;
    private double _telemetryLastLeftRootPoseRealtime;
    private double _telemetryLastRightRootPoseRealtime;
    private double _telemetryLastHeadPoseRealtime;

    private bool _telemetryHasLastLeftTargetDistance;
    private bool _telemetryHasLastRightTargetDistance;
    private float _telemetryLastLeftTargetDistance;
    private float _telemetryLastRightTargetDistance;
    private double _telemetryLastLeftTargetDistanceRealtime;
    private double _telemetryLastRightTargetDistanceRealtime;
    private int _telemetryLastLeftTargetColliderId;
    private int _telemetryLastRightTargetColliderId;
    private double _telemetryLeftStableTargetSinceRealtime;
    private double _telemetryRightStableTargetSinceRealtime;

    private double _telemetryLeftSpeedMpsSum;
    private int _telemetryLeftSpeedMpsSamples;
    private double _telemetryRightSpeedMpsSum;
    private int _telemetryRightSpeedMpsSamples;
    private double _telemetryLeftNearestDistanceSum;
    private int _telemetryLeftNearestDistanceSamples;
    private double _telemetryRightNearestDistanceSum;
    private int _telemetryRightNearestDistanceSamples;
    private double _telemetryLeftApproachRateSum;
    private int _telemetryLeftApproachRateSamples;
    private double _telemetryRightApproachRateSum;
    private int _telemetryRightApproachRateSamples;
    private double _telemetryLeftHandGazeAlignmentSum;
    private int _telemetryLeftHandGazeAlignmentSamples;
    private double _telemetryRightHandGazeAlignmentSum;
    private int _telemetryRightHandGazeAlignmentSamples;
    private double _telemetryLeftTargetGazeAlignmentSum;
    private int _telemetryLeftTargetGazeAlignmentSamples;
    private double _telemetryRightTargetGazeAlignmentSum;
    private int _telemetryRightTargetGazeAlignmentSamples;
    private double _telemetryLeftInteractionEvidenceSum;
    private int _telemetryLeftInteractionEvidenceSamples;
    private double _telemetryRightInteractionEvidenceSum;
    private int _telemetryRightInteractionEvidenceSamples;
    private double _telemetryLeftTargetStabilitySecondsSum;
    private int _telemetryLeftTargetStabilitySecondsSamples;
    private double _telemetryRightTargetStabilitySecondsSum;
    private int _telemetryRightTargetStabilitySecondsSamples;
    private double _telemetryLeftIntentProxySum;
    private int _telemetryLeftIntentProxySamples;
    private double _telemetryRightIntentProxySum;
    private int _telemetryRightIntentProxySamples;
    private double _lastTrainingFeatureExportRealtime;
    private bool _currentLeftTracked;
    private bool _currentRightTracked;
    private bool _currentLeftHasTarget;
    private bool _currentRightHasTarget;
    private float _currentLeftSpeedMps;
    private float _currentRightSpeedMps;
    private float _currentLeftNearestTargetDistanceM;
    private float _currentRightNearestTargetDistanceM;
    private float _currentLeftApproachRateMps;
    private float _currentRightApproachRateMps;
    private float _currentLeftHandGazeAlignment;
    private float _currentRightHandGazeAlignment;
    private float _currentLeftTargetGazeAlignment;
    private float _currentRightTargetGazeAlignment;
    private float _currentLeftInteractionEvidence;
    private float _currentRightInteractionEvidence;
    private float _currentLeftTargetStabilitySeconds;
    private float _currentRightTargetStabilitySeconds;
    private float _currentLeftIntentProxy;
    private float _currentRightIntentProxy;
    private float _currentMaxSpeedMps;
    private float _currentMaxIntentProxy;
    private float _currentHeadLinearSpeedMps;
    private float _currentHeadAngularSpeedDegPerSec;
    private IntentRuntimeState _currentIntentState = IntentRuntimeState.Idle;
    private IntentRuntimeState _externalGovernorState = IntentRuntimeState.Idle;
    private bool _hasExternalGovernorState;
    private string _externalGovernorSource = "none";
    private double _externalGovernorConfidence;
    private long _externalGovernorUpdatedMonoMs;
    private string _externalGovernorReason = "none";
    private bool _intentStateInitialized;
    private double _intentStateLastSwitchRealtime;
    private double _intentStateLastHeartbeatRealtime;

    public string CurrentGovernorMode => CurrentGovernorState;

    private void Awake()
    {
        if (enableQualityEventLog)
        {
            var qualityLogger = GetComponent<InteractionQualityLogger>();
            if (qualityLogger == null)
            {
                qualityLogger = gameObject.AddComponent<InteractionQualityLogger>();
            }

            qualityLogger.ConfigureFromRunner(this);
        }

        if (!enableCalibrationControls)
        {
            return;
        }

        if (GetComponent<IdleGuideCalibrator>() == null)
        {
            gameObject.AddComponent<IdleGuideCalibrator>();
        }
    }

    private void Start()
    {
        CreateHudIfNeeded();
        SetHudText("Protocol ready");

        if (autoStartOnPlay)
        {
            StartProtocol();
        }
    }

    [ContextMenu("Start Protocol")]
    public void StartProtocol()
    {
        if (_isRunning)
        {
            Debug.LogWarning("TRIAL_MARKER,event=protocol_start_ignored,reason=already_running");
            return;
        }

        CreateHudIfNeeded();
        SetHudText("Starting protocol...");
        _runningRoutine = StartCoroutine(RunProtocol());
    }

    [ContextMenu("Stop Protocol")]
    public void StopProtocol()
    {
        if (!_isRunning)
        {
            return;
        }

        if (_runningRoutine != null)
        {
            StopCoroutine(_runningRoutine);
            _runningRoutine = null;
        }

        FlushHandTelemetryWindow(Time.realtimeSinceStartupAsDouble, force: true);
        LogMarker("trial_stopped", "manual_stop", -1, 0f, "");
        _isRunning = false;
        _protocolStartRealtime = 0.0;
        SetHudText("Protocol stopped");
    }

    private IEnumerator RunProtocol()
    {
        _isRunning = true;
        ResetHandTelemetryState();
        InitializeIntentState(Time.realtimeSinceStartupAsDouble);

        if (startupDelaySeconds > 0f)
        {
            var lastStartupSecond = int.MinValue;
            var startupEnd = Time.realtimeSinceStartupAsDouble + startupDelaySeconds;
            while (Time.realtimeSinceStartupAsDouble < startupEnd)
            {
                var startupRemaining = (float)(startupEnd - Time.realtimeSinceStartupAsDouble);
                var startupSecond = Mathf.CeilToInt(Mathf.Max(0f, startupRemaining));
                if (startupSecond != lastStartupSecond)
                {
                    SetHudText($"Starting in {startupSecond}s");
                    lastStartupSecond = startupSecond;
                }
                yield return null;
            }
        }

        _protocolStartRealtime = Time.realtimeSinceStartupAsDouble;

        if (freeRoamMode)
        {
            var phaseName = string.IsNullOrWhiteSpace(freeRoamPhaseName) ? "FreeRoam" : freeRoamPhaseName.Trim();
            _activePhaseCount = 1;
            SwitchTelemetryContext("free_roam", phaseName, 0, _protocolStartRealtime);
            LogMarker("free_roam_start", phaseName, 0, 0f, "Free roam demo.");
            SetHudText("Free roam demo");

            while (_isRunning)
            {
                yield return null;
            }

            yield break;
        }

        SwitchTelemetryContext("startup", "startup", -1, _protocolStartRealtime);
        LogMarker("trial_start", "none", -1, 0f, "");

        var runPhaseCount = ResolvePhaseCount();
        _activePhaseCount = runPhaseCount;

        for (int i = 0; i < runPhaseCount; i++)
        {
            var phase = phases[i];
            var phaseName = string.IsNullOrWhiteSpace(phase.phaseName) ? $"Phase_{i}" : phase.phaseName.Trim();
            var phaseDuration = Mathf.Max(0.1f, phase.durationSeconds);
            var phaseInstruction = ResolveInstruction(phaseName, phase.instruction);

            SwitchTelemetryContext("phase", phaseName, i, Time.realtimeSinceStartupAsDouble);
            LogMarker("phase_start", phaseName, i, phaseDuration, phaseInstruction);
            var phaseStart = Time.realtimeSinceStartupAsDouble;
            UpdatePhaseHud(i, phaseName, phaseDuration, phaseDuration, phaseInstruction);

            while (Time.realtimeSinceStartupAsDouble - phaseStart < phaseDuration)
            {
                var elapsed = (float)(Time.realtimeSinceStartupAsDouble - phaseStart);
                var remaining = Mathf.Max(0f, phaseDuration - elapsed);
                UpdatePhaseHud(i, phaseName, phaseDuration, remaining, phaseInstruction);
                yield return null;
            }

            LogMarker("phase_end", phaseName, i, phaseDuration, phaseInstruction);

            // Add a short neutral buffer between tasks for hand reset and posture stabilization.
            if (i < runPhaseCount - 1 && betweenPhaseBufferSeconds > 0f)
            {
                var nextPhase = phases[i + 1];
                var nextPhaseName = string.IsNullOrWhiteSpace(nextPhase.phaseName) ? $"Phase_{i + 1}" : nextPhase.phaseName.Trim();
                var nextInstruction = ResolveInstruction(nextPhaseName, nextPhase.instruction);
                SwitchTelemetryContext("buffer", nextPhaseName, i + 1, Time.realtimeSinceStartupAsDouble);
                LogMarker("phase_buffer_start", phaseName, i, betweenPhaseBufferSeconds, nextInstruction);
                yield return RunPhaseBuffer(nextPhaseName, nextInstruction, betweenPhaseBufferSeconds);
                LogMarker("phase_buffer_end", phaseName, i, betweenPhaseBufferSeconds, nextInstruction);
            }
        }

        FlushHandTelemetryWindow(Time.realtimeSinceStartupAsDouble, force: true);
        LogMarker("trial_end", "none", -1, 0f, "");
        _isRunning = false;
        _runningRoutine = null;
        SetHudText("Protocol complete");
    }

    private void Update()
    {
        if ((!enableHandTelemetryLog && !enableIntentSignalLog && !enableIntentStateMachine && !enableTrainingFeatureExport) || _protocolStartRealtime <= 0.0)
        {
            return;
        }

        var nowRealtime = Time.realtimeSinceStartupAsDouble;
        if (_isRunning)
        {
            TickHandTelemetry(nowRealtime);
            return;
        }

        if (continueIntentSignalsAfterProtocolComplete && enableIntentStateMachine)
        {
            TickIntentSignalsOnly(nowRealtime);
        }
    }

    private IEnumerator RunPhaseBuffer(string nextPhaseName, string nextInstruction, float bufferSeconds)
    {
        var bufferEnd = Time.realtimeSinceStartupAsDouble + bufferSeconds;
        var lastSecond = int.MinValue;
        var safeNextInstruction = string.IsNullOrWhiteSpace(nextInstruction) ? "Prepare for next task." : nextInstruction.Trim();

        while (Time.realtimeSinceStartupAsDouble < bufferEnd)
        {
            var remaining = (float)(bufferEnd - Time.realtimeSinceStartupAsDouble);
            var remainingSecond = Mathf.CeilToInt(Mathf.Max(0f, remaining));
            if (remainingSecond != lastSecond)
            {
                SetHudText(
                    $"Transition Buffer ({remainingSecond}s)\n" +
                    $"Relax and reset hand posture\n" +
                    $"Next: {nextPhaseName}\n" +
                    $"{safeNextInstruction}"
                );
                lastSecond = remainingSecond;
            }

            yield return null;
        }
    }

    private void LateUpdate()
    {
        if (!showInHeadsetHud || _hudTransform == null)
        {
            return;
        }

        if (_mainCamera == null)
        {
            _mainCamera = Camera.main;
            if (_mainCamera == null)
            {
                return;
            }

            _hudTransform.SetParent(_mainCamera.transform, false);
        }

        _hudTransform.localPosition = hudLocalPosition;
        _hudTransform.localRotation = Quaternion.identity;
    }

    private void CreateHudIfNeeded()
    {
        if (!showInHeadsetHud || _hudText != null)
        {
            return;
        }

        _mainCamera = Camera.main;
        if (_mainCamera == null)
        {
            _mainCamera = FindObjectOfType<Camera>();
        }

        if (_mainCamera == null)
        {
            Debug.LogWarning("TRIAL_MARKER,event=hud_not_created,reason=no_camera_found");
            return;
        }

        var hudObject = new GameObject("TrialProtocolHUD");
        _hudTransform = hudObject.transform;
        _hudTransform.SetParent(_mainCamera.transform, false);
        _hudTransform.localPosition = hudLocalPosition;
        _hudTransform.localRotation = Quaternion.identity;

        _hudText = hudObject.AddComponent<TextMesh>();
        _hudText.anchor = TextAnchor.MiddleCenter;
        _hudText.alignment = TextAlignment.Center;
        _hudText.fontSize = Mathf.Max(16, hudFontSize);
        _hudText.characterSize = Mathf.Max(0.0005f, hudCharacterSize);
        _hudText.color = hudColor;

        var textRenderer = hudObject.GetComponent<MeshRenderer>();
        if (textRenderer != null)
        {
            textRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            textRenderer.receiveShadows = false;
        }
    }

    private void UpdatePhaseHud(int phaseIndex, string phaseName, float phaseDuration, float phaseRemaining, string instruction)
    {
        var safeInstruction = string.IsNullOrWhiteSpace(instruction) ? "" : $"\n{instruction.Trim()}";
        var displayPhase = phaseIndex + 1;
        var phaseCount = _activePhaseCount > 0 ? _activePhaseCount : (phases == null ? 0 : phases.Length);
        var remainingSecond = Mathf.CeilToInt(phaseRemaining);
        var elapsed = Mathf.Max(0f, phaseDuration - phaseRemaining);
        var phaseCue = ResolveLiveCue(phaseName, elapsed, phaseDuration);
        var safePhaseCue = string.IsNullOrWhiteSpace(phaseCue) ? "" : $"\n{phaseCue}";

        if (_lastPhaseHudIndex == phaseIndex && _lastPhaseHudSecond == remainingSecond && _lastPhaseCue == safePhaseCue)
        {
            return;
        }

        _lastPhaseHudIndex = phaseIndex;
        _lastPhaseHudSecond = remainingSecond;
        _lastPhaseCue = safePhaseCue;

        SetHudText(
            $"Phase {displayPhase}/{phaseCount}: {phaseName}\n" +
            $"Remaining: {remainingSecond}s  Elapsed: {Mathf.FloorToInt(elapsed)}s" +
            safeInstruction +
            safePhaseCue
        );
    }

    private void SetHudText(string value)
    {
        if (!showInHeadsetHud)
        {
            return;
        }

        if (_hudText == null)
        {
            CreateHudIfNeeded();
        }

        if (_hudText != null)
        {
            _hudText.text = value;
        }
    }

    private int ResolvePhaseCount()
    {
        var total = phases == null ? 0 : phases.Length;
        if (total <= 0)
        {
            return 0;
        }

        if (runIdleOnly)
        {
            return Mathf.Min(2, total);
        }

        return total;
    }

    private static string ResolveInstruction(string phaseName, string configuredInstruction)
    {
        if (!string.IsNullOrWhiteSpace(configuredInstruction))
        {
            return configuredInstruction.Trim();
        }

        if (string.IsNullOrWhiteSpace(phaseName))
        {
            return "Follow the current phase cue.";
        }

        var key = phaseName.Trim().ToLowerInvariant();

        if (key.Contains("idle_onscreen") || key.Contains("idle-onscreen") || key.Contains("idle onscreen"))
        {
            return "Look at the yellow focus marker. Place both hands on the cyan hand markers and hold still.";
        }

        if (key.Contains("idle_peripheral") || key.Contains("idle-peripheral") || key.Contains("idle peripheral"))
        {
            return "Look at the yellow focus marker. Place both hands on the purple side hand markers and hold still.";
        }

        if (key.Contains("reach"))
        {
            return "Repeat reach-and-return motions to the reach target for the full phase.";
        }

        if (key.Contains("interaction"))
        {
            return "For 30s, complete as many full loops as possible: left checkerboard, left poke, right grab, right snap in/out.";
        }

        return "Follow the current phase cue.";
    }

    private string ResolveLiveCue(string phaseName, float phaseElapsedSec, float phaseDurationSec)
    {
        if (!showLiveTaskPrompts || string.IsNullOrWhiteSpace(phaseName))
        {
            return string.Empty;
        }

        var key = phaseName.Trim().ToLowerInvariant();

        if (key.Contains("idle_onscreen") || key.Contains("idle-onscreen") || key.Contains("idle onscreen"))
        {
            return "Prompt: Eyes on yellow marker | hands steady on cyan markers.";
        }

        if (key.Contains("idle_peripheral") || key.Contains("idle-peripheral") || key.Contains("idle peripheral"))
        {
            return "Prompt: Eyes on yellow marker | hands steady on purple markers.";
        }

        if (key.Contains("reach"))
        {
            var cycleSec = Mathf.Max(0.1f, reachCycleSeconds);
            var cycleIndex = Mathf.FloorToInt(phaseElapsedSec / cycleSec) + 1;
            var totalCycles = Mathf.Max(1, Mathf.RoundToInt(phaseDurationSec / cycleSec));
            var cyclePhase = phaseElapsedSec % cycleSec;
            var subPrompt = cyclePhase < cycleSec * 0.5f ? "Reach to target now" : "Return to neutral now";
            return $"Cue (3s rhythm) | Cycle {Mathf.Min(cycleIndex, totalCycles)}/{totalCycles}: {subPrompt}";
        }

        if (key.Contains("interaction"))
        {
            var elapsedWhole = Mathf.FloorToInt(Mathf.Max(0f, phaseElapsedSec));
            return
                $"Cue (self-paced) | Elapsed {elapsedWhole}s\n" +
                "Loop order: L checkerboard -> L poke -> R grab -> R snap in/out";
        }

        return string.Empty;
    }

    private void LogMarker(string eventName, string phaseName, int phaseIndex, float phaseDurationSec, string instruction)
    {
        var monoMs = (long)(Time.realtimeSinceStartupAsDouble * 1000.0);
        var elapsedMs = _protocolStartRealtime > 0.0
            ? (long)((Time.realtimeSinceStartupAsDouble - _protocolStartRealtime) * 1000.0)
            : 0L;
        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var safeInstruction = Sanitize(instruction);
        var safePhaseName = Sanitize(phaseName);

        LogCompactLine(
            "TRIAL_MARKER" +
            $",event={eventName}" +
            $",protocol={Sanitize(protocolId)}" +
            $",participant={Sanitize(participantId)}" +
            $",condition={Sanitize(conditionLabel)}" +
            $",phase={safePhaseName}" +
            $",phase_index={phaseIndex}" +
            $",phase_duration_ms={(long)(phaseDurationSec * 1000f)}" +
            $",mono_ms={monoMs}" +
            $",elapsed_ms={elapsedMs}" +
            $",utc_ms={utcMs}" +
            $",instruction={safeInstruction}"
        );
    }

    private void TickHandTelemetry(double nowRealtime)
    {
        if (!_telemetryWindowInitialized)
        {
            _telemetryWindowInitialized = true;
            _telemetryWindowStartRealtime = nowRealtime;
            _lastTrainingFeatureExportRealtime = nowRealtime;
        }

        _telemetryFrameCount++;

        var leftStateOk = OVRPlugin.GetHandState(OVRPlugin.Step.Render, OVRPlugin.Hand.HandLeft, ref _telemetryLeftState);
        var rightStateOk = OVRPlugin.GetHandState(OVRPlugin.Step.Render, OVRPlugin.Hand.HandRight, ref _telemetryRightState);

        if (leftStateOk)
        {
            _telemetryLeftGetStateSuccessFrames++;
        }

        if (rightStateOk)
        {
            _telemetryRightGetStateSuccessFrames++;
        }

        var leftTracked = leftStateOk && IsTracked(_telemetryLeftState);
        var rightTracked = rightStateOk && IsTracked(_telemetryRightState);

        if (leftTracked)
        {
            _telemetryLeftTrackedFrames++;
        }

        if (rightTracked)
        {
            _telemetryRightTrackedFrames++;
        }

        if (leftTracked && rightTracked)
        {
            _telemetryBothTrackedFrames++;
        }

        if (leftTracked && leftStateOk)
        {
            var stamp = _telemetryLeftState.SampleTimeStamp;
            if (!double.IsNaN(stamp) && !double.IsInfinity(stamp))
            {
                if (!_telemetryHasLastLeftSampleTimestamp || HasTimestampAdvanced(stamp, _telemetryLastLeftSampleTimestamp))
                {
                    _telemetryLeftSampleUpdates++;
                    _telemetryLastLeftSampleTimestamp = stamp;
                    _telemetryHasLastLeftSampleTimestamp = true;
                }
            }
        }

        if (rightTracked && rightStateOk)
        {
            var stamp = _telemetryRightState.SampleTimeStamp;
            if (!double.IsNaN(stamp) && !double.IsInfinity(stamp))
            {
                if (!_telemetryHasLastRightSampleTimestamp || HasTimestampAdvanced(stamp, _telemetryLastRightSampleTimestamp))
                {
                    _telemetryRightSampleUpdates++;
                    _telemetryLastRightSampleTimestamp = stamp;
                    _telemetryHasLastRightSampleTimestamp = true;
                }
            }
        }

        if (enableIntentSignalLog || enableIntentStateMachine)
        {
            UpdateIntentSignals(nowRealtime, leftStateOk, rightStateOk, leftTracked, rightTracked);
        }

        if (enableTrainingFeatureExport)
        {
            var trainingIntervalSec = Math.Max(0.05, trainingFeatureExportIntervalSeconds);
            if ((nowRealtime - _lastTrainingFeatureExportRealtime) >= trainingIntervalSec)
            {
                EmitTrainingFeatureSample(nowRealtime);
                _lastTrainingFeatureExportRealtime = nowRealtime;
            }
        }

        var intervalSec = Mathf.Max(0.25f, handTelemetryIntervalSeconds);
        if (nowRealtime - _telemetryWindowStartRealtime >= intervalSec)
        {
            FlushHandTelemetryWindow(nowRealtime, force: false);
        }
    }

    private void TickIntentSignalsOnly(double nowRealtime)
    {
        var leftStateOk = OVRPlugin.GetHandState(OVRPlugin.Step.Render, OVRPlugin.Hand.HandLeft, ref _telemetryLeftState);
        var rightStateOk = OVRPlugin.GetHandState(OVRPlugin.Step.Render, OVRPlugin.Hand.HandRight, ref _telemetryRightState);
        var leftTracked = leftStateOk && IsTracked(_telemetryLeftState);
        var rightTracked = rightStateOk && IsTracked(_telemetryRightState);

        UpdateIntentSignals(nowRealtime, leftStateOk, rightStateOk, leftTracked, rightTracked);
    }

    private void SwitchTelemetryContext(string intervalType, string phaseName, int phaseIndex, double nowRealtime)
    {
        if (enableHandTelemetryLog || enableIntentSignalLog)
        {
            FlushHandTelemetryWindow(nowRealtime, force: true);
        }

        _telemetryIntervalType = string.IsNullOrWhiteSpace(intervalType) ? "none" : intervalType.Trim();
        _telemetryPhaseName = string.IsNullOrWhiteSpace(phaseName) ? "none" : phaseName.Trim();
        _telemetryPhaseIndex = phaseIndex;
        _telemetryWindowStartRealtime = nowRealtime;
        _telemetryWindowInitialized = true;
    }

    private void FlushHandTelemetryWindow(double nowRealtime, bool force)
    {
        if (!enableHandTelemetryLog && !enableIntentSignalLog)
        {
            return;
        }

        if (_telemetryFrameCount <= 0)
        {
            _telemetryWindowStartRealtime = nowRealtime;
            return;
        }

        var elapsedSec = Math.Max(0.001, nowRealtime - _telemetryWindowStartRealtime);
        if (!force && elapsedSec < 0.25)
        {
            return;
        }

        var elapsedMs = (long)Math.Round(elapsedSec * 1000.0);
        var leftHz = _telemetryLeftSampleUpdates / elapsedSec;
        var rightHz = _telemetryRightSampleUpdates / elapsedSec;
        var leftTrackedRatio = (float)_telemetryLeftTrackedFrames / _telemetryFrameCount;
        var rightTrackedRatio = (float)_telemetryRightTrackedFrames / _telemetryFrameCount;
        var bothTrackedRatio = (float)_telemetryBothTrackedFrames / _telemetryFrameCount;
        var leftGetStateSuccessRatio = (float)_telemetryLeftGetStateSuccessFrames / _telemetryFrameCount;
        var rightGetStateSuccessRatio = (float)_telemetryRightGetStateSuccessFrames / _telemetryFrameCount;
        var leftSpeedMean = SafeMean(_telemetryLeftSpeedMpsSum, _telemetryLeftSpeedMpsSamples);
        var rightSpeedMean = SafeMean(_telemetryRightSpeedMpsSum, _telemetryRightSpeedMpsSamples);
        var leftNearestDistanceMean = SafeMean(_telemetryLeftNearestDistanceSum, _telemetryLeftNearestDistanceSamples);
        var rightNearestDistanceMean = SafeMean(_telemetryRightNearestDistanceSum, _telemetryRightNearestDistanceSamples);
        var leftApproachRateMean = SafeMean(_telemetryLeftApproachRateSum, _telemetryLeftApproachRateSamples);
        var rightApproachRateMean = SafeMean(_telemetryRightApproachRateSum, _telemetryRightApproachRateSamples);
        var leftHandGazeAlignmentMean = SafeMean(_telemetryLeftHandGazeAlignmentSum, _telemetryLeftHandGazeAlignmentSamples);
        var rightHandGazeAlignmentMean = SafeMean(_telemetryRightHandGazeAlignmentSum, _telemetryRightHandGazeAlignmentSamples);
        var leftTargetGazeAlignmentMean = SafeMean(_telemetryLeftTargetGazeAlignmentSum, _telemetryLeftTargetGazeAlignmentSamples);
        var rightTargetGazeAlignmentMean = SafeMean(_telemetryRightTargetGazeAlignmentSum, _telemetryRightTargetGazeAlignmentSamples);
        var leftInteractionEvidenceMean = SafeMean(_telemetryLeftInteractionEvidenceSum, _telemetryLeftInteractionEvidenceSamples);
        var rightInteractionEvidenceMean = SafeMean(_telemetryRightInteractionEvidenceSum, _telemetryRightInteractionEvidenceSamples);
        var leftTargetStabilitySecondsMean = SafeMean(_telemetryLeftTargetStabilitySecondsSum, _telemetryLeftTargetStabilitySecondsSamples);
        var rightTargetStabilitySecondsMean = SafeMean(_telemetryRightTargetStabilitySecondsSum, _telemetryRightTargetStabilitySecondsSamples);
        var leftIntentProxyMean = SafeMean(_telemetryLeftIntentProxySum, _telemetryLeftIntentProxySamples);
        var rightIntentProxyMean = SafeMean(_telemetryRightIntentProxySum, _telemetryRightIntentProxySamples);
        var maxIntentProxyMean = Math.Max(leftIntentProxyMean, rightIntentProxyMean);
        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var monoMs = (long)(Time.realtimeSinceStartupAsDouble * 1000.0);
        var trialElapsedMs = _protocolStartRealtime > 0.0
            ? (long)((Time.realtimeSinceStartupAsDouble - _protocolStartRealtime) * 1000.0)
            : 0L;

        // Keep critical parser fields compact to avoid Android logcat tail truncation.
        LogCompactLine(
            "TRIAL_HAND_METRIC" +
            ",event=sample" +
            $",protocol={Sanitize(protocolId)}" +
            $",participant={Sanitize(participantId)}" +
            $",condition={Sanitize(conditionLabel)}" +
            $",governor_state={CurrentGovernorState}" +
            $",interval={Sanitize(_telemetryIntervalType)}" +
            $",phase={Sanitize(_telemetryPhaseName)}" +
            $",phase_index={_telemetryPhaseIndex}" +
            $",utc_ms={utcMs}" +
            $",mono_ms={monoMs}" +
            $",elapsed_ms={trialElapsedMs}" +
            $",instant_max_speed_mps={_currentMaxSpeedMps:F4}" +
            $",instant_max_intent_proxy={_currentMaxIntentProxy:F4}" +
            $",left_intent_proxy={leftIntentProxyMean:F4}" +
            $",right_intent_proxy={rightIntentProxyMean:F4}" +
            $",max_intent_proxy={maxIntentProxyMean:F4}" +
            $",window_ms={elapsedMs}" +
            $",frame_count={_telemetryFrameCount}" +
            $",left_getstate_success_frames={_telemetryLeftGetStateSuccessFrames}" +
            $",right_getstate_success_frames={_telemetryRightGetStateSuccessFrames}" +
            $",left_tracked_frames={_telemetryLeftTrackedFrames}" +
            $",right_tracked_frames={_telemetryRightTrackedFrames}" +
            $",both_tracked_frames={_telemetryBothTrackedFrames}" +
            $",left_sample_updates={_telemetryLeftSampleUpdates}" +
            $",right_sample_updates={_telemetryRightSampleUpdates}" +
            $",left_sample_hz={leftHz:F3}" +
            $",right_sample_hz={rightHz:F3}" +
            $",left_tracked_ratio={leftTrackedRatio:F4}" +
            $",right_tracked_ratio={rightTrackedRatio:F4}" +
            $",both_tracked_ratio={bothTrackedRatio:F4}" +
            $",left_getstate_success_ratio={leftGetStateSuccessRatio:F4}" +
            $",right_getstate_success_ratio={rightGetStateSuccessRatio:F4}"
        );

        // Extended predictor features are emitted separately to keep the core hand metric line below logcat truncation limits.
        LogCompactLine(
            "TRIAL_HAND_FEATURE" +
            ",event=sample" +
            $",protocol={Sanitize(protocolId)}" +
            $",participant={Sanitize(participantId)}" +
            $",condition={Sanitize(conditionLabel)}" +
            $",governor_state={CurrentGovernorState}" +
            $",interval={Sanitize(_telemetryIntervalType)}" +
            $",phase={Sanitize(_telemetryPhaseName)}" +
            $",phase_index={_telemetryPhaseIndex}" +
            $",utc_ms={utcMs}" +
            $",mono_ms={monoMs}" +
            $",elapsed_ms={trialElapsedMs}" +
            $",left_speed_mps={leftSpeedMean:F4}" +
            $",right_speed_mps={rightSpeedMean:F4}" +
            $",left_nearest_target_distance_m={leftNearestDistanceMean:F4}" +
            $",right_nearest_target_distance_m={rightNearestDistanceMean:F4}" +
            $",left_approach_rate_mps={leftApproachRateMean:F4}" +
            $",right_approach_rate_mps={rightApproachRateMean:F4}" +
            $",left_hand_gaze_alignment={leftHandGazeAlignmentMean:F4}" +
            $",right_hand_gaze_alignment={rightHandGazeAlignmentMean:F4}" +
            $",left_target_gaze_alignment={leftTargetGazeAlignmentMean:F4}" +
            $",right_target_gaze_alignment={rightTargetGazeAlignmentMean:F4}" +
            $",left_interaction_evidence={leftInteractionEvidenceMean:F4}" +
            $",right_interaction_evidence={rightInteractionEvidenceMean:F4}" +
            $",left_target_stability_seconds={leftTargetStabilitySecondsMean:F4}" +
            $",right_target_stability_seconds={rightTargetStabilitySecondsMean:F4}"
        );

        _telemetryWindowStartRealtime = nowRealtime;
        _telemetryFrameCount = 0;
        _telemetryLeftGetStateSuccessFrames = 0;
        _telemetryRightGetStateSuccessFrames = 0;
        _telemetryLeftTrackedFrames = 0;
        _telemetryRightTrackedFrames = 0;
        _telemetryBothTrackedFrames = 0;
        _telemetryLeftSampleUpdates = 0;
        _telemetryRightSampleUpdates = 0;
        _telemetryLeftSpeedMpsSum = 0.0;
        _telemetryLeftSpeedMpsSamples = 0;
        _telemetryRightSpeedMpsSum = 0.0;
        _telemetryRightSpeedMpsSamples = 0;
        _telemetryLeftNearestDistanceSum = 0.0;
        _telemetryLeftNearestDistanceSamples = 0;
        _telemetryRightNearestDistanceSum = 0.0;
        _telemetryRightNearestDistanceSamples = 0;
        _telemetryLeftApproachRateSum = 0.0;
        _telemetryLeftApproachRateSamples = 0;
        _telemetryRightApproachRateSum = 0.0;
        _telemetryRightApproachRateSamples = 0;
        _telemetryLeftHandGazeAlignmentSum = 0.0;
        _telemetryLeftHandGazeAlignmentSamples = 0;
        _telemetryRightHandGazeAlignmentSum = 0.0;
        _telemetryRightHandGazeAlignmentSamples = 0;
        _telemetryLeftTargetGazeAlignmentSum = 0.0;
        _telemetryLeftTargetGazeAlignmentSamples = 0;
        _telemetryRightTargetGazeAlignmentSum = 0.0;
        _telemetryRightTargetGazeAlignmentSamples = 0;
        _telemetryLeftInteractionEvidenceSum = 0.0;
        _telemetryLeftInteractionEvidenceSamples = 0;
        _telemetryRightInteractionEvidenceSum = 0.0;
        _telemetryRightInteractionEvidenceSamples = 0;
        _telemetryLeftTargetStabilitySecondsSum = 0.0;
        _telemetryLeftTargetStabilitySecondsSamples = 0;
        _telemetryRightTargetStabilitySecondsSum = 0.0;
        _telemetryRightTargetStabilitySecondsSamples = 0;
        _telemetryLeftIntentProxySum = 0.0;
        _telemetryLeftIntentProxySamples = 0;
        _telemetryRightIntentProxySum = 0.0;
        _telemetryRightIntentProxySamples = 0;
    }

    private void EmitTrainingFeatureSample(double nowRealtime)
    {
        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var monoMs = (long)(Time.realtimeSinceStartupAsDouble * 1000.0);
        var trialElapsedMs = _protocolStartRealtime > 0.0
            ? (long)((Time.realtimeSinceStartupAsDouble - _protocolStartRealtime) * 1000.0)
            : 0L;

        LogCompactLine(
            "TRIAL_HAND_TRAIN" +
            ",event=sample" +
            $",protocol={Sanitize(protocolId)}" +
            $",participant={Sanitize(participantId)}" +
            $",condition={Sanitize(conditionLabel)}" +
            $",governor_state={CurrentGovernorState}" +
            $",interval={Sanitize(_telemetryIntervalType)}" +
            $",phase={Sanitize(_telemetryPhaseName)}" +
            $",phase_index={_telemetryPhaseIndex}" +
            $",utc_ms={utcMs}" +
            $",mono_ms={monoMs}" +
            $",elapsed_ms={trialElapsedMs}" +
            $",left_tracked={(_currentLeftTracked ? 1 : 0)}" +
            $",right_tracked={(_currentRightTracked ? 1 : 0)}" +
            $",left_has_target={(_currentLeftHasTarget ? 1 : 0)}" +
            $",right_has_target={(_currentRightHasTarget ? 1 : 0)}" +
            $",left_speed_mps={_currentLeftSpeedMps:F4}" +
            $",right_speed_mps={_currentRightSpeedMps:F4}" +
            $",max_speed_mps={_currentMaxSpeedMps:F4}" +
            $",left_nearest_target_distance_m={_currentLeftNearestTargetDistanceM:F4}" +
            $",right_nearest_target_distance_m={_currentRightNearestTargetDistanceM:F4}" +
            $",left_approach_rate_mps={_currentLeftApproachRateMps:F4}" +
            $",right_approach_rate_mps={_currentRightApproachRateMps:F4}" +
            $",left_hand_gaze_alignment={_currentLeftHandGazeAlignment:F4}" +
            $",right_hand_gaze_alignment={_currentRightHandGazeAlignment:F4}" +
            $",left_target_gaze_alignment={_currentLeftTargetGazeAlignment:F4}" +
            $",right_target_gaze_alignment={_currentRightTargetGazeAlignment:F4}" +
            $",left_interaction_evidence={_currentLeftInteractionEvidence:F4}" +
            $",right_interaction_evidence={_currentRightInteractionEvidence:F4}" +
            $",left_target_stability_seconds={_currentLeftTargetStabilitySeconds:F4}" +
            $",right_target_stability_seconds={_currentRightTargetStabilitySeconds:F4}" +
            $",left_intent_proxy={_currentLeftIntentProxy:F4}" +
            $",right_intent_proxy={_currentRightIntentProxy:F4}" +
            $",max_intent_proxy={_currentMaxIntentProxy:F4}" +
            $",head_linear_speed_mps={_currentHeadLinearSpeedMps:F4}" +
            $",head_angular_speed_dps={_currentHeadAngularSpeedDegPerSec:F4}"
        );
    }

    private void ResetHandTelemetryState()
    {
        _telemetryIntervalType = "none";
        _telemetryPhaseName = "none";
        _telemetryPhaseIndex = -1;
        _telemetryWindowInitialized = false;
        _telemetryWindowStartRealtime = 0.0;
        _telemetryFrameCount = 0;
        _telemetryLeftGetStateSuccessFrames = 0;
        _telemetryRightGetStateSuccessFrames = 0;
        _telemetryLeftTrackedFrames = 0;
        _telemetryRightTrackedFrames = 0;
        _telemetryBothTrackedFrames = 0;
        _telemetryLeftSampleUpdates = 0;
        _telemetryRightSampleUpdates = 0;
        _telemetryHasLastLeftSampleTimestamp = false;
        _telemetryHasLastRightSampleTimestamp = false;
        _telemetryLastLeftSampleTimestamp = 0.0;
        _telemetryLastRightSampleTimestamp = 0.0;
        _telemetryHasLastLeftRootPose = false;
        _telemetryHasLastRightRootPose = false;
        _telemetryHasLastHeadPose = false;
        _telemetryLastLeftRootPoseWorld = Vector3.zero;
        _telemetryLastRightRootPoseWorld = Vector3.zero;
        _telemetryLastHeadPositionWorld = Vector3.zero;
        _telemetryLastHeadRotationWorld = Quaternion.identity;
        _telemetryLastLeftRootPoseSampleTimestamp = 0.0;
        _telemetryLastRightRootPoseSampleTimestamp = 0.0;
        _telemetryLastLeftRootPoseRealtime = 0.0;
        _telemetryLastRightRootPoseRealtime = 0.0;
        _telemetryLastHeadPoseRealtime = 0.0;
        _telemetryHasLastLeftTargetDistance = false;
        _telemetryHasLastRightTargetDistance = false;
        _telemetryLastLeftTargetDistance = 0.0f;
        _telemetryLastRightTargetDistance = 0.0f;
        _telemetryLastLeftTargetDistanceRealtime = 0.0;
        _telemetryLastRightTargetDistanceRealtime = 0.0;
        _telemetryLastLeftTargetColliderId = 0;
        _telemetryLastRightTargetColliderId = 0;
        _telemetryLeftStableTargetSinceRealtime = 0.0;
        _telemetryRightStableTargetSinceRealtime = 0.0;
        _telemetryLeftSpeedMpsSum = 0.0;
        _telemetryLeftSpeedMpsSamples = 0;
        _telemetryRightSpeedMpsSum = 0.0;
        _telemetryRightSpeedMpsSamples = 0;
        _telemetryLeftNearestDistanceSum = 0.0;
        _telemetryLeftNearestDistanceSamples = 0;
        _telemetryRightNearestDistanceSum = 0.0;
        _telemetryRightNearestDistanceSamples = 0;
        _telemetryLeftApproachRateSum = 0.0;
        _telemetryLeftApproachRateSamples = 0;
        _telemetryRightApproachRateSum = 0.0;
        _telemetryRightApproachRateSamples = 0;
        _telemetryLeftHandGazeAlignmentSum = 0.0;
        _telemetryLeftHandGazeAlignmentSamples = 0;
        _telemetryRightHandGazeAlignmentSum = 0.0;
        _telemetryRightHandGazeAlignmentSamples = 0;
        _telemetryLeftTargetGazeAlignmentSum = 0.0;
        _telemetryLeftTargetGazeAlignmentSamples = 0;
        _telemetryRightTargetGazeAlignmentSum = 0.0;
        _telemetryRightTargetGazeAlignmentSamples = 0;
        _telemetryLeftInteractionEvidenceSum = 0.0;
        _telemetryLeftInteractionEvidenceSamples = 0;
        _telemetryRightInteractionEvidenceSum = 0.0;
        _telemetryRightInteractionEvidenceSamples = 0;
        _telemetryLeftTargetStabilitySecondsSum = 0.0;
        _telemetryLeftTargetStabilitySecondsSamples = 0;
        _telemetryRightTargetStabilitySecondsSum = 0.0;
        _telemetryRightTargetStabilitySecondsSamples = 0;
        _telemetryLeftIntentProxySum = 0.0;
        _telemetryLeftIntentProxySamples = 0;
        _telemetryRightIntentProxySum = 0.0;
        _telemetryRightIntentProxySamples = 0;
        _lastTrainingFeatureExportRealtime = 0.0;
        _currentLeftTracked = false;
        _currentRightTracked = false;
        _currentLeftHasTarget = false;
        _currentRightHasTarget = false;
        _currentLeftSpeedMps = 0.0f;
        _currentRightSpeedMps = 0.0f;
        _currentLeftNearestTargetDistanceM = 0.0f;
        _currentRightNearestTargetDistanceM = 0.0f;
        _currentLeftApproachRateMps = 0.0f;
        _currentRightApproachRateMps = 0.0f;
        _currentLeftHandGazeAlignment = 0.0f;
        _currentRightHandGazeAlignment = 0.0f;
        _currentLeftTargetGazeAlignment = 0.0f;
        _currentRightTargetGazeAlignment = 0.0f;
        _currentLeftInteractionEvidence = 0.0f;
        _currentRightInteractionEvidence = 0.0f;
        _currentLeftTargetStabilitySeconds = 0.0f;
        _currentRightTargetStabilitySeconds = 0.0f;
        _currentLeftIntentProxy = 0.0f;
        _currentRightIntentProxy = 0.0f;
        _currentMaxSpeedMps = 0.0f;
        _currentMaxIntentProxy = 0.0f;
        _currentHeadLinearSpeedMps = 0.0f;
        _currentHeadAngularSpeedDegPerSec = 0.0f;
        _currentIntentState = IntentRuntimeState.Idle;
        _externalGovernorState = IntentRuntimeState.Idle;
        _hasExternalGovernorState = false;
        _externalGovernorSource = "none";
        _externalGovernorConfidence = 0.0;
        _externalGovernorUpdatedMonoMs = 0L;
        _externalGovernorReason = "none";
        _intentStateInitialized = false;
        _intentStateLastSwitchRealtime = 0.0;
        _intentStateLastHeartbeatRealtime = 0.0;
        _lastTargetRegistryRefreshRealtime = 0.0;
        _intentTargetColliders.Clear();
    }

    private void UpdateIntentSignals(double nowRealtime, bool leftStateOk, bool rightStateOk, bool leftTracked, bool rightTracked)
    {
        RefreshIntentTargetRegistryIfNeeded(nowRealtime);
        _currentLeftTracked = leftTracked && leftStateOk;
        _currentRightTracked = rightTracked && rightStateOk;

        var camera = _mainCamera != null ? _mainCamera : Camera.main;
        if (camera != null && _mainCamera == null)
        {
            _mainCamera = camera;
        }

        UpdateHeadMotionSignals(nowRealtime, camera);

        if (!leftTracked || !leftStateOk)
        {
            _currentLeftHasTarget = false;
            _currentLeftSpeedMps = 0.0f;
            _currentLeftNearestTargetDistanceM = 0.0f;
            _currentLeftApproachRateMps = 0.0f;
            _currentLeftHandGazeAlignment = 0.0f;
            _currentLeftTargetGazeAlignment = 0.0f;
            _currentLeftInteractionEvidence = 0.0f;
            _currentLeftTargetStabilitySeconds = 0.0f;
            _currentLeftIntentProxy = 0.0f;
        }

        if (!rightTracked || !rightStateOk)
        {
            _currentRightHasTarget = false;
            _currentRightSpeedMps = 0.0f;
            _currentRightNearestTargetDistanceM = 0.0f;
            _currentRightApproachRateMps = 0.0f;
            _currentRightHandGazeAlignment = 0.0f;
            _currentRightTargetGazeAlignment = 0.0f;
            _currentRightInteractionEvidence = 0.0f;
            _currentRightTargetStabilitySeconds = 0.0f;
            _currentRightIntentProxy = 0.0f;
        }

        if (leftTracked && leftStateOk)
        {
            UpdateHandIntentSignals(
                isLeft: true,
                nowRealtime: nowRealtime,
                handState: _telemetryLeftState,
                camera: camera);
        }

        if (rightTracked && rightStateOk)
        {
            UpdateHandIntentSignals(
                isLeft: false,
                nowRealtime: nowRealtime,
                handState: _telemetryRightState,
                camera: camera);
        }

        _currentMaxSpeedMps = Mathf.Max(_currentLeftSpeedMps, _currentRightSpeedMps);
        _currentMaxIntentProxy = Mathf.Max(_currentLeftIntentProxy, _currentRightIntentProxy);
        EvaluateIntentStateMachine(nowRealtime);
    }

    private void UpdateHeadMotionSignals(double nowRealtime, Camera camera)
    {
        if (camera == null)
        {
            _currentHeadLinearSpeedMps = 0.0f;
            _currentHeadAngularSpeedDegPerSec = 0.0f;
            return;
        }

        var currentPosition = camera.transform.position;
        var currentRotation = camera.transform.rotation;

        if (_telemetryHasLastHeadPose)
        {
            var deltaSec = nowRealtime - _telemetryLastHeadPoseRealtime;
            if (deltaSec > 1e-4)
            {
                _currentHeadLinearSpeedMps = (float)(Vector3.Distance(currentPosition, _telemetryLastHeadPositionWorld) / deltaSec);
                _currentHeadAngularSpeedDegPerSec = (float)(Quaternion.Angle(_telemetryLastHeadRotationWorld, currentRotation) / deltaSec);
            }
            else
            {
                _currentHeadLinearSpeedMps = 0.0f;
                _currentHeadAngularSpeedDegPerSec = 0.0f;
            }
        }
        else
        {
            _currentHeadLinearSpeedMps = 0.0f;
            _currentHeadAngularSpeedDegPerSec = 0.0f;
        }

        _telemetryHasLastHeadPose = true;
        _telemetryLastHeadPositionWorld = currentPosition;
        _telemetryLastHeadRotationWorld = currentRotation;
        _telemetryLastHeadPoseRealtime = nowRealtime;
    }

    private void UpdateHandIntentSignals(bool isLeft, double nowRealtime, OVRPlugin.HandState handState, Camera camera)
    {
        var sampleTimestamp = handState.SampleTimeStamp;
        var handPositionWorld = ConvertTrackingPoseToWorld(handState.RootPose.Position, camera);
        var speedMps = 0.0f;
        if (isLeft)
        {
            if (_telemetryHasLastLeftRootPose)
            {
                var deltaDistance = Vector3.Distance(handPositionWorld, _telemetryLastLeftRootPoseWorld);
                var deltaSec = ComputeDeltaSeconds(sampleTimestamp, _telemetryLastLeftRootPoseSampleTimestamp, nowRealtime, _telemetryLastLeftRootPoseRealtime);
                if (deltaSec > 1e-4)
                {
                    speedMps = (float)(deltaDistance / deltaSec);
                }
            }

            _telemetryHasLastLeftRootPose = true;
            _telemetryLastLeftRootPoseWorld = handPositionWorld;
            _telemetryLastLeftRootPoseSampleTimestamp = sampleTimestamp;
            _telemetryLastLeftRootPoseRealtime = nowRealtime;
        }
        else
        {
            if (_telemetryHasLastRightRootPose)
            {
                var deltaDistance = Vector3.Distance(handPositionWorld, _telemetryLastRightRootPoseWorld);
                var deltaSec = ComputeDeltaSeconds(sampleTimestamp, _telemetryLastRightRootPoseSampleTimestamp, nowRealtime, _telemetryLastRightRootPoseRealtime);
                if (deltaSec > 1e-4)
                {
                    speedMps = (float)(deltaDistance / deltaSec);
                }
            }

            _telemetryHasLastRightRootPose = true;
            _telemetryLastRightRootPoseWorld = handPositionWorld;
            _telemetryLastRightRootPoseSampleTimestamp = sampleTimestamp;
            _telemetryLastRightRootPoseRealtime = nowRealtime;
        }

        var targetFeatures = ComputeNearestTargetFeatures(handPositionWorld, camera);
        var nearestDistance = targetFeatures.DistanceMeters;
        var hasTarget = targetFeatures.Collider != null;
        var targetGazeAlignment = targetFeatures.HeadAlignment;

        var approachRateMps = 0.0f;
        if (isLeft)
        {
            if (_telemetryHasLastLeftTargetDistance)
            {
                var deltaSec = nowRealtime - _telemetryLastLeftTargetDistanceRealtime;
                if (deltaSec > 1e-4)
                {
                    approachRateMps = (float)((_telemetryLastLeftTargetDistance - nearestDistance) / deltaSec);
                }
            }

            _telemetryHasLastLeftTargetDistance = true;
            _telemetryLastLeftTargetDistance = nearestDistance;
            _telemetryLastLeftTargetDistanceRealtime = nowRealtime;
        }
        else
        {
            if (_telemetryHasLastRightTargetDistance)
            {
                var deltaSec = nowRealtime - _telemetryLastRightTargetDistanceRealtime;
                if (deltaSec > 1e-4)
                {
                    approachRateMps = (float)((_telemetryLastRightTargetDistance - nearestDistance) / deltaSec);
                }
            }

            _telemetryHasLastRightTargetDistance = true;
            _telemetryLastRightTargetDistance = nearestDistance;
            _telemetryLastRightTargetDistanceRealtime = nowRealtime;
        }

        var interactionEvidence = ComputeInteractionEvidence(handState);
        var targetColliderId = targetFeatures.Collider != null ? targetFeatures.Collider.GetInstanceID() : 0;
        var targetStabilitySeconds = isLeft
            ? UpdateTargetStabilitySeconds(targetColliderId, nowRealtime, ref _telemetryLastLeftTargetColliderId, ref _telemetryLeftStableTargetSinceRealtime)
            : UpdateTargetStabilitySeconds(targetColliderId, nowRealtime, ref _telemetryLastRightTargetColliderId, ref _telemetryRightStableTargetSinceRealtime);
        var handGazeAlignment = 0.0f;
        if (camera != null)
        {
            var cameraToHand = (handPositionWorld - camera.transform.position);
            if (cameraToHand.sqrMagnitude > 1e-6f)
            {
                handGazeAlignment = Vector3.Dot(camera.transform.forward, cameraToHand.normalized);
            }
        }

        var normalizedSpeed = Mathf.Clamp01(speedMps / Mathf.Max(0.05f, intentSpeedNormalizeMps));
        var normalizedNearness = Mathf.Clamp01(1.0f - (nearestDistance / Mathf.Max(0.2f, targetQueryMaxDistanceMeters)));
        var motionGate = Mathf.Clamp01(Mathf.Max(speedMps, Mathf.Max(0.0f, approachRateMps)) / Mathf.Max(0.01f, distanceFeatureGateSpeedMps));
        normalizedNearness *= Mathf.Lerp(idleNearnessAttenuation, 1.0f, motionGate);
        var normalizedApproach = Mathf.Clamp01(approachRateMps / Mathf.Max(0.05f, intentApproachNormalizeMps));
        var normalizedGaze = Mathf.Clamp01((handGazeAlignment + 1.0f) * 0.5f);
        var normalizedInteraction = Mathf.Clamp01(interactionEvidence);
        var normalizedStability = Mathf.Clamp01(targetStabilitySeconds / Mathf.Max(0.05f, targetStabilityNormalizeSeconds));
        var weightSum = Mathf.Max(
            0.001f,
            intentWeightSpeed +
            intentWeightDistance +
            intentWeightApproach +
            intentWeightGaze +
            intentWeightInteraction +
            intentWeightStability);
        var intentProxy = (
            normalizedSpeed * intentWeightSpeed +
            normalizedNearness * intentWeightDistance +
            normalizedApproach * intentWeightApproach +
            normalizedGaze * intentWeightGaze +
            normalizedInteraction * intentWeightInteraction +
            normalizedStability * intentWeightStability
        ) / weightSum;

        if (isLeft)
        {
            _currentLeftHasTarget = hasTarget;
            _currentLeftSpeedMps = speedMps;
            _currentLeftNearestTargetDistanceM = nearestDistance;
            _currentLeftApproachRateMps = approachRateMps;
            _currentLeftHandGazeAlignment = handGazeAlignment;
            _currentLeftTargetGazeAlignment = targetGazeAlignment;
            _currentLeftInteractionEvidence = interactionEvidence;
            _currentLeftTargetStabilitySeconds = targetStabilitySeconds;
            _currentLeftIntentProxy = intentProxy;
            _telemetryLeftSpeedMpsSum += speedMps;
            _telemetryLeftSpeedMpsSamples++;
            _telemetryLeftNearestDistanceSum += nearestDistance;
            _telemetryLeftNearestDistanceSamples++;
            _telemetryLeftApproachRateSum += approachRateMps;
            _telemetryLeftApproachRateSamples++;
            _telemetryLeftHandGazeAlignmentSum += handGazeAlignment;
            _telemetryLeftHandGazeAlignmentSamples++;
            _telemetryLeftTargetGazeAlignmentSum += targetGazeAlignment;
            _telemetryLeftTargetGazeAlignmentSamples++;
            _telemetryLeftInteractionEvidenceSum += interactionEvidence;
            _telemetryLeftInteractionEvidenceSamples++;
            _telemetryLeftTargetStabilitySecondsSum += targetStabilitySeconds;
            _telemetryLeftTargetStabilitySecondsSamples++;
            _telemetryLeftIntentProxySum += intentProxy;
            _telemetryLeftIntentProxySamples++;
        }
        else
        {
            _currentRightHasTarget = hasTarget;
            _currentRightSpeedMps = speedMps;
            _currentRightNearestTargetDistanceM = nearestDistance;
            _currentRightApproachRateMps = approachRateMps;
            _currentRightHandGazeAlignment = handGazeAlignment;
            _currentRightTargetGazeAlignment = targetGazeAlignment;
            _currentRightInteractionEvidence = interactionEvidence;
            _currentRightTargetStabilitySeconds = targetStabilitySeconds;
            _currentRightIntentProxy = intentProxy;
            _telemetryRightSpeedMpsSum += speedMps;
            _telemetryRightSpeedMpsSamples++;
            _telemetryRightNearestDistanceSum += nearestDistance;
            _telemetryRightNearestDistanceSamples++;
            _telemetryRightApproachRateSum += approachRateMps;
            _telemetryRightApproachRateSamples++;
            _telemetryRightHandGazeAlignmentSum += handGazeAlignment;
            _telemetryRightHandGazeAlignmentSamples++;
            _telemetryRightTargetGazeAlignmentSum += targetGazeAlignment;
            _telemetryRightTargetGazeAlignmentSamples++;
            _telemetryRightInteractionEvidenceSum += interactionEvidence;
            _telemetryRightInteractionEvidenceSamples++;
            _telemetryRightTargetStabilitySecondsSum += targetStabilitySeconds;
            _telemetryRightTargetStabilitySecondsSamples++;
            _telemetryRightIntentProxySum += intentProxy;
            _telemetryRightIntentProxySamples++;
        }
    }

    private void InitializeIntentState(double nowRealtime)
    {
        _currentIntentState = IntentRuntimeState.Idle;
        _intentStateInitialized = true;
        _intentStateLastSwitchRealtime = nowRealtime;
        _intentStateLastHeartbeatRealtime = nowRealtime;
        LogGovernorModeEvent("init", _currentIntentState, _currentIntentState, "protocol_start", nowRealtime);
    }

    private void EvaluateIntentStateMachine(double nowRealtime)
    {
        if (!enableIntentStateMachine)
        {
            return;
        }

        if (!_intentStateInitialized)
        {
            InitializeIntentState(nowRealtime);
        }

        var idleToApproachSpeedMps = perceptualSafetyConfig != null
            ? Mathf.Max(0f, perceptualSafetyConfig.lowToMidEntryMps)
            : Mathf.Max(0f, fallbackIdleToApproachSpeedMps);
        var approachToIdleSpeedMps = perceptualSafetyConfig != null
            ? Mathf.Max(0f, perceptualSafetyConfig.midToLowExitMps)
            : Mathf.Max(0f, fallbackApproachToIdleSpeedMps);
        var approachToActiveSpeedMps = perceptualSafetyConfig != null
            ? Mathf.Max(0f, perceptualSafetyConfig.midToHighEntryMps)
            : Mathf.Max(0f, fallbackApproachToActiveSpeedMps);
        var activeToApproachSpeedMps = perceptualSafetyConfig != null
            ? Mathf.Max(0f, perceptualSafetyConfig.highToMidExitMps)
            : Mathf.Max(0f, fallbackActiveToApproachSpeedMps);
        var debounceMs = perceptualSafetyConfig != null
            ? Mathf.Max(0f, perceptualSafetyConfig.debounceMs)
            : Mathf.Max(0f, fallbackDebounceMs);
        var minDwellMs = perceptualSafetyConfig != null
            ? Mathf.Max(0f, perceptualSafetyConfig.minDwellMs)
            : Mathf.Max(0f, fallbackMinDwellMs);
        var perceptualDownshiftGateEnabled = perceptualSafetyConfig != null
            ? perceptualSafetyConfig.gateDownshiftByPerceptualSpeed
            : false;
        var perceptualDownshiftGateSpeedMps = perceptualSafetyConfig != null
            ? Mathf.Max(0f, perceptualSafetyConfig.jitterConcealSpeedMps)
            : 0.0f;

        var nextState = _currentIntentState;
        var reason = "hold";
        var upshiftToApproach = _currentMaxIntentProxy >= idleToApproachIntentEntry || _currentMaxSpeedMps >= idleToApproachSpeedMps;
        var upshiftToActive = _currentMaxIntentProxy >= approachToActiveIntentEntry || _currentMaxSpeedMps >= approachToActiveSpeedMps;
        var downshiftToIdle = _currentMaxIntentProxy <= approachToIdleIntentExit && _currentMaxSpeedMps <= approachToIdleSpeedMps;
        var downshiftToApproach = _currentMaxIntentProxy <= activeToApproachIntentExit && _currentMaxSpeedMps <= activeToApproachSpeedMps;

        switch (_currentIntentState)
        {
            case IntentRuntimeState.Idle:
                if (upshiftToApproach)
                {
                    nextState = IntentRuntimeState.Approach;
                    reason = "idle_to_approach_threshold";
                }
                break;

            case IntentRuntimeState.Approach:
                if (upshiftToActive)
                {
                    nextState = IntentRuntimeState.Active;
                    reason = "approach_to_active_threshold";
                }
                else if (downshiftToIdle)
                {
                    nextState = IntentRuntimeState.Idle;
                    reason = "approach_to_idle_threshold";
                }
                break;

            case IntentRuntimeState.Active:
                if (downshiftToApproach)
                {
                    nextState = IntentRuntimeState.Approach;
                    reason = "active_to_approach_threshold";
                }
                break;
        }

        var isDownshift = nextState < _currentIntentState;
        if (isDownshift && perceptualDownshiftGateEnabled && _currentMaxSpeedMps > perceptualDownshiftGateSpeedMps)
        {
            nextState = _currentIntentState;
            reason = "downshift_blocked_perceptual_speed";
        }

        var elapsedSinceSwitchMs = (nowRealtime - _intentStateLastSwitchRealtime) * 1000.0;
        var canSwitch = elapsedSinceSwitchMs >= debounceMs && elapsedSinceSwitchMs >= minDwellMs;

        if (nextState != _currentIntentState)
        {
            if (canSwitch)
            {
                var previousState = _currentIntentState;
                _currentIntentState = nextState;
                _intentStateLastSwitchRealtime = nowRealtime;
                LogGovernorModeEvent("transition", previousState, nextState, reason, nowRealtime);
            }
            else
            {
                reason = "transition_blocked_by_dwell_debounce";
            }
        }

        if (emitGovernorHeartbeats)
        {
            if ((nowRealtime - _intentStateLastHeartbeatRealtime) >= Mathf.Max(0.2f, governorHeartbeatIntervalSeconds))
            {
                _intentStateLastHeartbeatRealtime = nowRealtime;
                LogGovernorModeEvent("heartbeat", _currentIntentState, _currentIntentState, reason, nowRealtime);
            }
        }
    }

    private void LogGovernorModeEvent(string eventName, IntentRuntimeState fromState, IntentRuntimeState toState, string reason, double nowRealtime)
    {
        var monoMs = (long)(nowRealtime * 1000.0);
        var elapsedMs = _protocolStartRealtime > 0.0
            ? (long)((nowRealtime - _protocolStartRealtime) * 1000.0)
            : 0L;
        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        LogCompactLine(
            "GOV_MODE_CHANGE" +
            $",event={Sanitize(eventName)}" +
            $",protocol={Sanitize(protocolId)}" +
            $",participant={Sanitize(participantId)}" +
            $",condition={Sanitize(conditionLabel)}" +
            $",from={fromState}" +
            $",to={toState}" +
            $",reason={Sanitize(reason)}" +
            $",phase={Sanitize(_telemetryPhaseName)}" +
            $",phase_index={_telemetryPhaseIndex}" +
            $",max_intent_proxy={_currentMaxIntentProxy:F4}" +
            $",max_speed_mps={_currentMaxSpeedMps:F4}" +
            $",mono_ms={monoMs}" +
            $",elapsed_ms={elapsedMs}" +
            $",utc_ms={utcMs}"
        );
    }

    private void RefreshIntentTargetRegistryIfNeeded(double nowRealtime)
    {
        if (nowRealtime - _lastTargetRegistryRefreshRealtime < Mathf.Max(0.5f, targetRegistryRefreshSeconds))
        {
            return;
        }

        _lastTargetRegistryRefreshRealtime = nowRealtime;
        _intentTargetColliders.Clear();
        var seen = new HashSet<Collider>();
        var behaviours = FindObjectsOfType<MonoBehaviour>(includeInactive: false);

        for (int i = 0; i < behaviours.Length; i++)
        {
            var behaviour = behaviours[i];
            if (behaviour == null || !LooksLikeXrInteractable(behaviour))
            {
                continue;
            }

            var colliders = behaviour.GetComponentsInChildren<Collider>(includeInactive: false);
            for (int c = 0; c < colliders.Length; c++)
            {
                var collider = colliders[c];
                if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (seen.Add(collider))
                {
                    _intentTargetColliders.Add(collider);
                }
            }
        }
    }

    private static bool LooksLikeXrInteractable(MonoBehaviour behaviour)
    {
        var type = behaviour.GetType();
        if (type == null)
        {
            return false;
        }

        if (type.Name.IndexOf("Interactable", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        var interfaces = type.GetInterfaces();
        for (int i = 0; i < interfaces.Length; i++)
        {
            var iface = interfaces[i];
            if (iface == null)
            {
                continue;
            }

            if (string.Equals(iface.Name, "IXRInteractable", StringComparison.Ordinal) ||
                (iface.FullName != null && iface.FullName.IndexOf("IXRInteractable", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
        }

        return false;
    }

    private TargetFeatureSample ComputeNearestTargetFeatures(Vector3 handPositionWorld, Camera camera)
    {
        var sample = new TargetFeatureSample
        {
            Collider = null,
            NearestPointWorld = handPositionWorld,
            DistanceMeters = Mathf.Max(0.2f, targetQueryMaxDistanceMeters),
            HeadAlignment = 0.0f,
        };

        if (_intentTargetColliders.Count <= 0)
        {
            return sample;
        }

        for (int i = 0; i < _intentTargetColliders.Count; i++)
        {
            var collider = _intentTargetColliders[i];
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
            {
                continue;
            }

            var nearestPoint = collider.ClosestPoint(handPositionWorld);
            var distance = Vector3.Distance(handPositionWorld, nearestPoint);
            if (distance >= sample.DistanceMeters)
            {
                continue;
            }

            sample.Collider = collider;
            sample.NearestPointWorld = nearestPoint;
            sample.DistanceMeters = distance;
            if (camera != null)
            {
                var cameraToTarget = nearestPoint - camera.transform.position;
                if (cameraToTarget.sqrMagnitude > 1e-6f)
                {
                    sample.HeadAlignment = Vector3.Dot(camera.transform.forward, cameraToTarget.normalized);
                }
            }
        }

        return sample;
    }

    private Vector3 ConvertTrackingPoseToWorld(OVRPlugin.Vector3f trackingPosition, Camera camera)
    {
        var local = new Vector3(trackingPosition.x, trackingPosition.y, trackingPosition.z);
        var trackingSpace = ResolveTrackingSpaceTransform(camera);
        // OVRPlugin hand root pose is in tracking coordinates. Convert via tracking space, not the HMD transform.
        return trackingSpace != null ? trackingSpace.TransformPoint(local) : local;
    }

    private Transform ResolveTrackingSpaceTransform(Camera camera)
    {
        if (trackingSpaceOverride != null)
        {
            return trackingSpaceOverride;
        }

        if (camera == null)
        {
            return null;
        }

        var cursor = camera.transform.parent;
        while (cursor != null)
        {
            if (cursor.name.IndexOf("tracking", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return cursor;
            }

            cursor = cursor.parent;
        }

        return camera.transform.parent;
    }

    private static float ComputeInteractionEvidence(OVRPlugin.HandState handState)
    {
        if (handState.PinchStrength == null || handState.PinchStrength.Length <= 0)
        {
            return 0.0f;
        }

        var maxPinchStrength = 0.0f;
        for (int i = 0; i < handState.PinchStrength.Length; i++)
        {
            maxPinchStrength = Mathf.Max(maxPinchStrength, handState.PinchStrength[i]);
        }

        return Mathf.Clamp01(maxPinchStrength);
    }

    private static float UpdateTargetStabilitySeconds(int currentTargetId, double nowRealtime, ref int previousTargetId, ref double stableSinceRealtime)
    {
        if (currentTargetId == 0)
        {
            previousTargetId = 0;
            stableSinceRealtime = 0.0;
            return 0.0f;
        }

        if (previousTargetId != currentTargetId)
        {
            previousTargetId = currentTargetId;
            stableSinceRealtime = nowRealtime;
            return 0.0f;
        }

        if (stableSinceRealtime <= 0.0)
        {
            stableSinceRealtime = nowRealtime;
            return 0.0f;
        }

        return Mathf.Max(0.0f, (float)(nowRealtime - stableSinceRealtime));
    }

    private static double ComputeDeltaSeconds(double sampleTimestamp, double previousSampleTimestamp, double nowRealtime, double previousRealtime)
    {
        var sampleDelta = sampleTimestamp - previousSampleTimestamp;
        if (sampleDelta > 1e-6 && sampleDelta < 1.0)
        {
            return sampleDelta;
        }

        return Math.Max(1e-4, nowRealtime - previousRealtime);
    }

    private static double SafeMean(double sum, int count)
    {
        return count > 0 ? sum / count : 0.0;
    }

    private static bool IsTracked(OVRPlugin.HandState state)
    {
        return (state.Status & OVRPlugin.HandStatus.HandTracked) != 0;
    }

    private static bool HasTimestampAdvanced(double current, double previous)
    {
        const double epsilon = 1e-6;
        return current - previous > epsilon;
    }

    private static void LogCompactLine(string message)
    {
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
    }

    public string ProtocolId => protocolId;

    public string ParticipantId => participantId;

    public string ConditionLabel => conditionLabel;

    public bool IsProtocolRunning => _isRunning && _protocolStartRealtime > 0.0;

    public bool IsIntentObservationActive => _protocolStartRealtime > 0.0 &&
        (_isRunning || (continueIntentSignalsAfterProtocolComplete && enableIntentStateMachine));

    public string CurrentPhaseName => _telemetryPhaseName;

    public int CurrentPhaseIndex => _telemetryPhaseIndex;

    public string CurrentGovernorState => ResolveCurrentGovernorState().ToString();

    public string CurrentHeuristicGovernorState => _currentIntentState.ToString();

    public string CurrentGovernorStateSource => governorStateSource == GovernorStateSource.ExternalLightGbm && _hasExternalGovernorState
        ? _externalGovernorSource
        : "heuristic";

    public bool TrySetExternalGovernorState(string state, string source, double confidence, long monoMs, string reason)
    {
        if (!TryParseIntentRuntimeState(state, out var parsedState))
        {
            return false;
        }

        _externalGovernorState = parsedState;
        _hasExternalGovernorState = true;
        _externalGovernorSource = Sanitize(source);
        _externalGovernorConfidence = Math.Max(0.0, Math.Min(1.0, confidence));
        _externalGovernorUpdatedMonoMs = Math.Max(0L, monoMs);
        _externalGovernorReason = Sanitize(reason);
        return true;
    }

    public void ClearExternalGovernorState(string source)
    {
        if (!_hasExternalGovernorState)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(source) &&
            !string.Equals(Sanitize(source), _externalGovernorSource, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _hasExternalGovernorState = false;
        _externalGovernorState = IntentRuntimeState.Idle;
        _externalGovernorSource = "none";
        _externalGovernorConfidence = 0.0;
        _externalGovernorUpdatedMonoMs = 0L;
        _externalGovernorReason = "none";
    }

    private IntentRuntimeState ResolveCurrentGovernorState()
    {
        if (governorStateSource == GovernorStateSource.ExternalLightGbm && _hasExternalGovernorState)
        {
            return _externalGovernorState;
        }

        return _currentIntentState;
    }

    private static bool TryParseIntentRuntimeState(string state, out IntentRuntimeState parsedState)
    {
        if (string.Equals(state, "Idle", StringComparison.OrdinalIgnoreCase))
        {
            parsedState = IntentRuntimeState.Idle;
            return true;
        }

        if (string.Equals(state, "Approach", StringComparison.OrdinalIgnoreCase))
        {
            parsedState = IntentRuntimeState.Approach;
            return true;
        }

        if (string.Equals(state, "Active", StringComparison.OrdinalIgnoreCase))
        {
            parsedState = IntentRuntimeState.Active;
            return true;
        }

        parsedState = IntentRuntimeState.Idle;
        return false;
    }

    public long CurrentElapsedMs => _protocolStartRealtime > 0.0
        ? (long)((Time.realtimeSinceStartupAsDouble - _protocolStartRealtime) * 1000.0)
        : 0L;

    public bool TryGetCurrentIntentFeatureObservation(out IntentFeatureObservation observation)
    {
        if (!IsIntentObservationActive)
        {
            observation = default;
            return false;
        }

        observation = new IntentFeatureObservation
        {
            MonoMs = (long)(Time.realtimeSinceStartupAsDouble * 1000.0),
            ElapsedMs = CurrentElapsedMs,
            LeftTracked = _currentLeftTracked,
            RightTracked = _currentRightTracked,
            LeftHasTarget = _currentLeftHasTarget,
            RightHasTarget = _currentRightHasTarget,
            LeftSpeedMps = _currentLeftSpeedMps,
            RightSpeedMps = _currentRightSpeedMps,
            MaxSpeedMps = _currentMaxSpeedMps,
            LeftNearestTargetDistanceM = _currentLeftNearestTargetDistanceM,
            RightNearestTargetDistanceM = _currentRightNearestTargetDistanceM,
            LeftApproachRateMps = _currentLeftApproachRateMps,
            RightApproachRateMps = _currentRightApproachRateMps,
            LeftHandGazeAlignment = _currentLeftHandGazeAlignment,
            RightHandGazeAlignment = _currentRightHandGazeAlignment,
            LeftTargetGazeAlignment = _currentLeftTargetGazeAlignment,
            RightTargetGazeAlignment = _currentRightTargetGazeAlignment,
            LeftInteractionEvidence = _currentLeftInteractionEvidence,
            RightInteractionEvidence = _currentRightInteractionEvidence,
            LeftTargetStabilitySeconds = _currentLeftTargetStabilitySeconds,
            RightTargetStabilitySeconds = _currentRightTargetStabilitySeconds,
            LeftIntentProxy = _currentLeftIntentProxy,
            RightIntentProxy = _currentRightIntentProxy,
            MaxIntentProxy = _currentMaxIntentProxy,
            HeadLinearSpeedMps = _currentHeadLinearSpeedMps,
            HeadAngularSpeedDps = _currentHeadAngularSpeedDegPerSec,
        };
        return true;
    }

    public static void LogCompactMessage(string message)
    {
        LogCompactLine(message);
    }

    public static string SanitizeLogValue(string value)
    {
        return Sanitize(value);
    }

    private static string Sanitize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "none";
        }

        return value.Trim().Replace(",", ";").Replace("\n", " ").Replace("\r", " ");
    }
}
