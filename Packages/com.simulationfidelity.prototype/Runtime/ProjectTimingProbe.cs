#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed class ProjectTimingProbe : MonoBehaviour
    {
        public const string ProjectRunKey = "SimulationFidelity.ProjectRun";
        public const string ProjectResultKey = "SimulationFidelity.ProjectResult";
        public const string ProgressKey = "SimulationFidelity.ProjectProgress";
        public const string NativeReplayGuidance = "Legacy keyboard and mouse replay requires the Windows Editor. " +
            "On macOS and Linux, use Unity Input System virtual-device replay with a supported binding such as <Gamepad>/buttonSouth. " +
            "Required legacy checks without other qualifying evidence stay pending.";

        public static bool SupportsNativeReplay(RuntimePlatform platform) => platform == RuntimePlatform.WindowsEditor;

        internal static string ReplayPlatformLimitation(ReplayBackend backend, RuntimePlatform platform) =>
            (backend == ReplayBackend.WindowsKeyboard || backend == ReplayBackend.WindowsMouse) && !SupportsNativeReplay(platform)
                ? NativeReplayGuidance : null;

        [Serializable]
        public sealed class ProjectRun : ISerializationCallbackReceiver
        {
            public string scene, scenePath, profileId, editorTarget, procedureDefinition, sceneDependencyHash;
            public float warmup, frameBudget, passingMissRate, zeroScoreMissRate;
            public float timingToleranceMs;
            public PacingPolicy pacing;
            public double[] frameIntervalsMs;
            public int frameSamples;
            public float geometryWeight;
            public ScoredCheck geometryPerformance;
            public long renderedTriangleBudget, renderedVertexBudget;
            public InteractionTargetKind interactionTarget;
            public bool touchCandidate;
            public float[] weights;
            public ScoredFidelityReport result;
            public ProjectReplayChecklist checklist;
            public VisualReferenceCheck[] visualReferences;
            public VisualEvidence visualEvidence;
            public string[] inputEvidence;
            public ReportObservation[] inputObservations;
            public bool generateBaseline, captureGameplayProcedure;
            public GameplayProcedureTrace.OutcomeCheck[] gameplayOutcomes;
            public MovementReplay[] testerInteractions;
            public InteractionEffect[] interactionEffects;
            public string[] testerInteractionRoutes, missingTesterInteractionRoutes;
            public string interactionApprovalJson;
            public ProcedureStep[] procedureSteps;
            public bool includeLegacyGeometryInventory;
            [SerializeField] private bool scoreVisualGeometry;
            public void OnAfterDeserialize(){includeLegacyGeometryInventory|=scoreVisualGeometry;scoreVisualGeometry=false;}
            public void OnBeforeSerialize(){scoreVisualGeometry=false;}
            public bool requiresPlayerCapture;
            public bool requireMatchedFrame;
            public float visualCaptureDelaySeconds, visualUiTimeoutSeconds;
            public string requestedReferenceQuality;
            public float rasterFloor;
            public VisualOutputCapture approvedOutput, renderedOutput;
        }

        public enum ProcedureAction { Wait, HoldKey, MouseLook, HoldMouseButton, WaitForEvent, Navigate, Aim, Interact }

        [Serializable]
        public sealed class ProcedureStep
        {
            public ProcedureAction action;
            public string input, untilEvent;
            public float seconds = 1;
            public int x, y;
            public string actorPath, destinationPath, cameraPath, observedObjectPath, attachmentPath;
            public string actorBinding, destinationBinding, cameraBinding, observedObjectBinding, attachmentBinding;
            public string eventBinding, eventMember;
            internal bool HasDestination => !string.IsNullOrWhiteSpace(destinationPath) || !string.IsNullOrEmpty(destinationBinding);
            public bool expectDetached;
            public float aimTolerance = 2;
            public bool invertAimX, invertAimY;
            public Vector3 destination;
            public string forward = "w", backward = "s", left = "a", right = "d";
            public float arrivalRadius = 0.5f;
            public bool planOnNavMesh;

            public bool Valid => seconds >= 0.05f && seconds <= 120 && (action switch
            {
                ProcedureAction.Wait => true,
                ProcedureAction.Aim => HasDestination && aimTolerance >= 0.25f && aimTolerance <= 10,
                ProcedureAction.Interact => ProjectReplayKeyboard.TryVirtualKey(input, out _) &&
                    (!HasDestination || (aimTolerance >= 0.25f && aimTolerance <= 10)),
                ProcedureAction.Navigate => (!string.IsNullOrWhiteSpace(actorPath) || !string.IsNullOrEmpty(actorBinding)) &&
                    arrivalRadius >= 0.1f && arrivalRadius <= 10 &&
                    ProjectReplayKeyboard.TryVirtualKey(forward, out _) && ProjectReplayKeyboard.TryVirtualKey(backward, out _) &&
                    ProjectReplayKeyboard.TryVirtualKey(left, out _) && ProjectReplayKeyboard.TryVirtualKey(right, out _) &&
                    !float.IsInfinity(destination.sqrMagnitude) && !float.IsNaN(destination.sqrMagnitude),
                ProcedureAction.HoldKey => ProjectReplayKeyboard.TryVirtualKey(input, out _),
                ProcedureAction.MouseLook => (x != 0 || y != 0) && x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000,
                ProcedureAction.HoldMouseButton => input != null && input.StartsWith("mouse ", StringComparison.Ordinal)
                    && int.TryParse(input.Substring(6), out _) && ProjectReplayMouse.IsSupported(input),
                ProcedureAction.WaitForEvent => !string.IsNullOrWhiteSpace(input) || !string.IsNullOrEmpty(eventBinding),
                _ => false
            });
        }

        private string progress;
        private int? restoreQuality;
        private GUIStyle progressStyle;
        private GameplayProcedureTrace activeGameplayTrace;
        private ProjectRun activeGameplayRun;
        private readonly ProjectReplayKeyboard keyboard = new ProjectReplayKeyboard();
        private readonly ProjectReplayMouse mouse = new ProjectReplayMouse();
        private readonly ProjectReplayDevice device = new ProjectReplayDevice();

        private IEnumerator Start()
        {
            var run = JsonUtility.FromJson<ProjectRun>(UnityEditor.SessionState.GetString(ProjectRunKey, ""));
            if (run.captureGameplayProcedure)
            {
                yield return CaptureGameplayProcedure(run);
                yield break;
            }
            int referenceLevel = Array.IndexOf(QualitySettings.names, run.requestedReferenceQuality);
            if (run.generateBaseline && referenceLevel >= 0)
            {
                restoreQuality = QualitySettings.GetQualityLevel();
                QualitySettings.SetQualityLevel(referenceLevel, true);
            }
            yield return run.checklist.MeasureProcedure(new ScoredCheck("Startup activation diagnostic"), SetProgress);
            SetProgress("Waiting for the startup presentation");
            bool presentationReady = false;
            yield return VisualOutputCapture.WaitForStartupPresentation(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),
                run.checklist.milestoneTimeoutSeconds, ready => presentationReady = ready);
            if (!presentationReady)
            {
                run.result.visual.observed = "Startup presentation did not finish before the checkpoint deadline.";
                Complete(run);
                yield break;
            }
            SetProgress("Visual · waiting for the capture checkpoint and required UI");
            progress = null; // Keep the runner's progress overlay out of the measured image.
            yield return VisualOutputCapture.Measure(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),
                run.result.UsesCurrentPolicy && !run.generateBaseline
                    ? VisualOutputScore.ApprovedGraphicPaths(run.approvedOutput) : run.checklist.Graphics, "After Editor activation checks", output => run.renderedOutput = output,
                run.visualCaptureDelaySeconds, run.visualUiTimeoutSeconds);
            SetProgress("Visual · collecting texture and scene inventory");
            try { run.visualEvidence = VisualEvidence.Collect(); }
            catch (Exception e) { Debug.LogWarning("Simulation Fidelity visual inventory could not be collected: " + e.Message); }
            if (run.generateBaseline && run.visualEvidence != null)
                run.visualReferences = run.visualEvidence.CreateBaselineReferences(run.includeLegacyGeometryInventory);
            MeasureVisual(run);
            if (run.requiresPlayerCapture)
                run.result.performance.observed = "Target frame timing requires a player capture on the selected platform.";
            else if (!run.generateBaseline)
                yield return MeasurePerformance(run);
            if (run.generateBaseline)
            {
                Complete(run);
                yield break;
            }
            if (run.requiresPlayerCapture && run.result.UsesCurrentPolicy)
            {
                run.result.interaction = TesterInteractionCapture.Score(null, run.testerInteractionRoutes, requireCompleteEvidence: true);
                run.result.interaction.observed = "Gameplay response requires a player replay on the selected target.";
            }
            else if (run.requiresPlayerCapture)
            {
                var missingRoutes = MissingTargetInputRoutes(run.checklist.Interactions, run.interactionTarget, run.touchCandidate);
                if (missingRoutes.Length > 0)
                {
                    run.result.interaction.Record(false, 0, "Required target input coverage is missing in the configured gameplay checks.");
                    run.result.interaction.observations = missingRoutes.Select(route =>
                        new ReportObservation($"No compatible target input route · {route}", "fail")).ToArray();
                }
                else
                    run.result.interaction.observed = "Gameplay response requires a player replay on the selected target.";
                run.result.procedural.status = "untested";
                run.result.procedural.observed = "Editor activation observations are diagnostic until the player verifies them on this target.";
            }
            else
                yield return MeasureInteractions(run);
            Complete(run);
        }

        private readonly List<GameplayProcedureTrace.AttemptRecord> gameplayAttempts = new List<GameplayProcedureTrace.AttemptRecord>();
        private double gameplaySessionStarted, gameplayAttemptStarted;
        private UnityEngine.SceneManagement.Scene gameplayAttemptScene;
        private int resumeGameplayAfterFrame;
        private bool gameplayReportSaved;
        private TesterInteractionCapture testerInteractionCapture;
        private InteractionEffectCapture interactionEffectCapture;

        private IEnumerator CaptureGameplayProcedure(ProjectRun run)
        {
            activeGameplayRun = run;
            gameplayAttempts.Clear(); gameplayReportSaved = false;
            gameplaySessionStarted = Time.realtimeSinceStartupAsDouble;
            if (string.IsNullOrEmpty(run.scenePath)) run.scenePath = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            bool testerLed = (run.procedureSteps?.Length ?? 0) == 0;
            if (testerLed) DontDestroyOnLoad(gameObject);
            if(testerLed)
            {
                testerInteractionCapture=gameObject.AddComponent<TesterInteractionCapture>();
                testerInteractionCapture.Configure(run.scenePath,run.testerInteractions);
                interactionEffectCapture=gameObject.AddComponent<InteractionEffectCapture>();interactionEffectCapture.Configure(run.scenePath,run.interactionEffects);
            }
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += GameplaySceneUnloaded;
            BeginGameplayAttempt(UnityEngine.SceneManagement.SceneManager.GetSceneByPath(run.scenePath));
            if (!testerLed)
                yield return ReplayProcedure(activeGameplayTrace, run.procedureSteps);
            else
                while (!FinishRequested)
                {
                    if (UnityEditor.SessionState.GetBool(GameplayProcedureTrace.NewAttemptKey, false))
                    {
                        UnityEditor.SessionState.SetBool(GameplayProcedureTrace.NewAttemptKey, false);
                        EndGameplayAttempt("Tester marked a new attempt / in-place respawn");
                        SaveGameplayReport(null);
                    }
                    if (activeGameplayTrace == null && Time.frameCount > resumeGameplayAfterFrame)
                    {
                        var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(run.scenePath);
                        if (scene.IsValid() && scene.isLoaded) BeginGameplayAttempt(scene);
                    }
                    activeGameplayTrace?.SampleOutcomes();
                    string approachProgress = activeGameplayTrace?.ApproachProgress();
                    if (!string.IsNullOrEmpty(approachProgress))
                        SetProgress($"Tester-led capture · attempt {gameplayAttempts.Count + 1} · {approachProgress}");
                    yield return null;
                }
            FinishGameplayCapture(null);
            UnityEditor.EditorApplication.ExitPlaymode();
        }

        private void BeginGameplayAttempt(UnityEngine.SceneManagement.Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            gameplayAttemptScene = scene;
            gameplayAttemptStarted = Time.realtimeSinceStartupAsDouble - gameplaySessionStarted;
            activeGameplayTrace = new GameplayProcedureTrace(scene, activeGameplayRun.gameplayOutcomes);
            activeGameplayTrace.StartEvaluation(activeGameplayRun.editorTarget);
            activeGameplayTrace.report.sceneDependencyHash = activeGameplayRun.sceneDependencyHash;
            activeGameplayTrace.report.procedureDefinition = activeGameplayRun.procedureDefinition;
            SetProgress($"Tester-led capture · attempt {gameplayAttempts.Count + 1} · {activeGameplayTrace.report.connections.Count} connections. Respawns continue capture; finish in XFAM.");
        }

        private void GameplaySceneUnloaded(UnityEngine.SceneManagement.Scene scene)
        {
            if (activeGameplayRun == null || activeGameplayTrace == null || scene.handle != gameplayAttemptScene.handle) return;
            EndGameplayAttempt("Scene unloaded / respawn boundary");
            resumeGameplayAfterFrame = Time.frameCount + 1;
            SaveGameplayReport(null);
            SetProgress($"Tester-led capture · {gameplayAttempts.Count} attempts retained · waiting for {activeGameplayRun.scenePath}. Finish in XFAM at any time.");
        }

        private void EndGameplayAttempt(string reason)
        {
            var trace = activeGameplayTrace;
            if (trace == null) return;
            activeGameplayTrace = null;
            try
            {
                trace.FinishEvaluation();
                gameplayAttempts.Add(new GameplayProcedureTrace.AttemptRecord { number = gameplayAttempts.Count + 1,
                    reason = reason, startSeconds = gameplayAttemptStarted,
                    endSeconds = Time.realtimeSinceStartupAsDouble - gameplaySessionStarted,
                    evidenceJson = JsonUtility.ToJson(trace.report) });
            }
            finally { trace.Dispose(); }
        }

        private void SaveGameplayReport(string interruption)
        {
            if (gameplayAttempts.Count == 0) return;
            var report = GameplayCaptureHistory.Combine(gameplayAttempts);
            report.interruption = interruption;
            report.scoringPolicy = MeasurementManifest.CurrentScoringModel;
            report.interactionApprovalJson = activeGameplayRun.interactionApprovalJson;
            if(testerInteractionCapture!=null)
            {
                report.testerInteractionObservations=testerInteractionCapture.Snapshot().Concat(interactionEffectCapture?.Snapshot()??Array.Empty<PlayerInputObservation>()).ToArray();
                report.testerInteractionRoutes=activeGameplayRun.testerInteractionRoutes;
                report.missingTesterInteractionRoutes=activeGameplayRun.missingTesterInteractionRoutes;
            }
            string key = GameplayProcedureTrace.ReportKey + activeGameplayRun.profileId;
            FidelityReportPersistence.EnsureLoaded(activeGameplayRun.profileId);
            if (!gameplayReportSaved)
            {
                string previous = UnityEditor.SessionState.GetString(key, "");
                if (!string.IsNullOrEmpty(previous))
                    UnityEditor.SessionState.SetString(GameplayProcedureTrace.PreviousReportKey + activeGameplayRun.profileId, previous);
                gameplayReportSaved = true;
            }
            UnityEditor.SessionState.SetString(key, JsonUtility.ToJson(report));
            FidelityReportPersistence.SaveSession(activeGameplayRun.profileId);
        }

        private void FinishGameplayCapture(string interruption)
        {
            if (activeGameplayRun == null) return;
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded -= GameplaySceneUnloaded;
            try
            {
                EndGameplayAttempt(interruption ?? "Tester finished capture");
                SaveGameplayReport(interruption);
            }
            finally
            {
                activeGameplayRun = null;
                UnityEditor.SessionState.SetBool(GameplayProcedureTrace.ActiveKey, false);
                UnityEditor.SessionState.SetBool(GameplayProcedureTrace.FinishKey, true);
            }
        }

        private static bool FinishRequested =>
            UnityEditor.SessionState.GetBool(GameplayProcedureTrace.FinishKey, false);

        private IEnumerator ReplayProcedure(GameplayProcedureTrace trace, ProcedureStep[] steps)
        {
            yield return null;
            trace.report.plannedInteractions = steps.Select(DescribeReplayStep).ToArray();
            int eventCursor = 0;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            for (int i = 0; i < steps.Length; i++)
            {
                trace.report.completedReplaySteps = i;
                var step = steps[i];
                string label = $"Step {i + 1}/{steps.Length} · {step.action} {step.input}";
                SetProgress(label);
                if (step.action == ProcedureAction.Navigate)
                {
                    string navigationError = null;
                    yield return NavigateProcedure(trace, step, detail => navigationError = detail);
                    if (navigationError != null || FinishRequested)
                    {
                        trace.report.replayStatus = FinishRequested ? "untested" : "fail";
                        trace.report.replayDetail = $"{label} · {navigationError ?? "Capture stopped."}";
                        yield break;
                    }
                    yield return null;
                    continue;
                }

                if (step.action == ProcedureAction.Aim ||
                    (step.action == ProcedureAction.Interact && step.HasDestination))
                {
                    string aimError = null;
                    yield return AimProcedure(trace, step, detail => aimError = detail);
                    if (aimError != null || FinishRequested)
                    {
                        trace.report.replayStatus = FinishRequested ? "untested" : "fail";
                        trace.report.replayDetail = $"{label} · {aimError ?? "Capture stopped."}";
                        yield break;
                    }
                    if (step.action == ProcedureAction.Aim)
                        continue;
                }

                bool usesInput = step.action != ProcedureAction.Wait && step.action != ProcedureAction.WaitForEvent;
                string expectedEvent = step.action == ProcedureAction.WaitForEvent ? step.input : usesInput ? step.untilEvent : null;
                bool expectsEvent = !string.IsNullOrWhiteSpace(expectedEvent) ||
                    (step.action != ProcedureAction.Wait && !string.IsNullOrEmpty(step.eventBinding));
                if (usesInput && expectsEvent)
                    eventCursor = trace.report.events.Count;
                bool MatchesEvent(int index) => trace.MatchesObservedEvent(index, expectedEvent, step.eventBinding, step.eventMember);
                string error = expectsEvent && string.IsNullOrEmpty(step.eventBinding) &&
                    !Enumerable.Range(0, trace.report.connections.Count).Any(MatchesEvent)
                    ? "Event is unavailable to the trace." : null;
                bool watchesAttachment = step.action == ProcedureAction.Interact &&
                    (!string.IsNullOrWhiteSpace(step.observedObjectPath) || !string.IsNullOrWhiteSpace(step.attachmentPath) ||
                    !string.IsNullOrEmpty(step.observedObjectBinding) || !string.IsNullOrEmpty(step.attachmentBinding));
                GameObject observedObject = watchesAttachment
                    ? ProcedureSceneBindings.Resolve(scene, step.observedObjectBinding, step.observedObjectPath) : null;
                GameObject attachment = watchesAttachment
                    ? ProcedureSceneBindings.Resolve(scene, step.attachmentBinding, step.attachmentPath) : null;
                if (watchesAttachment && (observedObject == null || attachment == null || observedObject == attachment))
                    error = "The watched object or attachment could not be resolved uniquely.";
                else if (watchesAttachment && AttachmentReached())
                    error = "The expected attachment state was already present before interaction.";

                bool AttachmentReached() => observedObject != null && attachment != null &&
                    observedObject.transform.IsChildOf(attachment.transform) != step.expectDetached;
                try
                {
                    if (usesInput && error == null && !FinishRequested)
                    {
                        bool sent = keyboard.IsGameFocused() && (step.action switch
                        {
                            ProcedureAction.HoldKey or ProcedureAction.Interact => keyboard.Press(step.input),
                            ProcedureAction.MouseLook => mouse.Move(step.x, step.y),
                            ProcedureAction.HoldMouseButton => mouse.Press(step.input),
                            _ => false
                        });
                        if (!sent)
                            error = "Input could not be sent to the focused Game view.";
                    }

                    double deadline = Time.realtimeSinceStartupAsDouble + step.seconds;
                    int startFrame = Time.frameCount;
                    bool observed = false;
                    while (error == null && !FinishRequested)
                    {
                        trace.SampleOutcomes();
                        if (expectsEvent)
                        {
                            while (eventCursor < trace.report.events.Count && !observed)
                                observed = MatchesEvent(trace.report.events[eventCursor++].connection);
                        }
                        if ((expectsEvent || watchesAttachment) && (!expectsEvent || observed) &&
                            (!watchesAttachment || AttachmentReached()))
                            break;
                        if (step.action == ProcedureAction.Interact && Time.frameCount > startFrame)
                            keyboard.Release();
                        if (usesInput && !keyboard.IsGameFocused())
                            error = "Game view lost focus.";
                        if ((step.action == ProcedureAction.Interact && !expectsEvent && !watchesAttachment && Time.frameCount > startFrame) ||
                            Time.realtimeSinceStartupAsDouble >= deadline)
                            break;
                        yield return null;
                    }
                    if (expectsEvent && !observed && error == null)
                        error = $"Event timed out: {expectedEvent}";
                    if (watchesAttachment && error == null && !AttachmentReached())
                        error = "The expected object attachment transition did not occur.";
                }
                finally
                {
                    keyboard.Release();
                    mouse.Release();
                }

                if (error != null || FinishRequested)
                {
                    trace.report.replayStatus = FinishRequested ? "untested" : "fail";
                    trace.report.replayDetail = $"{label} · {(FinishRequested ? "Capture stopped." : error)}";
                    yield break;
                }

                // Let Unity process the release before another input is pressed.
                yield return null;
            }

            trace.SampleOutcomes();
            trace.report.completedReplaySteps = steps.Length;
            trace.report.replayStatus = "pass";
            trace.report.replayDetail = $"Completed {steps.Length} replay steps.";
        }

        private static string DescribeReplayStep(ProcedureStep step)
        {
            string action = step.action switch
            {
                ProcedureAction.Navigate => $"Navigate {step.actorPath} to {(string.IsNullOrWhiteSpace(step.destinationPath) ? step.destination.ToString() : step.destinationPath)}",
                ProcedureAction.Aim => $"Aim at {step.destinationPath}",
                ProcedureAction.Interact => string.IsNullOrWhiteSpace(step.destinationPath)
                    ? $"Press {step.input}" : $"Aim at {step.destinationPath} and press {step.input}",
                ProcedureAction.MouseLook => $"Move mouse ({step.x}, {step.y})",
                ProcedureAction.WaitForEvent => $"Wait for {step.input}",
                ProcedureAction.Wait => "Wait",
                _ => $"Hold {step.input}"
            };
            if (!string.IsNullOrWhiteSpace(step.untilEvent))
                action += $" · expected event {step.untilEvent}";
            if (step.action == ProcedureAction.Interact && !string.IsNullOrWhiteSpace(step.observedObjectPath))
                action += $" · expected {(step.expectDetached ? "detach" : "attach")} {step.observedObjectPath} · {step.attachmentPath}";
            return action;
        }

        private IEnumerator AimProcedure(GameplayProcedureTrace trace, ProcedureStep step, Action<string> fail)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var target = ProcedureSceneBindings.Resolve(scene, step.destinationBinding, step.destinationPath);
            var camera = string.IsNullOrWhiteSpace(step.cameraPath) && string.IsNullOrEmpty(step.cameraBinding) ? Camera.main :
                ProcedureSceneBindings.Resolve(scene, step.cameraBinding, step.cameraPath)?.GetComponent<Camera>();
            if (target == null || camera == null || camera.gameObject.scene != scene)
            {
                fail("Aim requires a unique target and a camera in the active scene.");
                yield break;
            }

            var collider = target.GetComponentInChildren<Collider>();
            double deadline = Time.realtimeSinceStartupAsDouble + step.seconds;
            while (!FinishRequested)
            {
                trace.SampleOutcomes();
                if (!keyboard.IsGameFocused() || target == null || !target.activeInHierarchy || camera == null || !camera.isActiveAndEnabled)
                {
                    fail("The Game view, camera or aim target became unavailable.");
                    yield break;
                }

                Vector3 point = collider != null && collider.enabled ? collider.bounds.center : target.transform.position;
                Vector3 direction = camera.transform.InverseTransformPoint(point);
                if (direction.sqrMagnitude > 0 && Vector3.Angle(Vector3.forward, direction) <= step.aimTolerance)
                    yield break;
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                {
                    fail($"Camera did not align with {step.destinationPath}.");
                    yield break;
                }

                float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
                float pitch = Mathf.Atan2(-direction.y, new Vector2(direction.x, direction.z).magnitude) * Mathf.Rad2Deg;
                int x = AimDelta(yaw, step.invertAimX);
                int y = AimDelta(pitch, step.invertAimY);
                if (!mouse.Move(x, y))
                {
                    fail("Mouse motion could not be sent to the focused Game view.");
                    yield break;
                }
                // Give the game time to observe the delta and update its camera.
                yield return null;
                yield return null;
            }
        }

        private static int AimDelta(float error, bool inverted)
        {
            if (Mathf.Abs(error) < 0.25f)
                return 0;
            int magnitude = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(error) * 0.5f), 1, 24);
            return error < 0 ^ inverted ? -magnitude : magnitude;
        }

        private IEnumerator NavigateProcedure(GameplayProcedureTrace trace, ProcedureStep step, Action<string> fail)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var actor = ProcedureSceneBindings.Resolve(scene, step.actorBinding, step.actorPath);
            bool usesTarget = step.HasDestination;
            var target = usesTarget ? ProcedureSceneBindings.Resolve(scene, step.destinationBinding, step.destinationPath) : null;
            if (actor == null || (usesTarget && target == null))
            {
                fail("Actor or destination path is missing or ambiguous.");
                yield break;
            }

            Vector3 destination = usesTarget ? target.transform.position : step.destination;
            Vector3[] waypoints = { destination };
            if (step.planOnNavMesh)
            {
                var route = new UnityEngine.AI.NavMeshPath();
                const int areas = UnityEngine.AI.NavMesh.AllAreas;
                if (!UnityEngine.AI.NavMesh.SamplePosition(actor.transform.position, out var start, 1.5f, areas) ||
                    !UnityEngine.AI.NavMesh.SamplePosition(destination, out var end, 1.5f, areas) ||
                    !UnityEngine.AI.NavMesh.CalculatePath(start.position, end.position, areas, route) ||
                    route.status != UnityEngine.AI.NavMeshPathStatus.PathComplete)
                {
                    fail("No complete route on the loaded NavMesh.");
                    yield break;
                }
                waypoints = route.corners;
                if (waypoints.Length == 0)
                {
                    fail("The NavMesh returned no route corners.");
                    yield break;
                }
            }

            double deadline = Time.realtimeSinceStartupAsDouble + step.seconds;
            string held = null;
            try
            {
                foreach (Vector3 point in waypoints)
                {
                    while (!FinishRequested)
                    {
                        trace.SampleOutcomes();
                        if (actor == null || !actor.activeInHierarchy)
                        {
                            fail("The navigation actor became unavailable.");
                            yield break;
                        }

                        Vector3 offset = Vector3.ProjectOnPlane(point - actor.transform.position, Vector3.up);
                        if (offset.sqrMagnitude <= step.arrivalRadius * step.arrivalRadius)
                            break;
                        if (Time.realtimeSinceStartupAsDouble >= deadline || !keyboard.IsGameFocused())
                        {
                            fail($"Could not reach waypoint {point}. Last actor position: {actor.transform.position}.");
                            yield break;
                        }

                        Vector3 forward = Vector3.ProjectOnPlane(actor.transform.forward, Vector3.up).normalized;
                        if (forward.sqrMagnitude == 0)
                        {
                            fail("The actor has no horizontal forward direction.");
                            yield break;
                        }
                        float along = Vector3.Dot(offset, forward);
                        float across = Vector3.Dot(offset, Vector3.Cross(Vector3.up, forward));
                        string next = Mathf.Abs(along) >= Mathf.Abs(across)
                            ? (along >= 0 ? step.forward : step.backward)
                            : (across >= 0 ? step.right : step.left);
                        if (next != held)
                        {
                            keyboard.Release();
                            if (!keyboard.Press(next))
                            {
                                fail($"Could not send movement key {next}.");
                                yield break;
                            }
                            held = next;
                        }
                        yield return null;
                    }
                }
            }
            finally { keyboard.Release(); }
        }

        private IEnumerator MeasurePerformance(ProjectRun run)
        {
            if (run.warmup > 0)
            {
                SetProgress($"Performance · warming up for {run.warmup:g} s");
                yield return new WaitForSecondsRealtime(run.warmup);
            }
            SetProgress($"Performance · sampling frame timing (0/{run.frameSamples})");
            var renderedTriangles = new List<long>(run.frameSamples);
            var renderedVertices = new List<long>(run.frameSamples);
            yield return FrameTimingProbe.Measure(run.result.performance, run.frameBudget, run.passingMissRate,
                run.zeroScoreMissRate, sampleCount: run.frameSamples, sampled: count =>
                {
                    renderedTriangles.Add(UnityEditor.UnityStats.triangles);
                    renderedVertices.Add(UnityEditor.UnityStats.vertices);
                    if (count % 30 == 0 || count == run.frameSamples)
                        SetProgress($"Performance · sampling frame timing ({count}/{run.frameSamples})");
                }, toleranceMs: run.timingToleranceMs, policy: run.pacing,
                retain: values => run.frameIntervalsMs = values);
            var rendered = RenderedGeometry.Score(RenderedGeometry.Summarize(renderedTriangles, renderedVertices),
                run.renderedTriangleBudget, run.renderedVertexBudget, run.result.UsesCurrentPolicy);
            if (run.geometryWeight > 0)
                run.result.performance = CombinePerformance(run.result.performance,
                    rendered.HasScore || run.result.UsesCurrentPolicy ? rendered : run.geometryPerformance, run.geometryWeight,
                    rendered.HasScore || run.result.UsesCurrentPolicy);
            else if (rendered.observations != null)
            {
                var timingRows = new List<ReportObservation>(run.result.performance.observations ?? Array.Empty<ReportObservation>());
                foreach (var row in rendered.observations)
                    timingRows.Add(new ReportObservation(row.text, null));
                run.result.performance.observations = timingRows.ToArray();
            }
            if (run.result.UsesCurrentPolicy)
                run.result.performance.evidenceConfidence = $"Editor Play Mode · {run.frameSamples} frame intervals · local workload window";
        }

        private IEnumerator MeasureInteractions(ProjectRun run)
        {
            var replays = run.result.UsesCurrentPolicy ?
                (run.testerInteractions ?? Array.Empty<MovementReplay>()).Concat(run.checklist.Interactions.Where(
                    replay => replay?.expectation == ReplayExpectation.InputDelivery)).ToArray() : run.checklist.Interactions;
            var observations = new List<ReportObservation>();
            var inputEvidence = new List<ReportObservation>();
            var behaviourResults = new List<(MovementReplay replay, ScoredCheck evidence)>();
            for (int i = 0; i < replays.Length; i++)
            {
                var replay = replays[i];
                string action = string.IsNullOrWhiteSpace(replay.name) ? replay.measure.ToString() : replay.name;
                SetProgress($"Interaction {i + 1}/{replays.Length} · {action} on {replay.targetPath} using {replay.input}");
                yield return null;
                var evidence = new ScoredCheck(replay.input);
                yield return MeasureInteraction(replay, evidence);
                string line = $"{action} · {replay.targetPath} · {replay.input} · {evidence.status}: {evidence.observed}";
                if (replay.expectation == ReplayExpectation.InputDelivery)
                {
                    inputEvidence.Add(new ReportObservation(line, evidence.status));
                    continue;
                }
                behaviourResults.Add((replay, evidence));
                observations.Add(new ReportObservation(line, evidence.status));
                yield return null;
            }
            if (run.result.UsesCurrentPolicy)
                run.result.interaction = TesterInteractionCapture.Score(
                    ReplayResponseRows(behaviourResults.Where(item => MatchesTarget(item.replay, run.interactionTarget))),
                    run.testerInteractionRoutes, requireCompleteEvidence: true);
            else
            {
                run.result.interaction = TesterInteractionCapture.Score(ReplayResponseRows(behaviourResults),
                    behaviourResults.Select(item => item.replay.GameplayRoute).ToArray());
                if (run.interactionTarget != InteractionTargetKind.Default)
                    ApplyTargetInteraction(run.result.interaction, run.interactionTarget, run.touchCandidate, behaviourResults, observations);
            }
            run.result.interaction.observations = (run.result.interaction.observations??Array.Empty<ReportObservation>()).Concat(observations).ToArray();
            run.inputObservations = inputEvidence.ToArray();
        }

        private void Complete(ProjectRun run)
        {
            RestoreQuality();
            SetProgress("Complete · opening the XFAM report");
            UnityEditor.SessionState.SetString(ProjectResultKey, JsonUtility.ToJson(run));
            FidelityReportPersistence.SaveSession(run.profileId);
            UnityEditor.EditorApplication.ExitPlaymode();
        }

        private void OnDestroy()
        {
            keyboard.Release();
            mouse.Release();
            RestoreQuality();
        }

        private void RestoreQuality()
        {
            if (!restoreQuality.HasValue)
                return;
            QualitySettings.SetQualityLevel(restoreQuality.Value, true);
            restoreQuality = null;
        }

        private static void ApplyTargetInteraction(ScoredCheck check, InteractionTargetKind target, bool touchCandidate,
            List<(MovementReplay replay, ScoredCheck evidence)> checks, List<ReportObservation> observations)
        {
            var coverage = new List<ReportObservation>();
            bool requiresTouch = target == InteractionTargetKind.Touch || target == InteractionTargetKind.TouchOrController;
            string required = target == InteractionTargetKind.Touch ? "touch" :
                target == InteractionTargetKind.TouchOrController ? "touch or controller" :
                target == InteractionTargetKind.XRController ? "XR controller" : "controller";
            bool blocked = false;
            foreach (var group in checks.GroupBy(item => item.replay.GameplayRoute, StringComparer.Ordinal))
            {
                var matching = group.Where(item => MatchesTarget(item.replay, target)).ToArray();
                string name = group.Key;
                if (matching.Length == 0)
                {
                    bool knownIncompatible = group.All(item => item.replay.IsDesktopOnly ||
                        item.replay.IsController || item.replay.IsXRController || item.replay.IsTouch);
                    bool missing = knownIncompatible && !(requiresTouch && touchCandidate);
                    blocked |= missing;
                    coverage.Add(new ReportObservation(missing
                        ? $"{name} lacks a configured {required} route. Existing replay bindings are incompatible with this target requirement."
                        : $"{name} needs a {required} gameplay-response check. Discovery alone cannot verify the route.", missing ? "fail" : "untested"));
                    continue;
                }

            }
            if (blocked)
                check.Record(false, 0, $"Required {required} input coverage is missing.");
            else
            {
                var scored=TesterInteractionCapture.Score(ReplayResponseRows(checks.Where(item=>MatchesTarget(item.replay,target))),checks.Select(item=>item.replay.GameplayRoute).ToArray());
                if(scored.HasScore)check.Record(scored.status=="pass",scored.score,scored.observed);
                else {check.status="untested";check.score=0;check.observed=scored.observed;}
                check.observations=scored.observations;
            }
            check.expected = $"The selected target has a working {required} input route for each configured gameplay response.";
            observations.InsertRange(0, coverage);
        }
        private static PlayerInputObservation[] ReplayResponseRows(IEnumerable<(MovementReplay replay,ScoredCheck evidence)> checks)=>checks.Select(item=>new PlayerInputObservation {
            route=item.replay.GameplayRoute,actionRoute=item.replay.ActionRoute,label=item.replay.name,status=item.evidence.status,score=item.evidence.score,detail=item.evidence.observed}).ToArray();

        public static string[] MissingTargetInputRoutes(IEnumerable<MovementReplay> checks, InteractionTargetKind target, bool touchCandidate)
        {
            if (target == InteractionTargetKind.Default ||
                (touchCandidate && (target == InteractionTargetKind.Touch || target == InteractionTargetKind.TouchOrController)))
                return Array.Empty<string>();
            return checks.Where(replay => replay != null && replay.expectation != ReplayExpectation.InputDelivery)
                .GroupBy(replay => replay.GameplayRoute, StringComparer.Ordinal)
                .Where(group => !group.Any(replay => MatchesTarget(replay, target)) &&
                    group.All(replay => replay.IsDesktopOnly || replay.IsController || replay.IsXRController || replay.IsTouch))
                .Select(group => group.Key).ToArray();
        }

        public static bool MatchesTarget(MovementReplay replay, InteractionTargetKind target)
        {
            switch (target)
            {
                case InteractionTargetKind.Touch: return replay.IsTouch;
                case InteractionTargetKind.TouchOrController: return replay.IsTouch || replay.IsController;
                case InteractionTargetKind.Controller: return replay.IsController;
                case InteractionTargetKind.XRController: return replay.IsXRController;
                default: return true;
            }
        }

        private static ScoredCheck CombinePerformance(ScoredCheck timing, ScoredCheck geometry, float weight, bool measuredGeometry)
        {
            float timingWeight = 1 - weight;
            string geometryLabel = measuredGeometry ? "Measured rendered geometry" : "Estimated geometry (frame counters unavailable)";
            var result = new ScoredCheck($"Editor frame timing ({timingWeight:P0}) and {geometryLabel.ToLowerInvariant()} ({weight:P0}).");
            var observations = new List<ReportObservation>();
            AddPerformanceEvidence(observations, "Editor frame timing", timing, timingWeight);
            AddPerformanceEvidence(observations, geometryLabel, geometry, weight);
            result.observations = observations.ToArray();
            result.confirmedFailure = (timingWeight > 0 && timing?.status == "fail") ||
                (weight > 0 && geometry?.status == "fail");
            if (geometry != null && geometry.HasScore && (timingWeight == 0 || timing.HasScore))
                result.Record((timingWeight == 0 || timing.status != "fail") && geometry.status != "fail",
                    timing.score * timingWeight + geometry.score * weight, "Performance score uses the weighted results below.");
            else
                result.observed = "A weighted performance component has insufficient evidence.";
            return result;
        }

        private static void AddPerformanceEvidence(List<ReportObservation> rows, string label, ScoredCheck check, float weight)
        {
            if (check == null)
                return;
            string score = check.HasScore ? $"{check.score * 100:F2}/100 · {check.score * weight * 100:F2} points" : "Untested";
            rows.Add(new ReportObservation($"{label} · {weight:P0} weight · {score}", weight > 0 ? check.status : null));
            if (!string.IsNullOrEmpty(check.observed))
                rows.Add(new ReportObservation(check.observed, null));
            if (check.observations != null)
                rows.AddRange(check.observations);
        }

        private static void MeasureVisual(ProjectRun run)
        {
            var check = VisualOutputScore.Evaluate(run.generateBaseline ? null : run.approvedOutput,
                run.renderedOutput, run.requireMatchedFrame, run.rasterFloor, run.result.UsesCurrentPolicy);
            var rows = new List<ReportObservation>(check.observations ?? Array.Empty<ReportObservation>());
            if (!run.generateBaseline && run.visualEvidence != null)
            {
                foreach (var reference in run.visualReferences)
                {
                    float value = run.visualEvidence.Value(reference.metric);
                    rows.Add(new ReportObservation($"Diagnostic inventory (unscored) · {reference.metric}: {value:N0}, reference {reference.referenceMinimum:N0}–{reference.referenceMaximum:N0}. Geometry workload contributes to Performance; inventory matching does not establish appearance.", null));
                }
            }
            if (run.generateBaseline || run.requiresPlayerCapture)
            {
                check.status = "untested";
                check.confirmedFailure = false;
                check.observed = run.generateBaseline ? "Reference capture. Run the profile to score a separate observation." :
                    "Editor output is diagnostic for this target. Capture a player run to score target Visual Fidelity.";
            }
            check.observations = rows.ToArray();
            run.result.visual = check;
        }

        private IEnumerator MeasureInteraction(MovementReplay replay, ScoredCheck result)
        {
            string platformLimitation = ReplayPlatformLimitation(replay.backend, Application.platform);
            if (platformLimitation != null)
            {
                result.observed = platformLimitation;
                yield break;
            }
            if(replay.responsePhase!=InteractionResponsePhase.Press)
            {result.observed="Release and hold timing require tester-led capture; replay delivery does not verify these phases.";yield break;}
            if (replay.backend == ReplayBackend.Unavailable)
            {
                result.observed = "Binding discovered. No replay driver supports this input.";
                yield break;
            }
            var item = ProjectReplayChecklist.Find(replay.targetPath);
            if (item == null || !item.activeInHierarchy)
            {
                result.observed = "The interaction target is missing, ambiguous, or inactive.";
                yield break;
            }

            bool native = replay.backend != ReplayBackend.InputSystem;
            if (native && keyboard.IsEditorForeground() && !keyboard.IsGameFocused())
            {
                var gameView = typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView");
                if (gameView != null)
                    UnityEditor.EditorWindow.GetWindow(gameView).Focus();
                yield return null;
            }
            if (replay.backend == ReplayBackend.WindowsMouse && keyboard.IsGameFocused())
            {
                mouse.Prepare();
                yield return null;
            }
            Vector3 origin = item.transform.position;
            Quaternion rotation = item.transform.rotation;
            double start = Time.realtimeSinceStartupAsDouble;
            float baseline = 0;
            if (replay.expectation != ReplayExpectation.InputDelivery)
            {
                int quietAttempts = 0;
                do
                {
                origin = item.transform.position; rotation = item.transform.rotation; start = Time.realtimeSinceStartupAsDouble; baseline = 0;
                do
                {
                    yield return null;
                    if (item == null || native && !keyboard.IsGameFocused())
                    { result.observed = "No-input baseline interrupted; response attribution is unverified."; yield break; }
                    float change = replay.expectation == ReplayExpectation.Rotation ? Quaternion.Angle(rotation, item.transform.rotation) : replay.Displacement(item.transform.position - origin, rotation);
                    baseline = Mathf.Max(baseline, change);
                } while (Time.realtimeSinceStartupAsDouble - start < replay.holdSeconds);
                } while (!InteractionResponseScore.StableBaseline(baseline, replay.minimumDistance) && ++quietAttempts < 3);
                if (!InteractionResponseScore.StableBaseline(baseline, replay.minimumDistance))
                { result.observed = $"Target changed without input ({baseline:F3}); replay cannot establish an attributable response."; yield break; }
                origin = item.transform.position; rotation = item.transform.rotation;
            }
            var attribution=new InteractionStateEvidence(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),replay);
            start = Time.realtimeSinceStartupAsDouble;
            if (!Press(replay, out string problem))
            {
                result.observed = problem;
                yield break;
            }

            float distance = 0;
            double latency = double.PositiveInfinity;
            bool sampledKey = false, observedKey = false;
            try
            {
                do
                {
                    yield return null;
                    if ((native && !keyboard.IsGameFocused()) || item == null)
                    {
                        result.observed = "Replay was interrupted by focus loss or removal of the target.";
                        yield break;
                    }
                    double elapsed = Time.realtimeSinceStartupAsDouble - start;
                    if (TryObserveInput(replay, out bool held))
                    {
                        sampledKey = true;
                        observedKey |= held;
                    }
                    if (replay.expectation == ReplayExpectation.InputDelivery)
                    {
                        if (observedKey)
                        {
                            result.Record(true, 1, $"Unity observed input delivery after an engine-observed, frame-sampled estimate of {elapsed * 1000:F1} ms; not gameplay-response or physical input-to-display latency.");
                            yield break;
                        }
                        continue;
                    }
                    attribution.Sample();
                    float change = replay.expectation == ReplayExpectation.Rotation ? Quaternion.Angle(rotation, item.transform.rotation) :
                        replay.Displacement(item.transform.position - origin, rotation);
                    distance = Mathf.Max(distance, Mathf.Max(0, change - baseline));
                    if (observedKey && distance >= Mathf.Min(.005f, replay.minimumDistance) && double.IsPositiveInfinity(latency))
                        latency = elapsed * 1000;
                    if (observedKey && distance >= replay.minimumDistance && attribution.Verified)
                        break;
                } while (Time.realtimeSinceStartupAsDouble - start < replay.holdSeconds);
            }
            finally { ReleaseControls(); }

            if (replay.expectation == ReplayExpectation.InputDelivery)
            {
                if (sampledKey)
                    result.Record(false, 0, "Unity did not observe the injected input.");
                else
                    result.observed = "The active input backend does not expose delivery evidence for this control.";
                yield break;
            }
            latency=attribution.ResponseLatency(start,latency);
            string status = InteractionResponseScore.Evaluate(replay, sampledKey, observedKey, baseline, distance, latency, out float score);
            string response = double.IsPositiveInfinity(latency) ? "no verified required response" : $"engine-observed, frame-sampled required response onset estimate {latency:F1} ms; not physical input-to-display latency";
            string delivery = sampledKey ? (observedKey ? " Unity observed the input." : " Unity did not observe the input.") : "";
            string measurement = replay.expectation == ReplayExpectation.Rotation ? $"{distance:F3}° rotation" : $"{distance:F3} m {replay.measure} displacement";
            string detail = $"No-input baseline {baseline:F3}. Peak {measurement}, {response}.{delivery}";
            detail+=" "+attribution.Apply(ref status,ref score);
            if (status == "untested") result.observed = "Response evidence incomplete. " + detail;
            else result.Record(status == "pass", score, detail);
        }

        private bool Press(MovementReplay replay, out string problem)
        {
            if (replay.backend == ReplayBackend.InputSystem)
                return device.TryPress(replay.input, replay.controlValue, replay.touchPosition, out problem);
            problem = "Native replay requires Windows and focused Game view.";
            if (!keyboard.IsGameFocused())
                return false;
            if (replay.backend == ReplayBackend.WindowsMouse)
            {
                problem = "The pointer could not be confirmed inside the unobstructed Game view.";
                return mouse.Press(replay.input);
            }
            return keyboard.Press(replay.input);
        }

        private bool TryObserveInput(MovementReplay replay, out bool observed)
        {
            if (replay.backend == ReplayBackend.WindowsKeyboard)
                return keyboard.TryObserveHeld(out observed);
            if (replay.backend == ReplayBackend.WindowsMouse)
                return mouse.TryObserve(replay.legacyAxis, out observed);
            observed = device.Observe();
            return true;
        }

        private void OnDisable()
        {
            ReleaseControls();
            if (activeGameplayRun == null) return;
            FinishGameplayCapture("Capture ended when its persistent observer was disabled or Play Mode stopped. Completed attempts and partial evidence are retained; unobserved outcomes remain untested.");
            if (Application.isPlaying)
                UnityEditor.EditorApplication.delayCall += () => { if (UnityEditor.EditorApplication.isPlaying) UnityEditor.EditorApplication.ExitPlaymode(); };
        }

        private void ReleaseControls()
        {
            keyboard.Release();
            mouse.Release();
            device.Dispose();
        }

        private void OnGUI()
        {
            if (!string.IsNullOrEmpty(progress))
            {
                progressStyle ??= new GUIStyle(GUI.skin.box) { wordWrap = true, alignment = TextAnchor.MiddleCenter };
                GUI.Box(new Rect(8, Screen.height - 48, Mathf.Max(1, Screen.width - 16), 40), progress,
                    progressStyle);
            }
        }

        private void SetProgress(string value)
        {
            progress = value;
            UnityEditor.SessionState.SetString(ProgressKey, value);
        }
    }
}
#endif
