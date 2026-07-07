using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;


[DisallowMultipleComponent]
public class InteractorLoadSweepSpawner : MonoBehaviour
{
    public enum InteractablePreset
    {
        Count10 = 10,
        Count20 = 20,
        Count50 = 50,
        Count100 = 100,
        Count500 = 500,
        Count1000 = 1000,
    }

    [Header("Sweep Configuration")]
    [SerializeField] private InteractablePreset interactablePreset = InteractablePreset.Count500;
    [SerializeField] private Vector3 volumeCenterLocal = new Vector3(0f, 0.55f, 0.7f);
    [SerializeField] private Vector3 spacing = new Vector3(0.06f, 0.06f, 0.06f);
    [SerializeField, Min(0.005f)] private float colliderRadius = 0.02f;

    [Header("Lifecycle")]
    [SerializeField] private bool regenerateOnStart = true;
    [SerializeField] private bool clearExistingOnRegenerate = true;
    [SerializeField] private bool includeRigidbody = false;
    [SerializeField] private bool emitLogs = true;

    [Header("Optional Root Override")]
    [SerializeField] private Transform generatedRoot;

    [Header("Interaction Targeting")]
    [SerializeField] private string interactionLayerName = "Teleport";

    public int InteractableCount => (int)interactablePreset;

    private void Start()
    {
        if (!regenerateOnStart)
        {
            return;
        }

        Regenerate();
    }

    [ContextMenu("Regenerate Interactables")]
    public void Regenerate()
    {
        EnsureGeneratedRoot();

        if (clearExistingOnRegenerate)
        {
            ClearChildren();
        }

        int count = Mathf.Max(0, InteractableCount);
        if (count <= 0)
        {
            return;
        }

        var interactionMask = ResolveInteractionLayerMask();

        // Generate a vertical wall in front of the user/table:
        // X varies horizontally, Y varies vertically, Z stays fixed at center Z.
        int dimX = Mathf.CeilToInt(Mathf.Sqrt(count));
        int dimY = Mathf.CeilToInt((float)count / dimX);

        for (int i = 0; i < count; i++)
        {
            int x = i % dimX;
            int y = i / dimX;

            float xOffset = (x - (dimX - 1) * 0.5f) * spacing.x;
            // Build the wall upward from volumeCenterLocal.y (treat as wall base height).
            float yOffset = y * spacing.y;
            float zOffset = 0f;

            var interactableObject = new GameObject($"LoadInteractable_{i:D3}");
            interactableObject.transform.SetParent(generatedRoot, false);
            interactableObject.transform.localPosition = volumeCenterLocal + new Vector3(xOffset, yOffset, zOffset);
            interactableObject.transform.localRotation = Quaternion.identity;
            interactableObject.layer = gameObject.layer;

            var collider = interactableObject.AddComponent<SphereCollider>();
            collider.radius = colliderRadius;
            collider.isTrigger = false;

            if (includeRigidbody)
            {
                var rigidbody = interactableObject.AddComponent<Rigidbody>();
                rigidbody.isKinematic = true;
                rigidbody.useGravity = false;
            }

            var interactable = interactableObject.AddComponent<XRSimpleInteractable>();
            interactable.interactionLayers = interactionMask;
        }

        if (emitLogs)
        {
            Debug.Log(
                "LOAD_SWEEP" +
                ",event=generated" +
                $",count={count}" +
                $",interaction_layer_name={Sanitize(interactionLayerName)}" +
                $",interaction_layer_mask={interactionMask.value}" +
                $",scene={SceneManager.GetActiveScene().name}");
        }
    }

    [ContextMenu("Preset/10 Interactables")]
    private void Preset10()
    {
        interactablePreset = InteractablePreset.Count10;
        Regenerate();
    }

    [ContextMenu("Preset/20 Interactables")]
    private void Preset20()
    {
        interactablePreset = InteractablePreset.Count20;
        Regenerate();
    }

    [ContextMenu("Preset/50 Interactables")]
    private void Preset50()
    {
        interactablePreset = InteractablePreset.Count50;
        Regenerate();
    }

    [ContextMenu("Preset/100 Interactables")]
    private void Preset100()
    {
        interactablePreset = InteractablePreset.Count100;
        Regenerate();
    }

    [ContextMenu("Preset/500 Interactables")]
    private void Preset500()
    {
        interactablePreset = InteractablePreset.Count500;
        Regenerate();
    }

    [ContextMenu("Preset/1000 Interactables")]
    private void Preset1000()
    {
        interactablePreset = InteractablePreset.Count1000;
        Regenerate();
    }

    private void EnsureGeneratedRoot()
    {
        if (generatedRoot != null)
        {
            return;
        }

        var existing = transform.Find("Generated_Interactables");
        if (existing != null)
        {
            generatedRoot = existing;
            return;
        }

        var rootObject = new GameObject("Generated_Interactables");
        rootObject.transform.SetParent(transform, false);
        rootObject.transform.localPosition = Vector3.zero;
        rootObject.transform.localRotation = Quaternion.identity;
        rootObject.transform.localScale = Vector3.one;
        generatedRoot = rootObject.transform;
    }

    private void ClearChildren()
    {
        if (generatedRoot == null)
        {
            return;
        }

        for (int i = generatedRoot.childCount - 1; i >= 0; i--)
        {
            var child = generatedRoot.GetChild(i).gameObject;
            if (Application.isPlaying)
            {
                Destroy(child);
            }
            else
            {
                DestroyImmediate(child);
            }
        }
    }

    private InteractionLayerMask ResolveInteractionLayerMask()
    {
        var trimmedName = interactionLayerName == null ? string.Empty : interactionLayerName.Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return 1;
        }

        int maskValue = InteractionLayerMask.GetMask(trimmedName);
        if (maskValue != 0)
        {
            return maskValue;
        }

        Debug.LogWarning(
            "LOAD_SWEEP" +
            ",event=interaction_layer_fallback" +
            $",requested_layer={Sanitize(trimmedName)}" +
            ",fallback_layer=Default");
        return 1;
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
