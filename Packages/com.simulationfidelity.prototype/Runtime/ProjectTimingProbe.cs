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
            public string[] visual, interaction, procedural;
            public int[] visualVerdicts, interactionVerdicts, proceduralVerdicts;
            public VisualReferenceCheck[] visualReferences;
            public VisualEvidence visualEvidence;
            public bool generateBaseline;
        }

        private bool captured;

        private IEnumerator Start()
        {
            var run = JsonUtility.FromJson<ProjectRun>(UnityEditor.SessionState.GetString(ProjectRunKey, ""));
            yield return new WaitForSecondsRealtime(run.warmup);
            yield return FrameTimingProbe.Measure(run.result.performance, run.frameBudget, run.passingMissRate, run.zeroScoreMissRate);
            try { run.visualEvidence = VisualEvidence.Collect(); }
            catch (Exception e) { Debug.LogWarning("Simulation Fidelity visual inventory could not be collected: " + e.Message); }
            if (run.generateBaseline && run.visualEvidence != null)
                run.visualReferences = run.visualEvidence.CreateBaselineReferences();
            captured = true;
            UnityEditor.SessionState.SetString(ProjectResultKey, JsonUtility.ToJson(run));
        }

        private void OnGUI()
        {
            if (captured)
                GUI.Box(new Rect(8, Screen.height - 36, Mathf.Min(480, Screen.width - 16), 28),
                    "Timing captured. Exercise your checklist, then stop Play Mode.");
        }
    }
}
#endif
