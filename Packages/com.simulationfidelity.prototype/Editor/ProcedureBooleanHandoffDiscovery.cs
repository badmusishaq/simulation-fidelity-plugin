using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;

namespace SimulationFidelity
{
    internal sealed partial class InteractionDiscovery
    {
        // This adapter follows actual persistent receiver bindings, never names such as Door or Pad.
        internal IEnumerable<GameplayProcedureTrace.OutcomeCheck> GenerateEventOutcomeChecks()
        {
            foreach (var owner in scriptsByType.SelectMany(group => group))
            foreach (var field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!(field.GetValue(owner) is UnityEvent signal) || field.IsNotSerialized ||
                    !field.IsPublic && !field.IsDefined(typeof(SerializeField), false)) continue;
                string trigger = $"{AnimationUtility.CalculateTransformPath(owner.transform, null)} · {owner.GetType().Name}.{field.Name}";
                var serialized = new SerializedObject(owner);
                var calls = serialized.FindProperty(field.Name)?.FindPropertyRelative("m_PersistentCalls.m_Calls");
                for (int i = 0; i < signal.GetPersistentEventCount(); i++)
                {
                    if (signal.GetPersistentListenerState(i) == UnityEventCallState.Off || !(signal.GetPersistentTarget(i) is MonoBehaviour receiver)) continue;
                    var script = MonoScript.FromMonoBehaviour(receiver);
                    if (!SupportedSource(script)) continue;
                    string method = signal.GetPersistentMethodName(i);
                    bool? argument = null;
                    var call = calls != null && i < calls.arraySize ? calls.GetArrayElementAtIndex(i) : null;
                    if (call?.FindPropertyRelative("m_Mode")?.intValue == 6)
                        argument = call.FindPropertyRelative("m_Arguments.m_BoolArgument").boolValue;
                    var check = InferBooleanReceiver(receiver, method, script.text, argument);
                    if (check == null) continue;
                    check.trigger = trigger;
                    check.triggerBinding = ProcedureBindingAuthoring.Id(owner.gameObject);
                    check.triggerMember = field.DeclaringType.FullName + "." + field.Name;
                    check.discoveryId = "Event outcome · " + trigger + " → " + check.targetPath + " · " + check.component + "." + check.member;
                    check.sourceEvidence = $"{AssetDatabase.GetAssetPath(script)} · persistent receiver {receiver.GetType().Name}.{method} · {check.sourceEvidence}";
                    yield return check;
                    if (!check.animatorParameter)
                    {
                        foreach (var actor in receiver.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                            .Where(node => node.gameObject.tag != "Untagged" && node.GetComponentsInChildren<Collider>(true).Length > 0))
                        {
                            var approach = InferTimedApproach(receiver, script.text, check, AnimationUtility.CalculateTransformPath(actor, null));
                            if (approach != null) yield return approach;
                        }
                    }
                }
            }
        }

        internal static GameplayProcedureTrace.OutcomeCheck InferBooleanReceiver(MonoBehaviour owner, string method, string source, bool? argument)
        {
            // Mask comments without changing offsets or allowing commented statements to become evidence.
            source = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\r\n]*", match => new string(' ', match.Length));
            var declarations = Regex.Matches(source, @"\bvoid\s+" + Regex.Escape(method) + @"\s*\(\s*(?:bool\s+(?<arg>\w+))?\s*\)\s*\{").Cast<Match>().ToArray();
            if (declarations.Length != 1) return null;
            var declaration = declarations[0];
            string body = Body(source, declaration.Index + declaration.Length);
            if (body == null) return null;
            var assignment = Regex.Match(body, @"^\s*(?:this\.)?(?<field>\w+)\s*=\s*(?<value>true|false)\s*;\s*$");
            string path = AnimationUtility.CalculateTransformPath(owner.transform, null);
            var check = new GameplayProcedureTrace.OutcomeCheck { targetPath = path, targetBinding = ProcedureBindingAuthoring.Id(owner.gameObject), component = owner.GetType().FullName,
                seconds = 0, expectationReviewed = true,
                participants = new[] { new GameplayProcedureTrace.Participant { path = path, binding = ProcedureBindingAuthoring.Id(owner.gameObject), requiredComponents = owner.GetType().FullName } } };
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            if (assignment.Success && owner.GetType().GetField(assignment.Groups["field"].Value, fields)?.FieldType == typeof(bool))
            {
                check.member = assignment.Groups["field"].Value;
                check.expected = assignment.Groups["value"].Value == "true";
                check.sourceEvidence = "Flat Boolean assignment: " + assignment.Value.Trim() + ". This verifies the field, not an animation or downstream action.";
                return check;
            }
            // Bounded supported setter: optional single Boolean guard, then exactly one Animator.SetBool.
            var guard = Regex.Match(body, @"^\s*if\s*\(\s*(?<neg>!)?\s*(?<field>\w+)\s*\)\s*\{(?<body>[^{}]*)\}\s*$");
            if (!guard.Success)
                guard = Regex.Match(body, @"^\s*if\s*\(\s*(?<neg>!)?\s*(?<field>\w+)\s*\)\s*(?<body>[^{};]+;)\s*$");
            if (guard.Success)
            {
                string member = guard.Groups["field"].Value;
                if (owner.GetType().GetField(member, fields)?.FieldType != typeof(bool)) return null;
                check.eventGuardPath = path; check.eventGuardBinding = ProcedureBindingAuthoring.Id(owner.gameObject); check.eventGuardComponent = owner.GetType().FullName;
                check.eventGuardMember = member; check.eventGuardExpected = !guard.Groups["neg"].Success;
                body = guard.Groups["body"].Value;
            }
            var setter = Regex.Match(body, @"^\s*(?<animator>\w+)\.SetBool\s*\(\s*""(?<parameter>[^""\\]+)""\s*,\s*(?<value>\w+)\s*\)\s*;\s*$");
            if (!setter.Success) return null;
            var animator = owner.GetType().GetField(setter.Groups["animator"].Value, fields)?.GetValue(owner) as Animator;
            if (animator == null) return null;
            string value = setter.Groups["value"].Value;
            bool expected;
            if (value == "true" || value == "false") expected = value == "true";
            else if (declaration.Groups["arg"].Value == value && argument.HasValue) expected = argument.Value;
            else return null;
            check.targetPath = AnimationUtility.CalculateTransformPath(animator.transform, null);
            check.targetBinding = ProcedureBindingAuthoring.Id(animator.gameObject);
            check.component = typeof(Animator).FullName; check.animatorParameter = true;
            check.member = setter.Groups["parameter"].Value; check.expected = expected;
            check.sourceEvidence = $"Animator Boolean setter {setter.Value.Trim()}" +
                (guard.Success ? $" gated by {path}.{check.eventGuardMember} = {check.eventGuardExpected}." : ".") +
                " Event invocation and state are separate evidence; no event alone certifies the state.";
            return check;
        }
    }
}
