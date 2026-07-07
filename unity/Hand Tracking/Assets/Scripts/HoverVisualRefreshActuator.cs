using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class HoverVisualRefreshActuator : MonoBehaviour
{
    private static void LogInfo(string message)
    {
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
    }

    public enum ControlMode
    {
        Disabled = 0,
        ForceReduced = 1,
        ForceFull = 2,
        Auto = 3,
    }

    private enum GovernorState
    {
        Idle = 0,
        Approach = 1,
        Active = 2,
    }

    [Serializable]
    private sealed class GovernedTarget
    {
        public string label = "";
        public HoverVisualTarget hoverVisualTarget;
    }

    private sealed class RuntimeTarget
    {
        public string label;
        public HoverVisualTarget hoverVisualTarget;
        public float originalRefreshIntervalSeconds;
        public bool originalHoverVisualsEnabled;
    }

    [Header("Dependencies")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private List<GovernedTarget> governedTargets = new List<GovernedTarget>();
    [SerializeField] private bool autoDiscoverTargetsIfListEmpty = true;

    [Header("Control")]
    [SerializeField] private ControlMode controlMode = ControlMode.ForceFull;
    [SerializeField, Min(0f)] private float idleRefreshIntervalSeconds = 0.12f;
    [SerializeField, Min(0f)] private float approachRefreshIntervalSeconds = 0f;
    [SerializeField, Min(0f)] private float activeRefreshIntervalSeconds = 0f;
    [SerializeField] private bool restoreOriginalValuesOnDisable = true;

    [Header("Telemetry")]
    [SerializeField] private bool emitActuatorLogs = true;
    [SerializeField, Min(0.2f)] private float heartbeatIntervalSeconds = 1f;

    private readonly List<RuntimeTarget> _runtimeTargets = new List<RuntimeTarget>();
    private bool _runtimeInitialized;
    private float _lastHeartbeatTime;
    private ControlMode _lastAppliedMode = ControlMode.Disabled;
    private GovernorState _lastAppliedState = GovernorState.Active;
    private float _lastAppliedRefreshIntervalSeconds;
    private float _lastAutoDiscoverAttemptTime = -999f;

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
        TryAutoDiscoverTargetsIfNeeded();
        if (_runtimeTargets.Count <= 0)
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
        int managedTargetCount = 0;
        int hoveredTargetCount = 0;

        for (int i = 0; i < _runtimeTargets.Count; i++)
        {
            RuntimeTarget entry = _runtimeTargets[i];
            if (entry.hoverVisualTarget == null)
            {
                continue;
            }

            managedTargetCount++;
            if (entry.hoverVisualTarget.IsHovered)
            {
                hoveredTargetCount++;
            }
        }

        GovernorState state = ResolveGovernorState();
        LogInfo(
            "GOV_ACTUATOR" +
            ",event=hover_visual_refresh_heartbeat" +
            $",mode={controlMode}" +
            $",state={state}" +
            $",managed_target_count={managedTargetCount}" +
            $",hovered_target_count={hoveredTargetCount}" +
            $",target_refresh_interval_ms={ResolveRefreshIntervalSeconds(state) * 1000f:F1}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void OnDisable()
    {
        if (!restoreOriginalValuesOnDisable)
        {
            return;
        }

        for (int i = 0; i < _runtimeTargets.Count; i++)
        {
            RuntimeTarget entry = _runtimeTargets[i];
            if (entry.hoverVisualTarget != null)
            {
                entry.hoverVisualTarget.SetRefreshIntervalSeconds(entry.originalRefreshIntervalSeconds);
                entry.hoverVisualTarget.SetHoverVisualsEnabled(entry.originalHoverVisualsEnabled);
            }
        }
    }

    private void ApplyCurrentPolicy(bool forceLog)
    {
        GovernorState state = ResolveGovernorState();
        float refreshIntervalSeconds = ResolveRefreshIntervalSeconds(state);

        for (int i = 0; i < _runtimeTargets.Count; i++)
        {
            RuntimeTarget entry = _runtimeTargets[i];
            if (entry.hoverVisualTarget == null)
            {
                continue;
            }

            entry.hoverVisualTarget.SetHoverVisualsEnabled(true);
            entry.hoverVisualTarget.SetRefreshIntervalSeconds(refreshIntervalSeconds);
        }

        bool changed =
            forceLog ||
            controlMode != _lastAppliedMode ||
            state != _lastAppliedState ||
            !Mathf.Approximately(refreshIntervalSeconds, _lastAppliedRefreshIntervalSeconds);

        if (changed && emitActuatorLogs)
        {
            LogInfo(
                "GOV_ACTUATOR" +
                ",event=hover_visual_refresh_apply" +
                $",mode={controlMode}" +
                $",state={state}" +
                $",target_refresh_interval_ms={refreshIntervalSeconds * 1000f:F1}" +
                $",managed_target_count={_runtimeTargets.Count}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
        }

        _lastAppliedMode = controlMode;
        _lastAppliedState = state;
        _lastAppliedRefreshIntervalSeconds = refreshIntervalSeconds;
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

        _runtimeTargets.Clear();
        var seen = new HashSet<HoverVisualTarget>();

        if (governedTargets.Count > 0)
        {
            for (int i = 0; i < governedTargets.Count; i++)
            {
                GovernedTarget source = governedTargets[i];
                if (source == null || source.hoverVisualTarget == null || !seen.Add(source.hoverVisualTarget))
                {
                    continue;
                }

                _runtimeTargets.Add(new RuntimeTarget
                {
                    label = string.IsNullOrWhiteSpace(source.label) ? source.hoverVisualTarget.name : source.label.Trim(),
                    hoverVisualTarget = source.hoverVisualTarget,
                    originalRefreshIntervalSeconds = source.hoverVisualTarget.RefreshIntervalSeconds,
                    originalHoverVisualsEnabled = true,
                });
            }
        }

        if (_runtimeTargets.Count == 0)
        {
            TryAutoDiscoverTargets(force: true);
        }

        _runtimeInitialized = true;
    }

    private void TryAutoDiscoverTargetsIfNeeded()
    {
        if (!autoDiscoverTargetsIfListEmpty || _runtimeTargets.Count > 0)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now - _lastAutoDiscoverAttemptTime < 0.5f)
        {
            return;
        }

        TryAutoDiscoverTargets(force: false);
    }

    private void TryAutoDiscoverTargets(bool force)
    {
        if (!autoDiscoverTargetsIfListEmpty)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (!force && now - _lastAutoDiscoverAttemptTime < 0.5f)
        {
            return;
        }

        _lastAutoDiscoverAttemptTime = now;

        var seen = new HashSet<HoverVisualTarget>();
        for (int i = 0; i < _runtimeTargets.Count; i++)
        {
            RuntimeTarget existing = _runtimeTargets[i];
            if (existing.hoverVisualTarget != null)
            {
                seen.Add(existing.hoverVisualTarget);
            }
        }

        HoverVisualTarget[] targets = FindObjectsByType<HoverVisualTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < targets.Length; i++)
        {
            HoverVisualTarget hoverVisualTarget = targets[i];
            if (hoverVisualTarget == null || !seen.Add(hoverVisualTarget))
            {
                continue;
            }

            _runtimeTargets.Add(new RuntimeTarget
            {
                label = hoverVisualTarget.name,
                hoverVisualTarget = hoverVisualTarget,
                originalRefreshIntervalSeconds = hoverVisualTarget.RefreshIntervalSeconds,
                originalHoverVisualsEnabled = true,
            });
        }
    }

    private GovernorState ResolveGovernorState()
    {
        switch (controlMode)
        {
            case ControlMode.Disabled:
                return GovernorState.Active;
            case ControlMode.ForceReduced:
                return GovernorState.Idle;
            case ControlMode.ForceFull:
                return GovernorState.Active;
            case ControlMode.Auto:
                return ResolveAutoState();
            default:
                return GovernorState.Active;
        }
    }

    private GovernorState ResolveAutoState()
    {
        if (protocolRunner == null)
        {
            return GovernorState.Active;
        }

        string mode = protocolRunner.CurrentGovernorMode;
        if (string.Equals(mode, "idle", StringComparison.OrdinalIgnoreCase))
        {
            return GovernorState.Idle;
        }

        if (string.Equals(mode, "approach", StringComparison.OrdinalIgnoreCase))
        {
            return GovernorState.Approach;
        }

        return GovernorState.Active;
    }

    private float ResolveRefreshIntervalSeconds(GovernorState state)
    {
        return controlMode switch
        {
            ControlMode.Disabled => activeRefreshIntervalSeconds,
            ControlMode.ForceReduced => idleRefreshIntervalSeconds,
            ControlMode.ForceFull => activeRefreshIntervalSeconds,
            ControlMode.Auto => state switch
            {
                GovernorState.Idle => idleRefreshIntervalSeconds,
                GovernorState.Approach => approachRefreshIntervalSeconds,
                GovernorState.Active => activeRefreshIntervalSeconds,
                _ => activeRefreshIntervalSeconds,
            },
            _ => activeRefreshIntervalSeconds,
        };
    }
}
