using UnityEngine;

[DisallowMultipleComponent]
public class GovernorStateBeacon : MonoBehaviour
{
    [SerializeField] private TrialProtocolRunner protocolRunner;
    [SerializeField] private Renderer idleRenderer;
    [SerializeField] private Renderer approachRenderer;
    [SerializeField] private Renderer activeRenderer;
    [SerializeField] private TextMesh idleFrameCountLabel;
    [SerializeField] private TextMesh approachFrameCountLabel;
    [SerializeField] private TextMesh activeFrameCountLabel;
    [SerializeField] private Light accentLight;
    [SerializeField] private Color idleColor = new Color(0.94f, 0.68f, 0.34f, 1f);
    [SerializeField] private Color approachColor = new Color(0.38f, 0.74f, 0.72f, 1f);
    [SerializeField] private Color activeColor = new Color(1f, 0.91f, 0.74f, 1f);
    [SerializeField, Range(0f, 1f)] private float inactiveBrightness = 0.18f;
    [SerializeField, Min(0f)] private float emissionBoost = 1.35f;
    [SerializeField] private Vector3 frameCountLabelOffset = new Vector3(0.075f, 0f, 0f);
    [SerializeField, Min(0.001f)] private float frameCountLabelCharacterSize = 0.024f;
    [SerializeField] private bool countOnlyWhenIntentObservationActive = true;

    private MaterialPropertyBlock _propertyBlock;
    private string _lastState = string.Empty;
    private long _idleFrameCount;
    private long _approachFrameCount;
    private long _activeFrameCount;

    private void Awake()
    {
        _propertyBlock ??= new MaterialPropertyBlock();

        if (protocolRunner == null)
        {
            protocolRunner = FindFirstObjectByType<TrialProtocolRunner>();
        }

        if (idleRenderer == null)
        {
            idleRenderer = transform.Find("IdleLamp")?.GetComponent<Renderer>();
        }

        if (approachRenderer == null)
        {
            approachRenderer = transform.Find("ApproachLamp")?.GetComponent<Renderer>();
        }

        if (activeRenderer == null)
        {
            activeRenderer = transform.Find("ActiveLamp")?.GetComponent<Renderer>();
        }

        if (accentLight == null)
        {
            accentLight = GetComponentInChildren<Light>();
        }

        EnsureFrameCountLabels();
        ApplyState(protocolRunner != null ? protocolRunner.CurrentGovernorState : "Idle");
        UpdateFrameCountLabels();
    }

    private void Update()
    {
        if (protocolRunner == null)
        {
            return;
        }

        var currentState = protocolRunner.CurrentGovernorState;
        if (!countOnlyWhenIntentObservationActive || protocolRunner.IsIntentObservationActive)
        {
            IncrementFrameCount(currentState);
        }

        if (currentState != _lastState)
        {
            ApplyState(currentState);
        }

        UpdateFrameCountLabels();
    }

    private void LateUpdate()
    {
        PositionFrameCountLabel(idleFrameCountLabel, idleRenderer);
        PositionFrameCountLabel(approachFrameCountLabel, approachRenderer);
        PositionFrameCountLabel(activeFrameCountLabel, activeRenderer);
    }

    private void ApplyState(string currentState)
    {
        _lastState = currentState;

        SetIndicator(idleRenderer, idleColor, currentState == "Idle");
        SetIndicator(approachRenderer, approachColor, currentState == "Approach");
        SetIndicator(activeRenderer, activeColor, currentState == "Active");

        if (accentLight != null)
        {
            accentLight.color = currentState switch
            {
                "Approach" => approachColor,
                "Active" => activeColor,
                _ => idleColor,
            };
        }
    }

    private void IncrementFrameCount(string currentState)
    {
        if (currentState == "Approach")
        {
            _approachFrameCount++;
            return;
        }

        if (currentState == "Active")
        {
            _activeFrameCount++;
            return;
        }

        _idleFrameCount++;
    }

    private void EnsureFrameCountLabels()
    {
        idleFrameCountLabel = EnsureFrameCountLabel(idleFrameCountLabel, "IdleFrameCountLabel", idleColor);
        approachFrameCountLabel = EnsureFrameCountLabel(approachFrameCountLabel, "ApproachFrameCountLabel", approachColor);
        activeFrameCountLabel = EnsureFrameCountLabel(activeFrameCountLabel, "ActiveFrameCountLabel", activeColor);
    }

    private TextMesh EnsureFrameCountLabel(TextMesh label, string objectName, Color labelColor)
    {
        if (label == null)
        {
            label = transform.Find(objectName)?.GetComponent<TextMesh>();
        }

        if (label == null)
        {
            var labelObject = new GameObject(objectName);
            labelObject.transform.SetParent(transform, false);
            label = labelObject.AddComponent<TextMesh>();
        }

        label.anchor = TextAnchor.MiddleLeft;
        label.alignment = TextAlignment.Left;
        label.characterSize = frameCountLabelCharacterSize;
        label.fontSize = 72;
        label.color = labelColor;
        label.gameObject.SetActive(true);
        return label;
    }

    private void UpdateFrameCountLabels()
    {
        SetFrameCountLabel(idleFrameCountLabel, "Idle", _idleFrameCount);
        SetFrameCountLabel(approachFrameCountLabel, "Approach", _approachFrameCount);
        SetFrameCountLabel(activeFrameCountLabel, "Active", _activeFrameCount);
    }

    private static void SetFrameCountLabel(TextMesh label, string stateName, long frameCount)
    {
        if (label == null)
        {
            return;
        }

        label.text = $"{stateName}: {frameCount}";
    }

    private void PositionFrameCountLabel(TextMesh label, Renderer targetRenderer)
    {
        if (label == null || targetRenderer == null)
        {
            return;
        }

        Vector3 offset =
            transform.right * frameCountLabelOffset.x +
            transform.up * frameCountLabelOffset.y +
            transform.forward * frameCountLabelOffset.z;
        label.transform.position = targetRenderer.bounds.center + offset;

        var mainCamera = Camera.main;
        if (mainCamera == null)
        {
            return;
        }

        Vector3 forward = label.transform.position - mainCamera.transform.position;
        if (forward.sqrMagnitude > 0.0001f)
        {
            label.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        }
    }

    private void SetIndicator(Renderer targetRenderer, Color baseColor, bool isActive)
    {
        if (targetRenderer == null)
        {
            return;
        }

        _propertyBlock ??= new MaterialPropertyBlock();

        var displayColor = isActive ? baseColor : baseColor * inactiveBrightness;
        displayColor.a = 1f;

        _propertyBlock.Clear();
        _propertyBlock.SetColor("_Color", displayColor);
        _propertyBlock.SetColor("_EmissionColor", isActive ? baseColor * emissionBoost : Color.black);
        targetRenderer.SetPropertyBlock(_propertyBlock);
    }
}
