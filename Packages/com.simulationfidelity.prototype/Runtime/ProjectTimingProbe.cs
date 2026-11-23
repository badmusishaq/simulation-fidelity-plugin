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

        [Serializable]
        public sealed class ProjectRun
        {
            public string scene, profileId;
            public float warmup, frameBudget, passingMissRate, zeroScoreMissRate;
            public float[] weights;
            public ScoredFidelityReport result;
            public ProjectReplayChecklist checklist;
            public VisualReferenceCheck[] visualReferences;
            public VisualEvidence visualEvidence;
            public bool generateBaseline;
        }

        private string progress = "Waiting for procedural milestones…";
        private readonly ProjectReplayKeyboard keyboard = new ProjectReplayKeyboard();
        private readonly ProjectReplayDevice device = new ProjectReplayDevice();

        private IEnumerator Start()
        {
            var run = JsonUtility.FromJson<ProjectRun>(UnityEditor.SessionState.GetString(ProjectRunKey, ""));
            yield return run.checklist.MeasureProcedure(run.result.procedural);
            progress = "Measuring performance and visual evidence…";
            yield return new WaitForSecondsRealtime(run.warmup);
            yield return FrameTimingProbe.Measure(run.result.performance, run.frameBudget, run.passingMissRate, run.zeroScoreMissRate);
            try { run.visualEvidence = VisualEvidence.Collect(); }
            catch (Exception e) { Debug.LogWarning("Simulation Fidelity visual inventory could not be collected: " + e.Message); }
            if (run.generateBaseline && run.visualEvidence != null)
                run.visualReferences = run.visualEvidence.CreateBaselineReferences();
            yield return null;
            MeasureVisual(run);
            progress = "Replaying input. Keep Game view focused.";
            var replays = run.checklist.Interactions;
            var observations = new List<string>();
            float points = 0;
            bool allPassed = true, complete = true;
            foreach (var replay in replays)
            {
                var evidence = new ScoredCheck(replay.input);
                yield return MeasureInteraction(replay, evidence);
                observations.Add($"{replay.targetPath} · {replay.input} · {evidence.status}: {evidence.observed}");
                complete &= evidence.HasScore;
                allPassed &= evidence.status == "pass";
                points += evidence.score;
                yield return null;
            }
            string summary = string.Join("\n", observations);
            if (complete && replays.Length > 0)
                run.result.interaction.Record(allPassed, points / replays.Length, summary);
            else
                run.result.interaction.observed = replays.Length > 0 ? summary : "No movement checks configured.";
            UnityEditor.SessionState.SetString(ProjectResultKey, JsonUtility.ToJson(run));
            UnityEditor.EditorApplication.ExitPlaymode();
        }

        private static void MeasureVisual(ProjectRun run)
        {
            if (run.visualReferences.Length > 0 && run.visualEvidence == null)
            {
                run.result.visual.observed = "Visual reference checks need a rendered inventory.";
                return;
            }
            var graphics = run.checklist.Graphics;
            int count = graphics.Length + run.visualReferences.Length;
            if (count == 0)
            {
                run.result.visual.observed = "No Canvas graphics or visual references configured.";
                return;
            }
            float points = 0;
            bool passed = true;
            var observations = new List<string>();
            foreach (string graphic in graphics)
            {
                bool visible = ProjectReplayChecklist.GraphicVisible(graphic, out string observation);
                passed &= visible;
                if (visible) points++;
                observations.Add(observation);
            }
            foreach (var reference in run.visualReferences)
            {
                float gap = reference.DistanceOutside(run.visualEvidence.Value(reference.metric));
                passed &= gap == 0;
                points += Mathf.Clamp01(1 - gap / reference.distanceToZero);
            }
            run.result.visual.Record(passed, points / count, string.Join("\n", observations));
        }

        private IEnumerator MeasureInteraction(MovementReplay replay, ScoredCheck result)
        {
            var item = ProjectReplayChecklist.Find(replay.targetPath);
            if (item == null || !item.activeInHierarchy)
            {
                result.observed = "The movement target is missing, ambiguous, or inactive.";
                yield break;
            }

            Vector3 origin = item.transform.position;
            double start = Time.realtimeSinceStartupAsDouble;
            bool useKeyboard = replay.backend == ReplayBackend.WindowsKeyboard;
            string problem = "Keyboard replay requires Windows and focused Game view.";
            if (!(useKeyboard ? keyboard.Press(replay.input) : device.TryPress(replay.input, replay.controlValue, out problem)))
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
                    if ((useKeyboard && !keyboard.IsGameFocused()) || item == null)
                    {
                        result.observed = "Keyboard replay was interrupted by focus loss or removal of the target.";
                        yield break;
                    }
                    double elapsed = Time.realtimeSinceStartupAsDouble - start;
                    if (useKeyboard && keyboard.TryObserveHeld(out bool held))
                    {
                        sampledKey = true;
                        observedKey |= held;
                    }
                    distance = Mathf.Max(distance, replay.Displacement(item.transform.position - origin));
                    if (distance >= 0.005f && double.IsPositiveInfinity(latency))
                        latency = elapsed * 1000;
                } while (Time.realtimeSinceStartupAsDouble - start < replay.holdSeconds);
            }
            finally { ReleaseControls(); }

            float distanceScore = Mathf.Clamp01(distance / replay.minimumDistance);
            float latencyScore = Mathf.Clamp01((float)(replay.maximumResponseMilliseconds / latency));
            string response = double.IsPositiveInfinity(latency) ? "no motion response" : $"first motion after {latency:F1} ms";
            string delivery = sampledKey
                ? (observedKey ? " Legacy input observed the held key." : " Legacy input did not observe the held key.") : "";
            result.Record(distanceScore == 1 && latencyScore == 1, distanceScore * latencyScore,
                $"Peak {replay.measure} displacement {distance:F3} m, {response}.{delivery}");
        }

        private void OnDisable() => ReleaseControls();

        private void ReleaseControls()
        {
            keyboard.Release();
            device.Dispose();
        }

        private void OnGUI()
        {
            GUI.Box(new Rect(8, Screen.height - 36, Mathf.Min(480, Screen.width - 16), 28), progress);
        }
    }
}
#endif
