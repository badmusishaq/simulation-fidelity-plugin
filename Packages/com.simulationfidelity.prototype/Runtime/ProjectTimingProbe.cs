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

        [Serializable]
        public sealed class ProjectRun
        {
            public string scene, profileId;
            public float warmup, frameBudget, passingMissRate, zeroScoreMissRate;
            public float timingToleranceMs;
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
            public ProcedureStep[] procedureSteps;
            public bool scoreVisualGeometry;
            public bool requiresPlayerCapture;
            public bool requireMatchedFrame;
            public float visualCaptureDelaySeconds, visualUiTimeoutSeconds;
            public string requestedReferenceQuality;
            public float rasterFloor;
            public VisualOutputCapture approvedOutput, renderedOutput;
        }

        public enum ProcedureAction { Wait, HoldKey, MouseLook, HoldMouseButton, WaitForEvent }

        [Serializable]
        public sealed class ProcedureStep
        {
            public ProcedureAction action;
            public string input;
            public float seconds = 1;
            public int x, y;

            public bool Valid => seconds >= 0.05f && seconds <= 120 && (action switch
            {
                ProcedureAction.Wait => true,
                ProcedureAction.HoldKey => ProjectReplayKeyboard.TryVirtualKey(input, out _),
                ProcedureAction.MouseLook => (x != 0 || y != 0) && x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000,
                ProcedureAction.HoldMouseButton => input != null && input.StartsWith("mouse ", StringComparison.Ordinal)
                    && int.TryParse(input.Substring(6), out _) && ProjectReplayMouse.IsSupported(input),
                ProcedureAction.WaitForEvent => !string.IsNullOrWhiteSpace(input),
                _ => false
            });
        }

        private string progress;
        private int? restoreQuality;
        private GUIStyle progressStyle;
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
            yield return run.checklist.MeasureProcedure(run.result.procedural, SetProgress);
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
                run.checklist.Graphics, "After Editor activation checks", output => run.renderedOutput = output,
                run.visualCaptureDelaySeconds, run.visualUiTimeoutSeconds);
            SetProgress("Visual · collecting texture and scene inventory");
            try { run.visualEvidence = VisualEvidence.Collect(); }
            catch (Exception e) { Debug.LogWarning("Simulation Fidelity visual inventory could not be collected: " + e.Message); }
            if (run.generateBaseline && run.visualEvidence != null)
                run.visualReferences = run.visualEvidence.CreateBaselineReferences(run.scoreVisualGeometry);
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
            if (run.requiresPlayerCapture)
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

        private IEnumerator CaptureGameplayProcedure(ProjectRun run)
        {
            using (var trace = new GameplayProcedureTrace(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), run.gameplayOutcomes))
            {
                SetProgress($"Gameplay procedure capture · play the scenario, then finish in the XFAM window ({trace.report.connections.Count} connections discovered)");
                if (run.procedureSteps?.Length > 0)
                    yield return ReplayProcedure(trace, run.procedureSteps);
                while ((run.procedureSteps?.Length ?? 0) == 0 && !FinishRequested)
                {
                    trace.SampleOutcomes();
                    yield return null;
                }
                UnityEditor.SessionState.SetString(GameplayProcedureTrace.ReportKey + run.profileId, JsonUtility.ToJson(trace.report));
            }
            UnityEditor.EditorApplication.ExitPlaymode();
        }

        private static bool FinishRequested =>
            UnityEditor.SessionState.GetBool(GameplayProcedureTrace.FinishKey, false);

        private IEnumerator ReplayProcedure(GameplayProcedureTrace trace, ProcedureStep[] steps)
        {
            yield return null;
            int eventCursor = 0;
            for (int i = 0; i < steps.Length; i++)
            {
                var step = steps[i];
                string label = $"Step {i + 1}/{steps.Length} · {step.action} {step.input}";
                SetProgress(label);
                bool usesInput = step.action != ProcedureAction.Wait && step.action != ProcedureAction.WaitForEvent;
                int connectionIndex = step.action == ProcedureAction.WaitForEvent
                    ? trace.report.connections.FindIndex(connection => connection.observedByProbe && connection.source == step.input)
                    : -1;
                string error = step.action == ProcedureAction.WaitForEvent && connectionIndex < 0
                    ? "Event is unavailable to the trace." : null;
                try
                {
                    if (usesInput && !FinishRequested)
                    {
                        bool sent = keyboard.IsGameFocused() && (step.action switch
                        {
                            ProcedureAction.HoldKey => keyboard.Press(step.input),
                            ProcedureAction.MouseLook => mouse.Move(step.x, step.y),
                            ProcedureAction.HoldMouseButton => mouse.Press(step.input),
                            _ => false
                        });
                        if (!sent)
                            error = "Input could not be sent to the focused Game view.";
                    }

                    double deadline = Time.realtimeSinceStartupAsDouble + step.seconds;
                    bool observed = false;
                    while (error == null && !FinishRequested)
                    {
                        trace.SampleOutcomes();
                        if (connectionIndex >= 0)
                        {
                            while (eventCursor < trace.report.events.Count && !observed)
                                observed = trace.report.events[eventCursor++].connection == connectionIndex;
                            if (observed)
                                break;
                        }
                        if (usesInput && !keyboard.IsGameFocused())
                            error = "Game view lost focus.";
                        if (Time.realtimeSinceStartupAsDouble >= deadline)
                            break;
                        yield return null;
                    }
                    if (connectionIndex >= 0 && !observed && error == null)
                        error = "Event timed out.";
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
            trace.report.replayStatus = "pass";
            trace.report.replayDetail = $"Completed {steps.Length} replay steps.";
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
                }, toleranceMs: run.timingToleranceMs);
            var rendered = RenderedGeometry.Score(RenderedGeometry.Summarize(renderedTriangles, renderedVertices),
                run.renderedTriangleBudget, run.renderedVertexBudget);
            if (run.geometryWeight > 0)
                run.result.performance = CombinePerformance(run.result.performance,
                    rendered.HasScore ? rendered : run.geometryPerformance, run.geometryWeight, rendered.HasScore);
            else if (rendered.observations != null)
            {
                var timingRows = new List<ReportObservation>(run.result.performance.observations ?? Array.Empty<ReportObservation>());
                foreach (var row in rendered.observations)
                    timingRows.Add(new ReportObservation(row.text, null));
                run.result.performance.observations = timingRows.ToArray();
            }
        }

        private IEnumerator MeasureInteractions(ProjectRun run)
        {
            var replays = run.checklist.Interactions;
            var observations = new List<ReportObservation>();
            var inputEvidence = new List<ReportObservation>();
            var behaviourResults = new List<(MovementReplay replay, ScoredCheck evidence)>();
            float points = 0;
            int behaviourChecks = 0;
            bool allPassed = true, complete = true;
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
                behaviourChecks++;
                behaviourResults.Add((replay, evidence));
                observations.Add(new ReportObservation(line, evidence.status));
                complete &= evidence.HasScore;
                allPassed &= evidence.status == "pass";
                points += evidence.score;
                yield return null;
            }
            string summary = $"{behaviourChecks} gameplay-response checks recorded.";
            if (complete && behaviourChecks > 0)
                run.result.interaction.Record(allPassed, points / behaviourChecks, summary);
            else
                run.result.interaction.observed = behaviourChecks > 0 ? summary : "No gameplay-response checks configured.";
            if (run.interactionTarget != InteractionTargetKind.Default)
                ApplyTargetInteraction(run.result.interaction, run.interactionTarget, run.touchCandidate, behaviourResults, observations);
            run.result.interaction.observations = observations.ToArray();
            run.inputObservations = inputEvidence.ToArray();
        }

        private void Complete(ProjectRun run)
        {
            RestoreQuality();
            SetProgress("Complete · opening the XFAM report");
            UnityEditor.SessionState.SetString(ProjectResultKey, JsonUtility.ToJson(run));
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
            bool blocked = false, pending = checks.Count == 0, failed = false;
            float score = 0;
            int count = 0;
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
                    pending |= !missing;
                    coverage.Add(new ReportObservation(missing
                        ? $"{name} lacks a configured {required} route. Existing replay bindings are incompatible with this target requirement."
                        : $"{name} needs a {required} gameplay-response check. Discovery alone cannot verify the route.", missing ? "fail" : "untested"));
                    continue;
                }

                pending |= matching.Any(item => !item.evidence.HasScore);
                failed |= matching.Any(item => item.evidence.status == "fail");
                score += matching.Sum(item => item.evidence.score);
                count += matching.Length;
            }
            if (blocked)
                check.Record(false, 0, $"Required {required} input coverage is missing.");
            else if (pending || count == 0)
            {
                check.status = "untested";
                check.score = 0;
                check.observed = $"Required {required} gameplay responses are unverified.";
            }
            else
                check.Record(!failed, score / count, $"Scored {count} compatible {required} gameplay-response checks using simulated controls in the Editor.");
            check.expected = $"The selected target has a working {required} input route for each configured gameplay response.";
            observations.InsertRange(0, coverage);
        }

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
                run.renderedOutput, run.requireMatchedFrame, run.rasterFloor);
            var rows = new List<ReportObservation>(check.observations ?? Array.Empty<ReportObservation>());
            if (!run.generateBaseline && run.visualEvidence != null)
            {
                foreach (var reference in run.visualReferences)
                {
                    float value = run.visualEvidence.Value(reference.metric);
                    rows.Add(new ReportObservation($"Editor inventory · {reference.metric}: {value:N0}, reference {reference.referenceMinimum:N0}–{reference.referenceMaximum:N0}", null));
                }
            }
            if (run.generateBaseline || run.requiresPlayerCapture)
            {
                check.status = "untested";
                check.observed = run.generateBaseline ? "Reference capture. Run the profile to score a separate observation." :
                    "Editor output is diagnostic for this target. Capture a player run to score target Visual Fidelity.";
            }
            check.observations = rows.ToArray();
            run.result.visual = check;
        }

        private IEnumerator MeasureInteraction(MovementReplay replay, ScoredCheck result)
        {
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
                            result.Record(true, 1, $"Unity observed the input after {elapsed * 1000:F1} ms.");
                            yield break;
                        }
                        continue;
                    }
                    float change = replay.expectation == ReplayExpectation.Rotation ? Quaternion.Angle(rotation, item.transform.rotation) :
                        replay.Displacement(item.transform.position - origin, rotation);
                    distance = Mathf.Max(distance, change);
                    if (distance >= 0.005f && double.IsPositiveInfinity(latency))
                        latency = elapsed * 1000;
                    if (distance >= replay.minimumDistance)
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
            float distanceScore = Mathf.Clamp01(distance / replay.minimumDistance);
            float latencyScore = Mathf.Clamp01((float)(replay.maximumResponseMilliseconds / latency));
            string response = double.IsPositiveInfinity(latency) ? "no motion response" : $"first motion after {latency:F1} ms";
            string delivery = sampledKey ? (observedKey ? " Unity observed the input." : " Unity did not observe the input.") : "";
            string measurement = replay.expectation == ReplayExpectation.Rotation ? $"{distance:F3}° rotation" : $"{distance:F3} m {replay.measure} displacement";
            result.Record(distanceScore == 1 && latencyScore == 1, distanceScore * latencyScore,
                $"Peak {measurement}, {response}.{delivery}");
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

        private void OnDisable() => ReleaseControls();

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
