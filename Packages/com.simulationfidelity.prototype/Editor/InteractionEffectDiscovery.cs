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
        internal static void AttachDiscoveredResponseStates(IEnumerable<MovementReplay> checks,InteractionEffect[] effects)
        {
            foreach(var check in checks.Where(c=>c!=null&&c.expectation!=ReplayExpectation.InputDelivery))
            {
                var states=(check.responseStates??Array.Empty<InteractionStateRequirement>()).Where(s=>s!=null&&!s.discovered).ToList();
                if(check.responsePhase==InteractionResponsePhase.Press)
                foreach(var effect in effects??Array.Empty<InteractionEffect>())
                {
                    if(effect?.binding==null||effect.ownerPath!=check.targetPath||effect.binding.responsePhase!=check.responsePhase||
                        !string.Equals(TesterInteractionCapture.ControlPath(effect.binding),TesterInteractionCapture.ControlPath(check),StringComparison.OrdinalIgnoreCase)||
                        TesterInteractionCapture.ControlPath(check)==null||effect.binding.controlValue!=check.controlValue)continue;
                    InteractionStateRequirement state=null;
                    if(effect.kind==InteractionEffectKind.ReferenceType)
                        state=new InteractionStateRequirement {kind=InteractionStateKind.ReferenceType,expectedType=effect.expectedType};
                    if(effect.kind==InteractionEffectKind.SpeedModifier)
                        state=new InteractionStateRequirement {kind=InteractionStateKind.Number,expectedNumber=effect.expectedNumber};
                    if(state==null||string.IsNullOrEmpty(effect.member))continue;
                    state.targetPath=effect.ownerPath;state.component=effect.component;state.member=effect.member;state.evidence=effect.evidence;state.discovered=true;
                    if(!states.Any(s=>s.targetPath==state.targetPath&&s.component==state.component&&s.member==state.member))states.Add(state);
                }
                check.responseStates=states.ToArray();
            }
        }
        private static string Clean(string source)=>Regex.Replace(source,@"/\*[\s\S]*?\*/|//[^\r\n]*",m=>new string(' ',m.Length));
        private static string PathOf(Component c)=>AnimationUtility.CalculateTransformPath(c.transform,null);
        private static IEnumerable<(string method, string input, string body)> DirectKeyBranches(string source)
        {
            foreach (Match method in Regex.Matches(source, @"\bvoid\s+(\w+)\s*\(\s*\)\s*\{"))
            {
                string body = Body(source, method.Index + method.Length);
                if (body == null) continue;
                foreach (var branch in Branches(body))
                {
                    var key = Regex.Match(branch.condition, @"^\s*Input\s*\.\s*GetKey(?:Down)?\s*\(\s*KeyCode\.(\w+)\s*\)\s*$");
                    if (key.Success) yield return (method.Groups[1].Value, KeyCodeName(key.Groups[1].Value), branch.body);
                }
            }
        }

        private static bool WritesUpwardVelocity(MonoBehaviour owner, string source, string body)
        {
            var write = Regex.Match(body, @"\b(\w+)\.(velocity|linearVelocity)\s*=\s*new\s+Vector2\s*\(\s*\1\.\2\.x\s*,\s*(\w+)\s*\)");
            if (!write.Success || !owner.TryGetComponent<Rigidbody2D>(out _)) return false;
            string receiver = write.Groups[1].Value;
            var fields = Fields(owner.GetType()).ToArray();
            return fields.Any(f => f.Name == receiver && f.FieldType == typeof(Rigidbody2D)) &&
                Regex.IsMatch(source, @"\b" + Regex.Escape(receiver) + @"\s*=\s*GetComponent\s*<\s*Rigidbody2D\s*>\s*\(") &&
                fields.FirstOrDefault(f => f.Name == write.Groups[3].Value)?.GetValue(owner) is float impulse && impulse > 0;
        }

        private static InteractionEffect DirectSpawn(MonoBehaviour owner, Signal signal, string method, string body)
        {
            var spawn = Regex.Match(body, @"\b(\w+)\s*=\s*Instantiate\s*\(\s*(\w+)\s*,");
            if (!spawn.Success) return null;
            var prefab = Fields(owner.GetType()).FirstOrDefault(f => f.Name == spawn.Groups[2].Value)?.GetValue(owner) as GameObject;
            var read = Regex.Match(body.Substring(spawn.Index + spawn.Length), @"\b" + Regex.Escape(spawn.Groups[1].Value) + @"\.GetComponent\s*<\s*(\w+)\s*>");
            if (!prefab || !read.Success) return null;
            var marker = prefab.GetComponents<MonoBehaviour>().FirstOrDefault(c => c && c.GetType().Name == read.Groups[1].Value);
            if (!marker) return null;
            var rule = Rule(signal, owner, InteractionEffectKind.DirectProjectileSpawn, "Spawn " + marker.GetType().Name);
            rule.member = spawn.Groups[2].Value;
            rule.expectedType = marker.GetType().FullName;
            rule.method = owner.GetType().FullName + "::" + method;
            return rule;
        }
        private static IEnumerable<FieldInfo> Fields(Type type)
        {for(var t=type;t!=null && t!=typeof(MonoBehaviour);t=t.BaseType)foreach(var f in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))yield return f;}
        internal InteractionEffect[] DiscoverInteractionEffects()
        {
            var owners=scriptsByType.SelectMany(g=>g).Where(o=>o.enabled && o.gameObject.activeInHierarchy && SupportedSource(MonoScript.FromMonoBehaviour(o))).ToArray();
            var sources=owners.ToDictionary(o=>o,o=>Clean(MonoScript.FromMonoBehaviour(o).text));
            var scriptSources=AssetDatabase.FindAssets("t:MonoScript",new[]{"Assets","Packages"}).Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<MonoScript>)
                .Where(s=>s!=null && s.GetClass()!=null).GroupBy(s=>s.GetClass()).ToDictionary(g=>g.Key,g=>Clean(g.First().text));
            var outcomes=GenerateEventOutcomeChecks().Where(c=>c.animatorParameter || !string.IsNullOrEmpty(c.member)).ToArray();
            var result=new List<InteractionEffect>();
            var movementChecks=owners.Where(o=>IsMover(o.transform)).SelectMany(o=>ForTarget(o.transform,PathOf(o))).ToArray();
            var movementBindings=new HashSet<string>(movementChecks.Select(b=>b.input),StringComparer.OrdinalIgnoreCase);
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
                        if (direct)
                            foreach (var branch in DirectKeyBranches(source).Where(b => b.input == input))
                            {
                                var spawn = DirectSpawn(provider, signal, branch.method, branch.body);
                                if (spawn != null) found.Add(spawn);
                            }
                        var aliases=new List<string>();
                        var consumers=new List<string>();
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
                                if(consumer!=provider)consumers.Add(PathOf(consumer)+" · "+consumer.GetType().FullName);
                                if(!direct&&input.StartsWith("joystick ",StringComparison.OrdinalIgnoreCase)&&IsMover(consumer.transform))
                                {
                                    var alternatives=new HashSet<string>(legacyBindings[read.Groups[1].Value].Where(b=>!b.input.StartsWith("joystick ",StringComparison.OrdinalIgnoreCase)).Select(b=>b.input),StringComparer.OrdinalIgnoreCase);
                                    aliases.AddRange(movementChecks.Where(b=>b.targetPath==PathOf(consumer)&&alternatives.Contains(b.input)).Select(b=>b.GameplayRoute));
                                }
                                var modifier=InferSpeedModifier(consumer,text,token);
                                if(modifier!=null)
                                {
                                    var rule=Rule(signal,consumer,InteractionEffectKind.SpeedModifier,consumer.GetType().FullName+"."+modifier.Value.member+" speed modifier");
                                    rule.member=modifier.Value.member;rule.expectedNumber=modifier.Value.expected;
                                    rule.evidence+=$" · declared multiplier {rule.expectedNumber} feeds movement; requires steady pre-input speed and measured acceleration";
                                    found.Add(rule);
                                }
                                var queue=InferQueueDispatch(consumer,text,token);
                                if(queue!=null)
                                {
                                    var rule=Rule(signal,consumer,InteractionEffectKind.CollectionDispatch,consumer.GetType().FullName+"."+queue.Value.queue+" accepts "+queue.Value.type);
                                    rule.member=queue.Value.queue;rule.handoffMember=queue.Value.handoff;rule.expectedType=queue.Value.type;rule.method=queue.Value.method;
                                    rule.evidence+=" · guarded queue acceptance/handoff only; command completion and each branch are separate procedural requirements";
                                    found.Add(rule);
                                }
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
                        {
                            var unsupported=Rule(signal,provider,InteractionEffectKind.Unsupported,"unresolved "+(member??read.Value));
                            unsupported.representedByRoutes=aliases.Distinct().ToArray();
                            unsupported.reason=aliases.Count>0?"Alternative physical binding of the same source action. Logical coverage is represented by: "+string.Join(", ",unsupported.representedByRoutes)+". This device binding remains unverified; keyboard evidence does not certify joystick hardware.":
                                consumers.Count>0?"Active consumer(s): "+string.Join(", ",consumers.Distinct())+". No supported effect adapter proves the guarded/queued outcome; input delivery alone cannot pass.":
                                "No active statically linked consumer found for this input-provider member. Disabled components and dynamic/reflection consumers are not proof of a working effect. Review whether this binding is intended.";
                            found.Add(unsupported);
                        }
                        result.AddRange(found);
                    }
                }
            }
            foreach(var candidate in InputDeliveryChecks())
            {
                if(movementBindings.Contains(candidate.input) || result.Any(r=>r.binding.BindingIdentity==candidate.BindingIdentity))continue;
                result.Add(new InteractionEffect {id=UnresolvedRouteId(candidate),binding=candidate,
                    kind=InteractionEffectKind.Unsupported,ownerPath=candidate.targetPath,reason=FrameworkInputReason(candidate),
                    evidence=candidate.targetPath+" · "+candidate.name+" ← "+candidate.input});
            }
            return result.GroupBy(r=>r.id+"|"+r.binding.backend+"|"+r.binding.input+"|"+r.binding.responsePhase).Select(g=>g.First()).ToArray();
        }
        internal static (string member,float expected)? InferSpeedModifier(MonoBehaviour owner,string source,string inputToken)
        {
            if(!IsMover(owner.transform))return null;
            var match=Regex.Match(source,@"\b(?<state>\w+)\s*=\s*"+Regex.Escape(inputToken)+@"\s*\?\s*(?<value>\w+)\s*:\s*1(?:\.0+)?f?\s*;");
            if(!match.Success)return null;
            string state=match.Groups["state"].Value,value=match.Groups["value"].Value;
            var field=Fields(owner.GetType()).FirstOrDefault(f=>f.Name==state&&f.FieldType==typeof(float));
            var parameter=Fields(owner.GetType()).FirstOrDefault(f=>f.Name==value&&f.FieldType==typeof(float));
            if(field==null||parameter==null||!(parameter.GetValue(owner) is float expected)||expected<=1||float.IsInfinity(expected)||float.IsNaN(expected))return null;
            if(!Regex.IsMatch(source,@"\b(?:Move|MovePosition|SimpleMove)\s*\([^;]*\*\s*"+Regex.Escape(state)+@"\b"))return null;
            return(state,expected);
        }
        internal static (string queue,string handoff,string type,string method)? InferQueueDispatch(MonoBehaviour owner,string source,string token)
        {
            foreach(Match declaration in Regex.Matches(source,@"\bvoid\s+(?<method>\w+)\s*\([^)]*\)\s*\{"))
            {
                string body=Body(source,declaration.Index+declaration.Length);
                if(body==null||!body.Contains(token))continue;
                foreach(Match enqueue in Regex.Matches(body,@"\b(?<queue>\w+)\.Enqueue\s*\(\s*new\s+\w+\s*\("))
                {
                    string name=enqueue.Groups["queue"].Value;
                    var field=Fields(owner.GetType()).FirstOrDefault(f=>f.Name==name&&f.FieldType.IsGenericType&&f.FieldType.GetGenericTypeDefinition()==typeof(Queue<>));
                    if(field==null)continue;
                    var dequeue=Regex.Match(source,@"\b(?<field>\w+)\s*=\s*"+Regex.Escape(name)+@"\.Dequeue\s*\(");
                    return(name,dequeue.Success?dequeue.Groups["field"].Value:"",field.FieldType.GetGenericArguments()[0].FullName,owner.GetType().FullName+"::"+declaration.Groups["method"].Value);
                }
            }
            return null;
        }
        private string FrameworkInputReason(MovementReplay candidate)
        {
            var owner=scriptsByType.SelectMany(g=>g).FirstOrDefault(o=>PathOf(o)==candidate.targetPath&&o.GetType().FullName=="UnityEngine.InputSystem.UI.InputSystemUIInputModule");
            if(owner==null)return "Binding was discovered but no supported input-to-effect adapter establishes its gameplay outcome.";
            var handlers=scriptsByType.SelectMany(g=>g).Where(o=>o.isActiveAndEnabled && o.GetType().GetInterfaces().Any(i=>i.Namespace=="UnityEngine.EventSystems"&&i.Name!="IEventSystemHandler")).Select(o=>PathOf(o)+" · "+o.GetType().Name).Distinct().ToArray();
            return "Framework UI transport action, not an inferred gameplay effect. "+(handlers.Length==0?
                "No active scene UI event-handler component was discovered; runtime-created, inactive or custom receivers remain unknown. Applicability needs review, and this route is not passed or silently removed.":
                "Scene handler candidates: "+string.Join(", ",handlers)+". A configured binding and handler presence alone do not verify dispatch or its outcome.");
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
