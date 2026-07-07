using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[DisallowMultipleComponent]
public class InteractorProfileStressSpawner : MonoBehaviour
{
    private static void LogInfo(string message)
    {
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
    }

    [Header("Grid")]
    [SerializeField, Min(1)] private int columns = 14;
    [SerializeField, Min(1)] private int rows = 12;
    [SerializeField] private Vector3 volumeCenterLocal = new Vector3(0f, 1.15f, 0.45f);
    [SerializeField] private Vector2 spacing = new Vector2(0.055f, 0.055f);
    [SerializeField] private Vector3 buttonScale = new Vector3(0.04f, 0.02f, 0.04f);
    [SerializeField] private bool faceTowardOrigin = true;

    [Header("Rendering")]
    [SerializeField] private Color buttonColor = new Color(0.14f, 0.62f, 0.85f, 1f);
    [SerializeField] private bool emitLogs = true;

    [Header("Lifecycle")]
    [SerializeField] private bool regenerateOnStart = true;
    [SerializeField] private bool clearExistingOnRegenerate = true;
    [SerializeField] private Transform generatedRoot;

    private readonly List<GameObject> _spawnedButtons = new List<GameObject>();

    private void Start()
    {
        if (regenerateOnStart)
        {
            Regenerate();
        }
    }

    [ContextMenu("Regenerate")]
    public void Regenerate()
    {
        if (clearExistingOnRegenerate)
        {
            ClearGeneratedImmediate();
        }

        EnsureGeneratedRoot();
        SpawnGrid();

        if (!emitLogs)
        {
            return;
        }

        LogInfo(
            "INTERACTOR_PROFILE_STRESS" +
            ",event=generated" +
            $",count={_spawnedButtons.Count}" +
            $",columns={columns}" +
            $",rows={rows}" +
            $",mono_ms={(long)(Time.realtimeSinceStartupAsDouble * 1000.0)}");
    }

    private void EnsureGeneratedRoot()
    {
        if (generatedRoot != null)
        {
            return;
        }

        var existing = transform.Find("GeneratedInteractorPanel");
        if (existing != null)
        {
            generatedRoot = existing;
            return;
        }

        var root = new GameObject("GeneratedInteractorPanel");
        root.transform.SetParent(transform, false);
        generatedRoot = root.transform;
    }

    private void SpawnGrid()
    {
        float xStart = -(columns - 1) * spacing.x * 0.5f;
        float yStart = -(rows - 1) * spacing.y * 0.5f;

        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                Vector3 localPosition = volumeCenterLocal + new Vector3(
                    xStart + column * spacing.x,
                    yStart + row * spacing.y,
                    0f);

                var button = GameObject.CreatePrimitive(PrimitiveType.Cube);
                button.name = $"InteractorStressButton_{row:00}_{column:00}";
                button.transform.SetParent(generatedRoot, false);
                button.transform.localPosition = localPosition;
                button.transform.localScale = buttonScale;

                if (faceTowardOrigin)
                {
                    Vector3 towardOrigin = (Vector3.zero - button.transform.position);
                    towardOrigin.y = 0f;
                    if (towardOrigin.sqrMagnitude > 0.0001f)
                    {
                        button.transform.rotation = Quaternion.LookRotation(towardOrigin.normalized, Vector3.up);
                    }
                }

                var renderer = button.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.material.color = buttonColor;
                }

                var collider = button.GetComponent<BoxCollider>();
                var interactable = button.AddComponent<XRSimpleInteractable>();
                var pokeFilter = button.AddComponent<XRPokeFilter>();

                pokeFilter.pokeInteractable = interactable;
                pokeFilter.pokeCollider = collider;

                _spawnedButtons.Add(button);
            }
        }
    }

    private void ClearGeneratedImmediate()
    {
        if (generatedRoot == null)
        {
            var existing = transform.Find("GeneratedInteractorPanel");
            if (existing != null)
            {
                generatedRoot = existing;
            }
        }

        if (generatedRoot != null)
        {
            for (int i = generatedRoot.childCount - 1; i >= 0; i--)
            {
                var child = generatedRoot.GetChild(i);
                if (Application.isPlaying)
                {
                    Destroy(child.gameObject);
                }
                else
                {
                    DestroyImmediate(child.gameObject);
                }
            }
        }

        _spawnedButtons.Clear();
    }
}
