using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace SimulationFidelity
{
    public enum TrackingMode { Automatic, NoCode, Tester, NeedsReview }
    public enum NoCodeState { BooleanField, IntegerEquals, IntegerAtLeast, IntegerAtMost, ObjectActive, ComponentEnabled, AnimatorState }

    [Serializable]
    public sealed class TesterAssessment
    {
        public string id, tester, notes, evidence, recordedUtc, verdict, captureSession;
        public int attempt;
        public float credit;
    }

    public sealed partial class GameplayProcedureTrace
    {
        internal const int CurrentProcedureScoringVersion = 4;

        public static bool HasVerifiedRequirement(OutcomeResult outcome) => outcome.approvedRequirement?.IsApproved == true &&
            (outcome.requirementVerdict == "pass" || outcome.requirementVerdict == "fail");

        private static bool RequiresApprovedVerdict(OutcomeResult outcome, int version) =>
            version >= CurrentProcedureScoringVersion && outcome.approvedRequirement?.IsApproved == true;

        private static string AutomaticVerdict(OutcomeResult outcome, int version)
        {
            if (version >= 3 && HasVerifiedRequirement(outcome)) return outcome.requirementVerdict;
            return RequiresApprovedVerdict(outcome, version) ? "untested" : outcome.status;
        }

        public static bool IsAutomated(OutcomeResult outcome) => IsAutomated(outcome, CurrentProcedureScoringVersion);
        private static bool IsAutomated(OutcomeResult outcome, int version)
        {
            string verdict = AutomaticVerdict(outcome, version);
            return verdict == "pass" || verdict == "fail";
        }
        public static bool ValidAssessment(TesterAssessment item) => item != null && !string.IsNullOrWhiteSpace(item.tester) &&
            !string.IsNullOrWhiteSpace(item.notes) && !string.IsNullOrWhiteSpace(item.id) && !string.IsNullOrWhiteSpace(item.captureSession) &&
            item.attempt > 0 && DateTime.TryParse(item.recordedUtc, out _) &&
            ((item.verdict == "pass" && item.credit == 1) || (item.verdict == "fail" && item.credit == 0) ||
             (item.verdict == "partial" && item.credit > 0 && item.credit < 1));
        private static TesterAssessment EffectiveAssessment(OutcomeResult outcome) => outcome.tracking != TrackingMode.Tester ||
            string.IsNullOrWhiteSpace(outcome.acceptanceCriteria) ? null : (outcome.assessments ?? new List<TesterAssessment>())
            .Where(ValidAssessment).OrderBy(item => item.credit).FirstOrDefault();
        public static string Verdict(OutcomeResult outcome, int version = CurrentProcedureScoringVersion) =>
            IsAutomated(outcome, version) ? AutomaticVerdict(outcome, version) :
            RequiresApprovedVerdict(outcome, version) ? ApprovedAssessment(outcome)?.verdict ?? "untested" :
            EffectiveAssessment(outcome)?.verdict ?? "untested";
        public static float ExecutionCredit(OutcomeResult outcome) => Verdict(outcome) == "pass" ? 1 :
            Verdict(outcome) == "partial" ? EffectiveAssessment(outcome).credit : 0;
        public static string EvidenceLabel(OutcomeResult outcome, int version = CurrentProcedureScoringVersion) =>
            version >= 3 && HasVerifiedRequirement(outcome) ? "Automated · approved design requirement used for score" :
            RequiresApprovedVerdict(outcome, version) ? ApprovedAssessment(outcome) != null ?
                "Tester assessed · approved design requirement" : "Approved design requirement unverified" :
            IsAutomated(outcome, version) ?
            outcome.tracking == TrackingMode.NoCode ? "Automated · user-configured no-code check" : "Automated · discovered adapter" :
            EffectiveAssessment(outcome) != null ? "Tester assessed · manual evidence" : "Untested · no verified evidence";
        public static (int automated, int manual, int untested) Coverage(Capture report)
        {
            int version = report.proceduralScoringVersion;
            int automated = report.outcomes.Count(item => IsAutomated(item, version));
            int manual = report.outcomes.Count(item => !IsAutomated(item, version) &&
                (RequiresApprovedVerdict(item, version) ? ApprovedAssessment(item) : EffectiveAssessment(item)) != null);
            return (automated, manual, report.outcomes.Count - automated - manual);
        }

        public static (int approved, int verified) ApprovedRequirementCoverage(Capture capture) =>
            (capture.outcomes.Count(item => item.approvedRequirement?.IsApproved == true),
                capture.outcomes.Count(item => HasVerifiedRequirement(item) || ApprovedAssessment(item) != null));

        private static TesterAssessment ApprovedAssessment(OutcomeResult outcome) =>
            !HasVerifiedRequirement(outcome) && outcome.approvedRequirement?.IsApproved == true && outcome.approvedRequirement.useConfiguredVerification
                ? EffectiveAssessment(outcome) : null;

        [Serializable]
        private sealed class ProcedureSnapshot
        {
            public OutcomeCheck[] checks;
        }

        public static bool SameApprovedRequirements(string first, string second)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second)) return false;
            string[] ApprovedChecks(string json) => (JsonUtility.FromJson<ProcedureSnapshot>(json)?.checks ?? Array.Empty<OutcomeCheck>())
                .Where(item => item?.approvedRequirement?.IsApproved == true).Select(item => JsonUtility.ToJson(item))
                .OrderBy(snapshot => snapshot, StringComparer.Ordinal).ToArray();
            try { return ApprovedChecks(first).SequenceEqual(ApprovedChecks(second)); }
            catch (ArgumentException) { return false; }
        }

        public sealed partial class Capture
        {
            public bool UsesCurrentPolicy => scoringPolicy == MeasurementManifest.CurrentScoringModel;

            public ScoredCheck QualityFor(bool currentPolicy) => currentPolicy
                ? approvedQuality ?? ScoreApprovedRequirements(this) : procedural;

            public ScoredCheck ScoreInteraction(bool currentPolicy) => TesterInteractionCapture.Score(
                testerInteractionObservations, currentPolicy && string.IsNullOrEmpty(interactionApprovalJson) ? null : testerInteractionRoutes,
                missingTesterInteractionRoutes, currentPolicy);

#if UNITY_EDITOR
            public bool CanCombineInteraction(ProjectTimingProbe.ProjectRun run) => testerInteractionObservations != null &&
                (run?.result?.UsesCurrentPolicy != true || !string.IsNullOrEmpty(interactionApprovalJson) &&
                    interactionApprovalJson == run.interactionApprovalJson);
#endif
        }

        private static ScoredCheck ScoreApprovedRequirements(Capture capture)
        {
            var approved = capture.outcomes.Where(item => item.approvedRequirement?.IsApproved == true).ToArray();
            var assessments = approved.Select(item => (requirement: item, manual: ApprovedAssessment(item))).ToArray();
            int automated = approved.Count(HasVerifiedRequirement);
            int manual = assessments.Count(item => item.manual != null);
            int reviewed = automated + manual;
            float credit = approved.Count(item => item.requirementVerdict == "pass") +
                assessments.Where(item => item.manual != null).Sum(item => item.manual.credit);
            var discovery = Coverage(capture);
            var result = new ScoredCheck("Approved gameplay requirements produce their specified outcomes.")
            {
                observed = approved.Length == 0 ? "Approve gameplay requirements before scoring." :
                    "At least one approved gameplay requirement still needs a verdict.",
                verificationCoverage = $"{reviewed}/{approved.Length} approved requirements adjudicated · " +
                    $"{discovery.automated + discovery.manual}/{capture.outcomes.Count} tracked outcomes assessed",
                evidenceConfidence = reviewed == 0 ? "No qualifying requirement evidence" :
                    $"{automated} automated predicate verdict(s) · {manual} named tester assessment(s)",
                observations = assessments.Select(item => new ReportObservation(
                    $"{item.requirement.description} · {item.requirement.approvedRequirement.criteria} · " +
                    (item.manual == null ? item.requirement.requirementEvidence : $"{item.manual.tester} · {item.manual.notes}"),
                    item.manual?.verdict ?? Verdict(item.requirement))).ToArray()
            };
            result.confirmedFailure = assessments.Any(item =>
                item.requirement.requirementVerdict == "fail" ||
                (item.manual != null && item.manual.credit < 1));
            if (approved.Length > 0 && reviewed == approved.Length)
                result.Record(credit == approved.Length, credit / approved.Length,
                    $"{credit:G}/{approved.Length} credit across approved gameplay requirements.");
            return result;
        }

        // Returns a new session; never modifies automatic verdicts, original attempt snapshots or project assets.
        public static Capture Assess(Capture capture, int attemptNumber, int outcomeIndex, string tester,
            string verdict, float partialCredit, string notes, string evidence)
        {
            if (capture == null || capture.attempts == null || capture.attempts.Count == 0)
                throw new ArgumentException("Choose an outcome from a completed capture attempt.");
            var copy = JsonUtility.FromJson<Capture>(JsonUtility.ToJson(capture));
            var attempt = copy.attempts.Single(item => item.number == attemptNumber);
            var attemptReport = JsonUtility.FromJson<Capture>(attempt.evidenceJson);
            if (outcomeIndex < 0 || outcomeIndex >= attemptReport.outcomes.Count) throw new ArgumentOutOfRangeException(nameof(outcomeIndex));
            var outcome = attemptReport.outcomes[outcomeIndex];
            if (IsAutomated(outcome) || outcome.tracking != TrackingMode.Tester || string.IsNullOrWhiteSpace(outcome.acceptanceCriteria))
                throw new ArgumentException("Only a tester-assessment definition with acceptance criteria and no automatic verdict can be assessed.");
            var assessment = new TesterAssessment { id = Guid.NewGuid().ToString("N"), tester = tester?.Trim(), notes = notes?.Trim(),
                verdict = verdict, credit = verdict == "pass" ? 1 : verdict == "fail" ? 0 : partialCredit, evidence = evidence?.Trim(),
                recordedUtc = DateTime.UtcNow.ToString("O"), captureSession = capture.capturedUtc, attempt = attemptNumber };
            if (!ValidAssessment(assessment)) throw new ArgumentException("Enter tester name and observation notes; Partial credit must be above 0 and below 100%.");
            outcome.assessments ??= new List<TesterAssessment>();
            outcome.assessments.Add(assessment);
            Score(attemptReport, attemptReport.outcomes.Count);
            attempt.evidenceJson = JsonUtility.ToJson(attemptReport);
            var result = GameplayCaptureHistory.Combine(copy.attempts);
            result.interruption = capture.interruption;
            result.scoringPolicy = capture.scoringPolicy;
            result.interactionApprovalJson = copy.interactionApprovalJson;
            result.testerInteractionObservations = copy.testerInteractionObservations;
            result.testerInteractionRoutes = copy.testerInteractionRoutes;
            result.missingTesterInteractionRoutes = copy.missingTesterInteractionRoutes;
            return result;
        }

        private Func<bool> ResolveNoCodeReader(OutcomeCheck check, bool configurationOnly = false)
        {
            Func<bool> Compare(Func<object> actual, Func<object, bool> matches) => () =>
            {
                object value = actual();
                string binding = check.noCodeState == NoCodeState.ComponentEnabled ? check.component + ".enabled" :
                    check.noCodeState == NoCodeState.ObjectActive ? check.targetPath + ".activeInHierarchy" : check.member;
                if (!configurationOnly) report.outcomes[Array.IndexOf(checks, check)].observedState = $"{check.noCodeState} · {binding}: {value}";
                return matches(value);
            };
            var target = ProcedureSceneBindings.Resolve(scene, check.targetBinding, check.targetPath);
            if (target == null) return null;
            if (check.noCodeState == NoCodeState.ObjectActive) return Compare(() => target.activeInHierarchy, value => (bool)value == check.expected);
            var owners = target.GetComponents<Component>().Where(item => item != null &&
                (item.GetType().Name == check.component || item.GetType().FullName == check.component)).ToArray();
            if (owners.Length != 1) return null;
            var owner = owners[0];
            if (check.noCodeState == NoCodeState.ComponentEnabled)
            {
                if (owner is Behaviour behaviour) return Compare(() => behaviour.enabled, value => (bool)value == check.expected);
                if (owner is Collider collider) return Compare(() => collider.enabled, value => (bool)value == check.expected);
                if (owner is Renderer renderer) return Compare(() => renderer.enabled, value => (bool)value == check.expected);
                return null;
            }
            if (check.noCodeState == NoCodeState.AnimatorState)
            {
                if (!(owner is Animator animator) || animator.runtimeAnimatorController == null || string.IsNullOrWhiteSpace(check.member)) return null;
                return Compare(() => animator.isActiveAndEnabled && animator.GetCurrentAnimatorStateInfo(0).IsName(check.member), value => (bool)value);
            }
            var field = owner.GetType().GetField(check.member ?? "", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (check.noCodeState == NoCodeState.BooleanField)
                return field?.FieldType == typeof(bool) ? Compare(() => field.GetValue(owner), value => (bool)value == check.expected) : (Func<bool>)null;
            if (field?.FieldType != typeof(int)) return null;
            return Compare(() => field.GetValue(owner), value => check.noCodeState == NoCodeState.IntegerEquals ? (int)value == check.expectedNumber :
                check.noCodeState == NoCodeState.IntegerAtLeast ? (int)value >= check.expectedNumber : (int)value <= check.expectedNumber);
        }
    }
}
