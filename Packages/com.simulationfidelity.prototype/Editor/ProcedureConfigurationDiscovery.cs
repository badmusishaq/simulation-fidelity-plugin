using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    internal static class ProcedureConfigurationDiscovery
    {
        internal static void Populate(Scene scene,IEnumerable<GameplayProcedureTrace.OutcomeCheck> checks)
        {
            foreach(var check in checks.Where(c=>c!=null&&c.tracking!=TrackingMode.NeedsReview))
            {
                if(!string.IsNullOrEmpty(check.targetPath)&&!string.IsNullOrEmpty(check.component))Ensure(check,check.targetPath,check.component,check.targetBinding);
                if(!string.IsNullOrEmpty(check.approachActorPath)&&!string.IsNullOrEmpty(check.approachTriggerPath))
                {
                    var actor=Ensure(check,check.approachActorPath,"Collider",check.approachActorBinding);Ensure(check,check.approachTriggerPath,"Collider",check.approachTriggerBinding);
                    actor.includeChildComponents=true;
                    AddCollision(actor,check.approachTriggerPath,ProcedurePhysicsDimension.ThreeD,"Discovered approach actor/trigger relationship", otherBinding:check.approachTriggerBinding);
                    foreach(var pair in actor.collisions.Where(r=>r.otherPath==check.approachTriggerPath))pair.includeChildren=true;
                }
                if(!string.IsNullOrEmpty(check.contactTag)&&ProcedureBindingAuthoring.Resolve(scene,check.targetBinding,check.targetPath)?.GetComponent<Collider2D>()!=null)
                {
                    Ensure(check,check.targetPath,"Collider2D",check.targetBinding);
                    foreach(var item in scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<Transform>(true))
                        .Where(t=>t.gameObject.tag==check.contactTag&&t.GetComponent<Collider2D>()!=null&&Path(t)!=check.targetPath))
                    {
                        var p=Ensure(check,Path(item),"Collider2D",ProcedureBindingAuthoring.Id(item.gameObject));p.expectedTag=check.contactTag;
                        p.alternativeGroup="Contact alternatives · "+check.targetPath+" · "+check.contactTag;
                        AddCollision(p,check.targetPath,ProcedurePhysicsDimension.TwoD,"Discovered tag-filtered OnTriggerEnter2D relationship", otherBinding:check.targetBinding);
                    }
                }
                foreach(var participant in check.participants??Array.Empty<GameplayProcedureTrace.Participant>())
                {
                    var item=participant==null?null:ProcedureBindingAuthoring.Resolve(scene,participant.binding,participant.path);if(item==null)continue;
                    var refs=(participant.references??Array.Empty<ProcedureReferenceRequirement>()).ToList();
                    foreach(var owner in item.GetComponents<MonoBehaviour>().Where(c=>c!=null&&
                        (participant.requiredComponents??"").Split(',').Any(n=>n.Trim()==c.GetType().FullName||n.Trim()==c.GetType().Name)))
                        foreach(var r in RequiredReferences(owner,check.methodTrigger))
                            if(!refs.Any(old=>old!=null&&old.component==r.component&&old.field==r.field))refs.Add(r);
                    participant.references=refs.ToArray();
                }
            }
        }
        internal static GameplayProcedureTrace.Participant Ensure(GameplayProcedureTrace.OutcomeCheck check,string path,string components,string binding=null)
        {
            var p=(check.participants??Array.Empty<GameplayProcedureTrace.Participant>()).FirstOrDefault(x=>x!=null&&(string.IsNullOrEmpty(binding)||string.IsNullOrEmpty(x.binding)?x.path==path:x.binding==binding));
            if(p==null){p=new GameplayProcedureTrace.Participant {path=path};check.participants=(check.participants??Array.Empty<GameplayProcedureTrace.Participant>()).Concat(new[]{p}).ToArray();}
            if(string.IsNullOrEmpty(p.binding))p.binding=binding;
            p.requiredComponents=string.Join(", ",(p.requiredComponents??"").Split(',').Concat(components.Split(',')).Select(s=>s.Trim()).Where(s=>s.Length>0).Distinct());
            return p;
        }
        internal static ProcedureCollisionMode? InferCollisionMode(string source,ProcedurePhysicsDimension dimension)
        {
            source=InteractionDiscovery.MaskCommentsAndStrings(source??"");
            string suffix=dimension==ProcedurePhysicsDimension.TwoD?"2D":"";
            bool contact=Regex.IsMatch(source,@"\bvoid\s+OnCollision(?:Enter|Stay|Exit)"+suffix+@"\s*\(");
            bool trigger=Regex.IsMatch(source,@"\bvoid\s+OnTrigger(?:Enter|Stay|Exit)"+suffix+@"\s*\(");
            return contact==trigger?null:contact?ProcedureCollisionMode.Contact:ProcedureCollisionMode.Trigger;
        }
        internal static void AddCollision(GameplayProcedureTrace.Participant p,string other,ProcedurePhysicsDimension dimension,string evidence,ProcedureCollisionMode mode=ProcedureCollisionMode.Trigger,string otherBinding=null)
        {
            var existing=(p.collisions??Array.Empty<ProcedureCollisionRequirement>()).FirstOrDefault(r=>r!=null&&r.dimension==dimension&&(string.IsNullOrEmpty(otherBinding)||string.IsNullOrEmpty(r.otherBinding)?r.otherPath==other:r.otherBinding==otherBinding));
            if(existing==null)
                p.collisions=(p.collisions??Array.Empty<ProcedureCollisionRequirement>()).Concat(new[]{new ProcedureCollisionRequirement {
                    otherPath=other,otherBinding=otherBinding,dimension=dimension,mode=mode,evidence=evidence}}).ToArray();
            else if(existing.evidence==evidence||existing.evidence=="Discovered carry placement/removal trigger relationship")
            {existing.mode=mode;existing.evidence=evidence;if(string.IsNullOrEmpty(existing.otherBinding))existing.otherBinding=otherBinding;}
        }
        internal static IEnumerable<ProcedureReferenceRequirement> RequiredReferences(MonoBehaviour owner,string methodTrigger)
        {
            string source=MonoScript.FromMonoBehaviour(owner)?.text??"";
            source=InteractionDiscovery.MaskCommentsAndStrings(source);
            string body=null;
            string prefix=owner.GetType().FullName+"::";
            if(methodTrigger?.StartsWith(prefix,StringComparison.Ordinal)==true)
            {
                var match=Regex.Match(source,@"\bvoid\s+"+Regex.Escape(methodTrigger.Substring(prefix.Length))+@"\s*\([^)]*\)\s*\{");
                if(match.Success)
                {int depth=1,end=match.Index+match.Length;for(;end<source.Length&&depth>0;end++){if(source[end]=='{')depth++;if(source[end]=='}')depth--;}
                    if(depth==0)body=source.Substring(match.Index+match.Length,end-match.Index-match.Length-1);}
            }
            for(var type=owner.GetType();type!=null&&type!=typeof(MonoBehaviour);type=type.BaseType)
            foreach(var field in type.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
            {
                if(field.IsNotSerialized||field.IsInitOnly||!field.IsPublic&&!field.IsDefined(typeof(SerializeField),true))continue;
                var valueType=field.FieldType.IsArray?field.FieldType.GetElementType():field.FieldType.IsGenericType&&field.FieldType.GetGenericTypeDefinition()==typeof(List<>)?field.FieldType.GetGenericArguments()[0]:field.FieldType;
                if(!typeof(UnityEngine.Object).IsAssignableFrom(valueType))continue;
                bool explicitRequired=field.GetCustomAttributes(false).Any(a=>a.GetType().Name=="RequiredAttribute");
                bool directUse=body!=null&&!Regex.IsMatch(body,@"\bif\b|\?|&&|\|\||\breturn\b")&&
                    Regex.IsMatch(body,@"\b"+Regex.Escape(field.Name)+@"\s*\.")&&
                    !Regex.IsMatch(source,@"\b"+Regex.Escape(field.Name)+@"\s*=(?!=)");
                if(explicitRequired||directUse)yield return new ProcedureReferenceRequirement {component=owner.GetType().FullName,field=field.Name,
                    evidence=explicitRequired?"Explicit Required attribute":"Unconditional field dereference in discovered method "+methodTrigger};
            }
        }
        private static string Path(Transform t)=>AnimationUtility.CalculateTransformPath(t,null);
    }
}
