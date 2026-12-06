using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SimulationFidelity
{
    internal sealed partial class InteractionDiscovery
    {
        private GameplayProcedureTrace.OutcomeCheck DiscoverRepetition(MonoBehaviour owner, string source, GameplayProcedureTrace.OutcomeCheck handoff)
        {
            if (!handoff.expectationReviewed || string.IsNullOrEmpty(handoff.completionMethod)) return null;
            string name = handoff.completionMethod.Split(new[]{"::"}, StringSplitOptions.None).Last();
            string masked = MaskCommentsAndStrings(source);
            var method = Regex.Match(masked, @"\bvoid\s+" + Regex.Escape(name) + @"\s*\(\s*\)\s*\{");
            string body = method.Success ? Body(source, method.Index + method.Length) : null;
            if (body == null) return null;
            if (!ProcedureRepetitionPattern.TryParse(handoff.member, body, out var rule))
            {
                if (!Regex.IsMatch(MaskCommentsAndStrings(body), @"\bif\s*\(\s*" + Regex.Escape(handoff.member) + @"\b")) return null;
                var unsupported = JsonUtility.FromJson<GameplayProcedureTrace.OutcomeCheck>(JsonUtility.ToJson(handoff));
                unsupported.tracking = TrackingMode.NeedsReview; unsupported.expectationReviewed = false;
                unsupported.trigger = unsupported.discoveryId = $"{handoff.targetPath} · {owner.GetType().Name}.{name} · repetition threshold and state transition";
                unsupported.sourceEvidence += " Counter threshold candidate found at completion, but its expression or branch side effects are unsupported. Configure no-code tracking or tester assessment; automatic verification is untested.";
                return unsupported;
            }
            var state = owner.GetType().GetField(rule.stateMember, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (state?.FieldType != typeof(bool)) return null;
            if (!string.IsNullOrEmpty(rule.thresholdMember))
            {
                var field = owner.GetType().GetField(rule.thresholdMember, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                // Read authored data only, never execute project properties or static initializers.
                if (field?.FieldType != typeof(int) || field.IsStatic && !field.IsLiteral) return null;
                rule.threshold = (int)(field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(owner));
            }
            rule.delta = handoff.observedDirection; rule.boundaryMethod = handoff.completionMethod;
            var result = JsonUtility.FromJson<GameplayProcedureTrace.OutcomeCheck>(JsonUtility.ToJson(handoff));
            result.repetition = rule; result.completionMethod = result.animationStates = result.completionAnimationStates = null;
            result.trigger = $"{handoff.targetPath} · {owner.GetType().Name}.{name} · repetition threshold and state transition";
            result.discoveryId = result.trigger;
            int line = source.Take(method.Index).Count(character => character == '\n') + 1;
            result.sourceEvidence += $" · Completion rule at line {line}: {rule.Expectation(handoff.member)} Read from the authored script/serialized threshold, not a project preset. Supported bounded adapter; arbitrary expressions remain unsupported.";
            return result;
        }
    }
}
