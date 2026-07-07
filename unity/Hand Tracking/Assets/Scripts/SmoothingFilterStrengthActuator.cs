using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class SmoothingFilterStrengthActuator : MonoBehaviour
{
    public enum ControlMode
    {
        Disabled = 0,
        ForceMinimal = 1,
        ForceStrong = 2,
        Auto = 3,
    }

    private enum GovernorState
    {
        Idle = 0,
        Approach = 1,
        Active = 2,
    }

    [Serializable]
    private sealed class GovernedProcessor
    {
        public string label = "";
        public HandsSmoothingPostProcessor processor;
    }

    private sealed class RuntimeProcessor
    {
        public string label;
        public HandsSmoothingPostProcessor processor;
        public bool originalEnabled;
        public float originalMinCutoff;
        public float originalBeta;
    }

    private static void LogInfo(string message)
    {
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
    }

    [Header("Dependencies")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private List<GovernedProcessor> governedProcessors = new List<GovernedProcessor>();
    [SerializeField] private bool autoDiscoverProcessorsIfListEmpty = true;

    [Header("Control")]
    [SerializeField] private ControlMode controlMode = ControlMode.ForceStrong;
    [SerializeField] private bool idleProcessorEnabled = false;
    [SerializeField, Min(0f)] private float idleFilterMinCutoff = 1.0f;
    [SerializeField, Min(0f)] private float idleFilterBeta = 0.0f;
    [SerializeField] private bool approachProcessorEnabled = true;
    [SerializeField, Min(0f)] private float approachFilterMinCutoff = 0.2f;
    [SerializeField, Min(0f)] private float approachFilterBeta = 0.1f;
    [SerializeField] private bool activeProcessorEnabled = true;
    [SerializeField, Min(0f)] private float activeFilterMinCutoff = 0.1f;
    [SerializeField, Min(0f)] private float activeFilterBeta = 0.2f;
    [SerializeField] private bool restoreOriginalValuesOnDisable = true;

    [Header("Telemetry")]
    [SerializeField] private bool emitActuatorLogs = true;
    [SerializeField, Min(0.2f)] private float heartbeatIntervalSeconds = 1f;

    private readonly List<RuntimeProcessor> _runtimeProcessors = new List<RuntimeProcessor>();
    private bool _runtimeInitialized;
    private float _lastHeartbeatTime;
    private ControlMode _lastAppliedMode = ControlMode.Disabled;
    private GovernorState _lastAppliedState = GovernorState.Active;
    private bool _lastAppliedEnabled = true;
    private float _lastAppliedMinCutoff = -1f;
    private float _lastAppliedBeta = -1f;

    private void Awake()
    {
        EnsureRuntimeInitialized();
    }

    private void OnEnable()
    {
        EnsureRuntimeInitialized();
        _lastHeartbeatTime = Time.unscaledTime;
        ApplyCurrentPolicy(forceLog: true);
    }

    private void Update()
    {
        EnsureRuntimeInitialized();
        if (_runtimeProcessors.Count <= 0)
        {
            return;
        }

        ApplyCurrentPolicy(forceLog: false);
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
        int enabledCount = 0;
        for (int i = 0; i < _runtimeProcessors.Count; i++)
        {
            var entry = _runtimeProcessors[i];
            if (entry.processor == null)
            {
                continue;
            }

            managedCount++;
            if (entry.processor.enabled)
            {
                enabledCount++;
            }
        }

        LogInfo(
            "GOV_ACTUATOR" +
            ",event=smoothing_filter_heartbeat" +
            $",mode={controlMode}" +
            $",state={ResolveGovernorState()}" +
            $",target_processor_enabled={ResolveProcessorEnabled(ResolveGovernorState())}" +
            $",target_filter_min_cutoff={ResolveFilterMinCutoff(ResolveGovernorState()):F3}" +
            $",target_filter_beta={ResolveFilterBeta(ResolveGovernorState()):F3}" +
            $",managed_processor_count={managedCount}" +
            $",enabled_processor_count={enabledCount}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void OnDisable()
    {
        if (!restoreOriginalValuesOnDisable)
        {
            return;
        }

        for (int i = 0; i < _runtimeProcessors.Count; i++)
        {
            var entry = _runtimeProcessors[i];
            if (entry.processor == null)
            {
                continue;
            }

            entry.processor.FilterMinCutoff = entry.originalMinCutoff;
            entry.processor.FilterBeta = entry.originalBeta;
            entry.processor.enabled = entry.originalEnabled;
            if (entry.processor.enabled)
            {
                entry.processor.ResetFilters();
            }
        }
    }

    private void ApplyCurrentPolicy(bool forceLog)
    {
        GovernorState state = ResolveGovernorState();
        bool enabled = ResolveProcessorEnabled(state);
        float minCutoff = ResolveFilterMinCutoff(state);
        float beta = ResolveFilterBeta(state);

        for (int i = 0; i < _runtimeProcessors.Count; i++)
        {
            var entry = _runtimeProcessors[i];
            if (entry.processor == null)
            {
                continue;
            }

            bool changed = entry.processor.enabled != enabled;
            entry.processor.FilterMinCutoff = minCutoff;
            entry.processor.FilterBeta = beta;
            entry.processor.enabled = enabled;
            if (enabled && changed)
            {
                entry.processor.ResetFilters();
            }
        }

        bool shouldLog =
            forceLog ||
            controlMode != _lastAppliedMode ||
            state != _lastAppliedState ||
            enabled != _lastAppliedEnabled ||
            !Mathf.Approximately(minCutoff, _lastAppliedMinCutoff) ||
            !Mathf.Approximately(beta, _lastAppliedBeta);

        if (shouldLog && emitActuatorLogs)
        {
            LogInfo(
                "GOV_ACTUATOR" +
                ",event=smoothing_filter_apply" +
                $",mode={controlMode}" +
                $",state={state}" +
                $",target_processor_enabled={enabled}" +
                $",target_filter_min_cutoff={minCutoff:F3}" +
                $",target_filter_beta={beta:F3}" +
                $",managed_processor_count={_runtimeProcessors.Count}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
        }

        _lastAppliedMode = controlMode;
        _lastAppliedState = state;
        _lastAppliedEnabled = enabled;
        _lastAppliedMinCutoff = minCutoff;
        _lastAppliedBeta = beta;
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

        _runtimeProcessors.Clear();
        var seen = new HashSet<HandsSmoothingPostProcessor>();

        for (int i = 0; i < governedProcessors.Count; i++)
        {
            var binding = governedProcessors[i];
            if (binding.processor == null || !seen.Add(binding.processor))
            {
                continue;
            }

            _runtimeProcessors.Add(new RuntimeProcessor
            {
                label = string.IsNullOrWhiteSpace(binding.label) ? binding.processor.name : binding.label.Trim(),
                processor = binding.processor,
                originalEnabled = binding.processor.enabled,
                originalMinCutoff = binding.processor.FilterMinCutoff,
                originalBeta = binding.processor.FilterBeta,
            });
        }

        if (_runtimeProcessors.Count == 0 && autoDiscoverProcessorsIfListEmpty)
        {
            var discovered = FindObjectsOfType<HandsSmoothingPostProcessor>(includeInactive: false);
            for (int i = 0; i < discovered.Length; i++)
            {
                if (discovered[i] == null || !seen.Add(discovered[i]))
                {
                    continue;
                }

                _runtimeProcessors.Add(new RuntimeProcessor
                {
                    label = discovered[i].name,
                    processor = discovered[i],
                    originalEnabled = discovered[i].enabled,
                    originalMinCutoff = discovered[i].FilterMinCutoff,
                    originalBeta = discovered[i].FilterBeta,
                });
            }
        }

        _runtimeInitialized = true;
    }

    private GovernorState ResolveGovernorState()
    {
        switch (controlMode)
        {
            case ControlMode.ForceMinimal:
                return GovernorState.Idle;
            case ControlMode.ForceStrong:
                return GovernorState.Active;
            case ControlMode.Auto:
                if (protocolRunner != null && Enum.TryParse(protocolRunner.CurrentGovernorState, ignoreCase: true, out GovernorState parsedState))
                {
                    return parsedState;
                }

                return GovernorState.Active;
            default:
                return GovernorState.Active;
        }
    }

    private bool ResolveProcessorEnabled(GovernorState state)
    {
        switch (controlMode)
        {
            case ControlMode.Disabled:
                return false;
            case ControlMode.ForceMinimal:
                return false;
            case ControlMode.ForceStrong:
                return true;
            case ControlMode.Auto:
                switch (state)
                {
                    case GovernorState.Idle:
                        return idleProcessorEnabled;
                    case GovernorState.Approach:
                        return approachProcessorEnabled;
                    default:
                        return activeProcessorEnabled;
                }
            default:
                return true;
        }
    }

    private float ResolveFilterMinCutoff(GovernorState state)
    {
        switch (controlMode)
        {
            case ControlMode.ForceMinimal:
                return idleFilterMinCutoff;
            case ControlMode.ForceStrong:
                return activeFilterMinCutoff;
            case ControlMode.Auto:
                switch (state)
                {
                    case GovernorState.Idle:
                        return idleFilterMinCutoff;
                    case GovernorState.Approach:
                        return approachFilterMinCutoff;
                    default:
                        return activeFilterMinCutoff;
                }
            default:
                return activeFilterMinCutoff;
        }
    }

    private float ResolveFilterBeta(GovernorState state)
    {
        switch (controlMode)
        {
            case ControlMode.ForceMinimal:
                return idleFilterBeta;
            case ControlMode.ForceStrong:
                return activeFilterBeta;
            case ControlMode.Auto:
                switch (state)
                {
                    case GovernorState.Idle:
                        return idleFilterBeta;
                    case GovernorState.Approach:
                        return approachFilterBeta;
                    default:
                        return activeFilterBeta;
                }
            default:
                return activeFilterBeta;
        }
    }
}
