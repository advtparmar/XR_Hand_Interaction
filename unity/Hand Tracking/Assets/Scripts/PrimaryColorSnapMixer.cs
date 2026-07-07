using System.Collections.Generic;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using Oculus.Interaction.Samples;
using UnityEngine;

[ExecuteAlways]
[DisallowMultipleComponent]
public class PrimaryColorSnapMixer : MonoBehaviour
{
    private const string GeneratedRootName = "GeneratedPrimaryColorSnapMixer";

    [SerializeField] private Vector3 basePosition = new Vector3(-0.38f, 0.82f, 0.34f);
    [SerializeField] private Vector3 floatingBallOffset = new Vector3(0f, 0.26f, 0f);
    [SerializeField] private Vector3 tokenHomeOffset = new Vector3(0f, 0.045f, -0.16f);
    [SerializeField, Min(0.01f)] private float socketSpacingMeters = 0.12f;
    [SerializeField, Min(0.01f)] private float tokenRadiusMeters = 0.045f;
    [SerializeField, Min(0.01f)] private float floatingBallRadiusMeters = 0.085f;
    [SerializeField, Min(0.01f)] private float snapAcceptanceMeters = 0.08f;
    [SerializeField] private bool hideSprayBottleOnStart = true;

    private readonly MixerChannel[] _channels = new MixerChannel[3];
    private Renderer _floatingBallRenderer;
    private MaterialPropertyBlock _propertyBlock;

    private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorPropertyId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorPropertyId = Shader.PropertyToID("_EmissionColor");

    private void OnEnable()
    {
        EnsureTaskBuilt();
    }

    private void Awake()
    {
        EnsureTaskBuilt();
    }

    private void EnsureTaskBuilt()
    {
        _propertyBlock = new MaterialPropertyBlock();

        if (hideSprayBottleOnStart)
        {
            HideIfFound("SprayBottle");
        }

        RebuildTask();
    }

    private void Update()
    {
        bool changed = false;
        for (int i = 0; i < _channels.Length; i++)
        {
            changed |= UpdateChannel(_channels[i]);
        }

        if (changed)
        {
            UpdateFloatingBallColor();
        }
    }

    private void RebuildTask()
    {
        Transform existing = transform.Find(GeneratedRootName);
        if (existing != null)
        {
            DestroyObject(existing.gameObject);
        }

        var root = new GameObject(GeneratedRootName);
        root.transform.SetParent(transform, false);

        _floatingBallRenderer = CreatePrimitive(
            "FloatingMixedColorBall",
            PrimitiveType.Sphere,
            basePosition + floatingBallOffset,
            Vector3.one * floatingBallRadiusMeters * 2f,
            new Color(0.12f, 0.12f, 0.12f, 1f),
            root.transform).GetComponent<Renderer>();

        CreateLabel(
            "ColorMixerInstruction",
            "Snap colors below to mix",
            basePosition + floatingBallOffset + new Vector3(0f, 0.16f, 0f),
            0.024f,
            Color.white,
            root.transform);

        CreateChannel(0, "Red", Color.red, -socketSpacingMeters, root.transform);
        CreateChannel(1, "Green", Color.green, 0f, root.transform);
        CreateChannel(2, "Blue", Color.blue, socketSpacingMeters, root.transform);

        UpdateFloatingBallColor();
    }

    private void CreateChannel(int index, string label, Color color, float xOffset, Transform parent)
    {
        Vector3 socketPosition = basePosition + new Vector3(xOffset, 0f, 0f);
        Vector3 homePosition = socketPosition + new Vector3(tokenHomeOffset.x, tokenRadiusMeters, tokenHomeOffset.z);

        GameObject socket = CreatePrimitive(
            $"{label}SnapInteractableSocket",
            PrimitiveType.Cylinder,
            socketPosition,
            new Vector3(0.095f, 0.008f, 0.095f),
            color * 0.55f,
            parent);
        Rigidbody socketRigidbody = socket.AddComponent<Rigidbody>();
        socketRigidbody.isKinematic = true;
        socketRigidbody.useGravity = false;
        SnapInteractable snapInteractable = socket.AddComponent<SnapInteractable>();
        snapInteractable.InjectRigidbody(socketRigidbody);

        Collider socketCollider = socket.GetComponent<Collider>();
        if (socketCollider != null)
        {
            socketCollider.isTrigger = true;
        }

        CreateLabel(
            $"{label}MixerLabel",
            label,
            socketPosition + new Vector3(0f, 0.018f, 0.055f),
            0.018f,
            color,
            parent);

        GameObject token = CreatePrimitive(
            $"{label}SnapInteractorToken",
            PrimitiveType.Sphere,
            homePosition,
            Vector3.one * tokenRadiusMeters * 2f,
            color,
            parent);
        Rigidbody tokenRigidbody = token.AddComponent<Rigidbody>();
        tokenRigidbody.useGravity = false;
        tokenRigidbody.mass = 0.08f;
        tokenRigidbody.drag = 4f;
        tokenRigidbody.angularDrag = 6f;
        tokenRigidbody.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;
        tokenRigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        Grabbable grabbable = token.AddComponent<Grabbable>();
        grabbable.InjectOptionalRigidbody(tokenRigidbody);
        grabbable.InjectOptionalThrowWhenUnselected(false);

        HandGrabInteractable handGrab = token.AddComponent<HandGrabInteractable>();
        handGrab.InjectRigidbody(tokenRigidbody);
        handGrab.InjectOptionalPointableElement(grabbable);

        DistanceHandGrabInteractable distanceHandGrab = token.AddComponent<DistanceHandGrabInteractable>();
        distanceHandGrab.InjectAllDistanceHandGrabInteractable(
            handGrab.SupportedGrabTypes,
            tokenRigidbody,
            handGrab.PinchGrabRules,
            handGrab.PalmGrabRules);
        distanceHandGrab.InjectOptionalHandGrabPoses(new List<HandGrabPose>(handGrab.HandGrabPoses));
        distanceHandGrab.InjectOptionalPointableElement(grabbable);

        token.AddComponent<InteractableTriggerBroadcaster>();

        GameObject snapPose = new GameObject($"{label}SnapInteractorPose");
        snapPose.transform.SetParent(token.transform, false);
        snapPose.transform.localPosition = Vector3.zero;
        snapPose.transform.localRotation = Quaternion.identity;
        snapPose.transform.localScale = Vector3.one;

        SnapInteractor snapInteractor = token.AddComponent<SnapInteractor>();
        snapInteractor.InjectAllSnapInteractor(grabbable, tokenRigidbody);
        snapInteractor.InjectOptionalSnapPoseTransform(snapPose.transform);
        snapInteractor.DistanceThreshold = snapAcceptanceMeters;

        RespawnOnDrop respawn = token.AddComponent<RespawnOnDrop>();
        respawn.enabled = false;

        _channels[index] = new MixerChannel
        {
            Label = label,
            Color = color,
            Token = token.transform,
            TokenRigidbody = tokenRigidbody,
            Grabbable = grabbable,
            HandGrabInteractable = handGrab,
            DistanceHandGrabInteractable = distanceHandGrab,
            Socket = socket.transform,
            SocketRenderer = socket.GetComponent<Renderer>(),
            SnapInteractable = snapInteractable,
            HomePosition = homePosition,
            Active = false
        };
    }

    private bool UpdateChannel(MixerChannel channel)
    {
        if (channel == null || channel.Token == null || channel.Socket == null)
        {
            return false;
        }

        if (IsGrabbed(channel))
        {
            channel.WasGrabbed = true;
            ConstrainTokenToTablePlane(channel);
            return false;
        }

        bool withinSocket = Vector3.Distance(channel.Token.position, channel.Socket.position) <= snapAcceptanceMeters;
        if (channel.WasGrabbed)
        {
            channel.WasGrabbed = false;
            if (withinSocket)
            {
                SnapTokenToSocket(channel);
            }
            else
            {
                ReturnTokenHome(channel);
            }
        }
        else if (channel.Active)
        {
            SnapTokenToSocket(channel);
        }

        bool nextActive = IsSnapSelected(channel) || IsTokenAtSocket(channel);
        if (channel.Active == nextActive)
        {
            return false;
        }

        channel.Active = nextActive;
        ApplySocketColor(channel);
        return true;
    }

    private void SnapTokenToSocket(MixerChannel channel)
    {
        channel.Token.SetPositionAndRotation(SocketSnapPosition(channel), Quaternion.identity);
        ZeroVelocity(channel.TokenRigidbody);
    }

    private void ReturnTokenHome(MixerChannel channel)
    {
        channel.Token.SetPositionAndRotation(channel.HomePosition, Quaternion.identity);
        ZeroVelocity(channel.TokenRigidbody);
        channel.Active = false;
        ApplySocketColor(channel);
    }

    private bool IsTokenAtSocket(MixerChannel channel)
    {
        Vector3 target = SocketSnapPosition(channel);
        return Vector3.Distance(channel.Token.position, target) <= 0.012f;
    }

    private Vector3 SocketSnapPosition(MixerChannel channel)
    {
        return new Vector3(channel.Socket.position.x, channel.HomePosition.y, channel.Socket.position.z);
    }

    private void ConstrainTokenToTablePlane(MixerChannel channel)
    {
        Vector3 position = channel.Token.position;
        position.y = channel.HomePosition.y;
        channel.Token.SetPositionAndRotation(position, Quaternion.identity);

        if (channel.TokenRigidbody == null)
        {
            return;
        }

        Vector3 velocity = channel.TokenRigidbody.velocity;
        velocity.y = 0f;
        channel.TokenRigidbody.velocity = velocity;
        channel.TokenRigidbody.angularVelocity = Vector3.zero;
    }

    private static bool IsGrabbed(MixerChannel channel)
    {
        return HasSelectingInteractor(channel.HandGrabInteractable) ||
               HasSelectingInteractor(channel.DistanceHandGrabInteractable);
    }

    private static bool HasSelectingInteractor(HandGrabInteractable interactable)
    {
        if (interactable == null)
        {
            return false;
        }

        foreach (IInteractorView _ in interactable.SelectingInteractorViews)
        {
            return true;
        }

        return false;
    }

    private static bool HasSelectingInteractor(DistanceHandGrabInteractable interactable)
    {
        if (interactable == null)
        {
            return false;
        }

        foreach (IInteractorView _ in interactable.SelectingInteractorViews)
        {
            return true;
        }

        return false;
    }

    private static bool IsSnapSelected(MixerChannel channel)
    {
        if (channel.SnapInteractable == null)
        {
            return false;
        }

        foreach (IInteractorView _ in channel.SnapInteractable.SelectingInteractorViews)
        {
            return true;
        }

        return false;
    }

    private static void ZeroVelocity(Rigidbody target)
    {
        if (target == null)
        {
            return;
        }

        target.velocity = Vector3.zero;
        target.angularVelocity = Vector3.zero;
    }

    private void UpdateFloatingBallColor()
    {
        Color mixed = Color.black;
        bool anyActive = false;
        for (int i = 0; i < _channels.Length; i++)
        {
            MixerChannel channel = _channels[i];
            if (channel == null || !channel.Active)
            {
                continue;
            }

            mixed.r = Mathf.Clamp01(mixed.r + channel.Color.r);
            mixed.g = Mathf.Clamp01(mixed.g + channel.Color.g);
            mixed.b = Mathf.Clamp01(mixed.b + channel.Color.b);
            anyActive = true;
        }

        if (!anyActive)
        {
            mixed = new Color(0.12f, 0.12f, 0.12f, 1f);
        }
        else
        {
            mixed.a = 1f;
        }

        ApplyRendererColor(_floatingBallRenderer, mixed, anyActive ? 1.2f : 0.35f);
    }

    private void ApplySocketColor(MixerChannel channel)
    {
        float emission = channel.Active ? 1.0f : 0.25f;
        Color color = channel.Active ? channel.Color : channel.Color * 0.45f;
        color.a = 1f;
        ApplyRendererColor(channel.SocketRenderer, color, emission);
    }

    private GameObject CreatePrimitive(
        string objectName,
        PrimitiveType primitiveType,
        Vector3 position,
        Vector3 scale,
        Color color,
        Transform parent)
    {
        GameObject instance = GameObject.CreatePrimitive(primitiveType);
        instance.name = objectName;
        instance.layer = InteractionLayer();
        instance.transform.SetParent(parent, true);
        instance.transform.SetPositionAndRotation(position, Quaternion.identity);
        instance.transform.localScale = scale;
        ApplyRendererColor(instance.GetComponent<Renderer>(), color, 0.45f);
        return instance;
    }

    private void CreateLabel(
        string objectName,
        string text,
        Vector3 position,
        float characterSize,
        Color color,
        Transform parent)
    {
        var label = new GameObject(objectName);
        label.layer = InteractionLayer();
        label.transform.SetParent(parent, true);
        label.transform.SetPositionAndRotation(position, Quaternion.identity);

        TextMesh textMesh = label.AddComponent<TextMesh>();
        textMesh.text = text;
        textMesh.anchor = TextAnchor.MiddleCenter;
        textMesh.alignment = TextAlignment.Center;
        textMesh.characterSize = characterSize;
        textMesh.fontSize = 72;
        textMesh.color = color;
    }

    private void LateUpdate()
    {
        Camera mainCamera = Camera.main;
        if (mainCamera == null)
        {
            return;
        }

        Transform root = transform.Find(GeneratedRootName);
        if (root == null)
        {
            return;
        }

        TextMesh[] labels = root.GetComponentsInChildren<TextMesh>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            Transform labelTransform = labels[i].transform;
            Vector3 forward = labelTransform.position - mainCamera.transform.position;
            if (forward.sqrMagnitude > 0.0001f)
            {
                labelTransform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            }
        }
    }

    private void ApplyRendererColor(Renderer targetRenderer, Color color, float emissionMultiplier)
    {
        if (targetRenderer == null)
        {
            return;
        }

        if (_propertyBlock == null)
        {
            _propertyBlock = new MaterialPropertyBlock();
        }
        targetRenderer.GetPropertyBlock(_propertyBlock);
        _propertyBlock.SetColor(ColorPropertyId, color);
        _propertyBlock.SetColor(BaseColorPropertyId, color);
        _propertyBlock.SetColor(EmissionColorPropertyId, color * emissionMultiplier);
        targetRenderer.SetPropertyBlock(_propertyBlock);
    }

    private static void HideIfFound(string objectName)
    {
        GameObject found = GameObject.Find(objectName);
        if (found != null)
        {
            found.SetActive(false);
        }
    }

    private void DestroyObject(GameObject target)
    {
        if (target == null)
        {
            return;
        }

        if (Application.isPlaying)
        {
            Destroy(target);
        }
        else
        {
            DestroyImmediate(target);
        }
    }

    private int InteractionLayer()
    {
        int waterLayer = LayerMask.NameToLayer("Water");
        return waterLayer >= 0 ? waterLayer : gameObject.layer;
    }

    private sealed class MixerChannel
    {
        public string Label;
        public Color Color;
        public Transform Token;
        public Rigidbody TokenRigidbody;
        public Grabbable Grabbable;
        public HandGrabInteractable HandGrabInteractable;
        public DistanceHandGrabInteractable DistanceHandGrabInteractable;
        public Transform Socket;
        public Renderer SocketRenderer;
        public SnapInteractable SnapInteractable;
        public Vector3 HomePosition;
        public bool Active;
        public bool WasGrabbed;
    }
}
