using UnityEngine;
using System.Collections.Generic;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Processing;
using UnityEngine.XR.Interaction.Toolkit.Samples.Hands;

[DisallowMultipleComponent]
public class HandsSmoothingPostProcessor : MonoBehaviour, IXRHandProcessor
{
    [SerializeField, Min(0f)] private float filterMinCutoff = 0.1f;
    [SerializeField, Min(0f)] private float filterBeta = 0.2f;

    public float FilterMinCutoff
    {
        get => filterMinCutoff;
        set => filterMinCutoff = Mathf.Max(0f, value);
    }

    public float FilterBeta
    {
        get => filterBeta;
        set => filterBeta = Mathf.Max(0f, value);
    }

    public int callbackOrder => 0;

    private readonly OneEuroFilterVector3 _leftHandFilter = new OneEuroFilterVector3(Vector3.zero);
    private readonly OneEuroFilterVector3 _rightHandFilter = new OneEuroFilterVector3(Vector3.zero);
    private static readonly List<XRHandSubsystem> SubsystemsReuse = new List<XRHandSubsystem>();

    private bool _wasLeftTrackedLastFrame;
    private bool _wasRightTrackedLastFrame;
    private XRHandSubsystem _subsystem;

    private void Update()
    {
        if (_subsystem != null && _subsystem.running)
        {
            return;
        }

        SubsystemManager.GetSubsystems(SubsystemsReuse);
        XRHandSubsystem runningSubsystem = null;
        for (int i = 0; i < SubsystemsReuse.Count; i++)
        {
            if (SubsystemsReuse[i] != null && SubsystemsReuse[i].running)
            {
                runningSubsystem = SubsystemsReuse[i];
                break;
            }
        }

        if (runningSubsystem == null)
        {
            return;
        }

        if (_subsystem != null && _subsystem != runningSubsystem)
        {
            _subsystem.UnregisterProcessor(this);
        }

        _subsystem = runningSubsystem;
        _wasLeftTrackedLastFrame = false;
        _wasRightTrackedLastFrame = false;
        _subsystem.RegisterProcessor(this);
    }

    private void OnDisable()
    {
        if (_subsystem != null)
        {
            _subsystem.UnregisterProcessor(this);
            _subsystem = null;
        }
    }

    public void ProcessJoints(XRHandSubsystem subsystem, XRHandSubsystem.UpdateSuccessFlags successFlags, XRHandSubsystem.UpdateType updateType)
    {
        SmoothHand(subsystem, subsystem.leftHand, _leftHandFilter, ref _wasLeftTrackedLastFrame);
        SmoothHand(subsystem, subsystem.rightHand, _rightHandFilter, ref _wasRightTrackedLastFrame);
    }

    public void ResetFilters()
    {
        _wasLeftTrackedLastFrame = false;
        _wasRightTrackedLastFrame = false;
    }

    private void SmoothHand(XRHandSubsystem subsystem, XRHand hand, OneEuroFilterVector3 filter, ref bool wasTrackedLastFrame)
    {
        if (!hand.isTracked)
        {
            wasTrackedLastFrame = false;
            return;
        }

        var rootPose = hand.rootPose;
        if (!wasTrackedLastFrame)
        {
            filter.Initialize(rootPose.position);
            wasTrackedLastFrame = true;
            return;
        }

        Vector3 filteredPosition = filter.Filter(rootPose.position, Time.deltaTime, filterMinCutoff, filterBeta);
        hand.SetRootPose(new Pose(filteredPosition, rootPose.rotation));
        subsystem.SetCorrespondingHand(hand);
        wasTrackedLastFrame = true;
    }
}
