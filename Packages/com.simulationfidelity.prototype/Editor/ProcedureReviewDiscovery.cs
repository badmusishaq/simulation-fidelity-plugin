using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    internal sealed partial class InteractionDiscovery
    {
        private IEnumerable<GameplayProcedureTrace.OutcomeCheck> GenerateReviewCandidates(List<GameplayProcedureTrace.OutcomeCheck> supported)
        {
            foreach (var owner in scriptsByType.SelectMany(group => group))
            {
                var script = MonoScript.FromMonoBehaviour(owner);
                if (!SupportedSource(script)) continue;
                string source = script.text, masked = MaskCommentsAndStrings(source);
                string path = AnimationUtility.CalculateTransformPath(owner.transform, null);
                string binding = ProcedureBindingAuthoring.Id(owner.gameObject);
                foreach (Match declaration in Regex.Matches(masked, @"\b(?:void\s+(?<name>On(?:Trigger|Collision)(?:Enter|Stay|Exit)(?:2D)?)\s*\([^)]*\)|IEnumerator\s+(?<name>\w+)\s*\(\s*\))\s*\{"))
                {
                    string name = declaration.Groups["name"].Value;
                    if (supported.Any(check => (binding != null ? check.targetBinding == binding : check.targetPath == path) && check.component == owner.GetType().FullName &&
                        (check.trigger.Contains("." + name + " ·") || check.methodTrigger == owner.GetType().FullName + "::" + name ||
                         check.methodTrigger == owner.GetType().FullName + "::" + name + "#step"))) continue;
                    string body = Body(source, declaration.Index + declaration.Length);
                    if (body == null || !Regex.IsMatch(body, @"\b(SetActive|Play|GetComponent|Invoke|enabled|Instantiate|Destroy|StartCoroutine)\b|\b[A-Z]\w*\s*\(")) continue;
                    int line = source.Take(declaration.Index).Count(character => character == '\n') + 1;
                    string identity = path + " · " + owner.GetType().FullName + "." + name;
                    yield return new GameplayProcedureTrace.OutcomeCheck {
                        discoveryId = identity, trigger = "Review candidate · " + identity, targetPath = path, targetBinding = binding,
                        component = owner.GetType().FullName, member = name, tracking = TrackingMode.NeedsReview,
                        sourceEvidence = $"{AssetDatabase.GetAssetPath(script)} line {line} · {identity}. Callback/coroutine discovered; execution semantics require review. Source conditions and calls: " +
                            Regex.Replace(body.Trim(), @"\s+", " ") + ". This is source evidence, not proof of execution. Choose no-code tracking or a tester assessment and define acceptance criteria.",
                        participants = new[]{new GameplayProcedureTrace.Participant { path = path, binding = binding, requiredComponents = owner.GetType().FullName }} };
                }
            }
        }
    }
}
