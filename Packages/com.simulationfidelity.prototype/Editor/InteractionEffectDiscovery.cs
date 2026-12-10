using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    internal sealed partial class InteractionDiscovery
    {
        private sealed class Signal { public MonoBehaviour provider; public string member; public MovementReplay binding; }
        private static string Clean(string source)=>Regex.Replace(source,@"/\*[\s\S]*?\*/|//[^\r\n]*",m=>new string(' ',m.Length));
        private static string PathOf(Component c)=>AnimationUtility.CalculateTransformPath(c.transform,null);
        private static IEnumerable<FieldInfo> Fields(Type type)
        {for(var t=type;t!=null && t!=typeof(MonoBehaviour);t=t.BaseType)foreach(var f in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))yield return f;}
        internal InteractionEffect[] DiscoverInteractionEffects()
        {
            var owners=scriptsByType.SelectMany(g=>g).Where(o=>o.enabled && o.gameObject.activeInHierarchy && AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(o)).StartsWith("Assets/",StringComparison.Ordinal)).ToArray();
            var sources=owners.ToDictionary(o=>o,o=>Clean(MonoScript.FromMonoBehaviour(o).text));
            var scriptSources=AssetDatabase.FindAssets("t:MonoScript",new[]{"Assets"}).Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<MonoScript>)
                .Where(s=>s!=null && s.GetClass()!=null).GroupBy(s=>s.GetClass()).ToDictionary(g=>g.Key,g=>Clean(g.First().text));
            var outcomes=GenerateEventOutcomeChecks().Where(c=>c.animatorParameter || !string.IsNullOrEmpty(c.member)).ToArray();
            var result=new List<InteractionEffect>();
            var movementBindings=new HashSet<string>(owners.Where(o=>IsMover(o.transform)).SelectMany(o=>ForTarget(o.transform,PathOf(o))).Select(b=>b.input),StringComparer.OrdinalIgnoreCase);
            foreach(var provider in owners)
            {
                string source=sources[provider];
                var reads=DirectRead.Matches(source).Cast<Match>().Concat(LegacyRead.Matches(source).Cast<Match>()).OrderBy(m=>m.Index);
                foreach(var read in reads)
                {
                    bool direct=DirectRead.IsMatch(read.Value);string line=source.Substring(source.LastIndexOf('\n',read.Index)+1,read.Index-source.LastIndexOf('\n',read.Index)-1);
                    var assignment=Assignment.Match(line);string member=assignment.Success?assignment.Groups[1].Value:null;
                    IEnumerable<string> bindings;
                    if(direct)bindings=new[]{read.Groups[3].Success?"mouse "+read.Groups[3].Value:read.Groups[1].Success?KeyCodeName(read.Groups[1].Value):read.Groups[2].Value};
                    else bindings=legacyBindings[read.Groups[1].Value].Select(b=>b.input);
                    foreach(string input in bindings.Distinct())
                    {
                        var signal=new Signal {provider=provider,member=member,binding=Delivery(PathOf(provider),member??"Direct input",input)};
                        if(read.Value.Contains("KeyUp")||read.Value.Contains("ButtonUp"))signal.binding.responsePhase=InteractionResponsePhase.Release;
                        var found=new List<InteractionEffect>();
                        foreach(var consumer in owners)
                        {
                            string text=sources[consumer];
                            var prefixes=Fields(consumer.GetType()).Where(f=>f.FieldType==provider.GetType() &&
                                (ReferenceEquals(f.GetValue(consumer),provider) || f.GetValue(consumer)==null && owners.Count(o=>o.GetType()==provider.GetType())==1)).Select(f=>f.Name+".").ToList();
                            if(consumer==provider)prefixes.Add("");
                            foreach(string prefix in prefixes.Distinct())
                            {
                                string token=member==null ? read.Value : prefix+member;
                                if(!text.Contains(token))continue;
                                // Rotation adapter follows actual transform writes in the same method as the input use.
                                foreach(Match method in Regex.Matches(text,@"\bvoid\s+\w+\s*\([^)]*\)\s*\{"))
                                {
                                    string body=Body(text,method.Index+method.Length);if(body==null || !body.Contains(token))continue;
                                    foreach(Match rotation in Regex.Matches(body,@"\b(?<target>\w+)\.(?:Rotate\s*\(|localRotation\s*=|rotation\s*=)"))
                                    {
                                        string target=rotation.Groups["target"].Value;
                                        var transform=target=="transform"?consumer.transform:Fields(consumer.GetType()).FirstOrDefault(f=>f.Name==target)?.GetValue(consumer) as Transform;
                                        if(transform==null)continue;
                                        var rule=Rule(signal,consumer,InteractionEffectKind.Rotation,"rotation "+PathOf(transform));rule.ownerPath=PathOf(transform);rule.component=typeof(Transform).FullName;
                                        rule.localRotation=rotation.Value.Contains("localRotation");
                                        if(Regex.IsMatch(body,@"\.Rotate\s*\(\s*Vector3\.up\b"))rule.rotationAxis=Vector3.up;
                                        if(Regex.IsMatch(body,@"\.localRotation\s*=\s*Quaternion\.Euler\s*\(\s*\w+\s*,\s*0\s*,\s*0\s*\)"))rule.rotationAxis=Vector3.right;
                                        found.Add(rule);
                                    }
                                }
                                foreach(var branch in Branches(text).Where(b=>b.condition.Contains(token)))
                                {
                                    foreach(Match state in Regex.Matches(branch.body,@"\b(?<field>\w+)\s*=\s*new\s+(?<type>\w+)\s*\("))
                                    {
                                        string field=state.Groups["field"].Value;var f=Fields(consumer.GetType()).FirstOrDefault(x=>x.Name==field);
                                        var types=scriptSources.Keys.Where(t=>t.Name==state.Groups["type"].Value && f!=null && f.FieldType.IsAssignableFrom(t)).ToArray();if(types.Length!=1)continue;
                                        var rule=Rule(signal,consumer,InteractionEffectKind.ReferenceType,field+" = "+types[0].FullName);rule.member=field;rule.expectedType=types[0].FullName;found.Add(rule);
                                    }
                                    foreach(Match call in Regex.Matches(branch.body,@"\b(?<field>\w+)\.(?<method>\w+)\s*\(\s*(?<arg>\w*)\s*\)"))
                                    {
                                        string field=call.Groups["field"].Value,name=call.Groups["method"].Value,arg=call.Groups["arg"].Value;
                                        var receiver=Fields(consumer.GetType()).FirstOrDefault(f=>f.Name==field);if(receiver==null)continue;
                                        foreach(var implementation in scriptSources.Where(kv=>receiver.FieldType.IsAssignableFrom(kv.Key)))
                                        {
                                            var declaration=Regex.Match(implementation.Value,@"\bvoid\s+"+Regex.Escape(name)+@"\s*\([^)]*\)\s*\{");
                                            string body=declaration.Success?Body(implementation.Value,declaration.Index+declaration.Length):null;if(body==null)continue;
                                            var rule=Rule(signal,consumer,InteractionEffectKind.Unsupported,field+"."+name+" · "+implementation.Key.FullName);rule.member=field;rule.method=implementation.Key.FullName+"::"+name;
                                            if(Regex.IsMatch(body,@"\btransform\.SetParent\s*\(\s*null\s*\)"))rule.kind=InteractionEffectKind.Detachment;
                                            else if(Regex.IsMatch(body,@"\btransform\.SetParent\s*\(") && Fields(consumer.GetType()).FirstOrDefault(f=>f.Name==arg)?.GetValue(consumer) is Transform parent)
                                            {rule.kind=InteractionEffectKind.Attachment;rule.parentPath=PathOf(parent);}
                                            else if(Regex.IsMatch(body,@"\b(?:Instantiate\s*\(|\w+\.gameObject\.SetActive\s*\(\s*true\s*\))") && Regex.IsMatch(body,@"\b(?:AddForce|linearVelocity|velocity)\b"))rule.kind=InteractionEffectKind.SpawnOrActivation;
                                            if(rule.kind!=InteractionEffectKind.Unsupported){found.Add(rule);continue;}
                                            foreach(var concrete in owners.Where(o=>o.GetType()==implementation.Key))
                                            foreach(Match invoke in Regex.Matches(body,@"\b(?<event>\w+)\s*(?:\?\.|\.)\s*Invoke\s*\("))
                                            foreach(var outcome in outcomes.Where(o=>o.trigger==PathOf(concrete)+" · "+concrete.GetType().Name+"."+invoke.Groups["event"].Value))
                                            {
                                                var handoff=Rule(signal,consumer,InteractionEffectKind.EventOutcome,field+"."+name+" → "+outcome.targetPath+"."+outcome.member);
                                                handoff.member=field;handoff.method=rule.method;handoff.receiverPath=PathOf(concrete);handoff.outcome=outcome;found.Add(handoff);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        if(found.Count==0 && !movementBindings.Contains(input))
                        {var unsupported=Rule(signal,provider,InteractionEffectKind.Unsupported,"unresolved "+(member??read.Value));unsupported.reason="No supported input-to-gameplay-effect pattern was established; reading input alone is not a verified interaction.";found.Add(unsupported);}
                        result.AddRange(found);
                    }
                }
            }
            foreach(var candidate in InputDeliveryChecks())
            {
                if(movementBindings.Contains(candidate.input) || result.Any(r=>r.binding.BindingIdentity==candidate.BindingIdentity))continue;
                result.Add(new InteractionEffect {id=UnresolvedRouteId(candidate),binding=candidate,
                    kind=InteractionEffectKind.Unsupported,ownerPath=candidate.targetPath,reason="Binding was discovered but its gameplay effect is not supported by the current adapters.",
                    evidence=candidate.targetPath+" · "+candidate.name+" ← "+candidate.input});
            }
            return result.GroupBy(r=>r.id+"|"+r.binding.backend+"|"+r.binding.input).Select(g=>g.First()).ToArray();
        }
        private static InteractionEffect Rule(Signal signal,MonoBehaviour owner,InteractionEffectKind kind,string effect)=>new InteractionEffect {
            id=PathOf(owner)+" · "+effect,binding=JsonUtility.FromJson<MovementReplay>(JsonUtility.ToJson(signal.binding)),ownerPath=PathOf(owner),component=owner.GetType().FullName,kind=kind,
            evidence=AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(signal.provider))+" · "+signal.member+" ← "+signal.binding.input+" → "+AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(owner))+" · "+effect};
        private static IEnumerable<(string condition,string body)> Branches(string source)
        {
            foreach(Match start in Regex.Matches(source,@"\bif\s*\("))
            {
                int pos=start.Index+start.Length,depth=1,end=pos;for(;end<source.Length && depth>0;end++){if(source[end]=='(')depth++;if(source[end]==')')depth--;}
                if(depth!=0)continue;int brace=end;while(brace<source.Length && char.IsWhiteSpace(source[brace]))brace++;
                if(brace>=source.Length || source[brace]!='{')continue;string body=Body(source,brace+1);if(body!=null)yield return(source.Substring(pos,end-pos-1),body);
            }
        }
    }
}
