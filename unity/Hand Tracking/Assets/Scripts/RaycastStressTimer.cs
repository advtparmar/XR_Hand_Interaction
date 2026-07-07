using UnityEngine;

[DisallowMultipleComponent]
public class RaycastStressTimer : MonoBehaviour
{
    private static void LogInfo(string message)
    {
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
    }

    [Header("Timer")]
    [SerializeField] private bool autoStartOnEnable = true;
    [SerializeField, Min(1f)] private float durationSeconds = 60f;
    [SerializeField, Min(0f)] private float startupDelaySeconds = 0f;

    [Header("HUD")]
    [SerializeField] private bool showHud = true;
    [SerializeField] private Vector3 hudLocalPosition = new Vector3(0f, -0.08f, 0.6f);
    [SerializeField, Range(0.0005f, 0.02f)] private float hudCharacterSize = 0.004f;
    [SerializeField] private int hudFontSize = 72;
    [SerializeField] private Color hudColor = Color.white;
    [SerializeField] private string title = "Raycast Stress";
    [SerializeField] private string completeMessage = "Capture complete";

    private Camera _mainCamera;
    private Transform _hudTransform;
    private TextMesh _hudText;
    private bool _running;
    private bool _completed;
    private float _startTime;
    private int _lastDisplayedSecond = int.MinValue;
    private string _lastDisplayedText = "";

    private void OnEnable()
    {
        CreateHudIfNeeded();
        UpdateHudTransform();

        if (autoStartOnEnable)
        {
            StartTimer();
        }
        else
        {
            SetHudText(title);
        }
    }

    private void LateUpdate()
    {
        CreateHudIfNeeded();
        UpdateHudTransform();
        if (!_running)
        {
            return;
        }

        float elapsed = Time.unscaledTime - _startTime;
        float remaining = Mathf.Max(0f, durationSeconds - elapsed);
        int remainingWholeSeconds = Mathf.CeilToInt(remaining);

        if (remaining <= 0f)
        {
            _running = false;
            _completed = true;
            SetHudText($"{title}\n{completeMessage}");
            LogInfo(
                "RAYCAST_STRESS_TIMER" +
                ",event=complete" +
                $",duration_seconds={durationSeconds:F3}" +
                $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
            return;
        }

        if (remainingWholeSeconds == _lastDisplayedSecond)
        {
            return;
        }

        _lastDisplayedSecond = remainingWholeSeconds;
        SetHudText($"{title}\nRemaining: {remainingWholeSeconds}s");
    }

    [ContextMenu("Start Timer")]
    public void StartTimer()
    {
        _completed = false;
        _running = true;
        _lastDisplayedSecond = int.MinValue;
        _startTime = Time.unscaledTime + startupDelaySeconds;

        if (startupDelaySeconds > 0f)
        {
            SetHudText($"{title}\nStarting in {Mathf.CeilToInt(startupDelaySeconds)}s");
        }
        else
        {
            SetHudText($"{title}\nRemaining: {Mathf.CeilToInt(durationSeconds)}s");
        }

        LogInfo(
            "RAYCAST_STRESS_TIMER" +
            ",event=start" +
            $",duration_seconds={durationSeconds:F3}" +
            $",startup_delay_seconds={startupDelaySeconds:F3}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void UpdateHudTransform()
    {
        if (!showHud || _hudTransform == null)
        {
            return;
        }

        if (_mainCamera == null)
        {
            _mainCamera = Camera.main;
            if (_mainCamera == null)
            {
                _mainCamera = FindObjectOfType<Camera>();
            }

            if (_mainCamera == null)
            {
                return;
            }

            _hudTransform.SetParent(_mainCamera.transform, false);
        }

        _hudTransform.localPosition = hudLocalPosition;
        _hudTransform.localRotation = Quaternion.identity;
    }

    private void CreateHudIfNeeded()
    {
        if (!showHud || _hudText != null)
        {
            return;
        }

        _mainCamera = Camera.main;
        if (_mainCamera == null)
        {
            _mainCamera = FindObjectOfType<Camera>();
        }

        if (_mainCamera == null)
        {
            Debug.LogWarning("RAYCAST_STRESS_TIMER,event=hud_not_created,reason=no_camera_found");
            return;
        }

        var hudObject = new GameObject("RaycastStressTimerHUD");
        _hudTransform = hudObject.transform;
        _hudTransform.SetParent(_mainCamera.transform, false);
        _hudTransform.localPosition = hudLocalPosition;
        _hudTransform.localRotation = Quaternion.identity;

        _hudText = hudObject.AddComponent<TextMesh>();
        _hudText.anchor = TextAnchor.MiddleCenter;
        _hudText.alignment = TextAlignment.Center;
        _hudText.fontSize = Mathf.Max(16, hudFontSize);
        _hudText.characterSize = Mathf.Max(0.0005f, hudCharacterSize);
        _hudText.color = hudColor;

        var textRenderer = hudObject.GetComponent<MeshRenderer>();
        if (textRenderer != null)
        {
            textRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            textRenderer.receiveShadows = false;
        }
    }

    private void SetHudText(string value)
    {
        if (_hudText == null || value == _lastDisplayedText)
        {
            return;
        }

        _lastDisplayedText = value;
        _hudText.text = value;
    }
}
