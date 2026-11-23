#if UNITY_EDITOR
using System;
using System.Collections;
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
            yield return MeasureInteraction(run.checklist, run.result.interaction);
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
            bool visible = run.checklist.GraphicVisible(out string observation);
            float points = visible ? 1 : 0;
            bool passed = visible;
            foreach (var reference in run.visualReferences)
            {
                float gap = reference.DistanceOutside(run.visualEvidence.Value(reference.metric));
                passed &= gap == 0;
                points += Mathf.Clamp01(1 - gap / reference.distanceToZero);
            }
            run.result.visual.Record(passed, points / (1 + run.visualReferences.Length), observation);
        }

        private IEnumerator MeasureInteraction(ProjectReplayChecklist checklist, ScoredCheck result)
        {
            var item = ProjectReplayChecklist.Find(checklist.movementPath);
            if (item == null || !item.activeInHierarchy)
            {
                result.observed = "The movement target is missing, ambiguous, or inactive.";
                yield break;
            }

            Vector3 origin = item.transform.position;
            double start = Time.realtimeSinceStartupAsDouble;
            if (!keyboard.Press(char.ToUpperInvariant(checklist.replayKey[0])))
            {
                result.observed = "Keyboard replay requires Windows and focused Game view.";
                yield break;
            }

            float distance = 0;
            double latency = double.PositiveInfinity;
            try
            {
                do
                {
                    yield return null;
                    if (!keyboard.IsGameFocused() || item == null)
                    {
                        result.observed = "Keyboard replay was interrupted by focus loss or removal of the target.";
                        yield break;
                    }
                    double elapsed = Time.realtimeSinceStartupAsDouble - start;
                    var position = item.transform.position;
                    distance = Mathf.Max(distance, Vector2.Distance(new Vector2(origin.x, origin.z),
                        new Vector2(position.x, position.z)));
                    if (distance >= 0.005f && double.IsPositiveInfinity(latency))
                        latency = elapsed * 1000;
                } while (Time.realtimeSinceStartupAsDouble - start < checklist.holdSeconds);
            }
            finally { keyboard.Release(); }

            float distanceScore = Mathf.Clamp01(distance / checklist.minimumDistance);
            float latencyScore = Mathf.Clamp01((float)(checklist.maximumResponseMilliseconds / latency));
            string response = double.IsPositiveInfinity(latency) ? "no motion response" : $"first motion after {latency:F1} ms";
            result.Record(distanceScore == 1 && latencyScore == 1, distanceScore * latencyScore,
                $"Replayed {checklist.replayKey.ToUpperInvariant()}. Peak planar displacement {distance:F3} m, {response}.");
        }

        private void OnDisable() => keyboard.Release();

        private void OnGUI()
        {
            GUI.Box(new Rect(8, Screen.height - 36, Mathf.Min(480, Screen.width - 16), 28), progress);
        }
    }
}
#endif
