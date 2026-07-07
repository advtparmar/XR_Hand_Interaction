using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[DisallowMultipleComponent]
[RequireComponent(typeof(XRSimpleInteractable))]
[RequireComponent(typeof(Renderer))]
public class HoverVisualTarget : MonoBehaviour
{
    [SerializeField] private Renderer targetRenderer;
    [SerializeField] private Color baseColor = new Color(0.14f, 0.62f, 0.85f, 1f);
    [SerializeField] private Color hoverColor = new Color(1.0f, 0.72f, 0.18f, 1f);
    [SerializeField, Min(1f)] private float hoverScaleMultiplier = 1.12f;
    [SerializeField, Min(0.1f)] private float pulseFrequencyHz = 3f;
    [SerializeField, Range(0f, 0.5f)] private float pulseAmplitude = 0.08f;
    [SerializeField, Min(0f)] private float smoothingSpeed = 14f;

    private XRSimpleInteractable _interactable;
    private MaterialPropertyBlock _propertyBlock;
    private Vector3 _baseScale;
    private float _lastRefreshTime = -999f;
    private float _refreshIntervalSeconds;
    private bool _hoverVisualsEnabled = true;
    private bool _isHovered;

    private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorPropertyId = Shader.PropertyToID("_Color");

    public bool IsHovered => _isHovered;
    public float RefreshIntervalSeconds => _refreshIntervalSeconds;

    public void Configure(Renderer renderer, Color idleColor, Color activeColor, float scaleMultiplier, float frequencyHz, float amplitude)
    {
        targetRenderer = renderer;
        baseColor = idleColor;
        hoverColor = activeColor;
        hoverScaleMultiplier = Mathf.Max(1f, scaleMultiplier);
        pulseFrequencyHz = Mathf.Max(0.1f, frequencyHz);
        pulseAmplitude = Mathf.Clamp(amplitude, 0f, 0.5f);
    }

    public void SetRefreshIntervalSeconds(float seconds)
    {
        _refreshIntervalSeconds = Mathf.Max(0f, seconds);
    }

    public void SetHoverVisualsEnabled(bool enabled)
    {
        _hoverVisualsEnabled = enabled;
    }

    private void Awake()
    {
        _interactable = GetComponent<XRSimpleInteractable>();
        if (targetRenderer == null)
        {
            targetRenderer = GetComponent<Renderer>();
        }

        _propertyBlock = new MaterialPropertyBlock();
        _baseScale = transform.localScale;
    }

    private void OnEnable()
    {
        if (_interactable == null)
        {
            _interactable = GetComponent<XRSimpleInteractable>();
        }

        _interactable.hoverEntered.AddListener(OnHoverEntered);
        _interactable.hoverExited.AddListener(OnHoverExited);
        ApplyVisuals(force: true);
    }

    private void OnDisable()
    {
        if (_interactable != null)
        {
            _interactable.hoverEntered.RemoveListener(OnHoverEntered);
            _interactable.hoverExited.RemoveListener(OnHoverExited);
        }
    }

    private void Update()
    {
        if (targetRenderer == null)
        {
            return;
        }

        if (_refreshIntervalSeconds > 0f && (Time.unscaledTime - _lastRefreshTime) < _refreshIntervalSeconds)
        {
            return;
        }

        ApplyVisuals(force: false);
    }

    private void ApplyVisuals(bool force)
    {
        _lastRefreshTime = Time.unscaledTime;

        bool showHover = _hoverVisualsEnabled && _isHovered;
        float pulse = showHover
            ? 1f + (Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f * pulseFrequencyHz) * pulseAmplitude)
            : 1f;
        float targetScaleMultiplier = showHover ? hoverScaleMultiplier * pulse : 1f;

        Vector3 targetScale = _baseScale * targetScaleMultiplier;
        if (force || smoothingSpeed <= 0f)
        {
            transform.localScale = targetScale;
        }
        else
        {
            float t = Mathf.Clamp01(Time.deltaTime * smoothingSpeed);
            transform.localScale = Vector3.Lerp(transform.localScale, targetScale, t);
        }

        Color targetColor = showHover ? hoverColor : baseColor;
        targetRenderer.GetPropertyBlock(_propertyBlock);
        _propertyBlock.SetColor(BaseColorPropertyId, targetColor);
        _propertyBlock.SetColor(ColorPropertyId, targetColor);
        targetRenderer.SetPropertyBlock(_propertyBlock);
    }

    private void OnHoverEntered(HoverEnterEventArgs _)
    {
        _isHovered = true;
        ApplyVisuals(force: true);
    }

    private void OnHoverExited(HoverExitEventArgs _)
    {
        _isHovered = false;
        ApplyVisuals(force: true);
    }
}
