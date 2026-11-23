using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed class ProjectFidelityProfile : ScriptableObject
    {
        public SceneAsset scene;
        public ProjectReplayChecklist checklist = new ProjectReplayChecklist();
        [HideInInspector] public string[] visual;
        [Tooltip("Optional measured ranges from an approved reference or visual specification.")]
        public VisualReferenceCheck[] visualReferences = new VisualReferenceCheck[0];
        [Tooltip("Include explicitly approved triangle and vertex ranges in Visual Fidelity. Geometry budgets are reported separately.")]
        public bool scoreVisualGeometry;
        public GeometryBenchmarkSettings geometryBenchmark = new GeometryBenchmarkSettings();
        [HideInInspector] public string[] interaction;
        [HideInInspector] public string[] procedural;
        public bool useWarmup;
        [Min(0)] public float warmupSeconds = 2;
        [Range(30, 3600)] public int frameSamples = FrameTimingProbe.DefaultSampleCount;
        [Min(1)] public float targetHz = 60;
        [Range(0, 100)] public float maximumMissPercent = 5;
        [Range(0.01f, 100)] public float zeroScoreMissPercent = 20;
        public Vector4 weights = new Vector4(25, 25, 25, 25);
        [SerializeField, HideInInspector] internal bool generated;
        [SerializeField, HideInInspector] internal string[] previouslyGeneratedInteractions;
        [SerializeField, HideInInspector] internal string[] discoveredInputs;
        [SerializeField, HideInInspector] internal string[] discoveredMovementTargets;
        [SerializeField, HideInInspector] internal string[] discoveredGraphics;
        [SerializeField, HideInInspector] internal string[] discoveredCanvases;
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
        private bool showDiscovery;
        private int movementCandidate;
        private int inputCandidate;
        private int graphicCandidate;
        private int canvasCandidate;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.scene)));
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.checklist)),
                new GUIContent("Automatic checklist"), true);

            EditorGUILayout.Space();
            showTiming = EditorGUILayout.Foldout(showTiming, "Performance timing", true);
            if (showTiming)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.targetHz)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.maximumMissPercent)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.zeroScoreMissPercent)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.frameSamples)));
                    var warmup = serializedObject.FindProperty(nameof(ProjectFidelityProfile.useWarmup));
                    EditorGUILayout.PropertyField(warmup);
                    if (warmup.boolValue)
                        EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.warmupSeconds)));
                }
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.visualReferences)),
                new GUIContent("Visual reference ranges"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.scoreVisualGeometry)));
            var geometry = serializedObject.FindProperty(nameof(ProjectFidelityProfile.geometryBenchmark));
            EditorGUILayout.PropertyField(geometry, true);
            if (geometry.isExpanded)
                DrawCheckpointCapture(geometry);

            var profile = (ProjectFidelityProfile)target;
            showDiscovery = EditorGUILayout.Foldout(showDiscovery, "Discovered targets and inputs", true);
            if (showDiscovery)
            {
                var checklist = serializedObject.FindProperty(nameof(ProjectFidelityProfile.checklist));
                DrawPathPicker("Graphic", profile.discoveredGraphics, ref graphicCandidate,
                    checklist.FindPropertyRelative(nameof(ProjectReplayChecklist.graphicPaths)));
                DrawPathPicker("Canvas milestone", profile.discoveredCanvases, ref canvasCandidate,
                    checklist.FindPropertyRelative(nameof(ProjectReplayChecklist.milestones)));
                string[] targets = profile.discoveredMovementTargets ?? System.Array.Empty<string>();
                string[] inputs = profile.discoveredInputs ?? System.Array.Empty<string>();
                if (targets.Length > 0)
                    movementCandidate = EditorGUILayout.Popup("Movement target", Mathf.Clamp(movementCandidate, 0, targets.Length - 1), targets);
                if (inputs.Length > 0)
                    inputCandidate = EditorGUILayout.Popup("Input binding", Mathf.Clamp(inputCandidate, 0, inputs.Length - 1), inputs);
                using (new EditorGUI.DisabledScope(targets.Length == 0 || inputs.Length == 0))
                    if (GUILayout.Button("Add interaction check"))
                    {
                        var checks = checklist.FindPropertyRelative(nameof(ProjectReplayChecklist.interactionChecks));
                        var entry = checks.GetArrayElementAtIndex(checks.arraySize++);
                        string binding = inputs[inputCandidate];
                        string key = binding.Substring(binding.LastIndexOf(": ", System.StringComparison.Ordinal) + 2);
                        var candidate = InteractionDiscovery.Delivery(targets[movementCandidate], binding, key);
                        entry.FindPropertyRelative(nameof(MovementReplay.name)).stringValue = binding;
                        entry.FindPropertyRelative(nameof(MovementReplay.targetPath)).stringValue = targets[movementCandidate];
                        entry.FindPropertyRelative(nameof(MovementReplay.input)).stringValue = key;
                        entry.FindPropertyRelative(nameof(MovementReplay.backend)).enumValueIndex = (int)candidate.backend;
                        entry.FindPropertyRelative(nameof(MovementReplay.expectation)).enumValueIndex = (int)candidate.expectation;
                        entry.FindPropertyRelative(nameof(MovementReplay.measure)).enumValueIndex = (int)MovementAxis.GroundXZ;
                        entry.FindPropertyRelative(nameof(MovementReplay.controlValue)).vector2Value = candidate.controlValue;
                        entry.FindPropertyRelative(nameof(MovementReplay.legacyAxis)).stringValue = "";
                        entry.FindPropertyRelative(nameof(MovementReplay.holdSeconds)).floatValue = candidate.holdSeconds;
                        entry.FindPropertyRelative(nameof(MovementReplay.minimumDistance)).floatValue = 0.25f;
                        entry.FindPropertyRelative(nameof(MovementReplay.maximumResponseMilliseconds)).floatValue = 250;
                    }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("XFAM weights (%)", EditorStyles.boldLabel);
            XfamWeightPresets.Draw(serializedObject);
            serializedObject.ApplyModifiedProperties();
            XfamWeightPresets.DrawTotalWarning(profile.weights);
        }

        private void DrawCheckpointCapture(SerializedProperty settings)
        {
            var scene = serializedObject.FindProperty(nameof(ProjectFidelityProfile.scene)).objectReferenceValue;
            var camera = SceneView.lastActiveSceneView?.camera;
            bool sceneMatches = scene != null && AssetDatabase.GetAssetPath(scene) ==
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            using (new EditorGUI.DisabledScope(!sceneMatches || camera == null || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (!GUILayout.Button("Add Scene View checkpoint"))
                    return;
                var checkpoints = settings.FindPropertyRelative(nameof(GeometryBenchmarkSettings.checkpoints));
                int index = checkpoints.arraySize++;
                var entry = checkpoints.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.name)).stringValue = $"Scene View {index + 1}";
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.position)).vector3Value = camera.transform.position;
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.rotation)).vector3Value = camera.transform.eulerAngles;
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.fieldOfView)).floatValue = camera.fieldOfView;
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.orthographic)).boolValue = camera.orthographic;
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.orthographicSize)).floatValue = camera.orthographicSize;
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.near)).floatValue = Mathf.Max(.01f, camera.nearClipPlane);
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.far)).floatValue = camera.farClipPlane;
                entry.FindPropertyRelative(nameof(GeometryCheckpoint.layers)).intValue = camera.cullingMask;
            }
        }

        private static void DrawPathPicker(string label, string[] candidates, ref int index, SerializedProperty list)
        {
            if (candidates == null || candidates.Length == 0)
                return;
            using (new EditorGUILayout.HorizontalScope())
            {
                index = EditorGUILayout.Popup(label, Mathf.Clamp(index, 0, candidates.Length - 1), candidates);
                if (!GUILayout.Button("Add", GUILayout.Width(44)))
                    return;
                string path = candidates[index];
                for (int i = 0; i < list.arraySize; i++)
                    if (list.GetArrayElementAtIndex(i).stringValue == path)
                        return;
                list.GetArrayElementAtIndex(list.arraySize++).stringValue = path;
            }
        }
    }
}
