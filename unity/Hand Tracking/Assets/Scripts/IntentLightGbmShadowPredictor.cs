using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class IntentLightGbmShadowPredictor : MonoBehaviour
{
    private const float MissingDistanceMeters = 2.0f;
    private const float NoRecentEventMs = 5000.0f;

    [Serializable]
    private sealed class ShadowModel
    {
        public string[] labels;
        public string[] feature_names;
        public string feature_mode;
        public int[] temporal_windows_ms;
        public ShadowTree[] trees;
    }

    [Serializable]
    private sealed class ShadowTree
    {
        public int tree_index;
        public int class_index;
        public string class_label;
        public float shrinkage = 1.0f;
        public int node_count;
        public int[] is_leaf;
        public int[] feature_index;
        public float[] threshold;
        public int[] left_child;
        public int[] right_child;
        public float[] leaf_value;
        public int[] decision_code;
    }

    private enum PredictedState
    {
        Idle = 0,
        Approach = 1,
        Active = 2,
    }

    private enum OutputMode
    {
        ShadowOnly = 0,
        PublishFilteredState = 1,
    }

    private struct PredictionFrame
    {
        public long MonoMs;
        public PredictedState State;
        public double ProbIdle;
        public double ProbApproach;
        public double ProbActive;
    }

    private struct FeatureFrame
    {
        public long MonoMs;
        public float TrackedFraction;
        public float TargetFraction;
        public float BothTrackedFlag;
        public float BothHasTargetFlag;
        public float MaxSpeedMps;
        public float SpeedAbsDiffMps;
        public float SpeedBalance;
        public float MinNearestTargetDistanceM;
        public float MeanNearestTargetDistanceM;
        public float TargetDistanceAbsDiffM;
        public float MaxPositiveApproachRateMps;
        public float MinApproachRateMps;
        public float ApproachRateAbsDiffMps;
        public float MaxHandGazeAlignment;
        public float MaxTargetGazeAlignment;
        public float MaxInteractionEvidence;
        public float MaxTargetStabilitySeconds;
        public float HeadLinearSpeedMps;
        public float HeadAngularSpeedDps;
    }

    private struct WindowStats
    {
        public double TrackedFractionMean;
        public double TargetFractionMean;
        public double BothTrackedRatio;
        public double BothTargetRatio;
        public double SpeedMean;
        public double SpeedMax;
        public double SpeedStd;
        public double SpeedSlope;
        public double SpeedAbsDiffMean;
        public double SpeedBalanceMean;
        public double ApproachPosMean;
        public double ApproachPosMax;
        public double ApproachAbsDiffMean;
        public double ApproachPosRatio;
        public double InteractionMean;
        public double InteractionMax;
        public double InteractionActiveRatio;
        public double HandGazeMean;
        public double TargetGazeMean;
        public double DistanceMin;
        public double DistanceMean;
        public double HeadLinearMean;
        public double HeadLinearMax;
        public double HeadAngularMean;
        public double HeadAngularMax;
        public double TargetRecencyMs;
        public double InteractionRecencyMs;
    }

    [Header("Dependencies")]
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private TextAsset modelAsset;
    [SerializeField] private bool autoLoadModelFromResources = true;
    [SerializeField] private string modelResourcesPath = "IntentModels/lightgbm_intent_v1";

    [Header("Execution")]
    [SerializeField] private bool enableShadowInference = true;
    [SerializeField, Min(0.05f)] private float inferenceIntervalSeconds = 0.1f;
    [SerializeField] private bool emitPerSampleLogs = true;
    [SerializeField] private bool emitHeartbeatLogs = true;
    [SerializeField, Min(0.2f)] private float heartbeatIntervalSeconds = 1.0f;

    [Header("Filtered Governor Output")]
    [SerializeField] private OutputMode outputMode = OutputMode.ShadowOnly;
    [SerializeField, Min(1)] private int predictionHistorySize = 4;
    [SerializeField, Range(0.0f, 1.0f)] private float idleProbabilityThreshold = 0.60f;
    [SerializeField, Range(0.0f, 1.0f)] private float approachProbabilityThreshold = 0.50f;
    [SerializeField, Range(0.0f, 1.0f)] private float activeProbabilityThreshold = 0.55f;
    [SerializeField, Min(0.0f)] private float policyDebounceMs = 150.0f;
    [SerializeField, Min(0.0f)] private float policyMinDwellMs = 500.0f;

    private readonly List<FeatureFrame> _history = new List<FeatureFrame>(32);
    private readonly List<PredictionFrame> _predictionHistory = new List<PredictionFrame>(8);
    private readonly Dictionary<int, WindowStats> _windowStats = new Dictionary<int, WindowStats>();
    private readonly List<int> _windowList = new List<int>();
    private ShadowModel _model;
    private double[] _featureVector;
    private bool _modelLoaded;
    private bool _warnedMissingModel;
    private bool _wasProtocolRunning;
    private float _lastInferenceTime;
    private float _lastHeartbeatTime;
    private long _lastAnyTargetMonoMs = -1L;
    private long _lastInteractionMonoMs = -1L;
    private PredictedState _currentPredictedState = PredictedState.Idle;
    private PredictedState _currentFilteredState = PredictedState.Idle;
    private bool _hasPredictedState;
    private bool _hasFilteredState;
    private int _transitionCount;
    private int _filteredTransitionCount;
    private double _lastProbIdle;
    private double _lastProbApproach;
    private double _lastProbActive;
    private double _lastBufferedProbIdle;
    private double _lastBufferedProbApproach;
    private double _lastBufferedProbActive;
    private long _lastFilteredSwitchMonoMs;
    private string _lastPolicyReason = "none";

    public string CurrentPredictedState => _currentPredictedState.ToString();

    public string CurrentFilteredState => _currentFilteredState.ToString();

    private void Awake()
    {
        EnsureProtocolRunner();
        EnsureModelLoaded();
    }

    private void LateUpdate()
    {
        EnsureProtocolRunner();
        if (!enableShadowInference || protocolRunner == null)
        {
            return;
        }

        EnsureModelLoaded();
        if (!_modelLoaded)
        {
            return;
        }

        if (!protocolRunner.IsIntentObservationActive)
        {
            if (_wasProtocolRunning)
            {
                if (outputMode == OutputMode.PublishFilteredState)
                {
                    long monoMs = (long)(Time.realtimeSinceStartupAsDouble * 1000.0);
                    protocolRunner.TrySetExternalGovernorState(
                        PredictedState.Idle.ToString(),
                        "lightgbm",
                        1.0,
                        monoMs,
                        "protocol_end_hold_idle");
                }
                else
                {
                    protocolRunner.ClearExternalGovernorState("lightgbm");
                }
                ResetRuntimeState();
            }

            _wasProtocolRunning = false;
            return;
        }

        _wasProtocolRunning = protocolRunner.IsProtocolRunning;

        float now = Time.unscaledTime;
        if (now - _lastInferenceTime < Mathf.Max(0.05f, inferenceIntervalSeconds))
        {
            EmitHeartbeatIfNeeded(now);
            return;
        }

        _lastInferenceTime = now;

        if (!protocolRunner.TryGetCurrentIntentFeatureObservation(out var observation))
        {
            return;
        }

        AppendObservation(observation);
        EvaluateShadowPrediction(observation);
        EmitHeartbeatIfNeeded(now);
    }

    private void EnsureProtocolRunner()
    {
        if (protocolRunner == null)
        {
            protocolRunner = GetComponent<TrialProtocolRunner>();
        }
    }

    private void EnsureModelLoaded()
    {
        if (_modelLoaded)
        {
            return;
        }

        if (modelAsset == null && autoLoadModelFromResources && !string.IsNullOrWhiteSpace(modelResourcesPath))
        {
            modelAsset = Resources.Load<TextAsset>(modelResourcesPath);
        }

        if (modelAsset == null)
        {
            if (!_warnedMissingModel)
            {
                Debug.LogWarning($"IntentLightGbmShadowPredictor could not load model asset at Resources/{modelResourcesPath}");
                _warnedMissingModel = true;
            }
            return;
        }

        _model = JsonUtility.FromJson<ShadowModel>(modelAsset.text);
        if (!ValidateLoadedModel(_model))
        {
            Debug.LogError("IntentLightGbmShadowPredictor failed to parse a valid flattened LightGBM shadow model JSON.");
            return;
        }

        _featureVector = new double[_model.feature_names.Length];
        _windowList.Clear();
        if (_model.temporal_windows_ms != null)
        {
            for (int i = 0; i < _model.temporal_windows_ms.Length; i++)
            {
                int windowMs = Mathf.Max(1, _model.temporal_windows_ms[i]);
                if (!_windowList.Contains(windowMs))
                {
                    _windowList.Add(windowMs);
                }
            }
            _windowList.Sort();
        }

        _modelLoaded = true;
    }

    private static bool ValidateLoadedModel(ShadowModel model)
    {
        if (model == null || model.feature_names == null || model.labels == null || model.trees == null || model.trees.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < model.trees.Length; i++)
        {
            ShadowTree tree = model.trees[i];
            if (tree == null || tree.node_count <= 0 || tree.is_leaf == null || tree.feature_index == null || tree.threshold == null || tree.left_child == null || tree.right_child == null || tree.leaf_value == null || tree.decision_code == null)
            {
                return false;
            }

            int nodeCount = tree.node_count;
            if (tree.is_leaf.Length != nodeCount || tree.feature_index.Length != nodeCount || tree.threshold.Length != nodeCount || tree.left_child.Length != nodeCount || tree.right_child.Length != nodeCount || tree.leaf_value.Length != nodeCount || tree.decision_code.Length != nodeCount)
            {
                return false;
            }
        }

        return true;
    }

    private void ResetRuntimeState()
    {
        _history.Clear();
        _predictionHistory.Clear();
        _windowStats.Clear();
        _lastAnyTargetMonoMs = -1L;
        _lastInteractionMonoMs = -1L;
        _lastInferenceTime = 0.0f;
        _lastHeartbeatTime = 0.0f;
        _transitionCount = 0;
        _filteredTransitionCount = 0;
        _hasPredictedState = false;
        _hasFilteredState = false;
        _currentPredictedState = PredictedState.Idle;
        _currentFilteredState = PredictedState.Idle;
        _lastProbIdle = 0.0;
        _lastProbApproach = 0.0;
        _lastProbActive = 0.0;
        _lastBufferedProbIdle = 0.0;
        _lastBufferedProbApproach = 0.0;
        _lastBufferedProbActive = 0.0;
        _lastFilteredSwitchMonoMs = 0L;
        _lastPolicyReason = "none";
    }

    private void AppendObservation(TrialProtocolRunner.IntentFeatureObservation observation)
    {
        FeatureFrame frame = BuildFeatureFrame(observation);
        _history.Add(frame);

        if (frame.TargetFraction > 0.0f)
        {
            _lastAnyTargetMonoMs = observation.MonoMs;
        }

        if (frame.MaxInteractionEvidence > 0.05f)
        {
            _lastInteractionMonoMs = observation.MonoMs;
        }

        int maxWindowMs = _windowList.Count > 0 ? _windowList[_windowList.Count - 1] : 1000;
        while (_history.Count > 0 && observation.MonoMs - _history[0].MonoMs > maxWindowMs)
        {
            _history.RemoveAt(0);
        }
    }

    private FeatureFrame BuildFeatureFrame(TrialProtocolRunner.IntentFeatureObservation observation)
    {
        float leftDistance = observation.LeftHasTarget ? observation.LeftNearestTargetDistanceM : MissingDistanceMeters;
        float rightDistance = observation.RightHasTarget ? observation.RightNearestTargetDistanceM : MissingDistanceMeters;
        float leftApproachPositive = Mathf.Max(0.0f, observation.LeftApproachRateMps);
        float rightApproachPositive = Mathf.Max(0.0f, observation.RightApproachRateMps);
        float speedAbsDiff = Mathf.Abs(observation.LeftSpeedMps - observation.RightSpeedMps);
        float speedBalance = speedAbsDiff / Mathf.Max(observation.LeftSpeedMps + observation.RightSpeedMps, 1e-4f);

        return new FeatureFrame
        {
            MonoMs = observation.MonoMs,
            TrackedFraction = 0.5f * ((observation.LeftTracked ? 1.0f : 0.0f) + (observation.RightTracked ? 1.0f : 0.0f)),
            TargetFraction = 0.5f * ((observation.LeftHasTarget ? 1.0f : 0.0f) + (observation.RightHasTarget ? 1.0f : 0.0f)),
            BothTrackedFlag = observation.LeftTracked && observation.RightTracked ? 1.0f : 0.0f,
            BothHasTargetFlag = observation.LeftHasTarget && observation.RightHasTarget ? 1.0f : 0.0f,
            MaxSpeedMps = observation.MaxSpeedMps,
            SpeedAbsDiffMps = speedAbsDiff,
            SpeedBalance = speedBalance,
            MinNearestTargetDistanceM = Mathf.Min(leftDistance, rightDistance),
            MeanNearestTargetDistanceM = 0.5f * (leftDistance + rightDistance),
            TargetDistanceAbsDiffM = Mathf.Abs(leftDistance - rightDistance),
            MaxPositiveApproachRateMps = Mathf.Max(leftApproachPositive, rightApproachPositive),
            MinApproachRateMps = Mathf.Min(observation.LeftApproachRateMps, observation.RightApproachRateMps),
            ApproachRateAbsDiffMps = Mathf.Abs(observation.LeftApproachRateMps - observation.RightApproachRateMps),
            MaxHandGazeAlignment = Mathf.Max(observation.LeftHandGazeAlignment, observation.RightHandGazeAlignment),
            MaxTargetGazeAlignment = Mathf.Max(observation.LeftTargetGazeAlignment, observation.RightTargetGazeAlignment),
            MaxInteractionEvidence = Mathf.Max(observation.LeftInteractionEvidence, observation.RightInteractionEvidence),
            MaxTargetStabilitySeconds = Mathf.Max(observation.LeftTargetStabilitySeconds, observation.RightTargetStabilitySeconds),
            HeadLinearSpeedMps = observation.HeadLinearSpeedMps,
            HeadAngularSpeedDps = observation.HeadAngularSpeedDps,
        };
    }

    private void EvaluateShadowPrediction(TrialProtocolRunner.IntentFeatureObservation observation)
    {
        FeatureFrame currentFrame = _history[_history.Count - 1];
        BuildWindowStats(observation.MonoMs);
        FillFeatureVector(currentFrame, observation.MonoMs);

        double[] scores = new double[_model.labels.Length];
        for (int i = 0; i < _model.trees.Length; i++)
        {
            ShadowTree tree = _model.trees[i];
            // LightGBM dump_model leaf_value is already shrinkage-scaled.
            double value = EvaluateTree(tree);
            scores[tree.class_index] += value;
        }

        double[] probabilities = Softmax(scores);
        PredictedState predictedState = (PredictedState)ArgMax(probabilities);

        if (_hasPredictedState && predictedState != _currentPredictedState)
        {
            _transitionCount++;
        }

        _currentPredictedState = predictedState;
        _hasPredictedState = true;
        _lastProbIdle = probabilities.Length > 0 ? probabilities[0] : 0.0;
        _lastProbApproach = probabilities.Length > 1 ? probabilities[1] : 0.0;
        _lastProbActive = probabilities.Length > 2 ? probabilities[2] : 0.0;
        UpdateFilteredPolicy(observation, predictedState);

        if (!emitPerSampleLogs)
        {
            return;
        }

        TrialProtocolRunner.LogCompactMessage(
            "SHADOW_INTENT_MODEL" +
            ",event=sample" +
            ",model=lightgbm_v1" +
            $",protocol={TrialProtocolRunner.SanitizeLogValue(protocolRunner.ProtocolId)}" +
            $",participant={TrialProtocolRunner.SanitizeLogValue(protocolRunner.ParticipantId)}" +
            $",condition={TrialProtocolRunner.SanitizeLogValue(protocolRunner.ConditionLabel)}" +
            $",phase={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentPhaseName)}" +
            $",phase_index={protocolRunner.CurrentPhaseIndex}" +
            $",governor_state={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentGovernorState)}" +
            $",governor_source={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentGovernorStateSource)}" +
            $",heuristic_state={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentHeuristicGovernorState)}" +
            $",predicted_state={predictedState}" +
            $",filtered_state={_currentFilteredState}" +
            $",prob_idle={_lastProbIdle:F6}" +
            $",prob_approach={_lastProbApproach:F6}" +
            $",prob_active={_lastProbActive:F6}" +
            $",buffer_prob_idle={_lastBufferedProbIdle:F6}" +
            $",buffer_prob_approach={_lastBufferedProbApproach:F6}" +
            $",buffer_prob_active={_lastBufferedProbActive:F6}" +
            $",policy_reason={TrialProtocolRunner.SanitizeLogValue(_lastPolicyReason)}" +
            $",max_intent_proxy={observation.MaxIntentProxy:F4}" +
            $",max_speed_mps={observation.MaxSpeedMps:F4}" +
            $",mono_ms={observation.MonoMs}" +
            $",elapsed_ms={observation.ElapsedMs}");
    }

    private void EmitHeartbeatIfNeeded(float now)
    {
        if (!emitHeartbeatLogs || !_hasPredictedState)
        {
            return;
        }

        if (now - _lastHeartbeatTime < Mathf.Max(0.2f, heartbeatIntervalSeconds))
        {
            return;
        }

        _lastHeartbeatTime = now;
        TrialProtocolRunner.LogCompactMessage(
            "SHADOW_INTENT_MODEL" +
            ",event=heartbeat" +
            ",model=lightgbm_v1" +
            $",protocol={TrialProtocolRunner.SanitizeLogValue(protocolRunner.ProtocolId)}" +
            $",participant={TrialProtocolRunner.SanitizeLogValue(protocolRunner.ParticipantId)}" +
            $",condition={TrialProtocolRunner.SanitizeLogValue(protocolRunner.ConditionLabel)}" +
            $",phase={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentPhaseName)}" +
            $",phase_index={protocolRunner.CurrentPhaseIndex}" +
            $",governor_state={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentGovernorState)}" +
            $",governor_source={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentGovernorStateSource)}" +
            $",heuristic_state={TrialProtocolRunner.SanitizeLogValue(protocolRunner.CurrentHeuristicGovernorState)}" +
            $",predicted_state={_currentPredictedState}" +
            $",filtered_state={_currentFilteredState}" +
            $",prob_idle={_lastProbIdle:F6}" +
            $",prob_approach={_lastProbApproach:F6}" +
            $",prob_active={_lastProbActive:F6}" +
            $",buffer_prob_idle={_lastBufferedProbIdle:F6}" +
            $",buffer_prob_approach={_lastBufferedProbApproach:F6}" +
            $",buffer_prob_active={_lastBufferedProbActive:F6}" +
            $",transition_count={_transitionCount}" +
            $",filtered_transition_count={_filteredTransitionCount}" +
            $",policy_reason={TrialProtocolRunner.SanitizeLogValue(_lastPolicyReason)}" +
            $",history_count={_history.Count}" +
            $",elapsed_ms={protocolRunner.CurrentElapsedMs}");
    }

    private void UpdateFilteredPolicy(TrialProtocolRunner.IntentFeatureObservation observation, PredictedState predictedState)
    {
        _predictionHistory.Add(new PredictionFrame
        {
            MonoMs = observation.MonoMs,
            State = predictedState,
            ProbIdle = _lastProbIdle,
            ProbApproach = _lastProbApproach,
            ProbActive = _lastProbActive,
        });

        int maxHistory = Mathf.Max(1, predictionHistorySize);
        while (_predictionHistory.Count > maxHistory)
        {
            _predictionHistory.RemoveAt(0);
        }

        double idleMean = 0.0;
        double approachMean = 0.0;
        double activeMean = 0.0;
        for (int i = 0; i < _predictionHistory.Count; i++)
        {
            idleMean += _predictionHistory[i].ProbIdle;
            approachMean += _predictionHistory[i].ProbApproach;
            activeMean += _predictionHistory[i].ProbActive;
        }

        double denom = Math.Max(1, _predictionHistory.Count);
        _lastBufferedProbIdle = idleMean / denom;
        _lastBufferedProbApproach = approachMean / denom;
        _lastBufferedProbActive = activeMean / denom;

        PredictedState candidate = ResolveBufferedCandidate(_lastBufferedProbIdle, _lastBufferedProbApproach, _lastBufferedProbActive);
        if (!_hasFilteredState)
        {
            _currentFilteredState = candidate;
            _hasFilteredState = true;
            _lastFilteredSwitchMonoMs = observation.MonoMs;
            _lastPolicyReason = "policy_init";
            PublishFilteredStateIfEnabled(observation);
            return;
        }

        if (candidate == _currentFilteredState)
        {
            _lastPolicyReason = "policy_hold";
            PublishFilteredStateIfEnabled(observation);
            return;
        }

        long elapsedSinceSwitchMs = Math.Max(0L, observation.MonoMs - _lastFilteredSwitchMonoMs);
        double requiredDwellMs = Math.Max(0.0, Math.Max(policyDebounceMs, policyMinDwellMs));
        if (elapsedSinceSwitchMs < requiredDwellMs)
        {
            _lastPolicyReason = "policy_blocked_by_dwell";
            PublishFilteredStateIfEnabled(observation);
            return;
        }

        PredictedState previous = _currentFilteredState;
        _currentFilteredState = candidate;
        _lastFilteredSwitchMonoMs = observation.MonoMs;
        _filteredTransitionCount++;
        _lastPolicyReason = $"policy_transition_{previous}_to_{candidate}";
        PublishFilteredStateIfEnabled(observation);
    }

    private PredictedState ResolveBufferedCandidate(double idleMean, double approachMean, double activeMean)
    {
        if (activeMean >= Math.Max(0.0f, activeProbabilityThreshold))
        {
            return PredictedState.Active;
        }

        if (approachMean >= Math.Max(0.0f, approachProbabilityThreshold))
        {
            return PredictedState.Approach;
        }

        if (idleMean >= Math.Max(0.0f, idleProbabilityThreshold))
        {
            return PredictedState.Idle;
        }

        if (activeMean >= approachMean && activeMean >= idleMean)
        {
            return PredictedState.Active;
        }

        return approachMean >= idleMean ? PredictedState.Approach : PredictedState.Idle;
    }

    private void PublishFilteredStateIfEnabled(TrialProtocolRunner.IntentFeatureObservation observation)
    {
        if (outputMode != OutputMode.PublishFilteredState || protocolRunner == null)
        {
            return;
        }

        double confidence = Math.Max(_lastBufferedProbIdle, Math.Max(_lastBufferedProbApproach, _lastBufferedProbActive));
        protocolRunner.TrySetExternalGovernorState(
            _currentFilteredState.ToString(),
            "lightgbm",
            confidence,
            observation.MonoMs,
            _lastPolicyReason);
    }

    private void BuildWindowStats(long currentMonoMs)
    {
        _windowStats.Clear();
        for (int i = 0; i < _windowList.Count; i++)
        {
            int windowMs = _windowList[i];
            long lookbackStart = currentMonoMs - windowMs;
            int startIndex = 0;
            while (startIndex < _history.Count && _history[startIndex].MonoMs < lookbackStart)
            {
                startIndex++;
            }

            int count = _history.Count - startIndex;
            WindowStats stats = new WindowStats
            {
                DistanceMin = count > 0 ? double.MaxValue : 0.0,
                TargetRecencyMs = windowMs,
                InteractionRecencyMs = windowMs,
            };

            if (count <= 0)
            {
                _windowStats[windowMs] = stats;
                continue;
            }

            double speedFirst = 0.0;
            double speedLast = 0.0;
            long firstMono = 0L;
            long lastMono = 0L;
            long lastTargetMono = lookbackStart;
            long lastInteractionMono = lookbackStart;
            bool firstSet = false;

            for (int j = startIndex; j < _history.Count; j++)
            {
                FeatureFrame frame = _history[j];
                if (!firstSet)
                {
                    firstSet = true;
                    speedFirst = frame.MaxSpeedMps;
                    firstMono = frame.MonoMs;
                }

                speedLast = frame.MaxSpeedMps;
                lastMono = frame.MonoMs;
                stats.TrackedFractionMean += frame.TrackedFraction;
                stats.TargetFractionMean += frame.TargetFraction;
                stats.BothTrackedRatio += frame.BothTrackedFlag;
                stats.BothTargetRatio += frame.BothHasTargetFlag;
                stats.SpeedMean += frame.MaxSpeedMps;
                stats.SpeedMax = Math.Max(stats.SpeedMax, frame.MaxSpeedMps);
                stats.SpeedStd += frame.MaxSpeedMps * frame.MaxSpeedMps;
                stats.SpeedAbsDiffMean += frame.SpeedAbsDiffMps;
                stats.SpeedBalanceMean += frame.SpeedBalance;
                stats.ApproachPosMean += frame.MaxPositiveApproachRateMps;
                stats.ApproachPosMax = Math.Max(stats.ApproachPosMax, frame.MaxPositiveApproachRateMps);
                stats.ApproachAbsDiffMean += frame.ApproachRateAbsDiffMps;
                stats.InteractionMean += frame.MaxInteractionEvidence;
                stats.InteractionMax = Math.Max(stats.InteractionMax, frame.MaxInteractionEvidence);
                stats.HandGazeMean += frame.MaxHandGazeAlignment;
                stats.TargetGazeMean += frame.MaxTargetGazeAlignment;
                stats.DistanceMin = Math.Min(stats.DistanceMin, frame.MinNearestTargetDistanceM);
                stats.DistanceMean += frame.MeanNearestTargetDistanceM;
                stats.HeadLinearMean += frame.HeadLinearSpeedMps;
                stats.HeadLinearMax = Math.Max(stats.HeadLinearMax, frame.HeadLinearSpeedMps);
                stats.HeadAngularMean += frame.HeadAngularSpeedDps;
                stats.HeadAngularMax = Math.Max(stats.HeadAngularMax, frame.HeadAngularSpeedDps);

                if (frame.MaxPositiveApproachRateMps > 0.01f)
                {
                    stats.ApproachPosRatio += 1.0;
                }

                if (frame.MaxInteractionEvidence > 0.25f)
                {
                    stats.InteractionActiveRatio += 1.0;
                }

                if (frame.TargetFraction > 0.0f)
                {
                    lastTargetMono = frame.MonoMs;
                }

                if (frame.MaxInteractionEvidence > 0.05f)
                {
                    lastInteractionMono = frame.MonoMs;
                }
            }

            double denom = count;
            stats.TrackedFractionMean /= denom;
            stats.TargetFractionMean /= denom;
            stats.BothTrackedRatio /= denom;
            stats.BothTargetRatio /= denom;
            stats.SpeedMean /= denom;
            stats.SpeedAbsDiffMean /= denom;
            stats.SpeedBalanceMean /= denom;
            stats.ApproachPosMean /= denom;
            stats.ApproachAbsDiffMean /= denom;
            stats.ApproachPosRatio /= denom;
            stats.InteractionMean /= denom;
            stats.InteractionActiveRatio /= denom;
            stats.HandGazeMean /= denom;
            stats.TargetGazeMean /= denom;
            stats.DistanceMean /= denom;
            stats.HeadLinearMean /= denom;
            stats.HeadAngularMean /= denom;

            double speedMeanSquared = stats.SpeedMean * stats.SpeedMean;
            stats.SpeedStd = Math.Sqrt(Math.Max(0.0, (stats.SpeedStd / denom) - speedMeanSquared));

            double deltaSeconds = Math.Max(0.0, (lastMono - firstMono) / 1000.0);
            stats.SpeedSlope = deltaSeconds > 1e-6 ? (speedLast - speedFirst) / deltaSeconds : 0.0;
            stats.TargetRecencyMs = currentMonoMs - lastTargetMono;
            stats.InteractionRecencyMs = currentMonoMs - lastInteractionMono;
            _windowStats[windowMs] = stats;
        }
    }

    private void FillFeatureVector(FeatureFrame currentFrame, long currentMonoMs)
    {
        for (int i = 0; i < _model.feature_names.Length; i++)
        {
            _featureVector[i] = ResolveFeatureValue(_model.feature_names[i], currentFrame, currentMonoMs);
        }
    }

    private double ResolveFeatureValue(string featureName, FeatureFrame currentFrame, long currentMonoMs)
    {
        int windowToken = featureName.LastIndexOf("_w", StringComparison.Ordinal);
        if (windowToken > 0 && int.TryParse(featureName.Substring(windowToken + 2), out int windowMs))
        {
            string prefix = featureName.Substring(0, windowToken);
            if (_windowStats.TryGetValue(windowMs, out WindowStats stats))
            {
                return ResolveTemporalFeature(prefix, stats);
            }
            return 0.0;
        }

        switch (featureName)
        {
            case "tracked_fraction": return currentFrame.TrackedFraction;
            case "target_fraction": return currentFrame.TargetFraction;
            case "both_tracked_flag": return currentFrame.BothTrackedFlag;
            case "both_has_target_flag": return currentFrame.BothHasTargetFlag;
            case "max_speed_mps": return currentFrame.MaxSpeedMps;
            case "speed_abs_diff_mps": return currentFrame.SpeedAbsDiffMps;
            case "speed_balance": return currentFrame.SpeedBalance;
            case "min_nearest_target_distance_m": return currentFrame.MinNearestTargetDistanceM;
            case "mean_nearest_target_distance_m": return currentFrame.MeanNearestTargetDistanceM;
            case "target_distance_abs_diff_m": return currentFrame.TargetDistanceAbsDiffM;
            case "max_positive_approach_rate_mps": return currentFrame.MaxPositiveApproachRateMps;
            case "min_approach_rate_mps": return currentFrame.MinApproachRateMps;
            case "approach_rate_abs_diff_mps": return currentFrame.ApproachRateAbsDiffMps;
            case "max_hand_gaze_alignment": return currentFrame.MaxHandGazeAlignment;
            case "max_target_gaze_alignment": return currentFrame.MaxTargetGazeAlignment;
            case "max_interaction_evidence": return currentFrame.MaxInteractionEvidence;
            case "max_target_stability_seconds": return currentFrame.MaxTargetStabilitySeconds;
            case "head_linear_speed_mps": return currentFrame.HeadLinearSpeedMps;
            case "head_angular_speed_dps": return currentFrame.HeadAngularSpeedDps;
            case "time_since_any_target_ms": return _lastAnyTargetMonoMs >= 0L ? currentMonoMs - _lastAnyTargetMonoMs : NoRecentEventMs;
            case "time_since_interaction_ms": return _lastInteractionMonoMs >= 0L ? currentMonoMs - _lastInteractionMonoMs : NoRecentEventMs;
            default: return 0.0;
        }
    }

    private static double ResolveTemporalFeature(string prefix, WindowStats stats)
    {
        switch (prefix)
        {
            case "tracked_fraction_mean": return stats.TrackedFractionMean;
            case "target_fraction_mean": return stats.TargetFractionMean;
            case "both_tracked_ratio": return stats.BothTrackedRatio;
            case "both_target_ratio": return stats.BothTargetRatio;
            case "speed_mean": return stats.SpeedMean;
            case "speed_max": return stats.SpeedMax;
            case "speed_std": return stats.SpeedStd;
            case "speed_slope": return stats.SpeedSlope;
            case "speed_abs_diff_mean": return stats.SpeedAbsDiffMean;
            case "speed_balance_mean": return stats.SpeedBalanceMean;
            case "approach_pos_mean": return stats.ApproachPosMean;
            case "approach_pos_max": return stats.ApproachPosMax;
            case "approach_abs_diff_mean": return stats.ApproachAbsDiffMean;
            case "approach_pos_ratio": return stats.ApproachPosRatio;
            case "interaction_mean": return stats.InteractionMean;
            case "interaction_max": return stats.InteractionMax;
            case "interaction_active_ratio": return stats.InteractionActiveRatio;
            case "hand_gaze_mean": return stats.HandGazeMean;
            case "target_gaze_mean": return stats.TargetGazeMean;
            case "distance_min": return stats.DistanceMin;
            case "distance_mean": return stats.DistanceMean;
            case "head_linear_mean": return stats.HeadLinearMean;
            case "head_linear_max": return stats.HeadLinearMax;
            case "head_angular_mean": return stats.HeadAngularMean;
            case "head_angular_max": return stats.HeadAngularMax;
            case "target_recency_ms": return stats.TargetRecencyMs;
            case "interaction_recency_ms": return stats.InteractionRecencyMs;
            default: return 0.0;
        }
    }

    private double EvaluateTree(ShadowTree tree)
    {
        if (tree == null || tree.node_count <= 0)
        {
            return 0.0;
        }

        int nodeIndex = 0;
        int safety = 0;
        while (nodeIndex >= 0 && nodeIndex < tree.node_count && safety < tree.node_count + 1)
        {
            if (tree.is_leaf[nodeIndex] != 0)
            {
                return tree.leaf_value[nodeIndex];
            }

            int featureIndex = tree.feature_index[nodeIndex];
            if (featureIndex < 0 || featureIndex >= _featureVector.Length)
            {
                return 0.0;
            }

            double value = _featureVector[featureIndex];
            bool goLeft = EvaluateDecision(tree.decision_code[nodeIndex], value, tree.threshold[nodeIndex]);
            nodeIndex = goLeft ? tree.left_child[nodeIndex] : tree.right_child[nodeIndex];
            safety++;
        }

        return 0.0;
    }

    private static bool EvaluateDecision(int decisionCode, double value, double threshold)
    {
        switch (decisionCode)
        {
            case 0:
                return value <= threshold;
            case 1:
                return value < threshold;
            case 2:
                return value > threshold;
            case 3:
                return value >= threshold;
            default:
                return value <= threshold;
        }
    }

    private static int ArgMax(double[] values)
    {
        int bestIndex = 0;
        double bestValue = values[0];
        for (int i = 1; i < values.Length; i++)
        {
            if (values[i] > bestValue)
            {
                bestIndex = i;
                bestValue = values[i];
            }
        }
        return bestIndex;
    }

    private static double[] Softmax(double[] scores)
    {
        double maxScore = scores[0];
        for (int i = 1; i < scores.Length; i++)
        {
            if (scores[i] > maxScore)
            {
                maxScore = scores[i];
            }
        }

        double sum = 0.0;
        double[] output = new double[scores.Length];
        for (int i = 0; i < scores.Length; i++)
        {
            output[i] = Math.Exp(scores[i] - maxScore);
            sum += output[i];
        }

        if (sum <= 1e-12)
        {
            return output;
        }

        for (int i = 0; i < output.Length; i++)
        {
            output[i] /= sum;
        }

        return output;
    }
}
