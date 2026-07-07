using UnityEngine;

[CreateAssetMenu(
    fileName = "PerceptualSafetyConfig",
    menuName = "Governor/Perceptual Safety Config")]
public class PerceptualSafetyConfig : ScriptableObject
{
    [Header("Velocity Thresholds (m/s)")]
    [Tooltip("Promote from low-cost mode when motion exceeds this speed.")]
    [Min(0f)] public float lowToMidEntryMps = 0.18f;

    [Tooltip("Demote from mid mode when motion falls below this speed.")]
    [Min(0f)] public float midToLowExitMps = 0.12f;

    [Tooltip("Promote from mid mode when motion exceeds this speed.")]
    [Min(0f)] public float midToHighEntryMps = 0.35f;

    [Tooltip("Demote from high mode when motion falls below this speed.")]
    [Min(0f)] public float highToMidExitMps = 0.24f;

    [Header("Transition Guards")]
    [Tooltip("Minimum time between two consecutive mode switches.")]
    [Min(0f)] public float debounceMs = 150f;

    [Tooltip("Minimum time to remain in a mode before allowing another switch.")]
    [Min(0f)] public float minDwellMs = 500f;

    [Header("Perceptual Safety")]
    [Tooltip("Prefer downshifting only if motion is below perceptual concealment speed.")]
    [Min(0f)] public float jitterConcealSpeedMps = 0.10f;

    [Tooltip("Block downshifts when speed is above jitterConcealSpeedMps.")]
    public bool gateDownshiftByPerceptualSpeed = true;

    [Tooltip("Optional multiplier applied to thresholds for peripheral states (< 1 makes downshift easier).")]
    [Range(0.5f, 1.5f)] public float peripheralThresholdMultiplier = 0.90f;
}
