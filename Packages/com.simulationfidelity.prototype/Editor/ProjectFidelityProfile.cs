using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed class ProjectFidelityProfile : ScriptableObject
    {
        public SceneAsset scene;
        public ProjectReplayChecklist checklist = new ProjectReplayChecklist();
        [System.Serializable]
        internal sealed class InteractionRequirements
        {
            public MovementReplay[] replays = System.Array.Empty<MovementReplay>();
            public InteractionEffect[] effects = System.Array.Empty<InteractionEffect>();

            public string[] Routes => replays.Select(check => check.GameplayRoute)
                .Concat(effects.SelectMany(effect => effect.RequiredRoutes))
                .Distinct(System.StringComparer.Ordinal).OrderBy(route => route, System.StringComparer.Ordinal).ToArray();
        }

        [SerializeField, HideInInspector] private string approvedInteractionJson;
        internal InteractionRequirements ApprovedInteractions => string.IsNullOrEmpty(approvedInteractionJson)
            ? new InteractionRequirements() : JsonUtility.FromJson<InteractionRequirements>(approvedInteractionJson);

        internal InteractionRequirements InteractionCandidates() => new InteractionRequirements
        {
            replays = (checklist?.Interactions ?? System.Array.Empty<MovementReplay>())
                .Where(check => check != null && check.expectation != ReplayExpectation.InputDelivery).ToArray(),
            effects = (interactionEffects ?? System.Array.Empty<InteractionEffect>())
                .Where(effect => effect != null && effect.RequiredRoutes.Any()).ToArray()
        };

        internal bool InteractionApprovalMatches(InteractionRequirements requirements) =>
            approvedInteractionJson == JsonUtility.ToJson(requirements);

        internal void ApproveInteractions(InteractionRequirements requirements) =>
            approvedInteractionJson = JsonUtility.ToJson(requirements);
        public InteractionEffect[] interactionEffects = new InteractionEffect[0];
        public string[] interactionDiscoveryDiagnostics = new string[0];
        [SerializeField, HideInInspector] internal GameplayProcedureTrace.OutcomeCheck[] gameplayProcedureOutcomes;
        [SerializeField, HideInInspector] internal ProjectTimingProbe.ProcedureStep[] gameplayProcedureReplay;
        [HideInInspector] public string[] visual;
        [Tooltip("Legacy Editor inventory ranges for diagnostics. Rendered output determines Visual Fidelity.")]
        public VisualReferenceCheck[] visualReferences = new VisualReferenceCheck[0];
        [HideInInspector] public VisualOutputCapture renderedVisualReference;
        [SerializeField, HideInInspector] internal LightingEvidence discoveredLighting;
        [HideInInspector] public PlatformVisualReference[] platformVisualReferences;
        [UnityEngine.Serialization.FormerlySerializedAs("scoreVisualGeometry")]
        [Tooltip("Legacy geometry inventory diagnostics only. Does not affect Visual Fidelity or its weights.")]
        [HideInInspector] public bool includeLegacyGeometryInventory;
        [Tooltip("Score a pixel comparison as well. Use a deterministic checkpoint with the same camera pose, aspect ratio and scene state.")]
        public bool requireMatchedVisualFrame;
        [Range(0, 120), Tooltip("Extra real-time delay after the startup checkpoint, or after pressing Capture in a player.")]
        public float visualCaptureDelaySeconds;
        [Range(0, 120), Tooltip("After the delay, wait for all required graphics to appear together. Zero captures immediately. Missing graphics still fail after the timeout.")]
        public float visualUiTimeoutSeconds = 5;
        [Range(0, 2), Tooltip("Shared reference raster floor. 1 means native scene raster density. 0 uses the captured scale. Explicit platform references use their approved scale.")]
        public float sharedVisualRasterFloor = 1;
        [Tooltip("Optional Android test package ID. It must differ from the project's application ID. Empty uses the project ID with .xfamcapture appended.")]
        public string androidCaptureApplicationId;

        [System.Serializable]
        public sealed class PlatformVisualReference
        {
            public string platform;
            public VisualOutputCapture output;
        }

        internal VisualOutputCapture ResolveVisualReference(string platform)
        {
            foreach (var reference in platformVisualReferences ?? System.Array.Empty<PlatformVisualReference>())
                if (reference != null && reference.platform == platform && reference.output != null)
                    return reference.output;
            return renderedVisualReference;
        }

        internal float ResolveVisualRasterFloor(string platform) =>
            ReferenceEquals(ResolveVisualReference(platform), renderedVisualReference) ? sharedVisualRasterFloor : 0;
        public GeometryBenchmarkSettings geometryBenchmark = new GeometryBenchmarkSettings();
        public MobileInputRequirement mobileInputRequirement;
        [HideInInspector] public string[] interaction;
        [HideInInspector] public string[] procedural;
        public bool useWarmup;
        [Min(0)] public float warmupSeconds = 2;
        [Range(30, 3600)] public int frameSamples = FrameTimingProbe.DefaultSampleCount;
        [Min(1)] public float targetHz = 60;
        [Range(0, 100)] public float maximumMissPercent = 5;
        [Range(0, 5), Tooltip("Allowed timing jitter above the FPS period, capped at 10% of that period. The raw deadline misses are also shown.")]
        public float timingToleranceMs = .75f;
        [Range(0.01f, 100)] public float zeroScoreMissPercent = 20;
        [Min(0)] public float passingRms = .05f;
        [Min(0)] public float zeroRms = .50f;
        [Min(0)] public float maximumIntervalMs;
        [Min(0)] public int maximumStreak;
        public PacingPolicy Pacing => new PacingPolicy
        {
            version = PacingPolicy.MaximumPenalty, passingRms = passingRms, zeroRms = zeroRms,
            maximumIntervalMs = maximumIntervalMs, maximumStreak = maximumStreak
        };
        [Range(0, 100)] public float geometryPerformanceWeight = 30;
        public AcceptancePolicy acceptance;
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
        private bool customFrameRate;
        private bool showDiscovery;
        private int movementCandidate;
        private int inputCandidate;
        private int graphicCandidate;
        private int canvasCandidate;

        private bool showInputs = true;
        private bool showEffectSettings;
        private bool unresolvedInputsOnly;
        private string inputFilter = "";
        private void DrawInputMappings(ProjectFidelityProfile profile)
        {
            showInputs = EditorGUILayout.Foldout(showInputs, "Discovered inputs and response checks", true);
            if (!showInputs) return;
            inputFilter = EditorGUILayout.TextField("Find key or target", inputFilter);
            unresolvedInputsOnly = EditorGUILayout.ToggleLeft("Only inputs needing a response check", unresolvedInputsOnly);
            var effects = profile.interactionEffects ?? System.Array.Empty<InteractionEffect>();
            var checks = profile.checklist?.Interactions ?? System.Array.Empty<MovementReplay>();
            var bindings = checks.Concat(effects.Where(e => e != null).Select(e => e.binding))
                .Where(b => b != null).GroupBy(b => b.BindingIdentity);
            foreach (var group in bindings)
            {
                var binding = group.First();
                if ((binding.input + " " + binding.targetPath).IndexOf(inputFilter, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                var linked = effects.Where(e => e?.binding?.BindingIdentity == group.Key).ToArray();
                var routes = checks.Where(c => c != null && c.BindingIdentity == group.Key && c.expectation != ReplayExpectation.InputDelivery)
                    .Select(c => c.GameplayRoute).Concat(linked.Where(e => e.kind != InteractionEffectKind.Unsupported ||
                        e.representedByRoutes?.Length > 0).SelectMany(e => e.RequiredRoutes)).Distinct().ToArray();
                bool unresolved = routes.Length == 0 || linked.Any(e => e.kind == InteractionEffectKind.Unsupported &&
                    !(e.representedByRoutes?.Length > 0));
                if (unresolvedInputsOnly && !unresolved) continue;
                EditorGUILayout.LabelField($"{binding.input} · {binding.targetPath} · {binding.responsePhase}", EditorStyles.boldLabel);
                if (routes.Length > 0) EditorGUILayout.LabelField(string.Join("\n", routes), EditorStyles.wordWrappedLabel);
                foreach (var effect in linked.Where(e => e.kind == InteractionEffectKind.Unsupported))
                    EditorGUILayout.LabelField(effect.reason, EditorStyles.wordWrappedMiniLabel);
                if (unresolved)
                    EditorGUILayout.HelpBox("Configure the expected response in Interaction Checks. If an existing check verifies this input, enter its exact route in the effect’s Represented By Routes, then review the requirements in Setup.", MessageType.Info);
            }
            showEffectSettings = EditorGUILayout.Foldout(showEffectSettings, "Edit effect definitions", true);
            if (showEffectSettings)
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.interactionEffects)), true);
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.scene)));
            DrawInputMappings((ProjectFidelityProfile)target);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.interactionDiscoveryDiagnostics)),new GUIContent("Discovery scope diagnostics (not scored)"),true);
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.checklist)),
                new GUIContent("Automatic checklist"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.mobileInputRequirement)),
                new GUIContent("Mobile input requirement"));

            EditorGUILayout.Space();
            showTiming = EditorGUILayout.Foldout(showTiming, "Performance timing", true);
            if (showTiming)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.geometryPerformanceWeight)),
                        new GUIContent("Geometry weight (%)"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.maximumMissPercent)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.zeroScoreMissPercent)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.timingToleranceMs)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.passingRms)), new GUIContent("Passing RMS (frame budgets)"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.zeroRms)), new GUIContent("Zero-credit RMS"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.maximumIntervalMs)), new GUIContent("Maximum interval (ms)"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.maximumStreak)), new GUIContent("Maximum late streak"));
                    EditorGUILayout.HelpBox("Timing uses the lower of frequency and RMS severity credit. RMS limits are provisional. Interval and streak limits affect the verdict only. Zero disables either limit.", MessageType.Info);
                    if (!((ProjectFidelityProfile)target).Pacing.Valid)
                        EditorGUILayout.HelpBox("Zero-credit RMS must exceed passing RMS. All limits must be finite and nonnegative.", MessageType.Error);
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.frameSamples)));
                    var warmup = serializedObject.FindProperty(nameof(ProjectFidelityProfile.useWarmup));
                    EditorGUILayout.PropertyField(warmup);
                    if (warmup.boolValue)
                        EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.warmupSeconds)));
                }
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.androidCaptureApplicationId)),
                new GUIContent("Android test application ID"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.visualReferences)),
                new GUIContent("Visual reference ranges"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.requireMatchedVisualFrame)),
                new GUIContent("Require matching visual frame"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.visualCaptureDelaySeconds)),
                new GUIContent("Visual capture delay (s)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.visualUiTimeoutSeconds)),
                new GUIContent("Wait for required UI (s)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.sharedVisualRasterFloor)),
                new GUIContent("Shared raster floor"));
            var geometry = serializedObject.FindProperty(nameof(ProjectFidelityProfile.geometryBenchmark));
            geometry.isExpanded = EditorGUILayout.Foldout(geometry.isExpanded, "Geometry benchmark", true);
            if (geometry.isExpanded)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    var platform = geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.platform));
                    EditorGUILayout.PropertyField(platform, new GUIContent("Target platform"));
                    DrawTargetFrameRate(serializedObject.FindProperty(nameof(ProjectFidelityProfile.targetHz)), ref customFrameRate);
                    if (platform.enumValueIndex == (int)GeometryPlatform.Custom)
                    {
                        EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.targetDevice)));
                        EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.triangleBudget)));
                        EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.vertexBudget)));
                    }
                    var currentProfile = (ProjectFidelityProfile)target;
                    if (currentProfile.geometryBenchmark != null && currentProfile.targetHz >= 1 && !float.IsInfinity(currentProfile.targetHz))
                    {
                        var budget = currentProfile.geometryBenchmark.Resolve(EditorUserBuildSettings.activeBuildTarget, currentProfile.targetHz);
                        EditorGUILayout.LabelField($"{budget.triangles:N0} tris · {budget.vertices:N0} verts", EditorStyles.wordWrappedLabel);
                        EditorGUILayout.LabelField(budget.description, EditorStyles.wordWrappedMiniLabel);
                    }
                    EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.viewWidth)));
                    EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.viewHeight)));
                    EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.frameCounterBudgetMultiplier)));
                    EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.checkpoints)), true);
                    DrawCheckpointCapture(geometry);
                }
            }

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
                        entry.FindPropertyRelative(nameof(MovementReplay.responsePhase)).enumValueIndex = (int)InteractionResponsePhase.Press;
                        entry.FindPropertyRelative(nameof(MovementReplay.responseDeadlineMilliseconds)).floatValue = 1000;
                        entry.FindPropertyRelative(nameof(MovementReplay.requiredHoldSeconds)).floatValue = .25f;
                        entry.FindPropertyRelative(nameof(MovementReplay.responseSpeedThreshold)).floatValue = .02f;
                    }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("XFAM weights (%)", EditorStyles.boldLabel);
            XfamWeightPresets.Draw(serializedObject);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ProjectFidelityProfile.acceptance)),
                new GUIContent("Application acceptance"), true);
            EditorGUILayout.HelpBox("Choose mandatory check verdicts independently of weights. Minimums are in points (0 disables). All selected conditions must pass.", MessageType.Info);
            serializedObject.ApplyModifiedProperties();
            XfamWeightPresets.DrawTotalWarning(profile.weights);
        }

        internal static void DrawTargetFrameRate(SerializedProperty fps, ref bool customFrameRate)
        {
            float[] values = { 30, 60, 72, 90, 120 };
            string[] labels = { "30 FPS", "60 FPS", "72 FPS", "90 FPS", "120 FPS", "Custom" };
            int index = System.Array.IndexOf(values, fps.floatValue);
            if (index < 0 || customFrameRate) index = values.Length;
            int selection = EditorGUILayout.Popup("Target frame rate", index, labels);
            customFrameRate = selection == values.Length;
            if (selection < values.Length)
                fps.floatValue = values[selection];
            else
                EditorGUILayout.PropertyField(fps, new GUIContent("Custom FPS"));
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
