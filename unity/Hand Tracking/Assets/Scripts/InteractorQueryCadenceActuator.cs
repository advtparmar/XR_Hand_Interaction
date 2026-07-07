using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

[DisallowMultipleComponent]
public class InteractorQueryCadenceActuator : MonoBehaviour
{
    private static void LogInfo(string message)
    {
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
    }

    [Serializable]
    private sealed class GovernedInteractor
    {
        public string label = "";
        public Behaviour component;
    }

    private enum GovernorState
    {
        Idle = 0,
        Approach = 1,
        Active = 2,
    }

    private sealed class RuntimeInteractor
    {
        public string label;
        public Behaviour component;
        public bool originalEnabled;
        public float nextPulseAt;
        public float pulseEndsAt;
        public int pulseCountInWindow;
        public int enabledFramesInWindow;
        public Func<bool> isSelectingAccessor;
    }

    [Header("Dependencies")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private List<GovernedInteractor> governedInteractors = new List<GovernedInteractor>();
    [SerializeField] private bool autoDiscoverInteractorsIfListEmpty = true;

    [Header("Cadence (Hz)")]
    [SerializeField, Min(0f)] private float queryIdleHz = 12f;
    [SerializeField, Min(0f)] private float queryApproachHz = 45f;
    [SerializeField, Min(0f)] private float queryActiveHz = 72f;
    [SerializeField, Min(0.002f)] private float pulseOnTimeSeconds = 0.012f;
    [SerializeField, Min(0)] private int postApproachIdleBoostFrames = 0;

    [Header("Safety")]
    [SerializeField] private bool bypassWhenInteractorSelecting = true;
    [SerializeField] private bool governInitiallyDisabled = false;
    [SerializeField] private bool restoreOriginalEnabledOnDisable = true;

    [Header("Telemetry")]
    [SerializeField] private bool emitCadenceLogs = true;
    [SerializeField, Min(0.2f)] private float heartbeatIntervalSeconds = 1f;

    private static readonly string[] SelectionPropertyCandidates =
    {
        "hasSelection",
        "isSelectActive",
        "isSelecting",
        "hasSelectedInteractable",
    };

    private static readonly string[] SelectionFieldCandidates =
    {
        "hasSelection",
        "isSelectActive",
        "isSelecting",
        "hasSelectedInteractable",
    };

    private static readonly string[] SelectionCollectionPropertyCandidates =
    {
        "interactablesSelected",
        "selectedInteractables",
    };

    private static readonly string[] SelectionCollectionFieldCandidates =
    {
        "interactablesSelected",
        "selectedInteractables",
    };

    private static readonly string[] SelectionObjectPropertyCandidates =
    {
        "firstInteractableSelected",
        "selectedInteractable",
    };

    private static readonly string[] SelectionObjectFieldCandidates =
    {
        "firstInteractableSelected",
        "selectedInteractable",
    };

    private static readonly string[] SelectionMethodCandidates =
    {
        "GetOldestInteractableSelected",
    };

    private readonly List<RuntimeInteractor> _runtimeInteractors = new List<RuntimeInteractor>();
    private bool _runtimeInitialized;
    private GovernorState _lastState = GovernorState.Idle;
    private float _lastHeartbeatTime;
    private int _idleBoostFramesRemaining;

    private void Awake()
    {
        EnsureRuntimeInitialized();
    }

    private void OnEnable()
    {
        EnsureRuntimeInitialized();
        _lastHeartbeatTime = Time.unscaledTime;
        _idleBoostFramesRemaining = 0;
    }

    private void Update()
    {
        EnsureRuntimeInitialized();
        if (_runtimeInteractors.Count <= 0)
        {
            return;
        }

        var now = Time.unscaledTime;
        var state = ResolveGovernorState();
        var stateChanged = state != _lastState;
        if (stateChanged && _lastState == GovernorState.Approach && state == GovernorState.Idle)
        {
            _idleBoostFramesRemaining = Mathf.Max(0, postApproachIdleBoostFrames);
            if (emitCadenceLogs && _idleBoostFramesRemaining > 0)
            {
                LogInfo(
                    "GOV_ACTUATOR" +
                    ",event=idle_reacquire_boost_armed" +
                    $",frames={_idleBoostFramesRemaining}" +
                    $",boost_hz={GetIdleBoostHz():F3}" +
                    $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
            }
        }

        var targetHz = GetTargetHz(state);
        if (state == GovernorState.Idle && _idleBoostFramesRemaining > 0)
        {
            targetHz = Mathf.Max(targetHz, GetIdleBoostHz());
            _idleBoostFramesRemaining--;
        }

        var period = targetHz > 0f ? 1f / targetHz : float.PositiveInfinity;

        if (stateChanged && emitCadenceLogs)
        {
            LogInfo(
                "GOV_ACTUATOR" +
                ",event=state_apply" +
                $",from={_lastState}" +
                $",to={state}" +
                $",target_hz={targetHz:F3}" +
                $",idle_boost_frames_remaining={_idleBoostFramesRemaining}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
            _lastState = state;
        }
        else if (stateChanged)
        {
            _lastState = state;
        }

        int activeCount = 0;
        int managedCount = 0;
        int selectingBypassCount = 0;

        for (int i = 0; i < _runtimeInteractors.Count; i++)
        {
            var entry = _runtimeInteractors[i];
            if (entry.component == null)
            {
                continue;
            }

            managedCount++;
            var selecting = bypassWhenInteractorSelecting && entry.isSelectingAccessor != null && entry.isSelectingAccessor();
            if (selecting)
            {
                selectingBypassCount++;
                SetEnabled(entry, true);
                entry.nextPulseAt = now + period;
                entry.pulseEndsAt = now + Mathf.Max(0.002f, pulseOnTimeSeconds);
            }
            else
            {
                ApplyCadence(entry, now, targetHz, period);
            }

            if (entry.component.enabled)
            {
                activeCount++;
                entry.enabledFramesInWindow++;
            }
        }

        if (!emitCadenceLogs)
        {
            return;
        }

        var heartbeatInterval = Mathf.Max(0.2f, heartbeatIntervalSeconds);
        if (now - _lastHeartbeatTime < heartbeatInterval)
        {
            return;
        }

        var elapsed = Mathf.Max(0.001f, now - _lastHeartbeatTime);
        _lastHeartbeatTime = now;

        int pulsesInWindow = 0;
        int enabledFramesInWindow = 0;
        for (int i = 0; i < _runtimeInteractors.Count; i++)
        {
            pulsesInWindow += _runtimeInteractors[i].pulseCountInWindow;
            enabledFramesInWindow += _runtimeInteractors[i].enabledFramesInWindow;
            _runtimeInteractors[i].pulseCountInWindow = 0;
            _runtimeInteractors[i].enabledFramesInWindow = 0;
        }

        var observedPulseHzPerInteractor = managedCount > 0
            ? pulsesInWindow / (elapsed * managedCount)
            : 0f;
        var enabledRatio = managedCount > 0
            ? (float)activeCount / managedCount
            : 0f;

        LogInfo(
            "GOV_ACTUATOR" +
            ",event=query_cadence_heartbeat" +
            $",state={state}" +
            $",target_hz={targetHz:F3}" +
            $",observed_pulse_hz_per_interactor={observedPulseHzPerInteractor:F3}" +
            $",enabled_ratio={enabledRatio:F3}" +
            $",managed_count={managedCount}" +
            $",active_count={activeCount}" +
            $",bypass_selecting_count={selectingBypassCount}" +
            $",window_enabled_frames={enabledFramesInWindow}" +
            $",idle_boost_frames_remaining={_idleBoostFramesRemaining}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void OnDisable()
    {
        if (!restoreOriginalEnabledOnDisable)
        {
            return;
        }

        for (int i = 0; i < _runtimeInteractors.Count; i++)
        {
            var entry = _runtimeInteractors[i];
            if (entry.component == null)
            {
                continue;
            }

            entry.component.enabled = entry.originalEnabled;
        }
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

        _runtimeInteractors.Clear();
        var now = Time.unscaledTime;
        var seen = new HashSet<Behaviour>();

        if (governedInteractors.Count > 0)
        {
            for (int i = 0; i < governedInteractors.Count; i++)
            {
                var source = governedInteractors[i];
                if (source == null || source.component == null)
                {
                    continue;
                }

                AddRuntimeInteractor(
                    component: source.component,
                    label: source.label,
                    now: now,
                    seen: seen);
            }
        }
        else if (autoDiscoverInteractorsIfListEmpty)
        {
            var behaviours = FindObjectsOfType<MonoBehaviour>(includeInactive: false);
            for (int i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i] as Behaviour;
                if (behaviour == null || !LooksLikeInteractor(behaviour))
                {
                    continue;
                }

                AddRuntimeInteractor(
                    component: behaviour,
                    label: $"{behaviour.gameObject.name}.{behaviour.GetType().Name}",
                    now: now,
                    seen: seen);
            }
        }

        _runtimeInitialized = true;

        if (emitCadenceLogs)
        {
            LogInfo(
                "GOV_ACTUATOR" +
                ",event=actuator_init" +
                $",managed_count={_runtimeInteractors.Count}" +
                $",auto_discovered={(governedInteractors.Count == 0 && autoDiscoverInteractorsIfListEmpty ? 1 : 0)}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
        }
    }

    private void AddRuntimeInteractor(Behaviour component, string label, float now, HashSet<Behaviour> seen)
    {
        if (component == null || !seen.Add(component))
        {
            return;
        }

        if (!governInitiallyDisabled && !component.enabled)
        {
            return;
        }

        var runtime = new RuntimeInteractor
        {
            label = string.IsNullOrWhiteSpace(label) ? component.name : label.Trim(),
            component = component,
            originalEnabled = component.enabled,
            nextPulseAt = now,
            pulseEndsAt = now,
            pulseCountInWindow = 0,
            enabledFramesInWindow = 0,
            isSelectingAccessor = BuildSelectionAccessor(component),
        };
        _runtimeInteractors.Add(runtime);
    }

    private void ApplyCadence(RuntimeInteractor entry, float now, float targetHz, float period)
    {
        if (targetHz <= 0f)
        {
            SetEnabled(entry, false);
            return;
        }

        if (targetHz >= 90f)
        {
            SetEnabled(entry, true);
            return;
        }

        if (now >= entry.nextPulseAt)
        {
            SetEnabled(entry, true);
            entry.pulseCountInWindow++;
            entry.nextPulseAt = now + period;
            entry.pulseEndsAt = now + Mathf.Max(0.002f, pulseOnTimeSeconds);
            return;
        }

        if (now >= entry.pulseEndsAt)
        {
            SetEnabled(entry, false);
        }
    }

    private static void SetEnabled(RuntimeInteractor entry, bool enabled)
    {
        if (entry.component.enabled == enabled)
        {
            return;
        }

        entry.component.enabled = enabled;
    }

    private GovernorState ResolveGovernorState()
    {
        if (protocolRunner == null)
        {
            return GovernorState.Active;
        }

        var state = protocolRunner.CurrentGovernorState;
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

    private float GetTargetHz(GovernorState state)
    {
        switch (state)
        {
            case GovernorState.Idle:
                return Mathf.Max(0f, queryIdleHz);
            case GovernorState.Approach:
                return Mathf.Max(0f, queryApproachHz);
            default:
                return Mathf.Max(0f, queryActiveHz);
        }
    }

    private float GetIdleBoostHz()
    {
        // Boost window after Approach->Idle should use active cadence explicitly.
        return Mathf.Max(0f, queryActiveHz);
    }

    private static Func<bool> BuildSelectionAccessor(Behaviour component)
    {
        var type = component.GetType();
        if (type == null)
        {
            return null;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var accessors = new List<Func<bool>>();
        for (int i = 0; i < SelectionPropertyCandidates.Length; i++)
        {
            var prop = type.GetProperty(SelectionPropertyCandidates[i], flags);
            if (prop == null || prop.PropertyType != typeof(bool) || !prop.CanRead || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            accessors.Add(() =>
            {
                try
                {
                    return (bool)(prop.GetValue(component) ?? false);
                }
                catch
                {
                    return false;
                }
            });
        }

        for (int i = 0; i < SelectionFieldCandidates.Length; i++)
        {
            var field = type.GetField(SelectionFieldCandidates[i], flags);
            if (field == null || field.FieldType != typeof(bool))
            {
                continue;
            }

            accessors.Add(() =>
            {
                try
                {
                    return (bool)(field.GetValue(component) ?? false);
                }
                catch
                {
                    return false;
                }
            });
        }

        for (int i = 0; i < SelectionCollectionPropertyCandidates.Length; i++)
        {
            var prop = type.GetProperty(SelectionCollectionPropertyCandidates[i], flags);
            if (prop == null || !prop.CanRead || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            accessors.Add(() =>
            {
                try
                {
                    var value = prop.GetValue(component);
                    return HasAnyEntry(value);
                }
                catch
                {
                    return false;
                }
            });
        }

        for (int i = 0; i < SelectionCollectionFieldCandidates.Length; i++)
        {
            var field = type.GetField(SelectionCollectionFieldCandidates[i], flags);
            if (field == null)
            {
                continue;
            }

            accessors.Add(() =>
            {
                try
                {
                    var value = field.GetValue(component);
                    return HasAnyEntry(value);
                }
                catch
                {
                    return false;
                }
            });
        }

        for (int i = 0; i < SelectionObjectPropertyCandidates.Length; i++)
        {
            var prop = type.GetProperty(SelectionObjectPropertyCandidates[i], flags);
            if (prop == null || !prop.CanRead || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            accessors.Add(() =>
            {
                try
                {
                    return prop.GetValue(component) != null;
                }
                catch
                {
                    return false;
                }
            });
        }

        for (int i = 0; i < SelectionObjectFieldCandidates.Length; i++)
        {
            var field = type.GetField(SelectionObjectFieldCandidates[i], flags);
            if (field == null)
            {
                continue;
            }

            accessors.Add(() =>
            {
                try
                {
                    return field.GetValue(component) != null;
                }
                catch
                {
                    return false;
                }
            });
        }

        for (int i = 0; i < SelectionMethodCandidates.Length; i++)
        {
            var method = type.GetMethod(SelectionMethodCandidates[i], flags);
            if (method == null || method.GetParameters().Length != 0)
            {
                continue;
            }

            accessors.Add(() =>
            {
                try
                {
                    var value = method.Invoke(component, null);
                    if (value is bool boolValue)
                    {
                        return boolValue;
                    }

                    return value != null;
                }
                catch
                {
                    return false;
                }
            });
        }

        if (accessors.Count <= 0)
        {
            return null;
        }

        return () =>
        {
            for (int i = 0; i < accessors.Count; i++)
            {
                if (accessors[i]())
                {
                    return true;
                }
            }

            return false;
        };
    }

    private bool LooksLikeInteractor(Behaviour behaviour)
    {
        if (behaviour == this || behaviour is TrialProtocolRunner || behaviour is InteractionQualityLogger)
        {
            return false;
        }

        var type = behaviour.GetType();
        if (type == null)
        {
            return false;
        }

        if (type.Name.IndexOf("Interactor", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        var interfaces = type.GetInterfaces();
        for (int i = 0; i < interfaces.Length; i++)
        {
            var iface = interfaces[i];
            if (iface == null)
            {
                continue;
            }

            var ifaceName = iface.Name;
            var ifaceFullName = iface.FullName ?? string.Empty;
            if (ifaceName.IndexOf("IXRInteractor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ifaceFullName.IndexOf("IXRInteractor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ifaceName.IndexOf("IInteractor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ifaceFullName.IndexOf("IInteractor", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        // Guard fallback: only include interactor-like classes exposing interaction state members.
        return HasLikelyInteractorStateMember(type);
    }

    private static bool HasLikelyInteractorStateMember(Type type)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return
            type.GetProperty("hasSelection", flags) != null ||
            type.GetProperty("interactablesSelected", flags) != null ||
            type.GetProperty("firstInteractableSelected", flags) != null ||
            type.GetMethod("GetOldestInteractableSelected", flags) != null;
    }

    private static bool HasAnyEntry(object value)
    {
        if (value == null)
        {
            return false;
        }

        if (value is ICollection collection)
        {
            return collection.Count > 0;
        }

        if (value is IEnumerable enumerable)
        {
            var enumerator = enumerable.GetEnumerator();
            try
            {
                return enumerator != null && enumerator.MoveNext();
            }
            catch
            {
                return false;
            }
        }

        return false;
    }
}
