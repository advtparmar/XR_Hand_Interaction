using System;
using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;
using UnityEngine.XR.Hands.Samples.VisualizerSample;

[DisallowMultipleComponent]
public class HandVisualPolicyActuator : MonoBehaviour
{
    public enum ControlMode
    {
        Disabled = 0,
        ForceMinimal = 1,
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
    private sealed class GovernedVisualizer
    {
        public string label = "";
        public HandVisualizer handVisualizer;
        public HandVisual metaHandVisual;
    }

    [Serializable]
    private sealed class GovernedRenderer
    {
        public string label = "";
        public Renderer renderer;
    }

    private sealed class RuntimeVisualizer
    {
        public string label;
        public HandVisualizer handVisualizer;
        public HandVisual metaHandVisual;
        public bool originalDrawMeshes;
        public bool originalForceOffVisibility;
    }

    private sealed class RuntimeRenderer
    {
        public string label;
        public Renderer renderer;
        public bool originalEnabled;
    }

    [Header("Dependencies")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private List<GovernedVisualizer> governedVisualizers = new List<GovernedVisualizer>();
    [SerializeField] private bool autoDiscoverVisualizersIfListEmpty = true;
    [SerializeField] private List<GovernedRenderer> governedAuxiliaryRenderers = new List<GovernedRenderer>();
    [SerializeField] private bool autoDiscoverPinchPointersIfListEmpty = true;

    [Header("Control")]
    [SerializeField] private ControlMode controlMode = ControlMode.ForceFull;
    [SerializeField] private bool idleDrawMeshes = false;
    [SerializeField] private bool approachDrawMeshes = true;
    [SerializeField] private bool activeDrawMeshes = true;
    [SerializeField] private bool idleShowAuxiliaryRenderers = false;
    [SerializeField] private bool approachShowAuxiliaryRenderers = true;
    [SerializeField] private bool activeShowAuxiliaryRenderers = true;
    [SerializeField] private bool restoreOriginalValuesOnDisable = true;

    [Header("Telemetry")]
    [SerializeField] private bool emitActuatorLogs = true;
    [SerializeField, Min(0.2f)] private float heartbeatIntervalSeconds = 1f;

    private readonly List<RuntimeVisualizer> _runtimeVisualizers = new List<RuntimeVisualizer>();
    private readonly List<RuntimeRenderer> _runtimeAuxiliaryRenderers = new List<RuntimeRenderer>();
    private bool _runtimeInitialized;
    private float _lastHeartbeatTime;
    private ControlMode _lastAppliedMode = ControlMode.Disabled;
    private GovernorState _lastAppliedState = GovernorState.Active;
    private bool _lastAppliedDrawMeshes = true;
    private bool _lastAppliedShowAuxiliary = true;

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
        if (_runtimeVisualizers.Count <= 0 && _runtimeAuxiliaryRenderers.Count <= 0)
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
        var state = ResolveGovernorState();
        int managedVisualizerCount = 0;
        int drawMeshEnabledCount = 0;
        int managedAuxiliaryRendererCount = 0;
        int auxiliaryRendererEnabledCount = 0;

        for (int i = 0; i < _runtimeVisualizers.Count; i++)
        {
            var entry = _runtimeVisualizers[i];
            if (entry.handVisualizer != null)
            {
                managedVisualizerCount++;
                if (entry.handVisualizer.drawMeshes)
                {
                    drawMeshEnabledCount++;
                }

                continue;
            }

            if (entry.metaHandVisual != null)
            {
                managedVisualizerCount++;
                if (!entry.metaHandVisual.ForceOffVisibility)
                {
                    drawMeshEnabledCount++;
                }
            }
        }

        for (int i = 0; i < _runtimeAuxiliaryRenderers.Count; i++)
        {
            var entry = _runtimeAuxiliaryRenderers[i];
            if (entry.renderer == null)
            {
                continue;
            }

            managedAuxiliaryRendererCount++;
            if (entry.renderer.enabled)
            {
                auxiliaryRendererEnabledCount++;
            }
        }

        Debug.Log(
            "GOV_ACTUATOR" +
            ",event=hand_visual_policy_heartbeat" +
            $",mode={controlMode}" +
            $",state={state}" +
            $",target_draw_meshes={ResolveDrawMeshes(state)}" +
            $",target_show_auxiliary={ResolveShowAuxiliaryRenderers(state)}" +
            $",managed_visualizer_count={managedVisualizerCount}" +
            $",draw_mesh_enabled_count={drawMeshEnabledCount}" +
            $",managed_auxiliary_renderer_count={managedAuxiliaryRendererCount}" +
            $",auxiliary_renderer_enabled_count={auxiliaryRendererEnabledCount}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void OnDisable()
    {
        if (!restoreOriginalValuesOnDisable)
        {
            return;
        }

        for (int i = 0; i < _runtimeVisualizers.Count; i++)
        {
            var entry = _runtimeVisualizers[i];
            if (entry.handVisualizer != null)
            {
                entry.handVisualizer.drawMeshes = entry.originalDrawMeshes;
            }

            if (entry.metaHandVisual != null)
            {
                entry.metaHandVisual.ForceOffVisibility = entry.originalForceOffVisibility;
            }
        }

        for (int i = 0; i < _runtimeAuxiliaryRenderers.Count; i++)
        {
            var entry = _runtimeAuxiliaryRenderers[i];
            if (entry.renderer != null)
            {
                entry.renderer.enabled = entry.originalEnabled;
            }
        }
    }

    private void ApplyCurrentPolicy(bool forceLog)
    {
        var state = ResolveGovernorState();
        bool drawMeshes = ResolveDrawMeshes(state);
        bool showAuxiliaryRenderers = ResolveShowAuxiliaryRenderers(state);

        for (int i = 0; i < _runtimeVisualizers.Count; i++)
        {
            var entry = _runtimeVisualizers[i];
            if (entry.handVisualizer != null)
            {
                entry.handVisualizer.drawMeshes = drawMeshes;
            }

            if (entry.metaHandVisual != null)
            {
                entry.metaHandVisual.ForceOffVisibility = !drawMeshes;
            }
        }

        for (int i = 0; i < _runtimeAuxiliaryRenderers.Count; i++)
        {
            var entry = _runtimeAuxiliaryRenderers[i];
            if (entry.renderer == null)
            {
                continue;
            }

            entry.renderer.enabled = showAuxiliaryRenderers;
        }

        bool changed =
            forceLog ||
            controlMode != _lastAppliedMode ||
            state != _lastAppliedState ||
            drawMeshes != _lastAppliedDrawMeshes ||
            showAuxiliaryRenderers != _lastAppliedShowAuxiliary;

        if (changed && emitActuatorLogs)
        {
            Debug.Log(
                "GOV_ACTUATOR" +
                ",event=hand_visual_policy_apply" +
                $",mode={controlMode}" +
                $",state={state}" +
                $",target_draw_meshes={drawMeshes}" +
                $",target_show_auxiliary={showAuxiliaryRenderers}" +
                $",managed_visualizer_count={_runtimeVisualizers.Count}" +
                $",managed_auxiliary_renderer_count={_runtimeAuxiliaryRenderers.Count}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
        }

        _lastAppliedMode = controlMode;
        _lastAppliedState = state;
        _lastAppliedDrawMeshes = drawMeshes;
        _lastAppliedShowAuxiliary = showAuxiliaryRenderers;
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

        _runtimeVisualizers.Clear();
        var seenHandVisualizers = new HashSet<HandVisualizer>();
        var seenMetaHandVisuals = new HashSet<HandVisual>();

        if (governedVisualizers.Count > 0)
        {
            for (int i = 0; i < governedVisualizers.Count; i++)
            {
                var source = governedVisualizers[i];
                if (source == null)
                {
                    continue;
                }

                AddRuntimeVisualizer(source.handVisualizer, source.label, seenHandVisualizers);
                AddRuntimeVisualizer(source.metaHandVisual, source.label, seenMetaHandVisuals);
            }
        }
        else if (autoDiscoverVisualizersIfListEmpty)
        {
            var discoveredVisualizers = FindObjectsOfType<HandVisualizer>(includeInactive: false);
            for (int i = 0; i < discoveredVisualizers.Length; i++)
            {
                AddRuntimeVisualizer(discoveredVisualizers[i], discoveredVisualizers[i].gameObject.name, seenHandVisualizers);
            }

            var discoveredMetaVisualizers = FindObjectsOfType<HandVisual>(includeInactive: false);
            for (int i = 0; i < discoveredMetaVisualizers.Length; i++)
            {
                AddRuntimeVisualizer(discoveredMetaVisualizers[i], discoveredMetaVisualizers[i].gameObject.name, seenMetaHandVisuals);
            }
        }

        _runtimeAuxiliaryRenderers.Clear();
        var seenRenderers = new HashSet<Renderer>();
        if (governedAuxiliaryRenderers.Count > 0)
        {
            for (int i = 0; i < governedAuxiliaryRenderers.Count; i++)
            {
                var source = governedAuxiliaryRenderers[i];
                if (source == null || source.renderer == null)
                {
                    continue;
                }

                AddRuntimeRenderer(source.renderer, source.label, seenRenderers);
            }
        }
        else if (autoDiscoverPinchPointersIfListEmpty)
        {
            var discoveredRenderers = FindObjectsOfType<Renderer>(includeInactive: true);
            for (int i = 0; i < discoveredRenderers.Length; i++)
            {
                var renderer = discoveredRenderers[i];
                if (!LooksLikeAuxiliaryHandRenderer(renderer))
                {
                    continue;
                }

                AddRuntimeRenderer(renderer, renderer.gameObject.name, seenRenderers);
            }
        }

        _runtimeInitialized = true;
    }

    private void AddRuntimeVisualizer(HandVisualizer handVisualizer, string label, HashSet<HandVisualizer> seen)
    {
        if (handVisualizer == null || !seen.Add(handVisualizer))
        {
            return;
        }

        _runtimeVisualizers.Add(new RuntimeVisualizer
        {
            label = string.IsNullOrWhiteSpace(label) ? handVisualizer.gameObject.name : label.Trim(),
            handVisualizer = handVisualizer,
            metaHandVisual = null,
            originalDrawMeshes = handVisualizer.drawMeshes,
            originalForceOffVisibility = false,
        });
    }

    private void AddRuntimeVisualizer(HandVisual metaHandVisual, string label, HashSet<HandVisual> seen)
    {
        if (metaHandVisual == null || !seen.Add(metaHandVisual))
        {
            return;
        }

        _runtimeVisualizers.Add(new RuntimeVisualizer
        {
            label = string.IsNullOrWhiteSpace(label) ? metaHandVisual.gameObject.name : label.Trim(),
            handVisualizer = null,
            metaHandVisual = metaHandVisual,
            originalDrawMeshes = !metaHandVisual.ForceOffVisibility,
            originalForceOffVisibility = metaHandVisual.ForceOffVisibility,
        });
    }

    private void AddRuntimeRenderer(Renderer renderer, string label, HashSet<Renderer> seen)
    {
        if (renderer == null || !seen.Add(renderer))
        {
            return;
        }

        _runtimeAuxiliaryRenderers.Add(new RuntimeRenderer
        {
            label = string.IsNullOrWhiteSpace(label) ? renderer.gameObject.name : label.Trim(),
            renderer = renderer,
            originalEnabled = renderer.enabled,
        });
    }

    private GovernorState ResolveGovernorState()
    {
        if (controlMode != ControlMode.Auto)
        {
            return controlMode == ControlMode.ForceMinimal ? GovernorState.Idle : GovernorState.Active;
        }

        if (protocolRunner == null)
        {
            return GovernorState.Active;
        }

        return ParseGovernorState(protocolRunner.CurrentGovernorState);
    }

    private bool ResolveDrawMeshes(GovernorState state)
    {
        switch (controlMode)
        {
            case ControlMode.ForceMinimal:
                return idleDrawMeshes;
            case ControlMode.ForceFull:
                return activeDrawMeshes;
            case ControlMode.Disabled:
                return GetOriginalDrawMeshesFallback();
            case ControlMode.Auto:
                switch (state)
                {
                    case GovernorState.Idle:
                        return idleDrawMeshes;
                    case GovernorState.Approach:
                        return approachDrawMeshes;
                    default:
                        return activeDrawMeshes;
                }
            default:
                return activeDrawMeshes;
        }
    }

    private bool ResolveShowAuxiliaryRenderers(GovernorState state)
    {
        switch (controlMode)
        {
            case ControlMode.ForceMinimal:
                return idleShowAuxiliaryRenderers;
            case ControlMode.ForceFull:
                return activeShowAuxiliaryRenderers;
            case ControlMode.Disabled:
                return GetOriginalAuxiliaryEnabledFallback();
            case ControlMode.Auto:
                switch (state)
                {
                    case GovernorState.Idle:
                        return idleShowAuxiliaryRenderers;
                    case GovernorState.Approach:
                        return approachShowAuxiliaryRenderers;
                    default:
                        return activeShowAuxiliaryRenderers;
                }
            default:
                return activeShowAuxiliaryRenderers;
        }
    }

    private bool GetOriginalDrawMeshesFallback()
    {
        for (int i = 0; i < _runtimeVisualizers.Count; i++)
        {
            var entry = _runtimeVisualizers[i];
            if (entry.handVisualizer != null)
            {
                return entry.originalDrawMeshes;
            }

            if (entry.metaHandVisual != null)
            {
                return !entry.originalForceOffVisibility;
            }
        }

        return activeDrawMeshes;
    }

    private bool GetOriginalAuxiliaryEnabledFallback()
    {
        for (int i = 0; i < _runtimeAuxiliaryRenderers.Count; i++)
        {
            if (_runtimeAuxiliaryRenderers[i].renderer != null)
            {
                return _runtimeAuxiliaryRenderers[i].originalEnabled;
            }
        }

        return activeShowAuxiliaryRenderers;
    }

    private static bool LooksLikeAuxiliaryHandRenderer(Renderer renderer)
    {
        if (renderer == null)
        {
            return false;
        }

        string name = renderer.gameObject.name;
        if (name.StartsWith("Pinch_Pointer_LOD", StringComparison.Ordinal))
        {
            return true;
        }

        bool nameMatches =
            name.IndexOf("Reticle", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Cursor", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Pointer", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Ray", StringComparison.OrdinalIgnoreCase) >= 0;

        if (!nameMatches)
        {
            return false;
        }

        string path = GetHierarchyPath(renderer.transform);
        return
            path.IndexOf("OVRCameraRig", StringComparison.OrdinalIgnoreCase) >= 0 ||
            path.IndexOf("XR Origin Hands", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string GetHierarchyPath(Transform target)
    {
        if (target == null)
        {
            return string.Empty;
        }

        var segments = new List<string>(8);
        var current = target;
        while (current != null)
        {
            segments.Add(current.name);
            current = current.parent;
        }

        segments.Reverse();
        return string.Join("/", segments);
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
