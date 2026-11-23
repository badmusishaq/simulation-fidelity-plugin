using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed class ProjectFidelityProfile : ScriptableObject
    {
        public SceneAsset scene;
        [TextArea] public string[] visual = { "Required cues are readable in the intended view." };
        [Tooltip("Optional measured ranges from an approved reference or visual specification.")]
        public VisualReferenceCheck[] visualReferences = new VisualReferenceCheck[0];
        [TextArea] public string[] interaction = { "The specified player input produces the expected response." };
        [TextArea] public string[] procedural = { "The required gameplay sequence completes in the intended order." };
        [Min(0)] public float warmupSeconds = 2;
        [Min(1)] public float targetHz = 60;
        [Range(0, 100)] public float maximumMissPercent = 5;
        [Range(0.01f, 100)] public float zeroScoreMissPercent = 20;
        public Vector4 weights = new Vector4(25, 25, 25, 25);
        [SerializeField, HideInInspector] internal int weightPreset = -1;
    }

    internal static class XfamWeightPresets
    {
        internal const string TotalWarning = "XFAM weights must be non-negative and total 100 before you can run.";

        internal static bool IsValid(float visual, float interaction, float procedural, float performance)
        {
            double total = (double)visual + interaction + procedural + performance;
            return visual >= 0 && interaction >= 0 && procedural >= 0 && performance >= 0 &&
                System.Math.Abs(total - 100) <= 0.00001;
        }

        internal static bool IsValid(Vector4 weights) => IsValid(weights.x, weights.y, weights.z, weights.w);

        internal static void DrawTotalWarning(Vector4 weights)
        {
            if (!IsValid(weights))
                EditorGUILayout.HelpBox($"{TotalWarning} Current total: {(double)weights.x + weights.y + weights.z + weights.w:G8}.",
                    MessageType.Warning);
        }

        internal static readonly string[] Names = { "Gameplay controls", "Balanced", "Procedure training", "Visual recognition", "Custom" };
        internal static readonly float[][] Values =
        {
            new[] { 15f, 35f, 25f, 25f },
            new[] { 25f, 25f, 25f, 25f },
            new[] { 10f, 25f, 45f, 20f },
            new[] { 45f, 20f, 15f, 20f }
        };

        internal static void Draw(SerializedObject profile)
        {
            var weights = profile.FindProperty(nameof(ProjectFidelityProfile.weights));
            var preset = profile.FindProperty(nameof(ProjectFidelityProfile.weightPreset));
            var current = weights.vector4Value;
            int custom = Values.Length;
            int matching = System.Array.FindIndex(Values, values => current.Equals(ToVector(values)));
            int selected = preset.intValue == custom || matching < 0 ? custom : matching;
            int next = EditorGUILayout.Popup("XFAM weight preset", selected, Names);
            if (next != selected)
            {
                preset.intValue = next;
                if (next != custom)
                    current = ToVector(Values[next]);
            }

            EditorGUI.BeginChangeCheck();
            current.x = EditorGUILayout.DelayedFloatField("Visual fidelity", current.x);
            current.y = EditorGUILayout.DelayedFloatField("Interaction fidelity", current.y);
            current.z = EditorGUILayout.DelayedFloatField("Procedural fidelity", current.z);
            current.w = EditorGUILayout.DelayedFloatField("Performance fidelity", current.w);
            if (EditorGUI.EndChangeCheck())
                preset.intValue = custom;
            if (!current.Equals(weights.vector4Value))
                weights.vector4Value = current;
            EditorGUILayout.LabelField("Presets are starting points. Choose the one that fits the experience.", EditorStyles.wordWrappedMiniLabel);
        }

        private static Vector4 ToVector(float[] values) => new Vector4(values[0], values[1], values[2], values[3]);
    }

    [CustomEditor(typeof(ProjectFidelityProfile))]
    internal sealed class ProjectFidelityProfileInspector : UnityEditor.Editor
    {
        private bool showTiming;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.scene)));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Checklist", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.visual)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.interaction)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.procedural)));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("XFAM weights (%)", EditorStyles.boldLabel);
            XfamWeightPresets.Draw(serializedObject);

            EditorGUILayout.Space();
            showTiming = EditorGUILayout.Foldout(showTiming, "Performance timing", true);
            if (showTiming)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.targetHz)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.maximumMissPercent)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.zeroScoreMissPercent)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.warmupSeconds)));
                }
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.visualReferences)),
                new GUIContent("Visual reference ranges"), true);

            serializedObject.ApplyModifiedProperties();
            XfamWeightPresets.DrawTotalWarning(((ProjectFidelityProfile)target).weights);
        }
    }
}
