using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace SimulationFidelity
{
    public enum ThresholdComparison { Equal, AtLeast, Greater, AtMost, Less }
    [Serializable]
    public sealed class RepetitionRule
    {
        public bool enabled;
        public string boundaryMethod, stateMember, thresholdMember;
        public ThresholdComparison comparison;
        public int threshold = 1, resetValue, delta = 1, minimumCycles = 2;
        public bool flipScaleX;
        public string Expectation(string counter) => $"Repetition: {counter} changes by {delta}; at {comparison} {threshold} ({(string.IsNullOrEmpty(thresholdMember) ? "authored literal" : thresholdMember)}), reset to {resetValue}, toggle {stateMember}" +
            (flipScaleX ? " and reverse local X scale" : "") + $"; otherwise retain state. Verify {minimumCycles} complete cycles.";
        public bool Matches(int value) => comparison == ThresholdComparison.Equal ? value == threshold : comparison == ThresholdComparison.AtLeast ? value >= threshold :
            comparison == ThresholdComparison.Greater ? value > threshold : comparison == ThresholdComparison.AtMost ? value <= threshold : value < threshold;
    }

    // Pure evaluator: no project-name assumptions, gameplay invocation or writes to observed state.
    public sealed class RepetitionTracker
    {
        private readonly RepetitionRule rule;
        private int lastCounter;
        private bool pending, aligned;
        public int increments, boundaries, cycles, violations;
        public string lastDetail = "Waiting for an observed increment and completion boundary.";
        public string Status => violations > 0 ? "fail" : cycles >= rule.minimumCycles ? "pass" : "untested";
        public RepetitionTracker(RepetitionRule rule, int initialCounter) { this.rule = rule; lastCounter = initialCounter; aligned = initialCounter == rule.resetValue; }
        public void Reject(string reason) { violations++; lastDetail = reason; }
        public void Increment(int before, int after)
        {
            increments++;
            if (pending || before != lastCounter || (long)after - before != rule.delta) Reject($"Counter/order mismatch: {before} → {after}; expected one {rule.delta} change after {lastCounter}.");
            else lastDetail = $"Counter {before} → {after}; awaiting completion boundary.";
            pending = true; lastCounter = after;
        }
        public void Boundary(int before, int after, bool stateBefore, bool stateAfter, float scaleBefore = 1, float scaleAfter = 1)
        {
            boundaries++;
            bool threshold = rule.Matches(before);
            bool scale = !rule.flipScaleX || (Math.Abs(scaleBefore) > .00001f && Mathf.Approximately(scaleAfter, threshold ? -scaleBefore : scaleBefore));
            bool valid = pending && before == lastCounter && after == (threshold ? rule.resetValue : before) &&
                stateAfter == (threshold ? !stateBefore : stateBefore) && scale;
            if (!valid) Reject($"Boundary mismatch: counter {before} → {after}, state {stateBefore} → {stateAfter}, X scale {scaleBefore} → {scaleAfter}; threshold matched: {threshold}.");
            else
            {
                if (threshold) { if (aligned) cycles++; aligned = true; }
                lastDetail = $"Boundary verified: counter {before} → {after}, state {stateBefore} → {stateAfter}, X scale {scaleBefore} → {scaleAfter}; threshold matched: {threshold}.";
            }
            pending = false; lastCounter = after;
        }
        public string Summary => $"{cycles}/{rule.minimumCycles} complete cycles · {increments} increments · {boundaries} completion boundaries · {violations} violations. {lastDetail}";
    }

    public sealed partial class GameplayProcedureTrace
    {
        private sealed class RepetitionObservation
        {
            internal Component owner; internal FieldInfo counter, state, threshold;
            internal RepetitionTracker tracker, requirementTracker;
            internal readonly Dictionary<string, Stack<(int counter, bool state, float scale)>> entries = new Dictionary<string, Stack<(int, bool, float)>>();
        }
        private readonly Dictionary<OutcomeCheck, RepetitionObservation> repetitions = new Dictionary<OutcomeCheck, RepetitionObservation>();
        private IEnumerable<string> RepetitionIssues(OutcomeCheck check)
        {
            var rule = check.repetition; var target = DirectField(check);
            if (target.owner == null) { yield return "Repetition counter or unique component is missing"; yield break; }
            var state = target.owner.GetType().GetField(rule.stateMember ?? "", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (state?.FieldType != typeof(bool)) yield return "Repetition requires a readable boolean state field";
            if (!check.expectationReviewed || !ProcedureMethodEvents.HasHook(target.owner.GetType(), check.methodTrigger) ||
                !ProcedureMethodEvents.HasHook(target.owner.GetType(), rule.boundaryMethod))
                yield return "Repetition requires reviewed, instrumented increment and completion methods";
            if (rule.delta == 0 || rule.minimumCycles < 1 || rule.minimumCycles > 100 || !Enum.IsDefined(typeof(ThresholdComparison), rule.comparison)) yield return "Invalid repetition settings";
            if (!string.IsNullOrEmpty(rule.thresholdMember))
            {
                var threshold = ThresholdField(target.owner, rule.thresholdMember);
                if (threshold?.FieldType != typeof(int)) yield return "Authored threshold field is missing or unsupported";
            }
            foreach (var participant in check.participants ?? Array.Empty<Participant>())
                foreach (var issue in ParticipantIssues(participant)) yield return issue;
        }
        private static FieldInfo ThresholdField(Component owner, string member) => owner.GetType().GetField(member,
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private void StartRepetitions(IEnumerable<OutcomeCheck> candidates)
        {
            foreach (var check in candidates.Where(item => item.tracking == TrackingMode.Automatic && item.repetition?.enabled == true))
            {
                if (RepetitionIssues(check).Any()) continue;
                var target = DirectField(check); var rule = JsonUtility.FromJson<RepetitionRule>(JsonUtility.ToJson(check.repetition));
                var threshold = string.IsNullOrEmpty(rule.thresholdMember) ? null : ThresholdField(target.owner, rule.thresholdMember);
                if (threshold != null) rule.threshold = (int)threshold.GetValue(target.owner);
                repetitions[check] = new RepetitionObservation { owner = target.owner, counter = target.field, threshold = threshold,
                    state = target.owner.GetType().GetField(rule.stateMember, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic),
                    tracker = new RepetitionTracker(rule, (int)target.field.GetValue(target.owner)) };
                if (check.approvedRequirement?.IsApproved == true && check.approvedRequirement.verifyRepetitionThreshold)
                {
                    var designRule = JsonUtility.FromJson<RepetitionRule>(JsonUtility.ToJson(rule));
                    designRule.threshold = check.approvedRequirement.repetitionThreshold;
                    designRule.comparison = ThresholdComparison.Equal;
                    designRule.thresholdMember = null;
                    repetitions[check].requirementTracker = new RepetitionTracker(designRule, (int)target.field.GetValue(target.owner));
                }
                var result = report.outcomes[Array.IndexOf(checks, check)];
                result.expectedState = rule.Expectation(check.member);
                result.detail = "Waiting for complete repetition cycles; partial cycles remain untested.";
            }
        }
        private void ObserveRepetition(object receiver, string method, bool entering)
        {
            foreach (var pair in repetitions)
            {
                var check = pair.Key; var observation = pair.Value;
                if (!ReferenceEquals(receiver, observation.owner) || (method != check.methodTrigger && method != check.repetition.boundaryMethod)) continue;
                var tracker = observation.tracker;
                if (entering)
                {
                    if (!observation.entries.TryGetValue(method, out var stack)) observation.entries[method] = stack = new Stack<(int, bool, float)>();
                    stack.Push(((int)observation.counter.GetValue(receiver), (bool)observation.state.GetValue(receiver), observation.owner.transform.localScale.x));
                    continue;
                }
                if (!observation.entries.TryGetValue(method, out var entries) || entries.Count == 0) continue;
                var before = entries.Pop(); int after = (int)observation.counter.GetValue(receiver);
                if (!triggered.Contains(check))
                {
                    triggered.Add(check); int index = Array.IndexOf(checks, check);
                    if (graph[index].status != "pass") tracker.Reject("Prerequisite definition is invalid.");
                    foreach (string required in Prerequisites(check))
                        if (!checks.Where(item => item.stepId == required).Any(item => report.outcomes[Array.IndexOf(checks,item)].status == "pass"))
                        { tracker.Reject("Triggered before prerequisite " + required); report.orderViolations++; }
                }
                if (observation.threshold != null && (int)observation.threshold.GetValue(receiver) != check.repetition.threshold)
                    tracker.Reject("Authored threshold changed since discovery; refresh the definition before interpreting this capture.");
                if (method == check.methodTrigger)
                {
                    if (before.state != (bool)observation.state.GetValue(receiver) || check.repetition.flipScaleX && !Mathf.Approximately(before.scale, observation.owner.transform.localScale.x))
                        tracker.Reject("State or scale changed during increment instead of the authored completion boundary.");
                    tracker.Increment(before.counter, after);
                    observation.requirementTracker?.Increment(before.counter, after);
                }
                else
                {
                    bool state = (bool)observation.state.GetValue(receiver);
                    float scale = observation.owner.transform.localScale.x;
                    tracker.Boundary(before.counter, after, before.state, state, before.scale, scale);
                    observation.requirementTracker?.Boundary(before.counter, after, before.state, state, before.scale, scale);
                }
                var result = report.outcomes[Array.IndexOf(checks, check)];
                result.status = tracker.Status; result.observedState = tracker.Summary;
                result.detail = tracker.Summary + " Failure is retained even after later successful cycles.";
                Record(methodConnections[check], false, result.detail);
            }
        }
    }
}
