using Oculus.Interaction;
using UnityEngine;

[DisallowMultipleComponent]
public class D20RollIndicator : MonoBehaviour
{
    private const string LabelObjectName = "D20RollLabel";

    [SerializeField] private Rigidbody targetRigidbody;
    [SerializeField] private Grabbable grabbable;
    [SerializeField] private Vector3 labelLocalOffset = new Vector3(0f, 0.12f, 0f);
    [SerializeField] private Color labelColor = new Color(0.98f, 0.92f, 0.72f, 1f);
    [SerializeField] private Color nat20Color = new Color(0.30f, 0.95f, 0.40f, 1f);
    [SerializeField] private Color nat1Color = new Color(0.94f, 0.28f, 0.20f, 1f);
    [SerializeField, Min(0.005f)] private float minDistanceFromHomeForRoll = 0.045f;
    [SerializeField, Min(0f)] private float settleLinearSpeed = 0.08f;
    [SerializeField, Min(0f)] private float settleAngularSpeed = 0.35f;
    [SerializeField, Min(0.05f)] private float homeSettleDurationSeconds = 0.2f;

    private TextMesh _labelMesh;
    private Transform _labelTransform;
    private Vector3 _homePosition;
    private Quaternion _homeRotation;
    private float _homeSettledTimer;
    private bool _wasUserGrabbedAway;
    private bool _waitingForReleaseSettle;

    private void Awake()
    {
        if (targetRigidbody == null)
        {
            targetRigidbody = GetComponent<Rigidbody>();
        }

        if (grabbable == null)
        {
            grabbable = GetComponent<Grabbable>();
        }

        _homePosition = transform.position;
        _homeRotation = transform.rotation;
        EnsureLabelExists();
        SetLabelVisible(false);
    }

    private void Update()
    {
        if (targetRigidbody == null)
        {
            return;
        }

        EnsureLabelExists();

        float distanceFromHome = Vector3.Distance(transform.position, _homePosition);
        float linearSpeed = targetRigidbody.velocity.magnitude;
        float angularSpeed = targetRigidbody.angularVelocity.magnitude;
        bool awayFromHome = distanceFromHome >= minDistanceFromHomeForRoll;
        bool userGrabbedAway = awayFromHome && IsSelected();

        if (userGrabbedAway)
        {
            _wasUserGrabbedAway = true;
            _waitingForReleaseSettle = false;
            _homeSettledTimer = 0f;
            SetLabelVisible(false);
            return;
        }

        if (_wasUserGrabbedAway && !userGrabbedAway)
        {
            _wasUserGrabbedAway = false;
            _waitingForReleaseSettle = true;
            _homeSettledTimer = 0f;
            SetLabelVisible(false);
        }
        else if (awayFromHome && !IsSelected())
        {
            _waitingForReleaseSettle = true;
            SetLabelVisible(false);
        }

        if (!_waitingForReleaseSettle)
        {
            return;
        }

        bool settled =
            linearSpeed <= settleLinearSpeed &&
            angularSpeed <= settleAngularSpeed;
        if (!settled)
        {
            _homeSettledTimer = 0f;
            SetLabelVisible(false);
            return;
        }

        _homeSettledTimer += Time.deltaTime;
        if (_homeSettledTimer < homeSettleDurationSeconds)
        {
            return;
        }

        _waitingForReleaseSettle = false;
        _homeSettledTimer = 0f;
        SnapBackHome();
        ApplyRoll(Random.Range(1, 21));
    }

    private void LateUpdate()
    {
        if (_labelTransform == null || !_labelTransform.gameObject.activeSelf)
        {
            return;
        }

        _labelTransform.localPosition = labelLocalOffset;

        var mainCamera = Camera.main;
        if (mainCamera == null)
        {
            return;
        }

        Vector3 forward = _labelTransform.position - mainCamera.transform.position;
        if (forward.sqrMagnitude > 0.0001f)
        {
            _labelTransform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        }
    }

    private void ApplyRoll(int value)
    {
        if (_labelMesh == null)
        {
            return;
        }

        _labelMesh.color = labelColor;
        if (value == 20)
        {
            _labelMesh.text = "NAT 20 !";
            _labelMesh.color = nat20Color;
        }
        else if (value == 1)
        {
            _labelMesh.text = "NAT 1 !";
            _labelMesh.color = nat1Color;
        }
        else
        {
            _labelMesh.text = value.ToString();
        }

        SetLabelVisible(true);
    }

    private void SnapBackHome()
    {
        transform.SetPositionAndRotation(_homePosition, _homeRotation);

        if (targetRigidbody == null)
        {
            return;
        }

        targetRigidbody.velocity = Vector3.zero;
        targetRigidbody.angularVelocity = Vector3.zero;
        targetRigidbody.position = _homePosition;
        targetRigidbody.rotation = _homeRotation;
    }

    private bool IsSelected()
    {
        return grabbable != null && grabbable.GrabPoints != null && grabbable.GrabPoints.Count > 0;
    }

    private void EnsureLabelExists()
    {
        if (_labelTransform == null)
        {
            _labelTransform = transform.Find(LabelObjectName);
        }

        if (_labelTransform == null)
        {
            var labelObject = new GameObject(LabelObjectName);
            labelObject.transform.SetParent(transform, false);
            labelObject.transform.localPosition = labelLocalOffset;
            _labelTransform = labelObject.transform;
        }

        if (_labelMesh == null)
        {
            _labelMesh = _labelTransform.GetComponent<TextMesh>();
        }

        if (_labelMesh != null)
        {
            return;
        }

        _labelMesh = _labelTransform.gameObject.AddComponent<TextMesh>();
        _labelMesh.anchor = TextAnchor.MiddleCenter;
        _labelMesh.alignment = TextAlignment.Center;
        _labelMesh.characterSize = 0.02f;
        _labelMesh.fontSize = 96;
        _labelMesh.color = labelColor;

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font != null)
        {
            _labelMesh.font = font;
            var labelRenderer = _labelMesh.GetComponent<MeshRenderer>();
            if (labelRenderer != null)
            {
                labelRenderer.sharedMaterial = font.material;
            }
        }
    }

    private void SetLabelVisible(bool visible)
    {
        if (_labelMesh != null)
        {
            _labelMesh.gameObject.SetActive(visible);
        }
    }
}
