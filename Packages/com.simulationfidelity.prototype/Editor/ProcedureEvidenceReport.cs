using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private static string ProcedureObservedText(GameplayProcedureTrace.OutcomeResult outcome)
        {
            string observed = outcome.observedState;
            // Older snapshots carried the previously selected field name beside this enabled-state value.
            // Keep the original evidence, but display the actual state kind rather than that irrelevant field.
            if (outcome.tracking == TrackingMode.NoCode && observed?.StartsWith("ComponentEnabled ·", StringComparison.Ordinal) == true)
                return "Component enabled: " + observed.Substring(observed.LastIndexOf(':') + 1).Trim();
            return observed ?? "No state sample";
        }
        private void OpenProcedureTracking()
        {
            ProcedureTrackingWindow.Open(gameplayOutcomes.ToArray(), AssetDatabase.GetAssetPath(projectProfile.scene), checks =>
            {
                gameplayOutcomes.Clear(); gameplayOutcomes.AddRange(checks);
                Undo.RecordObject(projectProfile, "Configure procedure tracking");
                projectProfile.gameplayProcedureOutcomes = checks.Select(item => JsonUtility.FromJson<GameplayProcedureTrace.OutcomeCheck>(JsonUtility.ToJson(item))).ToArray();
                EditorUtility.SetDirty(projectProfile); AssetDatabase.SaveAssetIfDirty(projectProfile);
                message = "Saved tracking definitions. Run a new capture to evaluate this configuration."; Repaint();
            });
        }
        private void DrawEvidenceCoverage(GameplayProcedureTrace.Capture capture)
        {
            var coverage = GameplayProcedureTrace.Coverage(capture); int count = capture.outcomes.Count;
            DrawReportText($"Automated {coverage.automated}/{count} · Tester assessed {coverage.manual}/{count} · Untested {coverage.untested}/{count}", false);
        }
        private void DrawTesterAssessments(GameplayProcedureTrace.OutcomeResult outcome)
        {
            foreach (var assessment in outcome.assessments ?? new System.Collections.Generic.List<TesterAssessment>())
                DrawObservation($"Tester assessed · {assessment.verdict} · {assessment.credit:P0} credit · {assessment.tester} · {FormatLocalReportTime(assessment.recordedUtc)} · attempt {assessment.attempt} · " +
                    $"Criteria: {outcome.acceptanceCriteria} · Notes: {assessment.notes} · Evidence: {assessment.evidence ?? "Not supplied"}", assessment.verdict != "pass");
        }
    }
}
