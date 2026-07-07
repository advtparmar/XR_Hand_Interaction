using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

[DisallowMultipleComponent]
public class RaycastBudgetActuator : MonoBehaviour
{
    public enum ControlMode
    {
        Disabled = 0,
        ForceLow = 1,
        ForceHigh = 2,
        Auto = 3,
    }

    private enum GovernorState
    {
        Idle = 0,
        Approach = 1,
        Active = 2,
    }

    [Serializable]
    private sealed class GovernedRay
    {
        public string label = "";
        public XRRayInteractor rayInteractor;
        public XRInteractorLineVisual lineVisual;
    }

    private sealed class RuntimeRay
    {
        public string label;
        public XRRayInteractor rayInteractor;
        public XRInteractorLineVisual lineVisual;
        public int originalSampleFrequency;
        public bool originalLineVisualEnabled;
    }

    [Header("Dependencies")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private List<GovernedRay> governedRays = new List<GovernedRay>();
    [SerializeField] private bool autoDiscoverRaysIfListEmpty = true;

    [Header("Control")]
    [SerializeField] private ControlMode controlMode = ControlMode.ForceHigh;
    [SerializeField, Range(2, 100)] private int idleSampleFrequency = 2;
    [SerializeField, Range(2, 100)] private int approachSampleFrequency = 20;
    [SerializeField, Range(2, 100)] private int activeSampleFrequency = 50;

    [Header("Optional Visual Control")]
    [SerializeField] private bool controlLineVisual = false;
    [SerializeField] private bool hideLineVisualInIdle = true;
    [SerializeField] private bool hideLineVisualInApproach = false;
    [SerializeField] private bool hideLineVisualInActive = false;
    [SerializeField] private bool restoreOriginalValuesOnDisable = true;

    [Header("Telemetry")]
    [SerializeField] private bool emitActuatorLogs = true;
    [SerializeField, Min(0.2f)] private float heartbeatIntervalSeconds = 1f;

    private readonly List<RuntimeRay> _runtimeRays = new List<RuntimeRay>();
    private bool _runtimeInitialized;
    private float _lastHeartbeatTime;
    private ControlMode _lastAppliedMode = ControlMode.Disabled;
    private GovernorState _lastAppliedState = GovernorState.Idle;
    private int _lastAppliedSampleFrequency = -1;

    private void Awake()
    {
        EnsureRuntimeInitialized();
    }

    private void OnEnable()
    {
        EnsureRuntimeInitialized();
        _lastHeartbeatTime = Time.unscaledTime;
        ApplyCurrentBudget(forceLog: true);
    }

    private void Update()
    {
        EnsureRuntimeInitialized();
        if (_runtimeRays.Count <= 0)
        {
            return;
        }

        ApplyCurrentBudget(forceLog: false);

        if (!emitActuatorLogs)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now - _lastHeartbeatTime < Mathf.Max(0.2f, heartbeatIntervalSeconds))
        {
            return;
        }

        _lastHeartbeatTime = now;
        int managedCount = 0;
        int activeLineVisualCount = 0;
        int totalSampleFrequency = 0;

        for (int i = 0; i < _runtimeRays.Count; i++)
        {
            var entry = _runtimeRays[i];
            if (entry.rayInteractor == null)
            {
                continue;
            }

            managedCount++;
            totalSampleFrequency += entry.rayInteractor.sampleFrequency;
            if (entry.lineVisual != null && entry.lineVisual.enabled)
            {
                activeLineVisualCount++;
            }
        }

        float averageSampleFrequency = managedCount > 0
            ? (float)totalSampleFrequency / managedCount
            : 0f;

        Debug.Log(
            "GOV_ACTUATOR" +
            ",event=raycast_budget_heartbeat" +
            $",mode={controlMode}" +
            $",state={ResolveGovernorState()}" +
            $",target_sample_frequency={ResolveTargetSampleFrequency(ResolveGovernorState())}" +
            $",average_sample_frequency={averageSampleFrequency:F3}" +
            $",managed_count={managedCount}" +
            $",line_visual_enabled_count={activeLineVisualCount}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void OnDisable()
    {
        if (!restoreOriginalValuesOnDisable)
        {
            return;
        }

        for (int i = 0; i < _runtimeRays.Count; i++)
        {
            var entry = _runtimeRays[i];
            if (entry.rayInteractor != null)
            {
                entry.rayInteractor.sampleFrequency = entry.originalSampleFrequency;
            }

            if (entry.lineVisual != null)
            {
                entry.lineVisual.enabled = entry.originalLineVisualEnabled;
            }
        }
    }

    private void ApplyCurrentBudget(bool forceLog)
    {
        var state = ResolveGovernorState();
        int targetSampleFrequency = ResolveTargetSampleFrequency(state);
        bool shouldHideLineVisual = ResolveHideLineVisual(state);

        for (int i = 0; i < _runtimeRays.Count; i++)
        {
            var entry = _runtimeRays[i];
            if (entry.rayInteractor == null)
            {
                continue;
            }

            entry.rayInteractor.sampleFrequency = targetSampleFrequency;
            if (controlLineVisual && entry.lineVisual != null)
            {
                entry.lineVisual.enabled = !shouldHideLineVisual;
            }
        }

        bool changed =
            forceLog ||
            controlMode != _lastAppliedMode ||
            state != _lastAppliedState ||
            targetSampleFrequency != _lastAppliedSampleFrequency;

        if (changed && emitActuatorLogs)
        {
            Debug.Log(
                "GOV_ACTUATOR" +
                ",event=raycast_budget_apply" +
                $",mode={controlMode}" +
                $",state={state}" +
                $",target_sample_frequency={targetSampleFrequency}" +
                $",hide_line_visual={shouldHideLineVisual}" +
                $",managed_count={_runtimeRays.Count}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
        }

        _lastAppliedMode = controlMode;
        _lastAppliedState = state;
        _lastAppliedSampleFrequency = targetSampleFrequency;
    }

    private void EnsureRuntimeInitialized()
    {
        if (_runtimeInitialized)
        {
            return;
        }

        if (protocolRunner == null)
        {
            protocolRunner = GetComponent<TrialProtocolRunner>();
        }

        _runtimeRays.Clear();
        var seen = new HashSet<XRRayInteractor>();

        if (governedRays.Count > 0)
        {
            for (int i = 0; i < governedRays.Count; i++)
            {
                var source = governedRays[i];
                if (source == null || source.rayInteractor == null || IsExcludedRay(source.rayInteractor))
                {
                    continue;
                }

                AddRuntimeRay(source.rayInteractor, source.lineVisual, source.label, seen);
            }
        }
        else if (autoDiscoverRaysIfListEmpty)
        {
            var discoveredRays = FindObjectsOfType<XRRayInteractor>(includeInactive: false);
            for (int i = 0; i < discoveredRays.Length; i++)
            {
                var rayInteractor = discoveredRays[i];
                if (rayInteractor == null || IsExcludedRay(rayInteractor))
                {
                    continue;
                }

                AddRuntimeRay(rayInteractor, rayInteractor.GetComponent<XRInteractorLineVisual>(), rayInteractor.gameObject.name, seen);
            }
        }

        _runtimeInitialized = true;
    }

    private void AddRuntimeRay(XRRayInteractor rayInteractor, XRInteractorLineVisual lineVisual, string label, HashSet<XRRayInteractor> seen)
    {
        if (rayInteractor == null || !seen.Add(rayInteractor))
        {
            return;
        }

        _runtimeRays.Add(new RuntimeRay
        {
            label = string.IsNullOrWhiteSpace(label) ? rayInteractor.gameObject.name : label.Trim(),
            rayInteractor = rayInteractor,
            lineVisual = lineVisual,
            originalSampleFrequency = rayInteractor.sampleFrequency,
            originalLineVisualEnabled = lineVisual != null && lineVisual.enabled,
        });
    }

    private static bool IsExcludedRay(XRRayInteractor rayInteractor)
    {
        return rayInteractor is XRGazeInteractor;
    }

    private GovernorState ResolveGovernorState()
    {
        if (controlMode != ControlMode.Auto)
        {
            return controlMode == ControlMode.ForceLow ? GovernorState.Idle : GovernorState.Active;
        }

        if (protocolRunner == null)
        {
            return GovernorState.Active;
        }

        return ParseGovernorState(protocolRunner.CurrentGovernorState);
    }

    private int ResolveTargetSampleFrequency(GovernorState state)
    {
        switch (controlMode)
        {
            case ControlMode.ForceLow:
                return idleSampleFrequency;
            case ControlMode.ForceHigh:
                return activeSampleFrequency;
            case ControlMode.Disabled:
                return GetOriginalSampleFrequencyFallback();
            case ControlMode.Auto:
                switch (state)
                {
                    case GovernorState.Idle:
                        return idleSampleFrequency;
                    case GovernorState.Approach:
                        return approachSampleFrequency;
                    default:
                        return activeSampleFrequency;
                }
            default:
                return activeSampleFrequency;
        }
    }

    private bool ResolveHideLineVisual(GovernorState state)
    {
        if (!controlLineVisual)
        {
            return false;
        }

        switch (controlMode)
        {
            case ControlMode.ForceLow:
                return hideLineVisualInIdle;
            case ControlMode.ForceHigh:
                return hideLineVisualInActive;
            case ControlMode.Auto:
                switch (state)
                {
                    case GovernorState.Idle:
                        return hideLineVisualInIdle;
                    case GovernorState.Approach:
                        return hideLineVisualInApproach;
                    default:
                        return hideLineVisualInActive;
                }
            default:
                return false;
        }
    }

    private int GetOriginalSampleFrequencyFallback()
    {
        for (int i = 0; i < _runtimeRays.Count; i++)
        {
            if (_runtimeRays[i].rayInteractor != null)
            {
                return _runtimeRays[i].originalSampleFrequency;
            }
        }

        return activeSampleFrequency;
    }

    private static GovernorState ParseGovernorState(string state)
    {
        if (string.Equals(state, "Idle", StringComparison.OrdinalIgnoreCase))
        {
            return GovernorState.Idle;
        }

        if (string.Equals(state, "Approach", StringComparison.OrdinalIgnoreCase))
        {
            return GovernorState.Approach;
        }

        return GovernorState.Active;
    }
}
