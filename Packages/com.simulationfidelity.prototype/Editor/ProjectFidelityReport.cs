using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [SerializeField] private ProjectFidelityProfile projectProfile;
        private Vector2 projectScroll;
        private bool customProjectFrameRate;
        [SerializeField] private bool showGameplayProcedure, showProcedureConnections, showProcedureOutcomes;
        [SerializeField] private System.Collections.Generic.List<GameplayProcedureTrace.OutcomeCheck> gameplayOutcomes = new();
        [SerializeField] private bool showProfileSetup;
        [SerializeField] private int referenceQualityChoice;

        private void DrawProjectProfile(string target)
        {
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || runningAndroidEmulator))
            {
                projectProfile = (ProjectFidelityProfile)EditorGUILayout.ObjectField("Profile", projectProfile, typeof(ProjectFidelityProfile), false);
                if (projectProfile != null)
                    DrawProjectTarget();
                bool validWeights = projectProfile == null || XfamWeightPresets.IsValid(projectProfile.weights);
                if (!validWeights)
                    XfamWeightPresets.DrawTotalWarning(projectProfile.weights);
                if (projectProfile == null)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Create profile asset"))
                            CreateProjectProfile();
                        if (GUILayout.Button("Generate profile in Edit Mode"))
                            GenerateProjectProfile();
                    }
                }
                else
                {
                    using (new EditorGUI.DisabledScope(!validWeights || projectProfile.scene == null))
                        if (GUILayout.Button("Run project profile"))
                            RunProjectProfile(target);
                    using (new EditorGUI.DisabledScope(projectProfile.scene == null))
                        if (GUILayout.Button("Capture gameplay procedure"))
                            StartGameplayProcedureCapture(target);
                    DrawGameplayOutcomeSettings();

                    showProfileSetup = EditorGUILayout.Foldout(showProfileSetup, "Profile setup and references", true);
                    if (showProfileSetup)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button("Edit profile in Inspector"))
                                Selection.activeObject = projectProfile;
                            if (GUILayout.Button("Create profile asset"))
                                CreateProjectProfile();
                        }
                        if (GUILayout.Button(new GUIContent("Generate profile in Edit Mode",
                            "Discover graphics, milestones, movement, input and lighting without entering Play Mode.")))
                            GenerateProjectProfile();
                        using (new EditorGUI.DisabledScope(!validWeights))
                        {
                            DrawReferenceQuality();
                            if (GUILayout.Button(new GUIContent("Capture rendered baseline",
                                "Save a rendered reference. The quality override applies only to this capture.")))
                                GenerateProjectBaseline(target);
                        }
                        using (new EditorGUI.DisabledScope(projectProfile.scene == null))
                            if (GUILayout.Button("Run geometry benchmark in Edit Mode"))
                                RunGeometryBenchmark(target);
                    }

                    if (projectProfile.scene != null)
                        DrawTargetDeviceCapture(target);
                }
            }
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (SessionState.GetBool(GameplayProcedureTrace.ActiveKey, false) && GUILayout.Button("Finish gameplay capture"))
                    SessionState.SetBool(GameplayProcedureTrace.FinishKey, true);
                string progress = SessionState.GetString(ProjectTimingProbe.ProgressKey, "");
                if (!string.IsNullOrEmpty(progress))
                    EditorGUILayout.HelpBox(progress, MessageType.Info);
            }
            if (projectProfile == null || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            string data = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            var run = string.IsNullOrEmpty(data) ? null : JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            if (run != null && run.profileId != AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile)))
                run = null;
            projectScroll = EditorGUILayout.BeginScrollView(projectScroll);
            try
            {
                DrawGameplayProcedureCapture();
                DrawLightingInventory(projectProfile.discoveredLighting, true);
                DrawGeometryBenchmark();
                DrawRenderScaleRecommendation();
                DrawDeviceReport();
                if (run == null)
                    return;
                DrawSceneResult(run.result, run.weights, $"{run.scene} results", dimension =>
                {
                    if (dimension == 0)
                    {
                        DrawVisualEvidence(run);
                        DrawLightingInventory(run.renderedOutput?.lighting, false);
                    }
                    if (dimension != 1 || (run.inputObservations?.Length ?? run.inputEvidence?.Length ?? 0) == 0)
                        return;
                    EditorGUILayout.LabelField("Input delivery diagnostics", EditorStyles.boldLabel);
                    if (run.inputObservations != null)
                        foreach (var evidence in run.inputObservations)
                            DrawObservation(evidence);
                    else
                        foreach (string evidence in run.inputEvidence)
                            DrawLegacyObservations(evidence);
                });
            }
            finally { EditorGUILayout.EndScrollView(); }
        }

        private void DrawGameplayOutcomeSettings()
        {
            showProcedureOutcomes = EditorGUILayout.Foldout(showProcedureOutcomes, "Gameplay outcome checks", true);
            if (!showProcedureOutcomes)
                return;
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.LabelField("Use a discovered event as the trigger. Set the receiver’s scene path and the boolean state to verify.", EditorStyles.wordWrappedMiniLabel);
                for (int i = 0; i < gameplayOutcomes.Count; i++)
                {
                    var check = gameplayOutcomes[i];
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        check.trigger = EditorGUILayout.TextField("Trigger event", check.trigger);
                        check.targetPath = EditorGUILayout.TextField("Target scene path", check.targetPath);
                        check.animatorParameter = EditorGUILayout.Popup("State source", check.animatorParameter ? 1 : 0,
                            new[] { "Component boolean field", "Animator boolean parameter" }) == 1;
                        check.component = check.animatorParameter ? "Animator" : EditorGUILayout.TextField("Component type", check.component);
                        check.member = EditorGUILayout.TextField(check.animatorParameter ? "Parameter" : "Field name", check.member);
                        check.expected = EditorGUILayout.Toggle("Expected value", check.expected);
                        check.holdForWindow = EditorGUILayout.Toggle("Hold throughout window", check.holdForWindow);
                        check.seconds = EditorGUILayout.Slider("Window (seconds)", check.seconds, 0, 120);
                        if (GUILayout.Button("Remove outcome check"))
                        {
                            gameplayOutcomes.RemoveAt(i);
                            break;
                        }
                    }
                }
                if (GUILayout.Button("Add outcome check"))
                    gameplayOutcomes.Add(new GameplayProcedureTrace.OutcomeCheck());
            }
        }

        private string ProcedureProfileId => AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile));

        private void StartGameplayProcedureCapture(string target)
        {
            WithErrorHandling(() =>
            {
                if (gameplayOutcomes.Any(check => string.IsNullOrWhiteSpace(check.trigger) ||
                    string.IsNullOrWhiteSpace(check.targetPath) || string.IsNullOrWhiteSpace(check.component) ||
                    string.IsNullOrWhiteSpace(check.member)))
                    throw new InvalidOperationException("Complete each gameplay outcome check before capturing.");
                var run = new ProjectTimingProbe.ProjectRun
                {
                    captureGameplayProcedure = true, profileId = ProcedureProfileId,
                    gameplayOutcomes = gameplayOutcomes.ToArray()
                };
                SceneRunLauncher.Start(projectProfile.scene, target, typeof(ProjectTimingProbe), () =>
                {
                    SessionState.SetString(ProjectTimingProbe.ProjectRunKey, JsonUtility.ToJson(run));
                    SessionState.SetBool(GameplayProcedureTrace.FinishKey, false);
                    SessionState.SetBool(GameplayProcedureTrace.ActiveKey, true);
                    SessionState.SetString(ProjectTimingProbe.ProgressKey, "Preparing gameplay capture");
                });
                showGameplayProcedure = true;
                projectScroll = Vector2.zero;
            });
        }

        private void DrawGameplayProcedureCapture()
        {
            string data = SessionState.GetString(GameplayProcedureTrace.ReportKey + ProcedureProfileId, "");
            if (string.IsNullOrEmpty(data))
                return;
            var capture = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(data);
            if (capture.scene != AssetDatabase.GetAssetPath(projectProfile.scene))
                return;
            showGameplayProcedure = EditorGUILayout.Foldout(showGameplayProcedure, "Gameplay procedure trace", true);
            if (!showGameplayProcedure)
                return;

            DrawObservation($"Captured {FormatLocalReportTime(capture.capturedUtc)} (local time) · {capture.events.Count} event observations", false);
            DrawObservation("Observed event order and configured receivers. Outcome checks verify the configured state on the first trigger occurrence. This trace carries no XFAM weight.", false);
            if (capture.outcomes != null && capture.outcomes.Count > 0)
            {
                EditorGUILayout.LabelField("Gameplay outcomes", EditorStyles.boldLabel);
                foreach (var outcome in capture.outcomes)
                    DrawObservation($"{ObjectNames.NicifyVariableName(outcome.status)} · {outcome.description} · {outcome.detail}", IsFailure(outcome.status));
            }
            foreach (var entry in capture.events)
            {
                var connection = capture.connections[entry.connection];
                DrawObservation($"{entry.seconds:F2} s · frame {entry.frame} · {connection.source} → {string.Join(", ", connection.receivers)}", false);
            }
            if (capture.omitted > 0)
                DrawObservation($"{capture.omitted} additional event observations omitted at the capture limit.", false);
            showProcedureConnections = EditorGUILayout.Foldout(showProcedureConnections, $"Discovered connections ({capture.connections.Count})", true);
            if (showProcedureConnections)
            {
                var observed = capture.events.Select(entry => entry.connection).ToHashSet();
                for (int i = 0; i < capture.connections.Count; i++)
                {
                    var connection = capture.connections[i];
                    string status = observed.Contains(i) ? "Observed" : connection.observedByProbe ? "Not observed" : "Event signature unsupported";
                    DrawObservation($"{status} · {connection.source} → {string.Join(", ", connection.receivers)}", false);
                    if (connection.observedByProbe && !runningAndroidEmulator && GUILayout.Button("Use event for outcome check", EditorStyles.miniButton))
                    {
                        gameplayOutcomes.Add(new GameplayProcedureTrace.OutcomeCheck { trigger = connection.source });
                        showProcedureOutcomes = true;
                    }
                }
            }
        }

        private void DrawReferenceQuality()
        {
            string[] qualities = new[] { "Current" }.Concat(QualitySettings.names).ToArray();
            referenceQualityChoice = Mathf.Clamp(referenceQualityChoice, 0, qualities.Length - 1);
            if (qualities.Length > 3)
            {
                referenceQualityChoice = EditorGUILayout.Popup("Reference quality", referenceQualityChoice, qualities);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("Reference quality");
                referenceQualityChoice = GUILayout.Toolbar(referenceQualityChoice, qualities);
            }
        }

        private void DrawProjectTarget()
        {
            using var profile = new SerializedObject(projectProfile);
            var geometry = profile.FindProperty(nameof(ProjectFidelityProfile.geometryBenchmark));
            EditorGUILayout.PropertyField(geometry.FindPropertyRelative(nameof(GeometryBenchmarkSettings.platform)),
                new GUIContent("Target platform"));
            ProjectFidelityProfileInspector.DrawTargetFrameRate(profile.FindProperty(nameof(ProjectFidelityProfile.targetHz)),
                ref customProjectFrameRate);
            profile.ApplyModifiedProperties();
            float fps = projectProfile.targetHz;
            if (Finite(fps) && fps >= 1 && projectProfile.geometryBenchmark != null)
            {
                var budget = projectProfile.geometryBenchmark.ResolveFrameCounterBudgets(EditorUserBuildSettings.activeBuildTarget, fps);
                EditorGUILayout.LabelField($"Rendered budget · {budget.triangles:N0} tris · {budget.vertices:N0} verts",
                    EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void CreateProjectProfile()
        {
            string path = EditorUtility.SaveFilePanelInProject("Create fidelity profile", "FidelityProfile", "asset",
                "Choose where to save the profile in this project.");
            if (string.IsNullOrEmpty(path))
                return;
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                message = "Choose a new filename for the profile.";
                return;
            }
            projectProfile = CreateInstance<ProjectFidelityProfile>();
            projectProfile.scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            AssetDatabase.CreateAsset(projectProfile, path);
            Selection.activeObject = projectProfile;
        }

        private void GenerateProjectBaseline(string target)
        {
            if (projectProfile == null)
                CreateProjectProfile();
            if (projectProfile == null || !XfamWeightPresets.IsValid(projectProfile.weights))
                return;
            if (projectProfile.scene == null)
            {
                var activeScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
                if (activeScene == null)
                {
                    message = "Save the active scene or assign a scene asset before generating a baseline.";
                    return;
                }
                Undo.RecordObject(projectProfile, "Assign baseline scene");
                projectProfile.scene = activeScene;
                EditorUtility.SetDirty(projectProfile);
                AssetDatabase.SaveAssetIfDirty(projectProfile);
            }
            if (projectProfile.renderedVisualReference?.frames > 0 &&
                !EditorUtility.DisplayDialog("Replace rendered reference?",
                    "Use the next Editor capture as the approved visual reference for this profile.", "Capture", "Cancel"))
                return;
            RunProjectProfile(target, generateBaseline: true);
        }

        private void GenerateProjectProfile()
        {
            if (projectProfile == null)
                CreateProjectProfile();
            if (projectProfile == null)
                return;
            if (projectProfile.scene == null)
            {
                message = "Assign a saved scene in the profile Inspector before generating.";
                return;
            }
            WithErrorHandling(() =>
            {
                ProjectProfileDiscovery.Generate(projectProfile);
                Selection.activeObject = projectProfile;
                message = "Discovery saved. Review the generated interaction, graphic, and milestone checks in the Inspector.";
            });
        }

        private void RunProjectProfile(string target, bool generateBaseline = false)
        {
            var p = projectProfile;
            var references = generateBaseline ? Array.Empty<VisualReferenceCheck>()
                : p.visualReferences ?? Array.Empty<VisualReferenceCheck>();
            if (!p.scoreVisualGeometry)
                references = references.Where(reference => reference == null ||
                    (reference.metric != VisualMetric.DrawnTriangles && reference.metric != VisualMetric.DrawnVertices)).ToArray();
            float[] weights = { p.weights.x, p.weights.y, p.weights.z, p.weights.w };
            if (!XfamWeightPresets.IsValid(p.weights))
            {
                message = XfamWeightPresets.TotalWarning;
                return;
            }
            if (p.scene == null || !ValidChecklist(p.checklist) ||
                (p.useWarmup && (!Finite(p.warmupSeconds) || p.warmupSeconds < 0)) ||
                p.frameSamples < 30 || p.frameSamples > 3600 || !Finite(p.targetHz) || p.targetHz < 1 ||
                !Finite(p.geometryPerformanceWeight) || p.geometryPerformanceWeight < 0 || p.geometryPerformanceWeight > 100 ||
                !Finite(p.maximumMissPercent) || !Finite(p.zeroScoreMissPercent) ||
                p.maximumMissPercent < 0 || p.zeroScoreMissPercent > 100 || p.zeroScoreMissPercent <= p.maximumMissPercent ||
                !Finite(p.timingToleranceMs) || p.timingToleranceMs < 0 || p.timingToleranceMs > 5 ||
                references.Any(r => r == null || !Finite(r.referenceMinimum) || !Finite(r.referenceMaximum) ||
                    !Finite(r.distanceToZero) || r.referenceMinimum < 0 || r.referenceMaximum < r.referenceMinimum || r.distanceToZero <= 0))
            {
                message = "Choose a scene and complete the configured checks. Each movement check needs a target, a supported input path or key, and positive thresholds.";
                return;
            }
            float budget = 1000 / p.targetHz;
            var run = new ProjectTimingProbe.ProjectRun
            {
                scene = p.scene.name,
                profileId = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(p)),
                generateBaseline = generateBaseline,
                requestedReferenceQuality = generateBaseline && referenceQualityChoice > 0 &&
                    referenceQualityChoice <= QualitySettings.names.Length ? QualitySettings.names[referenceQualityChoice - 1] : null,
                rasterFloor = p.sharedVisualRasterFloor,
                scoreVisualGeometry = p.scoreVisualGeometry,
                approvedOutput = p.renderedVisualReference,
                requireMatchedFrame = p.requireMatchedVisualFrame,
                visualCaptureDelaySeconds = p.visualCaptureDelaySeconds,
                visualUiTimeoutSeconds = p.visualUiTimeoutSeconds,
                geometryWeight = p.geometryPerformanceWeight / 100,
                warmup = p.useWarmup ? p.warmupSeconds : 0,
                frameSamples = p.frameSamples,
                frameBudget = budget,
                timingToleranceMs = p.timingToleranceMs,
                passingMissRate = p.maximumMissPercent / 100,
                zeroScoreMissRate = p.zeroScoreMissPercent / 100,
                weights = weights.Select(w => w / 100).ToArray(),
                checklist = p.checklist,
                visualReferences = references,
                result = new ScoredFidelityReport
                {
                    target = p.geometryBenchmark != null && p.geometryBenchmark.platform != GeometryPlatform.ActiveBuildTarget &&
                        p.geometryBenchmark.platform != GeometryPlatform.Custom
                        ? p.geometryBenchmark.platform.ToString() : target, unity = Application.unityVersion,
                    graphics = SystemInfo.graphicsDeviceType.ToString(), capturedUtc = DateTime.UtcNow.ToString("O"),
                    visual = new ScoredCheck("Configured Canvas graphics intersect the viewport and reference ranges pass."),
                    interaction = new ScoredCheck("Configured inputs produce the required movement within their response limits."),
                    procedural = new ScoredCheck("Configured scene objects become active in order."),
                    performance = new ScoredCheck($"At most {p.maximumMissPercent:G}% of intervals exceed the target period plus pacing tolerance.")
                }
            };
            WithErrorHandling(() =>
            {
                run.requiresPlayerCapture = RequiresPlayerCapture(run.result.target);
                run.interactionTarget = ResolveInteractionTarget(run.result.target, p.mobileInputRequirement);
                if (run.interactionTarget == InteractionTargetKind.Touch || run.interactionTarget == InteractionTargetKind.TouchOrController)
                    run.touchCandidate = TargetInputCoverage.HasTouchCandidate(p.scene);
                if (p.geometryBenchmark != null)
                    (run.renderedTriangleBudget, run.renderedVertexBudget) = p.geometryBenchmark.ResolveFrameCounterBudgets(
                        EditorUserBuildSettings.activeBuildTarget, p.targetHz);
                if (run.geometryWeight > 0)
                    run.geometryPerformance = CaptureGeometryBenchmark(target).Score();
                SceneRunLauncher.Start(p.scene, run.result.target, typeof(ProjectTimingProbe), () =>
                {
                    string data = JsonUtility.ToJson(run);
                    SessionState.SetString(ProjectTimingProbe.ProjectRunKey, data);
                    SessionState.SetString(ProjectTimingProbe.ProjectResultKey, data);
                    SessionState.SetString(ProjectTimingProbe.ProgressKey, "Preparing the scene in Play Mode");
                });
            });
        }

        private static bool RequiresPlayerCapture(string target)
        {
            if (target == "Desktop")
                return !EditorUserBuildSettings.activeBuildTarget.ToString().StartsWith("Standalone", StringComparison.Ordinal);
            return target != EditorUserBuildSettings.activeBuildTarget.ToString() ||
                !target.StartsWith("Standalone", StringComparison.Ordinal);
        }

        private static InteractionTargetKind ResolveInteractionTarget(string target, MobileInputRequirement mobile)
        {
            if (target == "Android" || target == "iOS")
            {
                if (mobile == MobileInputRequirement.AnyConfiguredInput)
                    return InteractionTargetKind.Default;
                return mobile == MobileInputRequirement.TouchOrController ? InteractionTargetKind.TouchOrController : InteractionTargetKind.Touch;
            }
            if (target == "StandaloneXR")
                return InteractionTargetKind.XRController;
            if (target == "Console" || target == "PS4" || target == "PS5" || target == "XboxOne" ||
                target == "Switch" || target.StartsWith("GameCore", StringComparison.Ordinal))
                return InteractionTargetKind.Controller;
            return InteractionTargetKind.Default;
        }

        private void CompleteProjectRun()
        {
            if (SessionState.GetBool(GameplayProcedureTrace.ActiveKey, false))
            {
                SessionState.EraseBool(GameplayProcedureTrace.ActiveKey);
                SessionState.EraseBool(GameplayProcedureTrace.FinishKey);
                return;
            }
            SessionState.EraseString(ProjectTimingProbe.ProjectRunKey);
            SessionState.EraseString(ProjectTimingProbe.ProgressKey);
            projectScroll = Vector2.zero;
            string data = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            if (string.IsNullOrEmpty(data))
                return;
            var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            if (!run.generateBaseline)
                return;
            if (!string.IsNullOrEmpty(run.requestedReferenceQuality) && run.requestedReferenceQuality != run.renderedOutput?.quality)
            {
                message = $"Unity did not activate “{run.requestedReferenceQuality}” reference quality. Switch to a build target that includes that quality level.";
                return;
            }
            if (run.visualEvidence == null || run.visualReferences == null || run.visualReferences.Length == 0 ||
                run.renderedOutput == null || run.renderedOutput.frames != VisualOutputCapture.ExpectedFrames ||
                !(run.renderedOutput.rasterScale > 0))
            {
                message = "Baseline capture ended before visual evidence was ready. Wait for Timing captured in Game view.";
                return;
            }

            var profile = AssetDatabase.LoadAssetAtPath<ProjectFidelityProfile>(AssetDatabase.GUIDToAssetPath(run.profileId));
            if (profile == null)
            {
                message = "Baseline captured, but the profile asset could not be found.";
                return;
            }
            WithErrorHandling(() =>
            {
                Undo.RecordObject(profile, "Generate visual reference ranges");
                profile.renderedVisualReference = run.renderedOutput;
                if (profile.visualReferences == null || profile.visualReferences.Length == 0)
                    profile.visualReferences = run.visualReferences;
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
                message = "Rendered reference saved to the profile. Run the target separately to score it.";
            });
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool ValidChecklist(ProjectReplayChecklist checklist) =>
            checklist != null &&
            checklist.Graphics.All(path => !string.IsNullOrWhiteSpace(path)) &&
            (checklist.milestones ?? Array.Empty<string>()).All(path => !string.IsNullOrWhiteSpace(path)) &&
            Positive(checklist.milestoneTimeoutSeconds) &&
            checklist.Interactions.All(replay => replay != null && !string.IsNullOrWhiteSpace(replay.targetPath) &&
                replay.HasSupportedInputSyntax && Positive(replay.holdSeconds) && Positive(replay.minimumDistance) &&
                Positive(replay.maximumResponseMilliseconds) && Finite(replay.controlValue.x) && Finite(replay.controlValue.y));

        private static bool Positive(float value) => Finite(value) && value > 0;
    }
}
