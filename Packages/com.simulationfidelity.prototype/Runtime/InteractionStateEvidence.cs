using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public enum InteractionStateKind { Boolean, Number, ReferenceType }

    [Serializable] public sealed class InteractionStateRequirement
    {
        public string targetPath, component, member, expectedType, evidence;
        public InteractionStateKind kind;
        public bool expectedBoolean;
        public float expectedNumber;
        [HideInInspector] public bool discovered;
    }

    // Shared by passive capture and both replay paths. Reads fields only: never invokes gameplay getters/methods.
    internal sealed class InteractionStateEvidence
    {
        private readonly InteractionStateRequirement[] requirements;
        private readonly object[] before;
        private readonly bool[] available, changed;
        private readonly Scene scene;
        private double previousSample;
        internal double ConfirmedEarliest {get;private set;}=double.PositiveInfinity;
        internal double ConfirmedLatest {get;private set;}=double.PositiveInfinity;
        internal InteractionStateEvidence(Scene scene, MovementReplay check,double now=double.NaN)
        {
            this.scene=scene;requirements=check.responseStates??Array.Empty<InteractionStateRequirement>();
            previousSample=double.IsNaN(now)?Time.realtimeSinceStartupAsDouble:now;
            before=new object[requirements.Length];available=new bool[requirements.Length];changed=new bool[requirements.Length];
            for(int i=0;i<requirements.Length;i++)available[i]=Read(requirements[i],out before[i])&&!Expected(requirements[i],before[i]);
        }
        internal bool HasRequirements=>requirements.Length>0;
        internal void Sample(double now=double.NaN)
        {
            if(double.IsNaN(now))now=Time.realtimeSinceStartupAsDouble;
            for(int i=0;i<requirements.Length;i++)
            {
                if(!Read(requirements[i],out object value)){available[i]=false;continue;}
                changed[i]|=available[i]&&!Equals(before[i],value)&&Expected(requirements[i],value);
            }
            if(HasRequirements&&Verified&&double.IsPositiveInfinity(ConfirmedLatest))
            {ConfirmedEarliest=previousSample;ConfirmedLatest=now;}
            previousSample=now;
        }
        internal double ResponseLatency(double started,double motionMilliseconds)=>!HasRequirements?motionMilliseconds:
            Verified?Math.Max(motionMilliseconds,Math.Max(.001,(ConfirmedLatest-started)*1000)):motionMilliseconds;
        internal bool Verified=>!HasRequirements||available.All(v=>v)&&changed.All(v=>v);
        internal string Apply(ref string status,ref float score)
        {
            string detail=!HasRequirements?"Motion/input correlation only; no supported discovered state expectation for this binding.":
                string.Join("; ",requirements.Select((r,i)=>$"{r?.targetPath} · {r?.component}.{r?.member}: "+
                    (!available[i]?"unverified (missing/disabled/unsupported field or expected state already present)":changed[i]?"expected state transition observed":"expected state transition not observed")));
            if(HasRequirements&&!Verified)
            {
                if(status=="pass")status=available.All(v=>v)?"fail":"untested";
                score=0;
            }
            return detail+" State correlation strengthens attribution; it does not prove exclusive causation.";
        }
        private bool Read(InteractionStateRequirement r,out object value)
        {
            value=null;if(r==null||string.IsNullOrEmpty(r.member)||string.IsNullOrEmpty(r.component))return false;
            var item=VisualOutputCapture.FindUnique(scene,r.targetPath);
            if(item==null||!item.activeInHierarchy)return false;
            var components=item.GetComponents<Component>().Where(c=>c!=null&&c.GetType().FullName==r.component).ToArray();
            if(components.Length!=1||components[0] is Behaviour b&&!b.enabled)return false;
            for(var type=components[0].GetType();type!=null;type=type.BaseType)
            {
                var f=type.GetField(r.member,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
                if(f==null)continue;
                value=f.GetValue(components[0]);
                return r.kind==InteractionStateKind.Boolean?value is bool:r.kind==InteractionStateKind.Number?value is float||value is int||value is double:
                    r.kind==InteractionStateKind.ReferenceType&&!f.FieldType.IsValueType&&!string.IsNullOrEmpty(r.expectedType);
            }
            return false;
        }
        private static bool Expected(InteractionStateRequirement r,object value)
        {
            if(r==null)return false;
            if(r.kind==InteractionStateKind.Boolean)return value is bool b&&b==r.expectedBoolean;
            if(r.kind==InteractionStateKind.Number)return value!=null&&InteractionTimingEvidence.Finite(r.expectedNumber)&&
                InteractionTimingEvidence.Finite(Convert.ToDouble(value))&&Math.Abs(Convert.ToDouble(value)-r.expectedNumber)<.0001;
            return value!=null&&value.GetType().FullName==r.expectedType;
        }
    }
}
