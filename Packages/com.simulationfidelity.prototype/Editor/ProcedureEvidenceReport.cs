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
                bool sceneNeedsSave = ProcedureBindingAuthoring.Persist(projectProfile, checks);
                gameplayOutcomes.Clear(); gameplayOutcomes.AddRange(checks);
                Undo.RecordObject(projectProfile, "Configure procedure tracking");
                projectProfile.gameplayProcedureOutcomes = checks.Select(item => JsonUtility.FromJson<GameplayProcedureTrace.OutcomeCheck>(JsonUtility.ToJson(item))).ToArray();
                EditorUtility.SetDirty(projectProfile); AssetDatabase.SaveAssetIfDirty(projectProfile);
                message = sceneNeedsSave ? "Saved tracking definitions. Save the scene to persist its binding table." :
                    "Saved tracking definitions. Run a new capture to evaluate this configuration.";
                Repaint();
            });
        }
        private void DrawEvidenceCoverage(GameplayProcedureTrace.Capture capture)
        {
            var coverage = GameplayProcedureTrace.Coverage(capture); int count = capture.outcomes.Count;
            DrawReportText($"Automated {coverage.automated}/{count} · Tester assessed {coverage.manual}/{count} · Untested {coverage.untested}/{count}", false);
            var design = GameplayProcedureTrace.ApprovedRequirementCoverage(capture);
            DrawReportText($"Approved requirements · {design.verified}/{design.approved} verified · {design.approved - design.verified} untested", false);
            var split = GameplayProcedureTrace.CoverageBreakdown(capture);
            DrawReportText($"Remaining: supported untested {split.Count(ProcedureCoverageKind.SupportedUntested)} · unsupported {split.Count(ProcedureCoverageKind.Unsupported)} · awaiting tester {split.Count(ProcedureCoverageKind.AwaitingTester)} · unknown support {split.Count(ProcedureCoverageKind.Unknown)}", false);
        }

        private readonly System.Collections.Generic.HashSet<string> expandedCoverageDetails = new();

        private void DrawProcedureCoverageBreakdown(GameplayProcedureTrace.Capture capture)
        {
            string key = "coverage/" + capture.capturedUtc;
            bool open = EditorGUILayout.Foldout(expandedCoverageDetails.Contains(key), "Coverage breakdown (click for details)", true);
            if (open) expandedCoverageDetails.Add(key); else expandedCoverageDetails.Remove(key);
            if (!open) return;
            DrawReportText("Based on definitions saved with this capture. Unsupported is not a gameplay failure; untested is not a pass. This breakdown does not change scores.", false);
            var split = GameplayProcedureTrace.CoverageBreakdown(capture);
            foreach (var kind in new[] { ProcedureCoverageKind.SupportedUntested, ProcedureCoverageKind.Unsupported, ProcedureCoverageKind.AwaitingTester, ProcedureCoverageKind.Unknown })
            {
                var rows = split.remaining.Where(row => row.kind == kind).ToArray();
                if (rows.Length == 0) continue;
                string title = kind == ProcedureCoverageKind.SupportedUntested ? "Supported but untested" :
                    kind == ProcedureCoverageKind.Unsupported ? "Unsupported / needs review" :
                    kind == ProcedureCoverageKind.AwaitingTester ? "Awaiting tester assessment" : "Support unknown";
                string groupKey = key + "/" + kind;
                bool expanded = EditorGUILayout.Foldout(expandedCoverageDetails.Contains(groupKey), $"{title} ({rows.Length})", true);
                if (expanded) expandedCoverageDetails.Add(groupKey); else expandedCoverageDetails.Remove(groupKey);
                if (!expanded) continue;
                foreach (var row in rows)
                {
                    DrawReportText($"Check {row.index + 1} · {row.description}", false, heading: true);
                    if (!string.IsNullOrEmpty(row.actor)) DrawReportText("Approach actor · " + row.actor, false);
                    DrawReportText(row.reason, false);
                    if (!string.IsNullOrEmpty(row.sourceEvidence)) DrawReportText("Source evidence · " + row.sourceEvidence, false);
                }
            }
        }
        private void DrawTesterAssessments(GameplayProcedureTrace.OutcomeResult outcome)
        {
            foreach (var assessment in outcome.assessments ?? new System.Collections.Generic.List<TesterAssessment>())
                DrawObservation($"Tester assessed · {assessment.verdict} · {assessment.credit:P0} credit · {assessment.tester} · {FormatLocalReportTime(assessment.recordedUtc)} · attempt {assessment.attempt} · " +
                    $"Criteria: {outcome.acceptanceCriteria} · Notes: {assessment.notes} · Evidence: {assessment.evidence ?? "Not supplied"}", assessment.verdict != "pass");
        }
    }
}
