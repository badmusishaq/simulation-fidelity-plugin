#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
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
            public int frameSamples;
            public float[] weights;
            public ScoredFidelityReport result;
            public ProjectReplayChecklist checklist;
            public VisualReferenceCheck[] visualReferences;
            public VisualEvidence visualEvidence;
            public string[] inputEvidence;
            public ReportObservation[] inputObservations;
            public bool generateBaseline;
            public bool scoreVisualGeometry;
        }

        private string progress;
        private GUIStyle progressStyle;
        private readonly ProjectReplayKeyboard keyboard = new ProjectReplayKeyboard();
        private readonly ProjectReplayMouse mouse = new ProjectReplayMouse();
        private readonly ProjectReplayDevice device = new ProjectReplayDevice();

        private IEnumerator Start()
        {
            var run = JsonUtility.FromJson<ProjectRun>(UnityEditor.SessionState.GetString(ProjectRunKey, ""));
            yield return run.checklist.MeasureProcedure(run.result.procedural, SetProgress);
            if (run.warmup > 0)
            {
                SetProgress($"Performance · warming up for {run.warmup:g} s");
                yield return new WaitForSecondsRealtime(run.warmup);
            }
            SetProgress($"Performance · sampling frame timing (0/{run.frameSamples})");
            yield return FrameTimingProbe.Measure(run.result.performance, run.frameBudget, run.passingMissRate,
                run.zeroScoreMissRate, sampleCount: run.frameSamples, sampled: count =>
                {
                    if (count % 30 == 0 || count == run.frameSamples)
                        SetProgress($"Performance · sampling frame timing ({count}/{run.frameSamples})");
                });
            SetProgress("Visual · collecting rendered triangles, vertices and texture inventory");
            yield return null;
            try { run.visualEvidence = VisualEvidence.Collect(); }
            catch (Exception e) { Debug.LogWarning("Simulation Fidelity visual inventory could not be collected: " + e.Message); }
            if (run.generateBaseline && run.visualEvidence != null)
                run.visualReferences = run.visualEvidence.CreateBaselineReferences(run.scoreVisualGeometry);
            yield return MeasureVisual(run);
            var replays = run.checklist.Interactions;
            var observations = new List<ReportObservation>();
            var inputEvidence = new List<ReportObservation>();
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
            run.result.interaction.observations = observations.ToArray();
            run.inputObservations = inputEvidence.ToArray();
            SetProgress("Complete · opening the XFAM report");
            UnityEditor.SessionState.SetString(ProjectResultKey, JsonUtility.ToJson(run));
            UnityEditor.EditorApplication.ExitPlaymode();
        }

        private IEnumerator MeasureVisual(ProjectRun run)
        {
            if (run.visualReferences.Length > 0 && run.visualEvidence == null)
            {
                run.result.visual.observed = "Visual reference checks need a rendered inventory.";
                yield break;
            }
            var graphics = run.checklist.Graphics;
            int count = graphics.Length + run.visualReferences.Length;
            if (count == 0)
            {
                run.result.visual.observed = "No Canvas graphics or visual references configured.";
                yield break;
            }
            float points = 0;
            bool passed = true;
            var observations = new List<ReportObservation>();
            int index = 0;
            foreach (string graphic in graphics)
            {
                SetProgress($"Visual {++index}/{count} · checking visibility of {graphic}");
                yield return null;
                bool visible = ProjectReplayChecklist.GraphicVisible(graphic, out string observation);
                passed &= visible;
                if (visible) points++;
                observations.Add(new ReportObservation(observation, visible ? "pass" : "fail"));
            }
            foreach (var reference in run.visualReferences)
            {
                SetProgress($"Visual {++index}/{count} · comparing {reference.metric} to its reference range");
                yield return null;
                float gap = reference.DistanceOutside(run.visualEvidence.Value(reference.metric));
                passed &= gap == 0;
                points += Mathf.Clamp01(1 - gap / reference.distanceToZero);
            }
            run.result.visual.Record(passed, points / count, $"{count} visual checks recorded.");
            run.result.visual.observations = observations.ToArray();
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
                return device.TryPress(replay.input, replay.controlValue, out problem);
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
