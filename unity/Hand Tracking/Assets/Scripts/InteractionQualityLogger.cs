using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[DisallowMultipleComponent]
public class InteractionQualityLogger : MonoBehaviour
{
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private bool autoDiscoverInteractables = true;
    [SerializeField] private bool includeHoverEvents = false;
    [SerializeField, Min(0.2f)] private float attemptTimeoutSeconds = 8f;
    [SerializeField] private bool logDiscoverySummary = true;
    [SerializeField] private string qualityVersion = "v1";

    private struct AttemptState
    {
        public long startUtcMs;
        public long startElapsedMs;
        public string phaseName;
        public int phaseIndex;
        public string targetName;
        public string interactorName;
        public string governorState;
    }

    private readonly List<XRBaseInteractable> _subscribedInteractables = new List<XRBaseInteractable>();
    private readonly Dictionary<string, AttemptState> _openAttempts = new Dictionary<string, AttemptState>();

    private bool _lastRunning;
    private int _lastPhaseIndex = int.MinValue;
    private string _sessionId = "none";
    private long _sessionStartUtcMs;

    public void ConfigureFromRunner(TrialProtocolRunner runner)
    {
        protocolRunner = runner;
    }

    private void Awake()
    {
        if (protocolRunner == null)
        {
            protocolRunner = GetComponent<TrialProtocolRunner>();
        }
    }

    private void OnEnable()
    {
        if (autoDiscoverInteractables)
        {
            RefreshInteractableSubscriptions();
        }
    }

    private void Start()
    {
        if (autoDiscoverInteractables && _subscribedInteractables.Count <= 0)
        {
            RefreshInteractableSubscriptions();
        }
    }

    private void OnDisable()
    {
        FlushOpenAttempts("logger_disable");
        UnsubscribeAll();
    }

    private void Update()
    {
        var running = protocolRunner != null && protocolRunner.IsProtocolRunning;
        var phaseIndex = protocolRunner != null ? protocolRunner.CurrentPhaseIndex : -1;

        if (running && !_lastRunning)
        {
            _sessionStartUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _sessionId = $"{_sessionStartUtcMs}";
            _lastPhaseIndex = phaseIndex;
        }
        else if (!running && _lastRunning)
        {
            FlushOpenAttempts("trial_end");
        }
        else if (running && _lastPhaseIndex != int.MinValue && phaseIndex != _lastPhaseIndex)
        {
            FlushOpenAttempts("phase_change");
        }

        if (running)
        {
            ExpireTimedOutAttempts();
        }

        _lastRunning = running;
        _lastPhaseIndex = phaseIndex;
    }

    [ContextMenu("Refresh Interactable Subscriptions")]
    public void RefreshInteractableSubscriptions()
    {
        UnsubscribeAll();

        var interactables = FindObjectsOfType<XRBaseInteractable>(includeInactive: false);
        for (int i = 0; i < interactables.Length; i++)
        {
            var interactable = interactables[i];
            if (interactable == null)
            {
                continue;
            }

            Subscribe(interactable);
        }

        if (logDiscoverySummary)
        {
            LogQuality(
                eventName: "discovery_summary",
                targetName: "none",
                interactorName: "none",
                success: -1,
                latencyMs: -1,
                errorCode: $"count={_subscribedInteractables.Count}",
                allowOutsideProtocol: true);
        }
    }

    private void Subscribe(XRBaseInteractable interactable)
    {
        if (interactable == null)
        {
            return;
        }

        if (_subscribedInteractables.Contains(interactable))
        {
            return;
        }

        interactable.selectEntered.AddListener(OnSelectEntered);
        interactable.selectExited.AddListener(OnSelectExited);
        interactable.activated.AddListener(OnActivated);
        interactable.deactivated.AddListener(OnDeactivated);

        if (includeHoverEvents)
        {
            interactable.hoverEntered.AddListener(OnHoverEntered);
            interactable.hoverExited.AddListener(OnHoverExited);
        }

        _subscribedInteractables.Add(interactable);
    }

    private void UnsubscribeAll()
    {
        for (int i = 0; i < _subscribedInteractables.Count; i++)
        {
            var interactable = _subscribedInteractables[i];
            if (interactable == null)
            {
                continue;
            }

            interactable.selectEntered.RemoveListener(OnSelectEntered);
            interactable.selectExited.RemoveListener(OnSelectExited);
            interactable.activated.RemoveListener(OnActivated);
            interactable.deactivated.RemoveListener(OnDeactivated);

            if (includeHoverEvents)
            {
                interactable.hoverEntered.RemoveListener(OnHoverEntered);
                interactable.hoverExited.RemoveListener(OnHoverExited);
            }
        }

        _subscribedInteractables.Clear();
    }

    private void OnHoverEntered(HoverEnterEventArgs args)
    {
        if (!includeHoverEvents)
        {
            return;
        }

        var targetName = GetObjectName(args?.interactableObject as UnityEngine.Object);
        var interactorName = GetObjectName(args?.interactorObject as UnityEngine.Object);
        LogQuality("hover_enter", targetName, interactorName, -1, -1, "none");
    }

    private void OnHoverExited(HoverExitEventArgs args)
    {
        if (!includeHoverEvents)
        {
            return;
        }

        var targetName = GetObjectName(args?.interactableObject as UnityEngine.Object);
        var interactorName = GetObjectName(args?.interactorObject as UnityEngine.Object);
        LogQuality("hover_exit", targetName, interactorName, -1, -1, "none");
    }

    private void OnActivated(ActivateEventArgs args)
    {
        var targetName = GetObjectName(args?.interactableObject as UnityEngine.Object);
        var interactorName = GetObjectName(args?.interactorObject as UnityEngine.Object);
        LogQuality("activate", targetName, interactorName, 1, -1, "none");
    }

    private void OnDeactivated(DeactivateEventArgs args)
    {
        var targetName = GetObjectName(args?.interactableObject as UnityEngine.Object);
        var interactorName = GetObjectName(args?.interactorObject as UnityEngine.Object);
        LogQuality("deactivate", targetName, interactorName, 1, -1, "none");
    }

    private void OnSelectEntered(SelectEnterEventArgs args)
    {
        var targetObject = args?.interactableObject as UnityEngine.Object;
        var interactorObject = args?.interactorObject as UnityEngine.Object;
        var targetName = GetObjectName(targetObject);
        var interactorName = GetObjectName(interactorObject);
        var key = BuildAttemptKey(targetObject, interactorObject);
        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var elapsedMs = protocolRunner != null ? protocolRunner.CurrentElapsedMs : 0L;

        if (_openAttempts.TryGetValue(key, out var previous))
        {
            var staleLatencyMs = Math.Max(0, utcMs - previous.startUtcMs);
            LogQuality("attempt_abort", previous.targetName, previous.interactorName, 0, staleLatencyMs, "reentered");
        }

        _openAttempts[key] = new AttemptState
        {
            startUtcMs = utcMs,
            startElapsedMs = elapsedMs,
            phaseName = protocolRunner != null ? protocolRunner.CurrentPhaseName : "none",
            phaseIndex = protocolRunner != null ? protocolRunner.CurrentPhaseIndex : -1,
            targetName = targetName,
            interactorName = interactorName,
            governorState = protocolRunner != null ? protocolRunner.CurrentGovernorState : "none",
        };

        LogQuality("attempt_start", targetName, interactorName, -1, 0, "none");
        LogQuality("select_enter", targetName, interactorName, 1, -1, "none");
    }

    private void OnSelectExited(SelectExitEventArgs args)
    {
        var targetObject = args?.interactableObject as UnityEngine.Object;
        var interactorObject = args?.interactorObject as UnityEngine.Object;
        var targetName = GetObjectName(targetObject);
        var interactorName = GetObjectName(interactorObject);
        var key = BuildAttemptKey(targetObject, interactorObject);
        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        if (_openAttempts.TryGetValue(key, out var attempt))
        {
            var latencyMs = Math.Max(0, utcMs - attempt.startUtcMs);
            _openAttempts.Remove(key);
            LogQuality("attempt_end", targetName, interactorName, 1, latencyMs, "none");
        }
        else
        {
            LogQuality("attempt_end", targetName, interactorName, 0, -1, "no_start");
        }

        LogQuality("select_exit", targetName, interactorName, 1, -1, "none");
    }

    private void ExpireTimedOutAttempts()
    {
        if (_openAttempts.Count <= 0)
        {
            return;
        }

        var timeoutMs = Math.Max(200L, (long)(Math.Max(0.2f, attemptTimeoutSeconds) * 1000.0f));
        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var keys = new List<string>();

        foreach (var pair in _openAttempts)
        {
            if (utcMs - pair.Value.startUtcMs >= timeoutMs)
            {
                keys.Add(pair.Key);
            }
        }

        for (int i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            if (!_openAttempts.TryGetValue(key, out var attempt))
            {
                continue;
            }

            var latencyMs = Math.Max(0, utcMs - attempt.startUtcMs);
            LogQuality("attempt_abort", attempt.targetName, attempt.interactorName, 0, latencyMs, "timeout");
            _openAttempts.Remove(key);
        }
    }

    private void FlushOpenAttempts(string reason)
    {
        if (_openAttempts.Count <= 0)
        {
            return;
        }

        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var pending = new List<AttemptState>(_openAttempts.Values);
        _openAttempts.Clear();

        for (int i = 0; i < pending.Count; i++)
        {
            var attempt = pending[i];
            var latencyMs = Math.Max(0, utcMs - attempt.startUtcMs);
            LogQuality("attempt_abort", attempt.targetName, attempt.interactorName, 0, latencyMs, reason);
        }
    }

    private void LogQuality(
        string eventName,
        string targetName,
        string interactorName,
        int success,
        long latencyMs,
        string errorCode,
        bool allowOutsideProtocol = false)
    {
        if (!allowOutsideProtocol && (protocolRunner == null || !protocolRunner.IsProtocolRunning))
        {
            return;
        }

        var utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var monoMs = (long)(Time.realtimeSinceStartupAsDouble * 1000.0);
        var elapsedMs = protocolRunner != null ? protocolRunner.CurrentElapsedMs : 0L;
        var phaseName = protocolRunner != null ? protocolRunner.CurrentPhaseName : "none";
        var phaseIndex = protocolRunner != null ? protocolRunner.CurrentPhaseIndex : -1;
        var governorState = protocolRunner != null ? protocolRunner.CurrentGovernorState : "none";
        var protocolId = protocolRunner != null ? protocolRunner.ProtocolId : "none";
        var participantId = protocolRunner != null ? protocolRunner.ParticipantId : "none";
        var conditionLabel = protocolRunner != null ? protocolRunner.ConditionLabel : "none";
        var effectiveSessionId = string.IsNullOrWhiteSpace(_sessionId) ? "none" : _sessionId;

        Debug.Log(
            "TRIAL_QUALITY" +
            $",event={Sanitize(eventName)}" +
            $",protocol={Sanitize(protocolId)}" +
            $",participant={Sanitize(participantId)}" +
            $",condition={Sanitize(conditionLabel)}" +
            $",session_id={Sanitize(effectiveSessionId)}" +
            $",phase={Sanitize(phaseName)}" +
            $",phase_index={phaseIndex}" +
            $",governor_state={Sanitize(governorState)}" +
            $",target={Sanitize(targetName)}" +
            $",interactor={Sanitize(interactorName)}" +
            $",success={success}" +
            $",latency_ms={latencyMs}" +
            $",error_code={Sanitize(errorCode)}" +
            $",active_attempts={_openAttempts.Count}" +
            $",mono_ms={monoMs}" +
            $",elapsed_ms={elapsedMs}" +
            $",utc_ms={utcMs}" +
            $",quality_version={Sanitize(qualityVersion)}"
        );
    }

    private static string BuildAttemptKey(UnityEngine.Object targetObject, UnityEngine.Object interactorObject)
    {
        var targetId = targetObject != null ? targetObject.GetInstanceID().ToString() : "none";
        var interactorId = interactorObject != null ? interactorObject.GetInstanceID().ToString() : "none";
        return $"{targetId}|{interactorId}";
    }

    private static string GetObjectName(UnityEngine.Object value)
    {
        return value != null ? value.name : "none";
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
