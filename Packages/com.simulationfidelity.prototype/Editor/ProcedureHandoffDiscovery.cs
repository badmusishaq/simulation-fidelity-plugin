using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    internal sealed partial class InteractionDiscovery
    {
        private static string Body(string source, int start)
        {
            string masked = MaskCommentsAndStrings(source);
            int end = start, depth = 1;
            while (end < source.Length && depth > 0) { if (masked[end] == '{') depth++; if (masked[end] == '}') depth--; end++; }
            return depth == 0 ? source.Substring(start, end - start - 1) : null;
        }

        private static string[] PlayedStates(string source) => Regex.Matches(source, @"\b\w+\.Play\s*\(\s*""(?<state>[^""]+)""\s*\)")
            .Cast<Match>().Select(match => match.Groups["state"].Value).Distinct().ToArray();

        // Deliberately bounded patterns. Never evaluate project expressions or invoke project methods in Edit Mode.
        private void ExtendProcedure(MonoBehaviour owner, string source, int changeIndex, GameplayProcedureTrace.OutcomeCheck check)
        {
            string clean = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\r\n]*", match => new string(' ', match.Length));
            var contact = Regex.Match(clean, @"\bvoid\s+OnTriggerEnter2D\s*\(\s*Collider2D\s+(?<other>\w+)\s*\)\s*\{");
            if (contact.Success)
            {
                int start = contact.Index + contact.Length;
                string body = Body(clean, start);
                if (body != null && changeIndex >= start && changeIndex < start + body.Length)
                {
                    string prefix = clean.Substring(start, changeIndex - start);
                    var guarded = Regex.Match(prefix, @"^\s*if\s*\(\s*(?<neg>!)?\s*(?<guard>\w+)\s*\)\s*\{\s*if\s*\(\s*" +
                        Regex.Escape(contact.Groups["other"].Value) + @"\.tag\s*==\s*(?<tag>""[^""]+""|[\w.]+)\s*\)\s*\{\s*$");
                    if (guarded.Success && owner.GetType().GetField(guarded.Groups["guard"].Value,
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.FieldType == typeof(bool))
                    {
                        // Reuse the literal/static-literal resolver, with a synthetic flat body only for parsing.
                        var resolved = SimpleTrigger2D(owner, "void OnTriggerEnter2D(Collider2D other) { if (other.tag == " +
                            guarded.Groups["tag"].Value + ") { " + check.member + "--; } }");
                        if (resolved.tag != null)
                        {
                            check.contactTag = resolved.tag;
                            check.methodGuard = guarded.Groups["guard"].Value;
                            check.methodGuardExpected = !guarded.Groups["neg"].Success;
                            check.methodTrigger = owner.GetType().FullName + "::OnTriggerEnter2D";
                            check.trigger = $"{check.targetPath} · {owner.GetType().Name}.OnTriggerEnter2D · tag {resolved.tag} · guard {check.methodGuard}";
                            check.expectationReviewed = true;
                            check.sourceEvidence += " · Supported boolean-guarded contact; guard and contact argument observed at callback entry.";
                            DiscoverTerminalHandoff(owner, body, check);
                        }
                    }
                }
            }
            foreach (Match coroutine in Regex.Matches(clean, @"\bIEnumerator\s+(?<name>\w+)\s*\(\s*\)\s*\{"))
            {
                int start = coroutine.Index + coroutine.Length;
                string body = Body(clean, start);
                if (body == null || changeIndex < start || changeIndex >= start + body.Length) continue;
                string prefix = clean.Substring(start, changeIndex - start);
                // One wait followed only by simple boolean assignments before the integer mutation.
                if (!Regex.IsMatch(prefix, @"^\s*yield\s+return\s+new\s+WaitForSeconds\s*\([^;]+\)\s*;\s*(?:\w+\s*=\s*(?:true|false)\s*;\s*)*$")) continue;
                var animator = owner.GetComponent<Animator>();
                if (animator?.runtimeAnimatorController == null) continue;
                string[] states = PlayedStates(body);
                if (states.Length == 0) continue;
                var clips = animator.runtimeAnimatorController.animationClips.Distinct().ToArray();
                var callbacks = clips.Where(clip => states.Contains(clip.name)).SelectMany(AnimationUtility.GetAnimationEvents)
                    .Where(item => item.time >= .9f * clips.Where(clip => states.Contains(clip.name)).Select(clip => clip.length).DefaultIfEmpty(float.MaxValue).Min())
                    .Select(item => item.functionName).Distinct().ToArray();
                if (callbacks.Length != 1) continue;
                var declaration = Regex.Match(clean, @"\bvoid\s+" + Regex.Escape(callbacks[0]) + @"\s*\(\s*\)\s*\{");
                if (!declaration.Success) continue;
                string completion = Body(clean, declaration.Index + declaration.Length);
                string[] finalStates = completion == null ? Array.Empty<string>() : PlayedStates(completion);
                if (finalStates.Length == 0) continue;
                check.methodTrigger = owner.GetType().FullName + "::" + coroutine.Groups["name"].Value + "#step";
                check.trigger = $"{check.targetPath} · {owner.GetType().Name}.{coroutine.Groups["name"].Value} · resumed coroutine step";
                check.animationStates = string.Join("|", states);
                check.completionMethod = owner.GetType().FullName + "::" + callbacks[0];
                check.completionAnimationStates = string.Join("|", finalStates);
                check.expectationReviewed = true;
                check.seconds = 10;
                check.sourceEvidence += $" · WaitForSeconds → {check.member} transition → animation {check.animationStates} → authored clip event {callbacks[0]} → {check.completionAnimationStates}.";
            }
        }

        private static void DiscoverTerminalHandoff(MonoBehaviour owner, string body, GameplayProcedureTrace.OutcomeCheck check)
        {
            var terminal = Regex.Match(body, @"if\s*\(\s*" + Regex.Escape(check.member) + @"\s*==\s*(?<value>-?\d+)\s*\)\s*\{\s*GetComponent\s*<\s*(?<type>\w+)\s*>\s*\(\s*\)\s*\.\s*(?<method>\w+)\s*\(\s*\)\s*;\s*\w+\.Play\s*\(\s*""(?<state>[^""]+)""\s*\)\s*;\s*\}");
            if (!terminal.Success) return;
            var receivers = owner.GetComponents<MonoBehaviour>().Where(item => item != null && item.GetType().Name == terminal.Groups["type"].Value).ToArray();
            if (receivers.Length != 1) return;
            var script = MonoScript.FromMonoBehaviour(receivers[0]);
            var method = Regex.Match(script.text, @"\bvoid\s+" + Regex.Escape(terminal.Groups["method"].Value) + @"\s*\(\s*\)\s*\{");
            string methodBody = method.Success ? Body(script.text, method.Index + method.Length) : null;
            if (methodBody == null || !Regex.IsMatch(methodBody, @"\benabled\s*=\s*false\s*;")) return;
            check.terminalHandoff = true;
            check.terminalValue = int.Parse(terminal.Groups["value"].Value);
            check.terminalAnimation = terminal.Groups["state"].Value;
            check.terminalDisabledComponent = receivers[0].GetType().FullName;
            check.sourceEvidence += $" · At {check.member} == {check.terminalValue}, require {check.terminalAnimation} and disabled {check.terminalDisabledComponent}.";
        }
    }
}
