using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEditor;

namespace SimulationFidelity
{
    internal sealed partial class InteractionDiscovery
    {
        // Bounded source pattern: a Boolean guard, tag-filtered 3D stay, elapsed-time threshold,
        // then a single guarded Boolean Animator setter. Other control flow remains review-only.
        internal static GameplayProcedureTrace.OutcomeCheck InferTimedApproach(MonoBehaviour owner, string source,
            GameplayProcedureTrace.OutcomeCheck stateChange, string actorPath = null)
        {
            source = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\r\n]*", match => new string(' ', match.Length));
            foreach (Match method in Regex.Matches(source, @"\bvoid\s+(?<name>\w+)\s*\(\s*bool\s+\w+\s*\)\s*\{"))
            {
                var setter = InferBooleanReceiver(owner, method.Groups["name"].Value, source, true);
                if (setter == null || !setter.animatorParameter || setter.eventGuardMember != stateChange.member ||
                    setter.eventGuardExpected != stateChange.expected) continue;
                var callback = Regex.Match(source, @"\bvoid\s+OnTriggerStay\s*\(\s*Collider\s+(?<actor>\w+)\s*\)\s*\{");
                if (!callback.Success) continue;
                string body = Body(source, callback.Index + callback.Length);
                if (body == null) continue;
                string field = Regex.Escape(stateChange.member), actor = Regex.Escape(callback.Groups["actor"].Value);
                // Guard must explicitly reject the opposite state; do not infer from object names.
                string blocked = stateChange.expected ? "!" : "";
                var pattern = @"^\s*if\s*\(\s*" + blocked + field + @"\s*\)\s*return\s*;\s*" +
                    @"if\s*\(\s*!\s*" + actor + @"\.CompareTag\s*\(\s*""(?<tag>[^""\\]+)""\s*\)\s*\)\s*return\s*;\s*" +
                    @"(?<timer>\w+)\s*\+=\s*Time\.deltaTime\s*;\s*if\s*\(\s*\k<timer>\s*>=\s*(?<limit>\w+)\s*\)\s*\{\s*" +
                    @"\k<timer>\s*=\s*\k<limit>\s*;\s*" + Regex.Escape(method.Groups["name"].Value) + @"\s*\(\s*true\s*\)\s*;\s*\}\s*$";
                var timing = Regex.Match(body, pattern);
                if (!timing.Success) continue;
                string limit = timing.Groups["limit"].Value;
                var literal = Regex.Match(source, @"\bconst\s+float\s+" + Regex.Escape(limit) + @"\s*=\s*(?<value>\d+(?:\.\d+)?)f?\s*;");
                if (!literal.Success || !float.TryParse(literal.Groups["value"].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float delay) || delay < 0 || delay > 118) continue;
                string tag = timing.Groups["tag"].Value;
                var actors = owner.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Where(node => node.gameObject.tag == tag && node.GetComponentsInChildren<Collider>(true).Length > 0 &&
                        (actorPath == null || AnimationUtility.CalculateTransformPath(node, null) == actorPath)).ToArray();
                if (actors.Length != 1 || !owner.GetComponents<Collider>().Any(collider => collider.isTrigger)) continue;
                setter.trigger = stateChange.trigger;
                setter.triggerBinding = stateChange.triggerBinding;
                setter.triggerMember = stateChange.triggerMember;
                setter.approachActorBinding = ProcedureBindingAuthoring.Id(actors[0].gameObject);
                setter.approachTriggerBinding = ProcedureBindingAuthoring.Id(owner.gameObject);
                setter.eventGuardPath = null; setter.eventGuardBinding = null; setter.eventGuardComponent = null; setter.eventGuardMember = null;
                setter.approachActorPath = AnimationUtility.CalculateTransformPath(actors[0], null);
                setter.approachTriggerPath = AnimationUtility.CalculateTransformPath(owner.transform, null);
                setter.seconds = delay + 1; setter.requireTransition = true;
                setter.discoveryId = "Event outcome · " + setter.trigger + " → " + setter.targetPath + " · " + setter.component + "." + setter.member + " · actor " + setter.approachActorPath;
                setter.sourceEvidence = $"{stateChange.sourceEvidence} → OnTriggerStay(Collider), tag {tag}, guard {stateChange.member} = {stateChange.expected}, {limit} = {delay}s → {method.Groups["name"].Value}(true) → {setter.component}.{setter.member}. Requires a fresh collider approach and a new state transition; unlocking alone cannot pass this outcome.";
                return setter;
            }
            return null;
        }
    }
}
