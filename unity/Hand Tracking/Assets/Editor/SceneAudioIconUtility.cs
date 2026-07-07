using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Hides noisy audio gizmo icons in the Scene view.
/// Runs on editor load and provides menu commands to toggle visibility.
/// </summary>
[InitializeOnLoad]
public static class SceneAudioIconUtility
{
    private static readonly string[] AudioScriptClasses =
    {
        "AudioSource",
        "AudioListener",
        "AudioReverbZone"
    };

    static SceneAudioIconUtility()
    {
        EditorApplication.delayCall += HideAudioIcons;
    }

    [MenuItem("Tools/Scene/Hide Audio Icons")]
    public static void HideAudioIcons()
    {
        SetAudioIconsEnabled(false);
    }

    [MenuItem("Tools/Scene/Show Audio Icons")]
    public static void ShowAudioIcons()
    {
        SetAudioIconsEnabled(true);
    }

    private static void SetAudioIconsEnabled(bool enabled)
    {
        var annotationUtilityType = Type.GetType("UnityEditor.AnnotationUtility, UnityEditor");
        if (annotationUtilityType == null)
        {
            Debug.LogWarning("SCENE_AUDIO_ICONS: AnnotationUtility not found.");
            return;
        }

        var getAnnotations = annotationUtilityType.GetMethod("GetAnnotations", BindingFlags.Static | BindingFlags.NonPublic);
        var setIconEnabled = annotationUtilityType.GetMethod("SetIconEnabled", BindingFlags.Static | BindingFlags.NonPublic);
        if (getAnnotations == null || setIconEnabled == null)
        {
            Debug.LogWarning("SCENE_AUDIO_ICONS: Required AnnotationUtility methods not available.");
            return;
        }

        var annotations = getAnnotations.Invoke(null, null) as Array;
        if (annotations == null)
        {
            Debug.LogWarning("SCENE_AUDIO_ICONS: Could not enumerate annotations.");
            return;
        }

        var toggled = 0;
        foreach (var annotation in annotations)
        {
            if (annotation == null)
            {
                continue;
            }

            var annotationType = annotation.GetType();
            var classIdField = annotationType.GetField("classID");
            var scriptClassField = annotationType.GetField("scriptClass");
            if (classIdField == null || scriptClassField == null)
            {
                continue;
            }

            var classId = (int)classIdField.GetValue(annotation);
            var scriptClass = scriptClassField.GetValue(annotation) as string;
            if (string.IsNullOrEmpty(scriptClass))
            {
                continue;
            }

            for (var i = 0; i < AudioScriptClasses.Length; i++)
            {
                if (!string.Equals(scriptClass, AudioScriptClasses[i], StringComparison.Ordinal))
                {
                    continue;
                }

                setIconEnabled.Invoke(null, new object[] { classId, scriptClass, enabled ? 1 : 0 });
                toggled++;
                break;
            }
        }

        SceneView.RepaintAll();
        Debug.Log($"SCENE_AUDIO_ICONS: {(enabled ? "shown" : "hidden")} ({toggled} entries updated).");
    }
}
