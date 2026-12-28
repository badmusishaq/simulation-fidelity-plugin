using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [SerializeField] private ProjectFidelityProfile projectProfile;
        private Vector2 procedureScroll, projectLayoutScroll;
        [SerializeField] private float outcomePaneHeight = 190, replayPaneHeight = 130, discoveryPaneHeight = 160;
        [SerializeField] private bool showConfigurationReport, showConnectivityReport, showOutcomeReport = true, showEventTimeline;
        private bool customProjectFrameRate;
        [SerializeField] private bool showGameplayProcedure, showProcedureConnections, showProcedureOutcomes, showReplayPlan;
        [SerializeField] private System.Collections.Generic.List<GameplayProcedureTrace.OutcomeCheck> gameplayOutcomes = new();
        private enum GameplayCaptureMode { TesterLed, ReplaySequence }
        [SerializeField] private GameplayCaptureMode gameplayCaptureMode;
        [SerializeField] private bool showGameplaySetup, showProcedureReplay, showDiscoveredProcedureSteps;
        private GameplayProcedureTrace.Connection[] discoveredProcedureSteps;
        private string discoveredProcedureScenePath;
        private MovementReplay[] discoveredProcedureInputs;
        private ReportObservation[] directProcedureCandidates;
        private string[] discoveredAimTargets, discoveredAimCameras;
        private (string input, string camera, string attachment, string item, string placement, string removal)[] discoveredCarryProcedures;
        private Vector2 discoveryScroll, procedureValidationScroll, gameplayOutcomeScroll;
        private ReportObservation[] procedureConfiguration;
        private string procedureConfigurationSnapshot;
        private readonly System.Collections.Generic.HashSet<string> expandedProcedureOccurrences = new();
        [SerializeField] private System.Collections.Generic.List<ProjectTimingProbe.ProcedureStep> procedureSteps = new();
        [SerializeField] private int referenceQualityChoice;

        private enum ProjectTab { Setup, RunTest, Report }
        private enum TestMode { Editor, Gameplay, Device }
        private static readonly string[] Tabs = { "Setup", "Run Test", "Report" };
        [SerializeField] private ProjectTab projectTab;
        [SerializeField] private TestMode testMode;
        private bool showHistory, showReportDiagnostics, showPreviousCapture;
        [SerializeField] private TestMode reportSource;

        private void OpenLiveReport()
        {
            projectTab = ProjectTab.Report;
            reportSource = testMode;
            showReportDiagnostics = false;
            showPreviousCapture = false;
            expandedReportDetails.Clear();
            selectedReportHistoryId = "";
            compareReportHistory = showHistory = false;
            projectLayoutScroll = Vector2.zero;
            Repaint();
        }

        private void DrawProjectProfile(string target)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                DrawActiveEditorCapture();
                return;
            }

            using var busy = new EditorGUI.DisabledScope(runningAndroidEmulator);
            SynchronizeProcedureProfile();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Profile", GUILayout.ExpandWidth(false));
                var selected = (ProjectFidelityProfile)EditorGUILayout.ObjectField(projectProfile, typeof(ProjectFidelityProfile), false);
                if (selected != projectProfile)
                    WithErrorHandling(() =>
                    {
                        if (SelectProcedureProfile(selected, ResolveProcedureEdits))
                        {
                            projectTab = ProjectTab.Setup;
                            projectLayoutScroll = Vector2.zero;
                        }
                    });
                if (GUILayout.Button("New profile…", GUILayout.ExpandWidth(false)))
                    WithErrorHandling(CreateProjectProfile);
                if (EditorGUILayout.DropdownButton(new GUIContent("Diagnostics"), FocusType.Passive, GUILayout.ExpandWidth(false)))
                    ShowDiagnostics(target);
            }
            using (new EditorGUI.DisabledScope(projectProfile == null))
            {
                var tab = (ProjectTab)GUILayout.Toolbar((int)projectTab, Tabs, GUILayout.Height(25));
                if (tab != projectTab)
                {
                    projectTab = tab;
                    projectLayoutScroll = Vector2.zero;
                    message = null;
                }
            }
            if (projectProfile == null)
            {
                EditorGUILayout.HelpBox(message ?? "Select a profile or create one for a saved scene.", MessageType.Info);
                return;
            }

            using var scroll = new EditorGUILayout.ScrollViewScope(projectLayoutScroll);
            projectLayoutScroll = scroll.scrollPosition;
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);
            if (ProcedureEditsPending)
                EditorGUILayout.HelpBox("Unsaved gameplay edits. Save or reload them in Setup → Gameplay setup.", MessageType.Warning);

            FidelityReportPersistence.SaveSession(ProcedureProfileId);
            if (projectTab == ProjectTab.Report)
            {
                DrawProjectReport();
                return;
            }
            if (projectTab == ProjectTab.Setup)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var scene = (SceneAsset)EditorGUILayout.ObjectField("Scene", projectProfile.scene, typeof(SceneAsset), false);
                    if (scene != projectProfile.scene)
                    {
                        Undo.RecordObject(projectProfile, "Assign fidelity scene");
                        projectProfile.scene = scene;
                        EditorUtility.SetDirty(projectProfile);
                        AssetDatabase.SaveAssetIfDirty(projectProfile);
                        discoveredProcedureScenePath = null;
                        procedureConfiguration = null;
                        message = "Generate and review checks for the selected scene. Verify any existing references before testing.";
                    }
                    if (GUILayout.Button("Inspector", GUILayout.ExpandWidth(false)))
                        Selection.activeObject = projectProfile;
                }
                DrawProjectTarget();
            }
            if (projectProfile.scene == null)
            {
                EditorGUILayout.HelpBox("Choose a saved scene in Setup to enable discovery and testing.", MessageType.Info);
                return;
            }
            bool validWeights = XfamWeightPresets.IsValid(projectProfile.weights);
            if (!validWeights)
                XfamWeightPresets.DrawTotalWarning(projectProfile.weights);
            if (projectTab == ProjectTab.Setup)
            {
                DrawProfileSetup(target, validWeights);
                DrawGameplaySetup();
                return;
            }

            EditorGUILayout.LabelField("Scene", projectProfile.scene.name);
            testMode = (TestMode)EditorGUILayout.EnumPopup("Test mode", testMode);
            DrawTestReadiness(target);
            if (testMode == TestMode.Device)
                DrawTargetDeviceCapture(target);
            else
                DrawEditorCapture(target, validWeights);
        }

        private void ShowDiagnostics(string target)
        {
            var menu = new GenericMenu();
            if (projectProfile != null)
                menu.AddItem(new GUIContent("Verify scoring safeguards"), false, () => FidelitySafeguardWindow.Open(projectProfile));
            else
                menu.AddDisabledItem(new GUIContent("Verify scoring safeguards"));
            if (projectProfile != null && projectProfile.scene != null)
                menu.AddItem(new GUIContent("Run geometry benchmark in Edit Mode"), false, () => RunGeometryBenchmark(target));
            else
                menu.AddDisabledItem(new GUIContent("Run geometry benchmark in Edit Mode"));
            menu.ShowAsContext();
        }

        private void DrawProjectReport()
        {
            string data = FidelityReportPersistence.ProjectResult(ProcedureProfileId);
            var run = string.IsNullOrEmpty(data) ? null : JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            if (run != null && run.profileId != AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile)))
                run = null;
            showHistory = EditorGUILayout.Foldout(showHistory, "Report history and comparison", true);
            if (showHistory)
                DrawReportHistoryControls();
            else if (!string.IsNullOrEmpty(selectedReportHistoryId) || compareReportHistory)
                EditorGUILayout.HelpBox("Viewing saved history or comparison. Expand Report history to return to the live report.", MessageType.Info);
            string storage = FidelityReportPersistence.Status(ProcedureProfileId);
            bool storageError = storage.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || storage.Contains("could not be read");
            if (showHistory || storageError) DrawReportText(storage, storageError);
            var gameplay = ReadGameplayProcedureCapture();
            if (DrawSelectedReportHistory(run, gameplay)) return;

            reportSource = (TestMode)EditorGUILayout.EnumPopup("Capture source", reportSource);
            switch (reportSource)
            {
                case TestMode.Editor:
                    if (run == null || run.generateBaseline)
                        EditorGUILayout.HelpBox("No scored Editor run yet. Choose Run Test → Editor to measure this profile.", MessageType.Info);
                    else
                        DrawEditorResult(run, gameplay);
                    break;
                case TestMode.Gameplay:
                    if (gameplay == null)
                    {
                        EditorGUILayout.HelpBox("Choose Run Test → Gameplay to record a procedure.", MessageType.Info);
                        break;
                    }
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("Gameplay capture", EditorStyles.boldLabel);
                        EditorGUILayout.LabelField($"{gameplay.editorTarget}  ·  {FormatLocalReportTime(gameplay.capturedUtc)} (local)", EditorStyles.wordWrappedMiniLabel);
                        var quality = gameplay.QualityFor(gameplay.UsesCurrentPolicy);
                        if (quality != null)
                            DrawReportText(DimensionLabel("Procedural", quality), IsFailure(quality.status), true);
                        if (gameplay.testerInteractionObservations != null)
                        {
                            var interaction = gameplay.ScoreInteraction(gameplay.UsesCurrentPolicy);
                            DrawReportText(DimensionLabel("Interaction", interaction), IsFailure(interaction.status), true);
                        }
                        var coverage = GameplayProcedureTrace.Coverage(gameplay);
                        EditorGUILayout.LabelField($"{coverage.automated} automated  ·  {coverage.manual} manual  ·  {gameplay.outcomes.Count} outcomes");
                        if (quality?.HasScore != true)
                            EditorGUILayout.LabelField("Expand the trace to review missing evidence. Check approved requirements in Setup → Gameplay setup.", EditorStyles.wordWrappedLabel);
                        if (!string.IsNullOrEmpty(gameplay.interruption))
                            EditorGUILayout.HelpBox(gameplay.interruption, MessageType.Warning);
                    }
                    DrawGameplayProcedureCapture(gameplay);
                    if (!compareReportHistory) DrawProcedureComparison(run, gameplay, ReadGameplayProcedureCapture(previous: true));
                    break;
                case TestMode.Device:
                    DrawDeviceReport();
                    break;
            }
            EditorGUILayout.Space();
            showReportDiagnostics = EditorGUILayout.Foldout(showReportDiagnostics, "Scene and rendering diagnostics", true);
            if (showReportDiagnostics)
            {
                DrawLightingInventory(projectProfile.discoveredLighting, true);
                DrawGeometryBenchmark();
                DrawRenderScaleRecommendation();
            }
        }

        private void DrawEditorResult(ProjectTimingProbe.ProjectRun run, GameplayProcedureTrace.Capture gameplay)
        {
            if (!run.requiresPlayerCapture && gameplay?.procedural != null &&
                run.editorTarget == gameplay.editorTarget && run.scenePath == gameplay.scene &&
                (run.result.UsesCurrentPolicy
                    ? GameplayProcedureTrace.SameApprovedRequirements(gameplay.procedureDefinition, run.procedureDefinition)
                    : SameProcedureDefinition(gameplay.procedureDefinition, JsonUtility.ToJson(CurrentOutcomeConfiguration()))) &&
                CompatibleRevisions(run, gameplay))
            {
                run.result.procedural = gameplay.QualityFor(run.result.UsesCurrentPolicy);
                if (gameplay.CanCombineInteraction(run))
                    run.result.interaction = gameplay.ScoreInteraction(run.result.UsesCurrentPolicy);
                if(gameplay.testerInteractionObservations!=null)
                    DrawReportText($"Combined report: interaction/procedural capture {FormatLocalReportTime(gameplay.capturedUtc)}; visual/performance use the existing project-profile run.",false);
            }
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
            if (!run.requiresPlayerCapture) DrawRepeatMeasurement(run.frameSamples);
        }

        private void DrawActiveEditorCapture()
        {
            string progress = SessionState.GetString(ProjectTimingProbe.ProgressKey, "");
            if (!string.IsNullOrEmpty(progress))
                EditorGUILayout.HelpBox(progress, MessageType.Info);
            else if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);
            else
                EditorGUILayout.HelpBox("Return to Edit Mode to configure or start a capture.", MessageType.Info);

            if (!SessionState.GetBool(GameplayProcedureTrace.ActiveKey, false))
                return;
            if (GUILayout.Button("Finish gameplay capture"))
                SessionState.SetBool(GameplayProcedureTrace.FinishKey, true);
            if (GUILayout.Button(new GUIContent("Mark new procedure attempt",
                "Use after an in-place respawn or restart. Scene reloads already start a new attempt.")))
                SessionState.SetBool(GameplayProcedureTrace.NewAttemptKey, true);
        }

        [Serializable]
        private sealed class ProcedureReplayConfiguration
        {
            public ProjectTimingProbe.ProcedureStep[] steps;
            public GameplayProcedureTrace.OutcomeCheck[] checks;
        }

        private void DrawProfileSetup(string target, bool validWeights)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("1. Discover and review checks", EditorStyles.boldLabel);
            if (GUILayout.Button(new GUIContent("Generate profile in Edit Mode",
                "Discover graphics, milestones, movement, input and lighting without entering Play Mode.")))
                GenerateProjectProfile();
            using (new EditorGUI.DisabledScope(!validWeights))
            {
                DrawInteractionApproval();
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("2. Visual reference", HasBaseline ? "Baseline saved" : "No rendered baseline", EditorStyles.boldLabel);
                DrawReferenceQuality();
                if (GUILayout.Button("Capture rendered baseline"))
                    GenerateProjectBaseline(target);
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("3. Configure gameplay if needed", EditorStyles.boldLabel);
        }

        private bool HasBaseline => UsableBaseline(projectProfile.renderedVisualReference);

        private bool UsableBaseline(VisualOutputCapture reference) =>
            reference?.frames == VisualOutputCapture.ExpectedFrames && reference.rasterScale > 0 &&
            Finite(reference.rasterScale) && (string.IsNullOrEmpty(reference.scenePath) ||
                reference.scenePath == AssetDatabase.GetAssetPath(projectProfile.scene));

        private void DrawTestReadiness(string target)
        {
            var platform = projectProfile.geometryBenchmark?.platform ?? GeometryPlatform.ActiveBuildTarget;
            if (testMode != TestMode.Gameplay && platform != GeometryPlatform.ActiveBuildTarget && platform != GeometryPlatform.Custom)
                target = platform.ToString();
            var approval = projectProfile.ApprovedInteractions;
            if (approval.Routes.Length == 0)
                EditorGUILayout.HelpBox(projectProfile.InteractionCandidates().Routes.Length == 0
                    ? "Interaction needs a response check. Configure a binding and expected response in the profile Inspector, then approve it in Setup."
                    : "Interaction is pending. In Setup, review and approve the interaction requirements.", MessageType.Info);
            else
            {
                var inputTarget = ResolveInteractionTarget(target, projectProfile.mobileInputRequirement);
                if (approval.replays.Any(replay => !ProjectTimingProbe.MatchesTarget(replay, inputTarget) &&
                    !approval.replays.Any(other => other.GameplayRoute == replay.GameplayRoute && ProjectTimingProbe.MatchesTarget(other, inputTarget))))
                    EditorGUILayout.HelpBox("An approved response lacks a compatible binding for this target. Review the input requirements in Setup.", MessageType.Warning);
            }
            if (testMode == TestMode.Gameplay) return;

            var reference = testMode == TestMode.Device ? projectProfile.ResolveVisualReference(target) : projectProfile.renderedVisualReference;
            if (!UsableBaseline(reference))
                EditorGUILayout.HelpBox(testMode == TestMode.Device
                    ? "Visual needs a matching reference. Capture a baseline in Setup or approve a player capture for the target before scoring."
                    : "For visual scoring, capture a rendered baseline in Setup first.", MessageType.Info);
            if (!ShortWindow(projectProfile.frameSamples)) return;
            EditorGUILayout.HelpBox($"Short sample ({projectProfile.frameSamples} intervals). A few stalls can dominate the score.", MessageType.Warning);
            if (GUILayout.Button($"Use {FrameTimingProbe.DefaultSampleCount} intervals for this profile"))
            {
                Undo.RecordObject(projectProfile, "Set performance sample count");
                projectProfile.frameSamples = FrameTimingProbe.DefaultSampleCount;
                EditorUtility.SetDirty(projectProfile);
                AssetDatabase.SaveAssetIfDirty(projectProfile);
            }
        }

        internal static bool ShortWindow(int frames) => frames > 0 && frames < FrameTimingProbe.DefaultSampleCount;

        private void DrawRepeatMeasurement(int frames)
        {
            if (!ShortWindow(frames)) return;
            EditorGUILayout.HelpBox($"Short sample · {frames} intervals. Repeat under comparable conditions with {FrameTimingProbe.DefaultSampleCount} or more intervals before judging sustained performance.", MessageType.Warning);
            if (GUILayout.Button("Return to Run Test to repeat measurement"))
            {
                testMode = reportSource;
                projectTab = ProjectTab.RunTest;
                projectLayoutScroll = Vector2.zero;
                message = null;
            }
        }

        private void DrawEditorCapture(string target, bool validWeights)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (testMode == TestMode.Editor)
                {
                    EditorGUILayout.LabelField("Measure the scene in Play Mode. The report opens automatically.", EditorStyles.wordWrappedLabel);
                    using (new EditorGUI.DisabledScope(!validWeights))
                        if (GUILayout.Button("Run project profile", GUILayout.Height(28)))
                            RunProjectProfile(target);
                    return;
                }

                gameplayCaptureMode = (GameplayCaptureMode)EditorGUILayout.EnumPopup("Gameplay capture", gameplayCaptureMode);
                bool replay = gameplayCaptureMode == GameplayCaptureMode.ReplaySequence;
                bool replaySupported = ProjectTimingProbe.SupportsNativeReplay(Application.platform);
                if (!replaySupported && !replay)
                    EditorGUILayout.LabelField(ProjectTimingProbe.NativeReplayGuidance, EditorStyles.wordWrappedMiniLabel);
                string guidance = !replay
                    ? "Play the route yourself, then click Finish gameplay capture in this window."
                    : !replaySupported
                        ? "Keyboard and mouse sequence replay requires the Windows Editor."
                        : HasValidProcedureReplay
                            ? "The configured sequence runs automatically and saves its capture."
                            : "Add a valid sequence under Setup → Gameplay setup → Replay sequence.";
                EditorGUILayout.LabelField(guidance, EditorStyles.wordWrappedMiniLabel);
                using (new EditorGUI.DisabledScope(replay && (!replaySupported || !HasValidProcedureReplay)))
                    if (GUILayout.Button("Start gameplay capture"))
                        StartGameplayProcedureCapture(target, replay);
            }
        }

        private bool HasValidProcedureReplay => procedureSteps.Count > 0 && procedureSteps.All(step => step.Valid);

        private void DrawGameplaySetup()
        {
            showGameplaySetup = EditorGUILayout.Foldout(showGameplaySetup,
                $"Gameplay setup ({gameplayOutcomes.Count} checks, {procedureSteps.Count} replay steps)", true);
            if (!showGameplaySetup)
                return;

            DrawProcedureProfileActions();
            DrawDiscoveredProcedureSteps();
            DrawGameplayOutcomeSettings();
            DrawProcedureReplay();
        }

        private void DrawProcedureReplay()
        {
            showProcedureReplay = EditorGUILayout.Foldout(showProcedureReplay, "Replay sequence", true);
            if (!showProcedureReplay)
                return;
            EditorGUILayout.LabelField("Add steps in execution order. Use a discovered event name to verify a checkpoint.", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Load replay sequence…"))
                WithErrorHandling(() =>
                {
                    string path = EditorUtility.OpenFilePanel("Load gameplay replay sequence", "", "json");
                    if (string.IsNullOrEmpty(path))
                        return;
                    var config = JsonUtility.FromJson<ProcedureReplayConfiguration>(System.IO.File.ReadAllText(path));
                    if (config?.steps == null || config.steps.Length == 0)
                        throw new InvalidOperationException("The file needs a nonempty steps array.");
                    int invalidStep = Array.FindIndex(config.steps, step => step == null || !step.Valid);
                    if (invalidStep >= 0)
                        throw new InvalidOperationException($"Replay step {invalidStep + 1} ({config.steps[invalidStep]?.action}) has invalid settings.");
                    if (config.checks != null && config.checks.Any(check => !ValidGameplayOutcome(check)))
                        throw new InvalidOperationException("The file contains an incomplete gameplay outcome check.");
                    procedureSteps.Clear();
                    procedureSteps.AddRange(config.steps);
                    if (config.checks != null)
                    {
                        gameplayOutcomes.Clear();
                        gameplayOutcomes.AddRange(config.checks);
                    }
                    message = $"Loaded {procedureSteps.Count} replay steps and {gameplayOutcomes.Count} outcome checks.";
                });
            procedureScroll = EditorGUILayout.BeginScrollView(procedureScroll, GUILayout.Height(PaneHeight(replayPaneHeight)));
            for (int i = 0; i < procedureSteps.Count; i++)
            {
                var step = procedureSteps[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    step.action = (ProjectTimingProbe.ProcedureAction)EditorGUILayout.EnumPopup($"Step {i + 1}", step.action);
                    switch (step.action)
                    {
                        case ProjectTimingProbe.ProcedureAction.Aim:
                        case ProjectTimingProbe.ProcedureAction.Interact:
                            step.destinationPath = EditorGUILayout.TextField("Aim target path", step.destinationPath);
                            step.cameraPath = EditorGUILayout.TextField("Camera path (optional)", step.cameraPath);
                            step.aimTolerance = EditorGUILayout.FloatField("Aim tolerance (degrees)", step.aimTolerance);
                            step.invertAimX = EditorGUILayout.Toggle("Invert horizontal aim", step.invertAimX);
                            step.invertAimY = EditorGUILayout.Toggle("Invert vertical aim", step.invertAimY);
                            if (step.action == ProjectTimingProbe.ProcedureAction.Interact)
                            {
                                step.input = EditorGUILayout.TextField("Interaction key", step.input);
                                step.observedObjectPath = EditorGUILayout.TextField("Watched object (optional)", step.observedObjectPath);
                                step.attachmentPath = EditorGUILayout.TextField("Attachment path (optional)", step.attachmentPath);
                                if (!string.IsNullOrWhiteSpace(step.attachmentPath))
                                    step.expectDetached = EditorGUILayout.Toggle("Expect detachment", step.expectDetached);
                            }
                            break;
                        case ProjectTimingProbe.ProcedureAction.Navigate:
                            step.actorPath = EditorGUILayout.TextField("Actor scene path", step.actorPath);
                            step.destinationPath = EditorGUILayout.TextField("Destination scene path (optional)", step.destinationPath);
                            if (string.IsNullOrWhiteSpace(step.destinationPath))
                                step.destination = EditorGUILayout.Vector3Field("Destination (world space)", step.destination);
                            step.planOnNavMesh = EditorGUILayout.Toggle("Use existing NavMesh", step.planOnNavMesh);
                            step.arrivalRadius = EditorGUILayout.FloatField("Arrival radius", step.arrivalRadius);
                            step.forward = EditorGUILayout.TextField("Forward key", step.forward);
                            step.backward = EditorGUILayout.TextField("Backward key", step.backward);
                            step.left = EditorGUILayout.TextField("Left key", step.left);
                            step.right = EditorGUILayout.TextField("Right key", step.right);
                            break;
                        case ProjectTimingProbe.ProcedureAction.MouseLook:
                            step.x = EditorGUILayout.IntField("Horizontal delta", step.x);
                            step.y = EditorGUILayout.IntField("Vertical delta", step.y);
                            break;
                        case ProjectTimingProbe.ProcedureAction.HoldKey:
                            step.input = EditorGUILayout.TextField("Key", step.input);
                            break;
                        case ProjectTimingProbe.ProcedureAction.HoldMouseButton:
                            step.input = EditorGUILayout.TextField("Button (mouse 0–4)", step.input);
                            break;
                        case ProjectTimingProbe.ProcedureAction.WaitForEvent:
                            step.input = EditorGUILayout.TextField("Event name", step.input);
                            break;
                    }
                    if (step.action == ProjectTimingProbe.ProcedureAction.Interact ||
                        step.action == ProjectTimingProbe.ProcedureAction.HoldKey ||
                        step.action == ProjectTimingProbe.ProcedureAction.HoldMouseButton ||
                        step.action == ProjectTimingProbe.ProcedureAction.MouseLook)
                        step.untilEvent = EditorGUILayout.TextField("Until event (optional)", step.untilEvent);
                    step.seconds = EditorGUILayout.FloatField("Seconds", step.seconds);
                    if (GUILayout.Button("Remove step"))
                    {
                        procedureSteps.RemoveAt(i);
                        break;
                    }
                }
            }
            EditorGUILayout.EndScrollView();
            DrawPaneResize("Replay sequence", ref replayPaneHeight);
            if (GUILayout.Button("Add replay step"))
                procedureSteps.Add(new ProjectTimingProbe.ProcedureStep());
            if (procedureSteps.Count > 0 && !HasValidProcedureReplay)
                EditorGUILayout.HelpBox("Complete each step. Durations must be 0.05–120 seconds, mouse deltas within ±1000, and arrival radii 0.1–10.", MessageType.Warning);
        }

        private GameplayOutcomeConfiguration CurrentOutcomeConfiguration() =>
            new GameplayOutcomeConfiguration { checks = gameplayOutcomes.ToArray() };

        private float PaneHeight(float preferred) => Mathf.Clamp(preferred, 70, Mathf.Max(70, position.height - 260));

        private void DrawPaneResize(string label, ref float height)
        {
            Rect row = GUILayoutUtility.GetRect(0, 13, GUILayout.ExpandWidth(true));
            int control = GUIUtility.GetControlID(label.GetHashCode(), FocusType.Passive, row);
            GUI.Label(row, new GUIContent("  ↕ " + label, "Drag to resize this section."), EditorStyles.miniLabel);
            EditorGUIUtility.AddCursorRect(row, MouseCursor.ResizeVertical);
            var evt = Event.current;
            switch (evt.GetTypeForControl(control))
            {
                case EventType.MouseDown when evt.button == 0 && row.Contains(evt.mousePosition):
                    GUIUtility.hotControl = control;
                    height = PaneHeight(height);
                    evt.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == control:
                    height = PaneHeight(height + evt.delta.y);
                    evt.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == control:
                    GUIUtility.hotControl = 0;
                    evt.Use();
                    break;
            }
        }

        private void DrawProcedureProfileActions()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!ProcedureEditsPending))
                {
                    if (GUILayout.Button("Save gameplay setup"))
                        WithErrorHandling(SaveProcedureProfile);
                    if (GUILayout.Button("Reload saved setup…"))
                        WithErrorHandling(() =>
                        {
                            if (!ResolvePendingProcedureEdits(ResolveProcedureEdits)) return;
                            LoadProcedureProfile();
                            message = "Loaded gameplay procedure from the selected profile.";
                        });
                }
            }

            string path = AssetDatabase.GetAssetPath(projectProfile.scene);
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(path) || gameplayOutcomes.Count == 0))
                if (GUILayout.Button("Validate outcome configuration"))
                    WithErrorHandling(() =>
                    {
                        procedureConfiguration = null;
                        var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(path);
                        bool preview = !scene.IsValid() || !scene.isLoaded;
                        if (preview)
                            scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                        try
                        {
                            var definitions = gameplayOutcomes.ToArray();
                            procedureConfiguration = GameplayProcedureTrace.ValidateConfiguration(scene, definitions)
                                .Concat(GameplayProcedureTrace.ValidatePrerequisites(definitions)).ToArray();
                        }
                        finally
                        {
                            if (preview)
                                UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
                        }
                        procedureConfigurationSnapshot = path + JsonUtility.ToJson(CurrentOutcomeConfiguration());
                    });

            if (procedureConfiguration == null ||
                procedureConfigurationSnapshot != path + JsonUtility.ToJson(CurrentOutcomeConfiguration()))
                return;
            int passes = procedureConfiguration.Count(item => item.status == "pass");
            int failures = procedureConfiguration.Count(item => item.status == "fail");
            int untested = procedureConfiguration.Length - passes - failures;
            DrawReportText($"Current configuration and prerequisites · {passes}/{passes + failures} evaluated checks valid · {untested} untested/review findings", failures > 0, heading: true);
            procedureValidationScroll = EditorGUILayout.BeginScrollView(procedureValidationScroll, GUILayout.MaxHeight(105));
            try
            {
                foreach (var observation in procedureConfiguration)
                    DrawObservation(observation);
            }
            finally { EditorGUILayout.EndScrollView(); }
        }

        private void DrawDiscoveredProcedureSteps()
        {
            string path = AssetDatabase.GetAssetPath(projectProfile.scene);
            if (string.IsNullOrEmpty(path))
                return;

            showDiscoveredProcedureSteps = EditorGUILayout.Foldout(showDiscoveredProcedureSteps, "Discovered procedure steps", true);
            if (!showDiscoveredProcedureSteps)
                return;

            if (GUILayout.Button("Refresh discovery") || discoveredProcedureScenePath != path)
                WithErrorHandling(() =>
                {
                    discoveredProcedureScenePath = path;
                    discoveredProcedureSteps = null;
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(path);
                    bool openedPreview = !scene.IsValid() || !scene.isLoaded;
                    if (openedPreview)
                        scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                    try
                    {
                        var roots = scene.GetRootGameObjects();
                        discoveredAimCameras = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                            .Select(camera => AnimationUtility.CalculateTransformPath(camera.transform, null))
                            .Distinct().ToArray();
                        discoveredAimTargets = roots.SelectMany(root => root.GetComponentsInChildren<Collider>(true))
                            .Where(collider => collider.attachedRigidbody != null || collider.isTrigger ||
                                collider.GetComponents<MonoBehaviour>().Any(component => component != null))
                            .Select(collider => AnimationUtility.CalculateTransformPath(collider.transform, null))
                            .Distinct().OrderBy(value => value, StringComparer.Ordinal).ToArray();
                        var scanner = new InteractionDiscovery(roots);
                        directProcedureCandidates = scanner.DiscoverDirectProcedureCandidates();
                        var merged = InteractionDiscovery.MergeOutcomeChecks(gameplayOutcomes, scanner.GenerateDirectOutcomeChecks());
                        gameplayOutcomes.Clear();
                        gameplayOutcomes.AddRange(merged);
                        discoveredCarryProcedures = scanner.DiscoverCarryProcedures().Distinct().ToArray();
                        discoveredProcedureInputs = scanner.InputDeliveryChecks()
                            .Concat(roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                                .Where(InteractionDiscovery.IsMover)
                                .SelectMany(mover => scanner.ForTarget(mover, AnimationUtility.CalculateTransformPath(mover, null))))
                            .Where(binding => binding.backend == ReplayBackend.WindowsKeyboard ||
                                (binding.backend == ReplayBackend.WindowsMouse && binding.input != "mouse scroll"))
                            .GroupBy(binding => binding.input, StringComparer.OrdinalIgnoreCase)
                            .Select(group => group.First()).ToArray();
                        discoveredProcedureSteps = GameplayProcedureTrace.Discover(scene, gameplayOutcomes.ToArray());
                    }
                    finally
                    {
                        if (openedPreview)
                            UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
                    }
                });

            if (discoveredProcedureSteps == null)
                return;
            EditorGUILayout.LabelField($"{discoveredProcedureSteps.Length} event connections and {discoveredCarryProcedures?.Length ?? 0} carry candidates. Replay also needs an input route and execution order.", EditorStyles.wordWrappedMiniLabel);
            discoveryScroll = EditorGUILayout.BeginScrollView(discoveryScroll, GUILayout.Height(PaneHeight(discoveryPaneHeight)));
            try
            {
                if (directProcedureCandidates?.Length > 0)
                {
                    DrawObservation("Direct 2D procedure candidates · source evidence", false);
                    foreach (var finding in directProcedureCandidates)
                        DrawObservation(finding);
                }
                if (discoveredCarryProcedures?.Length > 0)
                {
                    EditorGUILayout.LabelField("Discovered carry transitions", EditorStyles.boldLabel);
                    foreach (var candidate in discoveredCarryProcedures)
                    {
                        EditorGUILayout.LabelField($"{candidate.input} · {candidate.item} → {candidate.attachment}", EditorStyles.wordWrappedMiniLabel);
                        EditorGUILayout.LabelField($"{candidate.placement}\n{candidate.removal}", EditorStyles.wordWrappedMiniLabel);
                        if (GUILayout.Button("Add pickup check"))
                            procedureSteps.Add(new ProjectTimingProbe.ProcedureStep
                            {
                                action = ProjectTimingProbe.ProcedureAction.Interact,
                                input = candidate.input, cameraPath = candidate.camera, destinationPath = candidate.item,
                                observedObjectPath = candidate.item, attachmentPath = candidate.attachment, seconds = 6
                            });
                    }
                }
                if (discoveredProcedureInputs?.Length > 0)
                {
                    EditorGUILayout.LabelField("Discovered replay inputs", EditorStyles.boldLabel);
                    foreach (var binding in discoveredProcedureInputs)
                    {
                        if (!GUILayout.Button(new GUIContent($"Add {binding.input}", binding.targetPath)))
                            continue;
                        bool horizontal = binding.input == "mouse delta x";
                        bool vertical = binding.input == "mouse delta y";
                        procedureSteps.Add(new ProjectTimingProbe.ProcedureStep
                        {
                            action = horizontal || vertical ? ProjectTimingProbe.ProcedureAction.MouseLook :
                                binding.backend == ReplayBackend.WindowsMouse ? ProjectTimingProbe.ProcedureAction.HoldMouseButton :
                                ProjectTimingProbe.ProcedureAction.HoldKey,
                            input = horizontal || vertical ? null : binding.input,
                            x = horizontal ? 24 : 0, y = vertical ? -24 : 0,
                            seconds = binding.holdSeconds
                        });
                    }
                }
                if (discoveredAimTargets?.Length > 0)
                {
                    EditorGUILayout.LabelField("Collider targets for aiming", EditorStyles.boldLabel);
                    foreach (string targetPath in discoveredAimTargets)
                        if (GUILayout.Button(new GUIContent($"Aim at {targetPath}", "Adds an aim step. Assign the camera if the scene has multiple gameplay cameras.")))
                            procedureSteps.Add(new ProjectTimingProbe.ProcedureStep
                            {
                                action = ProjectTimingProbe.ProcedureAction.Aim,
                                destinationPath = targetPath,
                                cameraPath = discoveredAimCameras.Length == 1 ? discoveredAimCameras[0] : null,
                                seconds = 5
                            });
                }
                foreach (var step in discoveredProcedureSteps)
                {
                    EditorGUILayout.LabelField(step.source, EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.LabelField(string.Join(", ", step.receivers), EditorStyles.wordWrappedMiniLabel);
                    if (!step.observedByProbe)
                        EditorGUILayout.LabelField("Checkpoint capture requires a parameterless event.", EditorStyles.wordWrappedMiniLabel);
                    else if (GUILayout.Button("Add event checkpoint"))
                        procedureSteps.Add(new ProjectTimingProbe.ProcedureStep
                        {
                            action = ProjectTimingProbe.ProcedureAction.WaitForEvent, input = step.source, seconds = 10
                        });
                }
            }
            finally { EditorGUILayout.EndScrollView(); }
            DrawPaneResize("Discovery", ref discoveryPaneHeight);
        }

        private void DrawGameplayOutcomeSettings()
        {
            showProcedureOutcomes = EditorGUILayout.Foldout(showProcedureOutcomes, "Gameplay outcome checks", true);
            if (!showProcedureOutcomes)
                return;
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.LabelField("Use a discovered event as the trigger. Set the receiver’s scene path and the boolean state to verify.", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("Load outcome checks…"))
                    WithErrorHandling(() =>
                    {
                        string path = EditorUtility.OpenFilePanel("Load gameplay outcome checks", "", "json");
                        if (string.IsNullOrEmpty(path))
                            return;
                        var config = JsonUtility.FromJson<GameplayOutcomeConfiguration>(System.IO.File.ReadAllText(path));
                        if (config?.checks == null || config.checks.Length == 0 || config.checks.Any(check => !ValidGameplayOutcome(check)))
                            throw new InvalidOperationException("The file needs a checks array of complete gameplay outcome checks.");
                        gameplayOutcomes.Clear();
                        gameplayOutcomes.AddRange(config.checks);
                        showProcedureOutcomes = false;
                        message = $"Loaded {gameplayOutcomes.Count} gameplay outcome checks.";
                    });
                if (GUILayout.Button("Discover required objects"))
                    WithErrorHandling(DiscoverProcedureParticipants);
                if (GUILayout.Button("Configure discovered tracking…")) OpenProcedureTracking();
                using (var scroll = new EditorGUILayout.ScrollViewScope(gameplayOutcomeScroll, GUILayout.Height(PaneHeight(outcomePaneHeight))))
                {
                    gameplayOutcomeScroll = scroll.scrollPosition;
                    for (int i = 0; i < gameplayOutcomes.Count; i++)
                    {
                        var check = gameplayOutcomes[i];
                        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                        {
                            DrawObservation($"Tracking · {check.tracking} · {check.acceptanceCriteria}", false);
                            if (check.tracking != TrackingMode.Automatic)
                            {
                                DrawObservation(check.sourceEvidence, false);
                                if (GUILayout.Button("Remove outcome check")) { gameplayOutcomes.RemoveAt(i); break; }
                                continue;
                            }
                            if (check.observedDirection != 0)
                            {
                                DrawObservation(check.sourceEvidence, false);
                                if (check.repetition?.enabled == true)
                                {
                                    DrawObservation(check.repetition.Expectation(check.member), false);
                                    check.repetition.minimumCycles = EditorGUILayout.IntSlider("Complete cycles required", check.repetition.minimumCycles, 1, 100);
                                    DrawProcedureParticipants(check);
                                    if (GUILayout.Button("Remove outcome check")) { gameplayOutcomes.RemoveAt(i); break; }
                                    continue;
                                }
                                check.expectationReviewed = EditorGUILayout.Toggle("Expectation reviewed", check.expectationReviewed);
                                DrawObservation("Execution credit requires a reviewed expectation and an observable trigger event. Field-only observations remain diagnostic.", false);
                                check.observedDirection = EditorGUILayout.Popup("Expected transition", check.observedDirection > 0 ? 0 : 1, new[] { "Increase", "Decrease" }) == 0 ? 1 : -1;
                                if (!string.IsNullOrEmpty(check.methodTrigger))
                                {
                                    check.methodTrigger = EditorGUILayout.TextField("Observed method", check.methodTrigger);
                                    check.methodGuard = EditorGUILayout.TextField("Precondition field", check.methodGuard);
                                    check.methodGuardExpected = EditorGUILayout.Toggle("Precondition expected", check.methodGuardExpected);
                                }
                            }
                            check.stepId = EditorGUILayout.TextField("Step ID (optional)", check.stepId);
                            check.prerequisites = EditorGUILayout.TextField("Prerequisite IDs (comma separated)", check.prerequisites);
                            check.trigger = EditorGUILayout.TextField("Trigger event", check.trigger);
                            check.targetPath = EditorGUILayout.TextField("Target path label", check.targetPath);
                            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(AssetDatabase.GetAssetPath(projectProfile.scene));
                            if (scene.IsValid() && scene.isLoaded)
                            {
                                var current = ProcedureBindingAuthoring.Resolve(scene, check.targetBinding, check.targetPath);
                                var target = (GameObject)EditorGUILayout.ObjectField("Scene target", current, typeof(GameObject), true);
                                if (target != current && (target == null || target.scene == scene))
                                {
                                    check.targetBinding = ProcedureBindingAuthoring.Id(target);
                                    check.targetPath = target != null ? AnimationUtility.CalculateTransformPath(target.transform, null) : "";
                                }
                            }
                            check.targetBinding = EditorGUILayout.TextField("Target binding ID", check.targetBinding);
                            check.triggerBinding = EditorGUILayout.TextField("Trigger binding ID", check.triggerBinding);
                            if (!string.IsNullOrEmpty(check.triggerBinding))
                                check.triggerMember = EditorGUILayout.TextField("Trigger member", check.triggerMember);
                            check.animatorParameter = EditorGUILayout.Popup("State source", check.animatorParameter ? 1 : 0,
                                new[] { "Component boolean field", "Animator boolean parameter" }) == 1;
                            check.component = check.animatorParameter ? "Animator" : EditorGUILayout.TextField("Component type", check.component);
                            check.member = EditorGUILayout.TextField(check.animatorParameter ? "Parameter" : "Field name", check.member);
                            check.expected = EditorGUILayout.Toggle("Expected value", check.expected);
                            check.holdForWindow = EditorGUILayout.Toggle("Hold throughout window", check.holdForWindow);
                            check.seconds = EditorGUILayout.Slider("Window (seconds)", check.seconds, 0, 120);
                            check.approachTriggerPath = EditorGUILayout.TextField("Approach trigger path", check.approachTriggerPath);
                            if (!string.IsNullOrWhiteSpace(check.approachTriggerPath))
                            {
                                check.approachActorPath = EditorGUILayout.TextField("Approaching actor path", check.approachActorPath);
                                check.approachTimeoutSeconds = EditorGUILayout.Slider("Approach timeout (s)", check.approachTimeoutSeconds, 1, 120);
                                check.resetEvent = EditorGUILayout.TextField("Reset event (optional)", check.resetEvent);
                            }
                            DrawProcedureParticipants(check);
                            if (GUILayout.Button("Remove outcome check"))
                            {
                                gameplayOutcomes.RemoveAt(i);
                                break;
                            }
                        }
                    }
                }
                DrawPaneResize("Outcome checks", ref outcomePaneHeight);
                if (GUILayout.Button("Add outcome check"))
                    gameplayOutcomes.Add(new GameplayProcedureTrace.OutcomeCheck());
            }
        }

        private void DiscoverProcedureParticipants()
        {
            string path = AssetDatabase.GetAssetPath(projectProfile.scene);
            if (string.IsNullOrEmpty(path))
                return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(path);
            bool preview = !scene.IsValid() || !scene.isLoaded;
            if (preview)
                scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                var scanner = new InteractionDiscovery(scene.GetRootGameObjects());
                var candidates = scanner.DiscoverCarryProcedures().ToArray();
                int matched = 0;
                foreach (var check in gameplayOutcomes)
                {
                    if(check.tracking==TrackingMode.NeedsReview)continue;
                    int separator = check.trigger?.LastIndexOf(" · ", StringComparison.Ordinal) ?? -1;
                    if (separator >= 0)
                    {
                        string owner = check.trigger.Substring(0, separator);
                        string member = check.trigger.Substring(separator + 3);
                        int dot = member.IndexOf('.');
                        if (dot > 0)
                            AddProcedureParticipant(check, owner, member.Substring(0, dot));
                    }
                    AddProcedureParticipant(check, check.targetPath, check.component);
                    foreach (var group in candidates.Where(candidate => candidate.placement == check.trigger ||
                        candidate.removal == check.trigger).GroupBy(candidate => candidate.placement))
                    {
                        matched++;
                        AddProcedureParticipant(check, group.Key.Substring(0, group.Key.LastIndexOf(" · ", StringComparison.Ordinal)), "Collider");
                        foreach (var candidate in group)
                        {
                            AddProcedureParticipant(check, candidate.item, "Collider, Rigidbody");
                            var participant = check.participants.First(item => item.path == candidate.item);
                            participant.alternativeGroup = group.Key;
                            string ownerPath = group.Key.Substring(0, group.Key.LastIndexOf(" · ", StringComparison.Ordinal));
                            var owner = VisualOutputCapture.FindUnique(scene, ownerPath);
                            string collisionSource=string.Join("\n",owner.GetComponents<MonoBehaviour>().Where(script=>script!=null).Select(script=>MonoScript.FromMonoBehaviour(script)?.text));
                            var collisionMode=ProcedureConfigurationDiscovery.InferCollisionMode(collisionSource,ProcedurePhysicsDimension.ThreeD);
                            if(collisionMode.HasValue)ProcedureConfigurationDiscovery.AddCollision(participant,ownerPath,ProcedurePhysicsDimension.ThreeD,
                                "Discovered carry placement/removal collision relationship",collisionMode.Value);
                            foreach (var script in owner.GetComponents<MonoBehaviour>().Where(script => script != null))
                            {
                                string source = MonoScript.FromMonoBehaviour(script)?.text ?? "";
                                var tags = System.Text.RegularExpressions.Regex.Matches(source,
                                    @"\bCompareTag\s*\(\s*""([^""]+)""").Cast<System.Text.RegularExpressions.Match>()
                                    .Select(match => match.Groups[1].Value).Distinct().ToArray();
                                if (tags.Length == 1)
                                    participant.expectedTag = tags[0];
                                var masks = script.GetType().GetFields(System.Reflection.BindingFlags.Instance |
                                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                                    .Where(field => field.FieldType == typeof(LayerMask)).ToArray();
                                if (masks.Length == 1)
                                {
                                    participant.allowedLayers = ((LayerMask)masks[0].GetValue(script)).value;
                                    participant.requireLayerMask = true;
                                }
                            }
                            var itemObject = VisualOutputCapture.FindUnique(scene, candidate.item);
                            foreach (var script in itemObject.GetComponents<MonoBehaviour>().Where(script => script != null))
                                AddProcedureParticipant(check, candidate.item, script.GetType().FullName);
                        }
                    }
                }
                ProcedureConfigurationDiscovery.Populate(scene,gameplayOutcomes);
                message = $"Discovered required objects for {matched} carry outcome checks; refreshed supported configuration relationships.";
            }
            finally
            {
                if (preview)
                    UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void AddProcedureParticipant(GameplayProcedureTrace.OutcomeCheck check, string path, string components)
        {
            var items = check.participants ?? Array.Empty<GameplayProcedureTrace.Participant>();
            var existing = items.FirstOrDefault(item => item?.path == path);
            if (existing != null)
            {
                existing.requiredComponents = string.Join(", ", (existing.requiredComponents ?? "").Split(',')
                    .Concat(components.Split(',')).Select(name => name.Trim()).Where(name => name.Length > 0).Distinct());
                return;
            }
            if (!items.Any(item => item?.path == path))
                check.participants = items.Append(new GameplayProcedureTrace.Participant
                    { path = path, requiredComponents = components }).ToArray();
        }

        private static void DrawProcedureParticipants(GameplayProcedureTrace.OutcomeCheck check)
        {
            EditorGUILayout.LabelField("Required scene objects", EditorStyles.boldLabel);
            var items = check.participants ?? Array.Empty<GameplayProcedureTrace.Participant>();
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i] ?? (items[i] = new GameplayProcedureTrace.Participant());
                item.path = EditorGUILayout.TextField("Scene path", item.path);
                item.requiredComponents = EditorGUILayout.TextField("Required components", item.requiredComponents);
                item.includeChildComponents=EditorGUILayout.Toggle("Include child components",item.includeChildComponents);
                item.alternativeGroup = EditorGUILayout.TextField("Alternative group (optional)", item.alternativeGroup);
                item.expectedTag = EditorGUILayout.TextField("Expected tag (optional)", item.expectedTag);
                item.expectedLayer = EditorGUILayout.IntField("Expected layer (-1 ignores)", item.expectedLayer);
                item.requireLayerMask = EditorGUILayout.Toggle("Require layer mask", item.requireLayerMask || item.allowedLayers != 0);
                if (item.requireLayerMask)
                    item.allowedLayers = EditorGUILayout.IntField("Allowed layers (0 = Nothing)", item.allowedLayers);
                else item.allowedLayers = 0;
                ProcedureConfigurationRequirementsView.Draw(item);
                if (GUILayout.Button("Remove required object"))
                {
                    check.participants = items.Where((entry, index) => index != i).ToArray();
                    return;
                }
            }
            if (GUILayout.Button("Add required object"))
                check.participants = items.Append(new GameplayProcedureTrace.Participant()).ToArray();
        }

        [Serializable]
        private sealed class GameplayOutcomeConfiguration
        {
            public GameplayProcedureTrace.OutcomeCheck[] checks;
        }

        private static bool ValidGameplayOutcome(GameplayProcedureTrace.OutcomeCheck check) =>
            check != null &&
            (!string.IsNullOrWhiteSpace(check.trigger) || !string.IsNullOrEmpty(check.triggerBinding)) &&
            (!string.IsNullOrWhiteSpace(check.targetPath) || !string.IsNullOrEmpty(check.targetBinding)) &&
            !string.IsNullOrWhiteSpace(check.component) && (check.tracking != TrackingMode.Automatic || !string.IsNullOrWhiteSpace(check.member)) &&
            Finite(check.seconds) && check.seconds >= 0 && check.seconds <= 120 &&
            ((string.IsNullOrWhiteSpace(check.approachTriggerPath) && string.IsNullOrEmpty(check.approachTriggerBinding)) ||
                ((!string.IsNullOrWhiteSpace(check.approachActorPath) || !string.IsNullOrEmpty(check.approachActorBinding)) &&
                Finite(check.approachTimeoutSeconds) && check.approachTimeoutSeconds >= 1 && check.approachTimeoutSeconds <= 120));

        private string ProcedureProfileId => AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile));

        private void DrawInteractionApproval()
        {
            var candidates = projectProfile.InteractionCandidates();
            var approved = projectProfile.ApprovedInteractions.Routes;
            var routes = candidates.Routes;
            DrawReportText($"Interaction requirements · {approved.Length} approved · {routes.Except(approved).Count()} new routes", false);
            if (projectProfile.InteractionApprovalMatches(candidates) || !GUILayout.Button("Review interaction requirements…"))
                return;

            string requirements = routes.Length == 0 ? "The profile currently has no interaction routes." :
                string.Join("\n", candidates.replays.Select(check =>
                    $"{check.GameplayRoute} · {check.input} · {check.maximumResponseMilliseconds:G} ms full credit")
                    .Concat(candidates.effects.SelectMany(effect => effect.RequiredRoutes)));
            if (!EditorUtility.DisplayDialog("Approve interaction requirements", requirements, "Approve listed routes", "Cancel"))
                return;

            Undo.RecordObject(projectProfile, "Approve XFAM interaction requirements");
            projectProfile.ApproveInteractions(candidates);
            EditorUtility.SetDirty(projectProfile);
            AssetDatabase.SaveAssetIfDirty(projectProfile);
        }

        private void StartGameplayProcedureCapture(string target, bool replay)
        {
            WithErrorHandling(() =>
            {
                SynchronizeProcedureProfile();
                if (!ResolvePendingProcedureEdits(ResolveProcedureEdits)) return;
                if (gameplayOutcomes.Any(check => !ValidGameplayOutcome(check)))
                    throw new InvalidOperationException("Complete each gameplay outcome check before capturing.");
                if (replay && !HasValidProcedureReplay)
                    throw new InvalidOperationException("Add a valid replay sequence under Gameplay setup before capturing.");
                var run = new ProjectTimingProbe.ProjectRun
                {
                    sceneDependencyHash = AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(projectProfile.scene)).ToString(),
                    captureGameplayProcedure = true, profileId = ProcedureProfileId, scenePath = AssetDatabase.GetAssetPath(projectProfile.scene),
                    gameplayOutcomes = gameplayOutcomes.ToArray(), procedureSteps = replay ? procedureSteps.ToArray() : null,
                    editorTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
                    procedureDefinition = JsonUtility.ToJson(CurrentOutcomeConfiguration())
                };
                var interactionTarget=ResolveInteractionTarget(target,projectProfile.mobileInputRequirement);
                var approval = projectProfile.ApprovedInteractions;
                var configured = approval.replays;
                run.testerInteractions=configured.Where(check=>check!=null && check.expectation!=ReplayExpectation.InputDelivery &&
                    ProjectTimingProbe.MatchesTarget(check,interactionTarget) && check.HasSupportedInputSyntax).ToArray();
                run.interactionEffects = approval.effects;
                run.testerInteractionRoutes = approval.Routes;
                run.interactionApprovalJson = JsonUtility.ToJson(approval);
                run.missingTesterInteractionRoutes = ProjectTimingProbe.MissingTargetInputRoutes(configured, interactionTarget, false)
                    .Intersect(run.testerInteractionRoutes).ToArray();
                SceneRunLauncher.Start(projectProfile.scene, target, typeof(ProjectTimingProbe), () =>
                {
                    SessionState.SetString(ProjectTimingProbe.ProjectRunKey, JsonUtility.ToJson(run));
                    SessionState.SetBool(GameplayProcedureTrace.FinishKey, false);
                    SessionState.SetBool(GameplayProcedureTrace.NewAttemptKey, false);
                    SessionState.SetBool(GameplayProcedureTrace.ActiveKey, true);
                    SessionState.SetString(ProjectTimingProbe.ProgressKey, "Preparing gameplay capture");
                });
                showGameplayProcedure = false;
                selectedReportHistoryId = "";
                projectLayoutScroll = Vector2.zero;
            });
        }

        private GameplayProcedureTrace.Capture ReadGameplayProcedureCapture(bool previous = false)
        {
            FidelityReportPersistence.EnsureLoaded(ProcedureProfileId);
            string data = SessionState.GetString((previous ? GameplayProcedureTrace.PreviousReportKey : GameplayProcedureTrace.ReportKey) + ProcedureProfileId, "");
            if (string.IsNullOrEmpty(data))
                return null;
            var capture = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(data);
            return capture?.scene == AssetDatabase.GetAssetPath(projectProfile.scene) ? capture : null;
        }

        private void DrawProcedureComparison(ProjectTimingProbe.ProjectRun run, GameplayProcedureTrace.Capture current,
            GameplayProcedureTrace.Capture previous)
        {
            if (current?.procedural == null || previous?.procedural == null ||
                current.editorTarget != previous.editorTarget)
                return;

            showPreviousCapture = EditorGUILayout.Foldout(showPreviousCapture, "Compare with previous gameplay capture", true);
            if (!showPreviousCapture) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawProcedureComparisonColumn("Previous capture", run, previous);
                DrawProcedureComparisonColumn("Latest capture", run, current);
            }
            if (previous.procedureDefinition != current.procedureDefinition)
                DrawReportText(previous.UsesCurrentPolicy && current.UsesCurrentPolicy &&
                    GameplayProcedureTrace.SameApprovedRequirements(previous.procedureDefinition, current.procedureDefinition)
                    ? "Tracked definitions changed. Both captures use the same approved procedural requirements."
                    : "These captures use different procedure definitions. Check their approvals and policy versions before comparing quality.", false);
        }

        private void DrawProcedureComparisonColumn(string title, ProjectTimingProbe.ProjectRun run, GameplayProcedureTrace.Capture capture, bool includeMeasurements = false)
        {
            bool compatible = run?.result != null && !run.requiresPlayerCapture && run.editorTarget == capture.editorTarget &&
                run.scenePath == capture.scene && CompatibleRevisions(run, capture);
            bool versioned = run?.result?.UsesCurrentPolicy == true || capture.UsesCurrentPolicy;
            if (versioned) compatible &= run?.result?.UsesCurrentPolicy == true &&
                GameplayProcedureTrace.SameApprovedRequirements(run.procedureDefinition, capture.procedureDefinition);
            var score = capture.QualityFor(versioned);
            var coverage = GameplayProcedureTrace.Coverage(capture);
            int verified = coverage.automated + coverage.manual;
            string total = "Pending";
            var interaction = capture.CanCombineInteraction(run)
                ? capture.ScoreInteraction(versioned) : run?.result?.interaction;
            if (compatible && TryWeightedScore(run.result.visual, interaction, score, run.result.performance,
                run.weights, out float weighted))
                total = $"{weighted * 100:F2}/100";
            var configuration = (capture.configurationReport ?? Array.Empty<ReportObservation>())
                .Concat(capture.objectConfigurationReport ?? Array.Empty<ReportObservation>()).ToArray();
            // Archived scores keep their original denominator. The format fallback covers the first v2 report revision.
            bool currentScoring = capture.proceduralScoringVersion >= 2 || capture.procedural?.observed?.Contains("evaluated checks;") == true;
            int pendingConfiguration = currentScoring ? configuration.Count(check => check.status != "pass" && check.status != "fail") : 0;
            if (currentScoring) configuration = configuration.Where(check => check.status == "pass" || check.status == "fail").ToArray();
            int validConfig = configuration.Count(check => check.status == "pass");
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(Mathf.Max(80, (position.width - 48) / 2))))
            {
                reportTextWidth = Mathf.Max(40, (position.width - 72) / 2);
                DrawReportText(title, false, heading: true);
                DrawReportText(FormatLocalReportTime(capture.capturedUtc), false);
                if(!string.IsNullOrEmpty(capture.configurationSource))DrawReportText($"Configuration refreshed {FormatLocalReportTime(capture.configurationRefreshedUtc)} · {capture.configurationSource}",false);
                DrawReportText($"Coverage {verified}/{capture.outcomes.Count}", false);
                DrawEvidenceCoverage(capture);
                DrawReportText($"Configuration {(versioned ? "diagnostics · " : "")}{validConfig}/{configuration.Length}", validConfig < configuration.Length);
                if (!currentScoring) DrawReportText("Legacy saved scoring · recalculate to apply current rules", false);
                if (pendingConfiguration > 0) DrawReportText($"{pendingConfiguration} untested/review findings excluded from configuration score", false);
                if (!includeMeasurements)
                    DrawReportText($"Procedural {(score?.HasScore == true ? $"{score.score * 100:F2}/100" : "Pending")}", IsFailure(score?.status));
                if (includeMeasurements)
                {
                    var measurements = new[]{run?.result?.visual, interaction, score, run?.result?.performance};
                    for (int i = 0; i < measurements.Length; i++)
                    {
                        var check = measurements[i];
                        string weight = run?.weights?.Length == 4 ? $" ({run.weights[i] * 100:F0}% weight)" : "";
                        DrawReportText($"{Dimensions[i]}{weight} · {(check?.HasScore == true ? $"{check.score * 100:F2}/100" : "Pending")}", IsFailure(check?.status));
                    }
                }
                if (versioned) DrawEvidenceSummary(score, "Procedural");
                DrawReportText($"Total XFAM {total}", IsFailure(score?.status) && total != "Pending");
                DrawReportText("Includes automated visual checks only; perceptual visual assessment is not part of this total.",false);
                reportTextWidth = 0;
            }
        }

        private static bool CompatibleRevisions(ProjectTimingProbe.ProjectRun run, GameplayProcedureTrace.Capture capture) =>
            string.IsNullOrEmpty(run.sceneDependencyHash) || string.IsNullOrEmpty(capture.sceneDependencyHash) ||
            run.sceneDependencyHash == capture.sceneDependencyHash;

        private static bool SameProcedureDefinition(string a,string b)
        {
            if(a==b)return true;if(string.IsNullOrEmpty(a)||string.IsNullOrEmpty(b))return false;
            try{return JsonUtility.ToJson(JsonUtility.FromJson<GameplayOutcomeConfiguration>(a))==JsonUtility.ToJson(JsonUtility.FromJson<GameplayOutcomeConfiguration>(b));}
            catch{return false;}
        }
        private void DrawGameplayProcedureCapture(GameplayProcedureTrace.Capture capture, bool readOnly = false)
        {
            if (capture == null)
                return;
            int scoringVersion = capture.proceduralScoringVersion;
            showGameplayProcedure = EditorGUILayout.Foldout(showGameplayProcedure,
                capture.UsesCurrentPolicy ? $"Gameplay procedure trace · {capture.scoringPolicy}" : "Gameplay procedure trace", true);
            if (!showGameplayProcedure)
                return;

            DrawObservation($"Captured {FormatLocalReportTime(capture.capturedUtc)} (local time) · {capture.events.Sum(entry => Math.Max(1, entry.count))} event observations", false);
            DrawEvidenceCoverage(capture);
            DrawProcedureCoverageBreakdown(capture);
            if(capture.testerInteractionObservations!=null)
            {
                var interaction = capture.ScoreInteraction(capture.UsesCurrentPolicy);
                if (capture.UsesCurrentPolicy) DrawEvidenceSummary(interaction, "Interaction");
                DrawReportText("Tester-led Interaction Fidelity · "+(interaction.HasScore ? $"{interaction.score*100:F2}/100" : "Pending"),IsFailure(interaction.status));
                foreach(var row in interaction.observations)DrawObservation(row);
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying || readOnly))
                if (GUILayout.Button("Assess unverified behaviours… (manual evidence)"))
                    ProcedureAssessmentWindow.Open(capture, updated =>
                    {
                        SessionState.SetString(GameplayProcedureTrace.ReportKey + ProcedureProfileId, JsonUtility.ToJson(updated));
                        FidelityReportPersistence.SaveSession(ProcedureProfileId);
                        message = "Recorded tester assessment. Automated verdicts are unchanged; coverage and score disclose manual evidence.";
                        Repaint();
                    });
            if (!string.IsNullOrEmpty(capture.interruption))
                EditorGUILayout.HelpBox(capture.interruption, MessageType.Warning);
            var quality = capture.QualityFor(capture.UsesCurrentPolicy);
            if (quality != null)
            {
                string score = quality.HasScore ? $"{quality.score * 100:F2}/100" : "Pending";
                DrawObservation($"Procedural quality · {score} · {quality.observed}", IsFailure(quality.status));
                if (capture.UsesCurrentPolicy) DrawEvidenceSummary(quality, "Procedural");
            }
            foreach (var attempt in capture.attempts ?? new System.Collections.Generic.List<GameplayProcedureTrace.AttemptRecord>())
            {
                var evidence = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(attempt.evidenceJson);
                var key = (capture.capturedUtc, $"Attempt {attempt.number}");
                var attemptCoverage = GameplayProcedureTrace.Coverage(evidence);
                int verified = attemptCoverage.automated + attemptCoverage.manual;
                var attemptQuality = evidence.QualityFor(capture.UsesCurrentPolicy);
                string score = attemptQuality?.HasScore == true ? $"{attemptQuality.score * 100:F2}/100" : "Pending";
                bool expanded = expandedReportDetails.Contains(key);
                bool next = DrawReportFoldout(expanded, $"Attempt {attempt.number} · {attempt.startSeconds:F2}–{attempt.endSeconds:F2}s · {verified}/{evidence.outcomes.Count} verified · {score} · {attempt.reason}", IsFailure(evidence.procedural?.status));
                if (next) expandedReportDetails.Add(key); else expandedReportDetails.Remove(key);
                if (!next) continue;
                DrawObservation(attemptQuality?.observed, IsFailure(attemptQuality?.status));
                DrawEvidenceCoverage(evidence);
                foreach (var outcome in evidence.outcomes)
                {
                    DrawObservation($"{GameplayProcedureTrace.EvidenceLabel(outcome, scoringVersion)} · {GameplayProcedureTrace.Verdict(outcome, scoringVersion)} · {outcome.description} · {ProcedureObservedText(outcome)} · Automatic observation: {outcome.status} · {outcome.detail}", GameplayProcedureTrace.Verdict(outcome, scoringVersion) == "fail");
                    DrawTesterAssessments(outcome);
                }
            }
            if (!string.IsNullOrEmpty(capture.replayDetail))
                DrawObservation($"Replay · {capture.replayDetail}", capture.replayStatus == "fail");
            showConfigurationReport = EditorGUILayout.Foldout(showConfigurationReport, "Configuration report", true);
            if (showConfigurationReport)
            {
                var objects = capture.objectConfigurationReport ?? Array.Empty<ReportObservation>();
                DrawObservation($"Required object checks · {objects.Count(item => item.status == "pass")}/{objects.Length} valid", objects.Any(item => IsFailure(item.status)));
                foreach (var finding in objects)
                    DrawObservation(finding);
                foreach (var finding in capture.configurationReport ?? Array.Empty<ReportObservation>())
                    DrawObservation(finding);
            }
            showConnectivityReport = EditorGUILayout.Foldout(showConnectivityReport, "Connectivity report", true);
            if (showConnectivityReport)
                foreach (var finding in capture.connectivityReport ?? Array.Empty<ReportObservation>())
                    DrawObservation(finding);
            showOutcomeReport = EditorGUILayout.Foldout(showOutcomeReport, "Gameplay outcomes", true);
            if (showOutcomeReport && capture.outcomes != null && capture.outcomes.Count > 0)
            {
                EditorGUILayout.LabelField("Gameplay outcomes", EditorStyles.boldLabel);
                foreach (var outcome in capture.outcomes)
                {
                    string verdict = GameplayProcedureTrace.Verdict(outcome, scoringVersion);
                    bool failed = IsFailure(verdict);
                    DrawObservation($"{GameplayProcedureTrace.EvidenceLabel(outcome, scoringVersion)} · {verdict}", failed);
                    DrawTesterAssessments(outcome);
                    if (string.IsNullOrEmpty(outcome.expectedState))
                    {
                        DrawObservation($"{ObjectNames.NicifyVariableName(outcome.status)} · {outcome.description} · {outcome.detail}", failed);
                        continue;
                    }
                    DrawObservation($"Automatic observation: {ObjectNames.NicifyVariableName(outcome.status)} · {outcome.detail}", IsFailure(outcome.status));
                    DrawObservation($"Trigger · {outcome.trigger}", false);
                    if (!string.IsNullOrWhiteSpace(outcome.prerequisiteIds))
                        DrawObservation($"Prerequisites · {outcome.prerequisiteIds}", false);
                    DrawObservation($"Expected state · {outcome.expectedState}", false);
                    DrawObservation($"Observed state · {ProcedureObservedText(outcome)}", IsFailure(outcome.status));
                    DrawObservation("Expectation origin · " + (string.IsNullOrEmpty(outcome.expectationOrigin) ? "Unknown (legacy evidence)" : outcome.expectationOrigin), false);
                    var approval = outcome.approvedRequirement;
                    if (approval?.IsApproved == true)
                    {
                        DrawObservation($"Approved design · {approval.criteria} · {approval.approvedBy} · {FormatLocalReportTime(approval.approvedUtc)}", false);
                        if (approval.verifyRepetitionThreshold)
                            DrawObservation($"Approved repetition threshold {approval.repetitionThreshold} · {outcome.requirementVerdict} · {outcome.requirementEvidence}", IsFailure(outcome.requirementVerdict));
                        else DrawObservation("Approved design verification · " + verdict, failed);
                    }
                    else DrawObservation("No design approval recorded", false);
                    if (outcome.occurrences?.Length > 1)
                    {
                        string key = capture.capturedUtc + "|" + outcome.description;
                        bool expanded = EditorGUILayout.Foldout(expandedProcedureOccurrences.Contains(key), $"Occurrence details ({outcome.occurrences.Length})", true);
                        if (expanded) expandedProcedureOccurrences.Add(key); else expandedProcedureOccurrences.Remove(key);
                        if (expanded) foreach (var occurrence in outcome.occurrences)
                            DrawObservation($"Occurrence {occurrence.number} · {(occurrence.resetWindow ? "reset/cancelled (not evaluated)" : occurrence.status)} · {occurrence.observedState} · {occurrence.detail}", IsFailure(occurrence.status));
                    }
                }
            }
            if (capture.plannedInteractions?.Length > 0)
            {
                showReplayPlan = EditorGUILayout.Foldout(showReplayPlan, "Expected replay interactions", true);
                if (showReplayPlan)
                    for (int i = 0; i < capture.plannedInteractions.Length; i++)
                    {
                        bool failed = i == capture.completedReplaySteps && capture.replayStatus == "fail";
                        string status = i < capture.completedReplaySteps ? "Completed" : failed ? "Failed" : "Untested";
                        DrawObservation($"{i + 1}. {status} · {capture.plannedInteractions[i]}", failed);
                    }
            }
            showEventTimeline = DrawReportFoldout(showEventTimeline, capture.attempts?.Count > 0 ? "Combined event timeline · labelled by attempt" : "Event timeline");
            if (showEventTimeline)
            for (int i = 0; i < capture.events.Count;)
            {
                var first = capture.events[i++];
                var last = first;
                int count = Math.Max(1, first.count);
                while (i < capture.events.Count && capture.events[i].connection == first.connection &&
                    capture.events[i].attempt == first.attempt &&
                    capture.events[i].detail == first.detail &&
                    capture.events[i].frame - last.frame <= 1 &&
                    capture.events[i].seconds - last.seconds <= 0.25)
                {
                    last = capture.events[i++];
                    count += Math.Max(1, last.count);
                }

                var connection = capture.connections[first.connection];
                string span = count == 1 ? $"{first.seconds:F2} s · frame {first.frame}" :
                    $"{first.seconds:F2}–{Math.Max(last.seconds, last.lastSeconds):F2} s · frames {first.frame}–{Math.Max(last.frame, last.lastFrame)} · {count} observations";
                bool hasOutcome = capture.outcomes?.Any(outcome => outcome.trigger == connection.source) == true;
                string context = hasOutcome ? "Outcome check configured" : "Event observation";
                DrawObservation($"{(first.attempt > 0 ? "Attempt " + first.attempt + " · " : "")}{span} · {connection.kind ?? context} · {connection.source} → {string.Join(", ", connection.receivers)} · {first.detail}", false);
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
                    string status = observed.Contains(i) ? "Observed" : connection.observedByProbe ? "Not observed" : "Diagnostic / unsupported for execution";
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
            SynchronizeProcedureProfile();
            if (!ResolvePendingProcedureEdits(ResolveProcedureEdits)) return;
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
            LoadProcedureProfile();
            projectTab = ProjectTab.Setup;
            message = null;
            projectLayoutScroll = Vector2.zero;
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
                SynchronizeProcedureProfile();
                if (!ResolvePendingProcedureEdits(ResolveProcedureEdits)) return;
                try
                {
                    EditorUtility.DisplayProgressBar("Simulation Fidelity", $"Discovering checks in {projectProfile.scene.name}…", 0.5f);
                    ProjectProfileDiscovery.Generate(projectProfile);
                }
                finally { EditorUtility.ClearProgressBar(); }
                LoadProcedureProfile();
                discoveredProcedureScenePath = null;
                Selection.activeObject = projectProfile;
                message = "Discovery saved. Review the generated interaction, graphic, and milestone checks in the Inspector.";
            });
        }

        private void RunProjectProfile(string target, bool generateBaseline = false)
        {
            selectedReportHistoryId = "";
            var p = projectProfile;
            var references = generateBaseline ? Array.Empty<VisualReferenceCheck>()
                : p.visualReferences ?? Array.Empty<VisualReferenceCheck>();
            if (!p.includeLegacyGeometryInventory)
                references = references.Where(reference => reference == null ||
                    (reference.metric != VisualMetric.DrawnTriangles && reference.metric != VisualMetric.DrawnVertices)).ToArray();
            float[] weights = { p.weights.x, p.weights.y, p.weights.z, p.weights.w };
            if (!XfamWeightPresets.IsValid(p.weights))
            {
                message = XfamWeightPresets.TotalWarning;
                return;
            }
            var approval = p.ApprovedInteractions;
            if (p.scene == null || !ValidChecklist(p.checklist, approval.replays) ||
                (p.useWarmup && (!Finite(p.warmupSeconds) || p.warmupSeconds < 0)) ||
                p.frameSamples < 30 || p.frameSamples > 3600 || !Finite(p.targetHz) || p.targetHz < 1 ||
                !Finite(p.geometryPerformanceWeight) || p.geometryPerformanceWeight < 0 || p.geometryPerformanceWeight > 100 ||
                !p.Pacing.Valid || !Finite(p.maximumMissPercent) || !Finite(p.zeroScoreMissPercent) ||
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
                sceneDependencyHash = AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(projectProfile.scene)).ToString(),
                scene = p.scene.name,
                scenePath = AssetDatabase.GetAssetPath(p.scene),
                editorTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
                profileId = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(p)),
                generateBaseline = generateBaseline,
                requestedReferenceQuality = generateBaseline && referenceQualityChoice > 0 &&
                    referenceQualityChoice <= QualitySettings.names.Length ? QualitySettings.names[referenceQualityChoice - 1] : null,
                rasterFloor = p.sharedVisualRasterFloor,
                includeLegacyGeometryInventory = p.includeLegacyGeometryInventory,
                approvedOutput = p.renderedVisualReference,
                requireMatchedFrame = p.requireMatchedVisualFrame,
                visualCaptureDelaySeconds = p.visualCaptureDelaySeconds,
                visualUiTimeoutSeconds = p.visualUiTimeoutSeconds,
                geometryWeight = p.geometryPerformanceWeight / 100,
                warmup = p.useWarmup ? p.warmupSeconds : 0,
                frameSamples = p.frameSamples,
                frameBudget = budget,
                timingToleranceMs = p.timingToleranceMs, pacing = p.Pacing,
                passingMissRate = p.maximumMissPercent / 100,
                zeroScoreMissRate = p.zeroScoreMissPercent / 100,
                weights = weights.Select(w => w / 100).ToArray(),
                checklist = p.checklist,
                procedureDefinition = JsonUtility.ToJson(new GameplayOutcomeConfiguration { checks = p.gameplayProcedureOutcomes }),
                testerInteractionRoutes = approval.Routes,
                testerInteractions = approval.replays,
                interactionApprovalJson = JsonUtility.ToJson(approval),
                visualReferences = references,
                result = new ScoredFidelityReport
                {
                    acceptance = p.acceptance,
                    scoringPolicy = MeasurementManifest.CurrentScoringModel,
                    target = p.geometryBenchmark != null && p.geometryBenchmark.platform != GeometryPlatform.ActiveBuildTarget &&
                        p.geometryBenchmark.platform != GeometryPlatform.Custom
                        ? p.geometryBenchmark.platform.ToString() : target, unity = Application.unityVersion,
                    graphics = SystemInfo.graphicsDeviceType.ToString(), capturedUtc = DateTime.UtcNow.ToString("O"),
                    visual = new ScoredCheck("Configured Canvas graphics intersect the viewport and reference ranges pass."),
                    interaction = new ScoredCheck("Configured inputs produce the required movement within their response limits."),
                    procedural = new ScoredCheck("Configured gameplay steps complete in prerequisite order and produce verified outcomes."),
                    performance = new ScoredCheck($"At most {p.maximumMissPercent:G}% late intervals and RMS overrun ≤ {p.passingRms:G} frame budgets.")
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
            // The probe clears ActiveKey when it finishes. The launch request survives Play Mode.
            string request = SessionState.GetString(ProjectTimingProbe.ProjectRunKey, "");
            SessionState.EraseString(ProjectTimingProbe.ProjectRunKey);
            SessionState.EraseString(ProjectTimingProbe.ProgressKey);
            if (!string.IsNullOrEmpty(request) && JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(request).captureGameplayProcedure)
            {
                testMode = TestMode.Gameplay;
                showGameplayProcedure = false;
                SessionState.EraseBool(GameplayProcedureTrace.ActiveKey);
                SessionState.EraseBool(GameplayProcedureTrace.FinishKey);
                OpenLiveReport();
                return;
            }
            projectLayoutScroll = Vector2.zero;
            string data = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            if (string.IsNullOrEmpty(data))
                return;
            var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            if (!run.generateBaseline)
            {
                testMode = TestMode.Editor;
                OpenLiveReport();
                return;
            }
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
        private static bool ValidChecklist(ProjectReplayChecklist checklist, MovementReplay[] approvedReplays) =>
            checklist != null &&
            checklist.Graphics.All(path => !string.IsNullOrWhiteSpace(path)) &&
            (checklist.milestones ?? Array.Empty<string>()).All(path => !string.IsNullOrWhiteSpace(path)) &&
            Positive(checklist.milestoneTimeoutSeconds) &&
            approvedReplays.All(replay => replay != null && !string.IsNullOrWhiteSpace(replay.targetPath) &&
                replay.HasSupportedInputSyntax && Positive(replay.holdSeconds) && Positive(replay.minimumDistance) &&
                replay.ValidResponseTiming && Finite(replay.controlValue.x) && Finite(replay.controlValue.y));

        private static bool Positive(float value) => Finite(value) && value > 0;
    }
}
