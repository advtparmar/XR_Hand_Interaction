using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;


public class IdleGuideCalibrator : MonoBehaviour
{
    [Header("Target")]
    [SerializeField] private Transform targetRoot;
    [SerializeField] private string fallbackTargetPath = "StudyRoot/Station_Idle/IdleGuides";

    [Header("Linked Roots")]
    [SerializeField] private bool moveLinkedRootsWithTarget = true;
    [SerializeField] private string[] linkedRootPaths = { "Table", "TableHandle" };

    [Header("Control Panel")]
    [SerializeField] private bool createControlsOnStart = true;
    [SerializeField] private Vector3 panelWorldPosition = new Vector3(0f, 1.0f, 0.55f);
    [SerializeField] private Vector3 panelWorldEuler = new Vector3(0f, 180f, 0f);
    [SerializeField] private bool createDirectionalButtons = false;
    [SerializeField] private bool createGrabHandle = true;
    [SerializeField] private float moveStepMeters = 0.03f;
    [SerializeField] private float buttonSizeMeters = 0.06f;
    [SerializeField] private float buttonSpacingMeters = 0.09f;
    [SerializeField] private float grabHandleSizeMeters = 0.1f;
    [SerializeField] private Vector3 grabHandleLocalPosition = new Vector3(0f, -0.2f, 0f);
    [SerializeField, Range(0.1f, 2.0f)] private float grabResponseScale = 0.75f;
    [SerializeField] private bool snapHandleBackOnRelease = false;
    [SerializeField] private float textYawOffsetDegrees = 180f;

    [Header("Logging")]
    [SerializeField] private bool logToCsv = true;
    [SerializeField] private string logFileName = "idle_guide_calibration_log.csv";

    private Transform _panelRoot;
    private TextMesh _statusText;
    private string _logPath;
    private readonly List<TextMesh> _panelTexts = new List<TextMesh>();
    private Transform _grabHandleTransform;
    private Vector3 _grabHandleHomeLocalPosition;
    private bool _grabActive;
    private Vector3 _lastGrabPos;
    private Vector3 _grabAccumulatedDelta;
    private Rigidbody _grabHandleRigidbody;
    private readonly List<Transform> _linkedRoots = new List<Transform>();

    private void Start()
    {
        ResolveTargetRoot();
        ResolveLinkedRoots();
        PrepareLogFile();

        if (createControlsOnStart)
        {
            CreateOrRefreshControls();
        }

        LogSnapshot("init", Vector3.zero);
    }

    [ContextMenu("Create Calibration Controls")]
    public void CreateOrRefreshControls()
    {
        _panelTexts.Clear();

        if (_panelRoot != null)
        {
            Destroy(_panelRoot.gameObject);
            _panelRoot = null;
        }

        var panelObject = new GameObject("IdleCalibrationControls");
        _panelRoot = panelObject.transform;
        _panelRoot.position = panelWorldPosition;
        _panelRoot.rotation = Quaternion.Euler(panelWorldEuler);

        if (createDirectionalButtons)
        {
            CreateButton("UP", new Vector3(0f, buttonSpacingMeters, 0f), new Color(0.25f, 0.9f, 0.25f), MoveUp);
            CreateButton("DOWN", new Vector3(0f, -buttonSpacingMeters, 0f), new Color(0.95f, 0.5f, 0.25f), MoveDown);
            CreateButton("LEFT", new Vector3(-buttonSpacingMeters, 0f, 0f), new Color(0.25f, 0.7f, 1f), MoveLeft);
            CreateButton("RIGHT", new Vector3(buttonSpacingMeters, 0f, 0f), new Color(0.95f, 0.8f, 0.25f), MoveRight);
            CreateButton("LOG", Vector3.zero, new Color(0.85f, 0.35f, 0.95f), LogCurrentPose);
        }
        else
        {
            CreateButton("LOG", new Vector3(0f, buttonSpacingMeters * 0.9f, 0f), new Color(0.85f, 0.35f, 0.95f), LogCurrentPose);
        }

        if (createGrabHandle)
        {
            CreateGrabHandle(grabHandleLocalPosition);
        }

        var statusObj = new GameObject("StatusText");
        statusObj.transform.SetParent(_panelRoot, false);
        statusObj.transform.localPosition = new Vector3(0f, buttonSpacingMeters * 1.9f, 0f);
        _statusText = statusObj.AddComponent<TextMesh>();
        _statusText.anchor = TextAnchor.MiddleCenter;
        _statusText.alignment = TextAlignment.Center;
        _statusText.fontSize = 64;
        _statusText.characterSize = 0.0045f;
        _statusText.color = Color.white;
        _statusText.transform.localRotation = Quaternion.Euler(0f, textYawOffsetDegrees, 0f);
        _panelTexts.Add(_statusText);

        UpdateStatusText();
    }

    [ContextMenu("Move Up")]
    public void MoveUp()
    {
        MoveTarget(new Vector3(0f, moveStepMeters, 0f), "move_up");
    }

    [ContextMenu("Move Down")]
    public void MoveDown()
    {
        MoveTarget(new Vector3(0f, -moveStepMeters, 0f), "move_down");
    }

    [ContextMenu("Move Left")]
    public void MoveLeft()
    {
        MoveTarget(new Vector3(-moveStepMeters, 0f, 0f), "move_left");
    }

    [ContextMenu("Move Right")]
    public void MoveRight()
    {
        MoveTarget(new Vector3(moveStepMeters, 0f, 0f), "move_right");
    }

    [ContextMenu("Log Current Pose")]
    public void LogCurrentPose()
    {
        LogSnapshot("manual_log", Vector3.zero);
    }

    private void CreateGrabHandle(Vector3 localPosition)
    {
        var handle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        handle.name = "Calib_GrabHandle";
        handle.transform.SetParent(_panelRoot, false);
        handle.transform.localPosition = localPosition;
        handle.transform.localScale = Vector3.one * grabHandleSizeMeters;

        var renderer = handle.GetComponent<MeshRenderer>();
        if (renderer != null)
        {
            renderer.material.color = new Color(0.95f, 0.2f, 0.2f);
        }

        var grab = handle.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
        grab.selectEntered.AddListener(_ => OnGrabStart());
        grab.selectExited.AddListener(_ => OnGrabEnd());
        grab.throwOnDetach = false;
        grab.attachEaseInTime = 0.1f;

        var rb = handle.GetComponent<Rigidbody>();
        if (rb == null)
        {
            rb = handle.AddComponent<Rigidbody>();
        }

        rb.useGravity = false;
        rb.isKinematic = true;
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        rb.velocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        _grabHandleRigidbody = rb;

        _grabHandleTransform = handle.transform;
        _grabHandleHomeLocalPosition = localPosition;

        var labelObj = new GameObject("Label");
        labelObj.transform.SetParent(handle.transform, false);
        labelObj.transform.localPosition = new Vector3(0f, grabHandleSizeMeters * 0.9f, 0f);

        var text = labelObj.AddComponent<TextMesh>();
        text.text = "DRAG XYZ";
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.fontSize = 72;
        text.characterSize = 0.006f;
        text.color = Color.white;
        text.transform.localRotation = Quaternion.Euler(0f, textYawOffsetDegrees, 0f);
        _panelTexts.Add(text);
    }

    private void OnGrabStart()
    {
        if (_grabHandleTransform == null)
        {
            return;
        }

        if (_grabHandleRigidbody != null)
        {
            _grabHandleRigidbody.velocity = Vector3.zero;
            _grabHandleRigidbody.angularVelocity = Vector3.zero;
            _grabHandleRigidbody.useGravity = false;
        }

        _grabActive = true;
        _lastGrabPos = _grabHandleTransform.position;
        _grabAccumulatedDelta = Vector3.zero;
        LogSnapshot("grab_start", Vector3.zero);
    }

    private void OnGrabEnd()
    {
        _grabActive = false;
        LogSnapshot("grab_end", _grabAccumulatedDelta);

        if (_grabHandleRigidbody != null)
        {
            _grabHandleRigidbody.velocity = Vector3.zero;
            _grabHandleRigidbody.angularVelocity = Vector3.zero;
            _grabHandleRigidbody.useGravity = false;
        }

        if (snapHandleBackOnRelease && _grabHandleTransform != null)
        {
            _grabHandleTransform.localPosition = _grabHandleHomeLocalPosition;
        }
    }

    private void MoveTarget(Vector3 delta, string eventName)
    {
        if (!ResolveTargetRoot())
        {
            Debug.LogWarning("CALIB_MARKER,event=move_ignored,reason=target_missing");
            return;
        }

        targetRoot.position += delta;
        ApplyDeltaToLinkedRoots(delta);
        LogSnapshot(eventName, delta);
    }

    private bool ResolveTargetRoot()
    {
        if (targetRoot != null)
        {
            return true;
        }

        var targetObj = GameObject.Find(fallbackTargetPath);
        if (targetObj != null)
        {
            targetRoot = targetObj.transform;
            return true;
        }

        targetObj = GameObject.Find("IdleGuides");
        if (targetObj != null)
        {
            targetRoot = targetObj.transform;
            return true;
        }

        return false;
    }

    private void ResolveLinkedRoots()
    {
        _linkedRoots.Clear();
        if (!moveLinkedRootsWithTarget || linkedRootPaths == null)
        {
            return;
        }

        for (var i = 0; i < linkedRootPaths.Length; i++)
        {
            var rawPath = linkedRootPaths[i];
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            var path = rawPath.Trim();
            var targetObj = GameObject.Find(path);
            if (targetObj == null)
            {
                continue;
            }

            var root = targetObj.transform;
            if (root == null || root == targetRoot || _linkedRoots.Contains(root))
            {
                continue;
            }

            _linkedRoots.Add(root);
        }
    }

    private void ApplyDeltaToLinkedRoots(Vector3 delta)
    {
        if (!moveLinkedRootsWithTarget || delta.sqrMagnitude < 0.00000001f)
        {
            return;
        }

        if (_linkedRoots.Count == 0)
        {
            ResolveLinkedRoots();
        }

        for (var i = 0; i < _linkedRoots.Count; i++)
        {
            var root = _linkedRoots[i];
            if (root == null)
            {
                continue;
            }

            root.position += delta;
        }
    }

    private void CreateButton(string label, Vector3 localPosition, Color color, Action onPress)
    {
        var buttonObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        buttonObj.name = $"Calib_{label}";
        buttonObj.transform.SetParent(_panelRoot, false);
        buttonObj.transform.localPosition = localPosition;
        buttonObj.transform.localScale = Vector3.one * buttonSizeMeters;

        var renderer = buttonObj.GetComponent<MeshRenderer>();
        if (renderer != null)
        {
            renderer.material.color = color;
        }

        var interactable = buttonObj.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>();
        interactable.selectEntered.AddListener(_ => onPress?.Invoke());

        var labelObj = new GameObject("Label");
        labelObj.transform.SetParent(buttonObj.transform, false);
        labelObj.transform.localPosition = new Vector3(0f, 0f, buttonSizeMeters * 0.7f);

        var text = labelObj.AddComponent<TextMesh>();
        text.text = label;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.fontSize = 72;
        text.characterSize = 0.006f;
        text.color = Color.black;
        text.transform.localRotation = Quaternion.Euler(0f, textYawOffsetDegrees, 0f);
        _panelTexts.Add(text);
    }

    private void PrepareLogFile()
    {
        if (!logToCsv)
        {
            return;
        }

        _logPath = Path.Combine(Application.persistentDataPath, logFileName);
        if (File.Exists(_logPath))
        {
            return;
        }

        var header = "utc_iso,utc_unix_ms,event,delta_x,delta_y,delta_z,target_x,target_y,target_z,idle_focus_x,idle_focus_y,idle_focus_z,idle_hand_l_x,idle_hand_l_y,idle_hand_l_z,idle_hand_r_x,idle_hand_r_y,idle_hand_r_z,idle_periph_focus_x,idle_periph_focus_y,idle_periph_focus_z,idle_periph_hand_l_x,idle_periph_hand_l_y,idle_periph_hand_l_z,idle_periph_hand_r_x,idle_periph_hand_r_y,idle_periph_hand_r_z";
        File.WriteAllText(_logPath, header + Environment.NewLine, Encoding.UTF8);
    }

    private void LogSnapshot(string eventName, Vector3 delta)
    {
        var utcNow = DateTimeOffset.UtcNow;

        var targetPos = targetRoot != null ? targetRoot.position : Vector3.zero;
        var idleFocus = GetMarkerPosition("IdleFocus");
        var idleHandL = GetMarkerPosition("IdleHandL");
        var idleHandR = GetMarkerPosition("IdleHandR");
        var idlePeriphFocus = GetMarkerPosition("IdlePeripheralFocus");
        var idlePeriphHandL = GetMarkerPosition("IdlePeripheralHandL");
        var idlePeriphHandR = GetMarkerPosition("IdlePeripheralHandR");

        var logLine =
            $"CALIB_MARKER,event={eventName}" +
            $",utc_ms={utcNow.ToUnixTimeMilliseconds()}" +
            $",delta={ToVec(delta)}" +
            $",target={ToVec(targetPos)}" +
            $",idle_focus={ToVec(idleFocus)}" +
            $",idle_hand_l={ToVec(idleHandL)}" +
            $",idle_hand_r={ToVec(idleHandR)}" +
            $",idle_periph_focus={ToVec(idlePeriphFocus)}" +
            $",idle_periph_hand_l={ToVec(idlePeriphHandL)}" +
            $",idle_periph_hand_r={ToVec(idlePeriphHandR)}";

        Debug.Log(logLine);

        if (logToCsv)
        {
            if (string.IsNullOrWhiteSpace(_logPath))
            {
                PrepareLogFile();
            }

            var csvLine =
                $"{utcNow:O},{utcNow.ToUnixTimeMilliseconds()},{eventName}," +
                $"{delta.x:F4},{delta.y:F4},{delta.z:F4}," +
                $"{targetPos.x:F4},{targetPos.y:F4},{targetPos.z:F4}," +
                $"{idleFocus.x:F4},{idleFocus.y:F4},{idleFocus.z:F4}," +
                $"{idleHandL.x:F4},{idleHandL.y:F4},{idleHandL.z:F4}," +
                $"{idleHandR.x:F4},{idleHandR.y:F4},{idleHandR.z:F4}," +
                $"{idlePeriphFocus.x:F4},{idlePeriphFocus.y:F4},{idlePeriphFocus.z:F4}," +
                $"{idlePeriphHandL.x:F4},{idlePeriphHandL.y:F4},{idlePeriphHandL.z:F4}," +
                $"{idlePeriphHandR.x:F4},{idlePeriphHandR.y:F4},{idlePeriphHandR.z:F4}";

            File.AppendAllText(_logPath, csvLine + Environment.NewLine, Encoding.UTF8);
        }

        UpdateStatusText();
    }

    private Vector3 GetMarkerPosition(string markerName)
    {
        if (targetRoot != null)
        {
            var marker = targetRoot.Find(markerName);
            if (marker != null)
            {
                return marker.position;
            }
        }

        var markerObj = GameObject.Find(markerName);
        return markerObj != null ? markerObj.transform.position : Vector3.zero;
    }

    private void UpdateStatusText()
    {
        if (_statusText == null)
        {
            return;
        }

        var targetPos = targetRoot != null ? targetRoot.position : Vector3.zero;
        _statusText.text =
            $"Idle Calibrator\nStep: {moveStepMeters:F2}m\n" +
            $"Target Root: ({targetPos.x:F2}, {targetPos.y:F2}, {targetPos.z:F2})";
    }

    private void LateUpdate()
    {
        HandleGrabMove();
    }

    private void HandleGrabMove()
    {
        if (!_grabActive || _grabHandleTransform == null || !ResolveTargetRoot())
        {
            return;
        }

        var current = _grabHandleTransform.position;
        var delta = current - _lastGrabPos;
        if (delta.sqrMagnitude < 0.00000001f)
        {
            return;
        }

        var scaledDelta = delta * Mathf.Max(0.1f, grabResponseScale);
        targetRoot.position += scaledDelta;
        ApplyDeltaToLinkedRoots(scaledDelta);
        _lastGrabPos = current;
        _grabAccumulatedDelta += scaledDelta;
        UpdateStatusText();
    }

    private static string ToVec(Vector3 value)
    {
        return $"[{value.x:F4}|{value.y:F4}|{value.z:F4}]";
    }
}
