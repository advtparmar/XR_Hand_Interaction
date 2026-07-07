using System;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using UnityEngine;

[DisallowMultipleComponent]
public class MiniChessSnapPiece : MonoBehaviour
{
    [SerializeField] private Rigidbody targetRigidbody;
    [SerializeField] private Grabbable grabbable;
    [SerializeField] private TouchHandGrabInteractable touchHandGrabInteractable;
    [SerializeField] private GrabInteractable grabInteractable;
    [SerializeField] private HandGrabInteractable[] handGrabInteractables;
    [SerializeField] private DistanceHandGrabInteractable[] distanceHandGrabInteractables;
    [SerializeField] private Transform snapTarget;
    [SerializeField] private Transform homeSnap;
    [SerializeField] private Transform[] snapTiles;
    [SerializeField] private Renderer targetMarkerRenderer;
    [SerializeField] private bool lockVerticalPosition;
    [SerializeField] private float lockedWorldY;
    [SerializeField, Min(0.01f)] private float snapDistanceMeters = 0.035f;
    [SerializeField, Min(0.01f)] private float tileSnapAcceptanceMeters = 0.05f;
    [SerializeField, Min(0f)] private float settleLinearSpeed = 0.08f;
    [SerializeField, Min(0f)] private float settleAngularSpeed = 0.35f;
    [SerializeField, Min(0.02f)] private float settleHoldSeconds = 0.16f;
    [SerializeField] private bool lockAfterSnap = true;
    [SerializeField] private Color inactiveMarkerColor = new Color(0.16f, 0.20f, 0.20f, 0.9f);
    [SerializeField] private Color activeMarkerColor = new Color(0.26f, 0.82f, 0.52f, 1f);
    [SerializeField] private Color solvedMarkerColor = new Color(0.95f, 0.88f, 0.34f, 1f);

    private MaterialPropertyBlock _markerPropertyBlock;
    private float _settledTimer;
    private bool _interactableEnabled;
    private bool _hardcodedTileSnap;

    public event Action<MiniChessSnapPiece> Snapped;

    public bool IsSolved { get; private set; }

    private void Awake()
    {
        _markerPropertyBlock = new MaterialPropertyBlock();

        RefreshInteractionReferences();

        ApplyMarkerVisual();
    }

    public void RefreshInteractionReferences()
    {
        if (targetRigidbody == null)
        {
            targetRigidbody = GetComponent<Rigidbody>();
        }

        if (grabbable == null)
        {
            grabbable = GetComponent<Grabbable>();
        }

        if (touchHandGrabInteractable == null)
        {
            touchHandGrabInteractable = GetComponent<TouchHandGrabInteractable>();
        }

        if (grabInteractable == null)
        {
            grabInteractable = GetComponentInChildren<GrabInteractable>(true);
        }

        handGrabInteractables = GetComponentsInChildren<HandGrabInteractable>(true);
        distanceHandGrabInteractables = GetComponentsInChildren<DistanceHandGrabInteractable>(true);
    }

    private void Update()
    {
        if (_hardcodedTileSnap)
        {
            UpdateHardcodedTileSnap();
            return;
        }

        if (IsSolved || !_interactableEnabled || snapTarget == null || targetRigidbody == null)
        {
            return;
        }

        if (IsGrabbed())
        {
            _settledTimer = 0f;
            return;
        }

        if (Vector3.Distance(transform.position, snapTarget.position) > snapDistanceMeters)
        {
            _settledTimer = 0f;
            return;
        }

        if (targetRigidbody.velocity.magnitude > settleLinearSpeed ||
            targetRigidbody.angularVelocity.magnitude > settleAngularSpeed)
        {
            _settledTimer = 0f;
            return;
        }

        _settledTimer += Time.deltaTime;
        if (_settledTimer < settleHoldSeconds)
        {
            return;
        }

        SnapNow();
    }

    private void FixedUpdate()
    {
        if (lockVerticalPosition)
        {
            ClampToLockedHeight();
        }
    }

    public void Configure(Transform target, Renderer marker)
    {
        snapTarget = target;
        targetMarkerRenderer = marker;
        IsSolved = false;
        _settledTimer = 0f;
        ApplyMarkerVisual();
    }

    public void ConfigureHardcodedTileSnap(Transform target, Renderer marker, Transform home, Transform[] tiles)
    {
        Configure(target, marker);
        homeSnap = home;
        snapTiles = tiles;
        _hardcodedTileSnap = homeSnap != null && snapTiles != null && snapTiles.Length > 0;
        SnapToTransform(homeSnap);
    }

    public void SetHomeSnap(Transform home)
    {
        homeSnap = home;
        SnapToTransform(homeSnap);
    }

    public void LockVerticalPosition(float worldY)
    {
        lockedWorldY = worldY;
        lockVerticalPosition = true;
        ClampToLockedHeight();
    }

    public void SetInteractable(bool value)
    {
        _interactableEnabled = value && !IsSolved;

        if (targetRigidbody != null)
        {
            if (!_interactableEnabled)
            {
                targetRigidbody.velocity = Vector3.zero;
                targetRigidbody.angularVelocity = Vector3.zero;
            }

            targetRigidbody.isKinematic = !_interactableEnabled || IsSolved;
        }

        if (touchHandGrabInteractable != null)
        {
            touchHandGrabInteractable.enabled = _interactableEnabled;
        }

        if (grabInteractable != null)
        {
            grabInteractable.enabled = _interactableEnabled;
        }

        SetBehavioursEnabled(handGrabInteractables, _interactableEnabled);
        SetBehavioursEnabled(distanceHandGrabInteractables, _interactableEnabled);

        ApplyMarkerVisual();
    }

    public void SnapNow()
    {
        if (snapTarget == null)
        {
            return;
        }

        transform.SetPositionAndRotation(snapTarget.position, snapTarget.rotation);

        if (targetRigidbody != null)
        {
            targetRigidbody.velocity = Vector3.zero;
            targetRigidbody.angularVelocity = Vector3.zero;
            if (lockAfterSnap)
            {
                targetRigidbody.isKinematic = true;
            }
        }

        IsSolved = true;
        SetInteractable(false);
        ApplyMarkerVisual();
        Snapped?.Invoke(this);
    }

    private bool IsGrabbed()
    {
        return grabbable != null && grabbable.GrabPoints != null && grabbable.GrabPoints.Count > 0;
    }

    private void UpdateHardcodedTileSnap()
    {
        if (targetRigidbody == null)
        {
            return;
        }

        if (IsSolved || !_interactableEnabled)
        {
            SnapToTransform(IsSolved ? snapTarget : homeSnap);
            return;
        }

        if (IsGrabbed())
        {
            _settledTimer = 0f;
            return;
        }

        Transform nearestTile = FindNearestTile(out float distance);
        if (nearestTile == snapTarget && distance <= tileSnapAcceptanceMeters)
        {
            SnapNow();
            return;
        }

        SnapToTransform(homeSnap);
    }

    private Transform FindNearestTile(out float nearestDistance)
    {
        nearestDistance = float.MaxValue;
        Transform nearest = null;
        if (snapTiles == null)
        {
            return null;
        }

        for (int i = 0; i < snapTiles.Length; i++)
        {
            Transform tile = snapTiles[i];
            if (tile == null)
            {
                continue;
            }

            float distance = Vector3.Distance(transform.position, tile.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = tile;
            }
        }

        return nearest;
    }

    private void SnapToTransform(Transform target)
    {
        if (target == null)
        {
            return;
        }

        transform.SetPositionAndRotation(target.position, target.rotation);
        if (targetRigidbody == null)
        {
            return;
        }

        targetRigidbody.velocity = Vector3.zero;
        targetRigidbody.angularVelocity = Vector3.zero;
    }

    private void ClampToLockedHeight()
    {
        Vector3 position = transform.position;
        if (Mathf.Abs(position.y - lockedWorldY) > 0.0005f)
        {
            position.y = lockedWorldY;
            transform.position = position;
        }

        if (targetRigidbody == null)
        {
            return;
        }

        Vector3 velocity = targetRigidbody.velocity;
        if (Mathf.Abs(velocity.y) > 0.0001f)
        {
            velocity.y = 0f;
            targetRigidbody.velocity = velocity;
        }
    }

    private static void SetBehavioursEnabled<T>(T[] behaviours, bool value) where T : Behaviour
    {
        if (behaviours == null)
        {
            return;
        }

        foreach (T behaviour in behaviours)
        {
            if (behaviour != null)
            {
                behaviour.enabled = value;
            }
        }
    }

    private void ApplyMarkerVisual()
    {
        if (targetMarkerRenderer == null)
        {
            return;
        }

        if (_markerPropertyBlock == null)
        {
            _markerPropertyBlock = new MaterialPropertyBlock();
        }

        targetMarkerRenderer.enabled = IsSolved || _interactableEnabled;

        Color markerColor = inactiveMarkerColor;
        if (IsSolved)
        {
            markerColor = solvedMarkerColor;
        }
        else if (_interactableEnabled)
        {
            markerColor = activeMarkerColor;
        }

        _markerPropertyBlock.Clear();
        _markerPropertyBlock.SetColor("_Color", markerColor);
        _markerPropertyBlock.SetColor("_BaseColor", markerColor);
        _markerPropertyBlock.SetColor("_EmissionColor", markerColor * 0.75f);
        targetMarkerRenderer.SetPropertyBlock(_markerPropertyBlock);
    }
}
