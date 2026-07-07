using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[DisallowMultipleComponent]
public class InteractorEnableProfileActuator : MonoBehaviour
{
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

    private enum InteractorFamily
    {
        NearFar = 0,
        Poke = 1,
        Gaze = 2,
    }

    [Serializable]
    private sealed class GovernedInteractor
    {
        public string label = "";
        public MonoBehaviour interactorComponent;
        public InteractorFamily family = InteractorFamily.NearFar;
    }

    private sealed class RuntimeInteractor
    {
        public string label;
        public MonoBehaviour interactorComponent;
        public InteractorFamily family;
        public bool originalEnabled;
        public Func<bool> isSelectingAccessor;
    }

    [Header("Dependencies")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private List<GovernedInteractor> governedInteractors = new List<GovernedInteractor>();
    [SerializeField] private bool autoDiscoverInteractorsIfListEmpty = true;

    [Header("Control Mode")]
    [SerializeField] private ControlMode controlMode = ControlMode.ForceFull;
    [SerializeField] private bool bypassWhenInteractorSelecting = true;
    [SerializeField] private bool restoreOriginalValuesOnDisable = true;

    [Header("Near-Far Family")]
    [SerializeField] private bool idleEnableNearFar = false;
    [SerializeField] private bool approachEnableNearFar = true;
    [SerializeField] private bool activeEnableNearFar = true;

    [Header("Poke Family")]
    [SerializeField] private bool idleEnablePoke = false;
    [SerializeField] private bool approachEnablePoke = true;
    [SerializeField] private bool activeEnablePoke = true;

    [Header("Gaze Family")]
    [SerializeField] private bool idleEnableGaze = true;
    [SerializeField] private bool approachEnableGaze = true;
    [SerializeField] private bool activeEnableGaze = true;

    [Header("Telemetry")]
    [SerializeField] private bool emitActuatorLogs = true;
    [SerializeField, Min(0.2f)] private float heartbeatIntervalSeconds = 1f;

    private static readonly string[] SelectionPropertyCandidates =
    {
        "hasSelection",
        "isSelectActive",
        "isSelecting",
        "hasSelectedInteractable",
        "HasSelectedInteractable",
        "IsGrabbing",
        "HasInteractable",
    };

    private static readonly string[] SelectionFieldCandidates =
    {
        "hasSelection",
        "isSelectActive",
        "isSelecting",
        "hasSelectedInteractable",
        "HasSelectedInteractable",
        "IsGrabbing",
        "HasInteractable",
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
        "TargetInteractable",
        "SelectedInteractable",
        "Interactable",
    };

    private static readonly string[] SelectionObjectFieldCandidates =
    {
        "firstInteractableSelected",
        "selectedInteractable",
        "TargetInteractable",
        "SelectedInteractable",
        "Interactable",
    };

    private static readonly string[] SelectionMethodCandidates =
    {
        "GetOldestInteractableSelected",
    };

    private readonly List<RuntimeInteractor> _runtimeInteractors = new List<RuntimeInteractor>();
    private bool _runtimeInitialized;
    private float _lastHeartbeatTime;
    private ControlMode _lastAppliedMode = ControlMode.Disabled;
    private GovernorState _lastAppliedState = GovernorState.Active;
    private bool _lastIdleNearFar;
    private bool _lastIdlePoke;
    private bool _lastIdleGaze;

    private void Awake()
    {
        EnsureRuntimeInitialized();
    }

    private void OnEnable()
    {
        EnsureRuntimeInitialized();
        _lastHeartbeatTime = Time.unscaledTime;
        ApplyCurrentProfile(forceLog: true);
    }

    private void Update()
    {
        EnsureRuntimeInitialized();
        if (_runtimeInteractors.Count <= 0)
        {
            return;
        }

        int selectingBypassCount = ApplyCurrentProfile(forceLog: false);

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
        var state = ResolveGovernorState();
        int managedCount = 0;
        int enabledCount = 0;
        int nearFarEnabled = 0;
        int pokeEnabled = 0;
        int gazeEnabled = 0;

        for (int i = 0; i < _runtimeInteractors.Count; i++)
        {
            var entry = _runtimeInteractors[i];
            if (entry.interactorComponent == null)
            {
                continue;
            }

            managedCount++;
            bool enabled = entry.interactorComponent.enabled;
            if (!enabled)
            {
                continue;
            }

            enabledCount++;
            switch (entry.family)
            {
                case InteractorFamily.NearFar:
                    nearFarEnabled++;
                    break;
                case InteractorFamily.Poke:
                    pokeEnabled++;
                    break;
                case InteractorFamily.Gaze:
                    gazeEnabled++;
                    break;
            }
        }

        Debug.Log(
            "GOV_ACTUATOR" +
            ",event=interactor_enable_profile_heartbeat" +
            $",mode={controlMode}" +
            $",state={state}" +
            $",managed_count={managedCount}" +
            $",enabled_count={enabledCount}" +
            $",nearfar_enabled_count={nearFarEnabled}" +
            $",poke_enabled_count={pokeEnabled}" +
            $",gaze_enabled_count={gazeEnabled}" +
            $",bypass_selecting_count={selectingBypassCount}" +
            $",target_nearfar={ResolveNearFarEnabled(state)}" +
            $",target_poke={ResolvePokeEnabled(state)}" +
            $",target_gaze={ResolveGazeEnabled(state)}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void OnDisable()
    {
        if (!restoreOriginalValuesOnDisable)
        {
            return;
        }

        for (int i = 0; i < _runtimeInteractors.Count; i++)
        {
            var entry = _runtimeInteractors[i];
            if (entry.interactorComponent != null)
            {
                entry.interactorComponent.enabled = entry.originalEnabled;
            }
        }
    }

    private int ApplyCurrentProfile(bool forceLog)
    {
        var state = ResolveGovernorState();
        bool enableNearFar = ResolveNearFarEnabled(state);
        bool enablePoke = ResolvePokeEnabled(state);
        bool enableGaze = ResolveGazeEnabled(state);
        int selectingBypassCount = 0;

        for (int i = 0; i < _runtimeInteractors.Count; i++)
        {
            var entry = _runtimeInteractors[i];
            if (entry.interactorComponent == null)
            {
                continue;
            }

            bool shouldEnable = entry.family switch
            {
                InteractorFamily.NearFar => enableNearFar,
                InteractorFamily.Poke => enablePoke,
                InteractorFamily.Gaze => enableGaze,
                _ => true,
            };

            bool selecting =
                bypassWhenInteractorSelecting &&
                entry.isSelectingAccessor != null &&
                entry.isSelectingAccessor();

            if (selecting && !shouldEnable)
            {
                selectingBypassCount++;
                entry.interactorComponent.enabled = true;
                continue;
            }

            entry.interactorComponent.enabled = shouldEnable;
        }

        bool changed =
            forceLog ||
            controlMode != _lastAppliedMode ||
            state != _lastAppliedState ||
            enableNearFar != _lastIdleNearFar ||
            enablePoke != _lastIdlePoke ||
            enableGaze != _lastIdleGaze;

        if (changed && emitActuatorLogs)
        {
            Debug.Log(
                "GOV_ACTUATOR" +
                ",event=interactor_enable_profile_apply" +
                $",mode={controlMode}" +
                $",state={state}" +
                $",target_nearfar={enableNearFar}" +
                $",target_poke={enablePoke}" +
                $",target_gaze={enableGaze}" +
                $",bypass_selecting_count={selectingBypassCount}" +
                $",managed_count={_runtimeInteractors.Count}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
        }

        _lastAppliedMode = controlMode;
        _lastAppliedState = state;
        _lastIdleNearFar = enableNearFar;
        _lastIdlePoke = enablePoke;
        _lastIdleGaze = enableGaze;
        return selectingBypassCount;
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
        var seen = new HashSet<MonoBehaviour>();

        if (governedInteractors.Count > 0)
        {
            for (int i = 0; i < governedInteractors.Count; i++)
            {
                var source = governedInteractors[i];
                if (source == null || source.interactorComponent == null)
                {
                    continue;
                }

                AddRuntimeInteractor(source.interactorComponent, source.family, source.label, seen);
            }
        }
        else if (autoDiscoverInteractorsIfListEmpty)
        {
            DiscoverFamily<NearFarInteractor>(InteractorFamily.NearFar, seen);
            DiscoverFamily<XRPokeInteractor>(InteractorFamily.Poke, seen);
            DiscoverFamily<XRGazeInteractor>(InteractorFamily.Gaze, seen);

            DiscoverFamilyByTypeName("Oculus.Interaction.HandGrabInteractor", InteractorFamily.NearFar, seen);
            DiscoverFamilyByTypeName("Oculus.Interaction.TouchHandGrabInteractor", InteractorFamily.NearFar, seen);
            DiscoverFamilyByTypeName("Oculus.Interaction.DistanceHandGrabInteractor", InteractorFamily.NearFar, seen);
            DiscoverFamilyByTypeName("Oculus.Interaction.HandGrabUseInteractor", InteractorFamily.Poke, seen);
            DiscoverFamilyByTypeName("Oculus.Interaction.RayInteractor", InteractorFamily.Gaze, seen);
        }

        _runtimeInitialized = true;
    }

    private void DiscoverFamily<T>(InteractorFamily family, HashSet<MonoBehaviour> seen) where T : MonoBehaviour
    {
        var discovered = FindObjectsOfType<T>(includeInactive: false);
        for (int i = 0; i < discovered.Length; i++)
        {
            AddRuntimeInteractor(discovered[i], family, discovered[i].gameObject.name, seen);
        }
    }

    private void DiscoverFamilyByTypeName(string fullTypeName, InteractorFamily family, HashSet<MonoBehaviour> seen)
    {
        Type type = ResolveType(fullTypeName);
        if (type == null || !typeof(MonoBehaviour).IsAssignableFrom(type))
        {
            return;
        }

        var discovered = FindObjectsOfType(type, includeInactive: false);
        for (int i = 0; i < discovered.Length; i++)
        {
            if (discovered[i] is not MonoBehaviour behaviour)
            {
                continue;
            }

            AddRuntimeInteractor(behaviour, family, behaviour.gameObject.name, seen);
        }
    }

    private void AddRuntimeInteractor(MonoBehaviour interactorComponent, InteractorFamily family, string label, HashSet<MonoBehaviour> seen)
    {
        if (interactorComponent == null || !seen.Add(interactorComponent))
        {
            return;
        }

        _runtimeInteractors.Add(new RuntimeInteractor
        {
            label = string.IsNullOrWhiteSpace(label) ? interactorComponent.gameObject.name : label.Trim(),
            interactorComponent = interactorComponent,
            family = family,
            originalEnabled = interactorComponent.enabled,
            isSelectingAccessor = BuildSelectionAccessor(interactorComponent),
        });
    }

    private GovernorState ResolveGovernorState()
    {
        if (controlMode != ControlMode.Auto)
        {
            return controlMode == ControlMode.ForceReduced ? GovernorState.Idle : GovernorState.Active;
        }

        if (protocolRunner == null)
        {
            return GovernorState.Active;
        }

        return ParseGovernorState(protocolRunner.CurrentGovernorState);
    }

    private bool ResolveNearFarEnabled(GovernorState state)
    {
        return ResolveFamilyEnabled(state, idleEnableNearFar, approachEnableNearFar, activeEnableNearFar);
    }

    private bool ResolvePokeEnabled(GovernorState state)
    {
        return ResolveFamilyEnabled(state, idleEnablePoke, approachEnablePoke, activeEnablePoke);
    }

    private bool ResolveGazeEnabled(GovernorState state)
    {
        return ResolveFamilyEnabled(state, idleEnableGaze, approachEnableGaze, activeEnableGaze);
    }

    private bool ResolveFamilyEnabled(GovernorState state, bool idleValue, bool approachValue, bool activeValue)
    {
        switch (controlMode)
        {
            case ControlMode.ForceReduced:
                return idleValue;
            case ControlMode.ForceFull:
                return activeValue;
            case ControlMode.Disabled:
                return true;
            case ControlMode.Auto:
                return state switch
                {
                    GovernorState.Idle => idleValue,
                    GovernorState.Approach => approachValue,
                    _ => activeValue,
                };
            default:
                return activeValue;
        }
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

    private static Type ResolveType(string fullTypeName)
    {
        if (string.IsNullOrWhiteSpace(fullTypeName))
        {
            return null;
        }

        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (int i = 0; i < assemblies.Length; i++)
        {
            var assembly = assemblies[i];
            if (assembly == null)
            {
                continue;
            }

            var type = assembly.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
            if (type != null)
            {
                return type;
            }
        }

        return Type.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
    }

    private static Func<bool> BuildSelectionAccessor(MonoBehaviour component)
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
                    return HasAnyEntry(prop.GetValue(component));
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
                    return HasAnyEntry(field.GetValue(component));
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
