using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimulationFidelity
{
    public enum ProcedureCoverageKind { Unsupported, SupportedUntested, AwaitingTester, Unknown }

    public sealed class ProcedureCoverageEntry
    {
        public int index;
        public ProcedureCoverageKind kind;
        public string description, reason, actor, sourceEvidence;
    }

    public sealed class ProcedureCoverageBreakdown
    {
        public int automated, manual;
        public ProcedureCoverageEntry[] remaining = Array.Empty<ProcedureCoverageEntry>();
        public int Count(ProcedureCoverageKind kind) => remaining.Count(item => item.kind == kind);
    }

    public sealed partial class GameplayProcedureTrace
    {
        [Serializable] private sealed class RecordedProcedureDefinitions { public OutcomeCheck[] checks; }

        // Classify the captured definition, never the current profile or current scene.
        public static ProcedureCoverageBreakdown CoverageBreakdown(Capture capture)
        {
            var coverage = Coverage(capture);
            var result = new ProcedureCoverageBreakdown { automated = coverage.automated, manual = coverage.manual };
            OutcomeCheck[] definitions = null;
            try
            {
                if (!string.IsNullOrEmpty(capture.procedureDefinition))
                    definitions = JsonUtility.FromJson<RecordedProcedureDefinitions>(capture.procedureDefinition)?.checks;
            }
            catch (ArgumentException) { }
            bool mapped = definitions?.Length == capture.outcomes.Count;
            var rows = new List<ProcedureCoverageEntry>();
            for (int i = 0; i < capture.outcomes.Count; i++)
            {
                var outcome = capture.outcomes[i];
                if (Verdict(outcome, capture.proceduralScoringVersion) != "untested") continue;
                var check = mapped ? definitions[i] : null;
                var row = new ProcedureCoverageEntry { index = i, description = outcome.description,
                    actor = check?.approachActorPath, sourceEvidence = check?.sourceEvidence };
                if (RequiresApprovedVerdict(outcome, capture.proceduralScoringVersion))
                {
                    row.kind = ProcedureCoverageKind.SupportedUntested;
                    row.reason = "Approved requirement unverified. " + outcome.requirementEvidence;
                }
                else if (check == null)
                {
                    row.kind = ProcedureCoverageKind.Unknown;
                    row.reason = "Captured definition is missing or cannot be matched by index; support cannot be established from the archived evidence.";
                }
                else if (outcome.supportStatus == "unsupported")
                {
                    row.kind = ProcedureCoverageKind.Unsupported;
                    row.reason = outcome.supportReason ?? "Observation adapter unavailable on captured runtime.";
                }
                else if (check.tracking == TrackingMode.NeedsReview)
                {
                    row.kind = ProcedureCoverageKind.Unsupported;
                    row.reason = "Discovered source candidate; no supported automatic adapter or configured tracking definition.";
                }
                else if (check.tracking == TrackingMode.Automatic && check.observedDirection != 0 && !check.expectationReviewed)
                {
                    row.kind = ProcedureCoverageKind.Unsupported;
                    row.reason = "Diagnostic field observation only. Its trigger-to-outcome expectation was not verified/reviewed.";
                }
                else if (check.tracking == TrackingMode.NoCode && (!check.expectationReviewed || string.IsNullOrWhiteSpace(check.acceptanceCriteria)) ||
                    check.tracking == TrackingMode.Tester && string.IsNullOrWhiteSpace(check.acceptanceCriteria))
                {
                    row.kind = ProcedureCoverageKind.Unsupported;
                    row.reason = "Tracking is incomplete: review the definition and supply acceptance criteria.";
                }
                else if (check.tracking == TrackingMode.Tester)
                {
                    row.kind = ProcedureCoverageKind.AwaitingTester;
                    row.reason = "Tester-assessment criteria are configured, but no valid assessment was recorded.";
                }
                else
                {
                    row.kind = ProcedureCoverageKind.SupportedUntested;
                    string member = string.IsNullOrEmpty(check.triggerBinding) ? check.SyntheticMember : check.triggerMember;
                    string binding = string.IsNullOrEmpty(check.triggerBinding) && member != null ? check.targetBinding : check.triggerBinding;
                    bool triggered = capture.events.Any(item => item.connection >= 0 && item.connection < capture.connections.Count &&
                        capture.connections[item.connection].MatchesSource(check.trigger, binding, member));
                    row.reason = !triggered ? "Supported definition; the configured trigger was not observed in this capture." :
                        !string.IsNullOrEmpty(check.approachActorPath) ? $"Trigger observed, but no completed approach/state window was verified for actor {check.approachActorPath}." :
                        "Trigger observed, but no completed outcome verdict was verified.";
                    row.reason += " " + outcome.detail;
                    if (capture.configurationReport?.Length == capture.outcomes.Count && capture.configurationReport[i].status == "fail")
                        row.reason = "Supported definition blocked by configuration: " + capture.configurationReport[i].text;
                }
                rows.Add(row);
            }
            result.remaining = rows.ToArray();
            return result;
        }
    }
}
