using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public enum InteractionEffectKind { Unsupported, Rotation, ReferenceType, Attachment, Detachment, SpawnOrActivation, EventOutcome }
    [Serializable] public sealed class InteractionEffect
    {
        public MovementReplay binding;
        public string id,ownerPath,component,member,expectedType,method,receiverPath,parentPath,evidence,reason;
        public InteractionEffectKind kind;
        public GameplayProcedureTrace.OutcomeCheck outcome;
        public bool localRotation;
        public Vector3 rotationAxis;
        public string Route => "Effect · "+id+(binding!=null&&binding.responsePhase!=InteractionResponsePhase.Press?" · "+binding.responsePhase:"");
    }
    // Reads effects on real gameplay objects. Never invokes project methods or changes their state.
    [DefaultExecutionOrder(-32000)]
    public sealed class InteractionEffectCapture : MonoBehaviour
    {
        private sealed class Watch
        {
            public InteractionEffect rule;
            public Component owner;
            public object before;
            public Quaternion rotation;
            public double start;
            public bool pressed,armed,eligible,seen;
            public int attempts;
            public PlayerInputObservation result;
            public HashSet<int> activeBodies;
            public Transform parent;
            public Quaternion previousRotation;
            public double previousTime;
            public float quiet;
            public string scoredDetail;
            public double inputEarliest,inputLatest;
            public string timingSource;
            public bool holdEligible;
        }
        private Watch[] watches=Array.Empty<Watch>();
        private string scenePath;
        private InteractionInputClock inputClock;
        public void Configure(string scene,InteractionEffect[] definitions)
        {
            scenePath=scene;
            watches=(definitions??Array.Empty<InteractionEffect>()).Where(d=>d?.binding!=null).Select(d=>new Watch {rule=d,result=new PlayerInputObservation {
                label=d.binding.name+" · "+d.binding.input+" → "+d.id,route=d.Route,actionRoute="Effect · "+d.id,status="untested",detail=d.kind==InteractionEffectKind.Unsupported ? "Unsupported · "+d.reason+" · "+d.evidence : "Supported, not exercised · "+d.evidence }}).ToArray();
            ProcedureMethodEvents.Observed-=Method;ProcedureMethodEvents.Observed+=Method;
            inputClock?.Dispose();inputClock=new InteractionInputClock(watches.Select(w=>w.rule.binding));
        }
        public PlayerInputObservation[] Snapshot()=>watches.Select(w=>JsonUtility.FromJson<PlayerInputObservation>(JsonUtility.ToJson(w.result))).ToArray();
        public string Progress
        {
            get
            {
                var supported=watches.Where(w=>w.rule.kind!=InteractionEffectKind.Unsupported).GroupBy(w=>w.rule.Route).ToArray();
                return $"Gameplay effects · {supported.Count(group=>group.Any(w=>w.result.status=="pass" || w.result.status=="fail"))}/{supported.Length} responses measured · {watches.Count(w=>w.rule.kind==InteractionEffectKind.Unsupported)} unresolved bindings";
            }
        }
        private void OnDestroy(){ProcedureMethodEvents.Observed-=Method;inputClock?.Dispose();}
        public void Stop(){ProcedureMethodEvents.Observed-=Method;inputClock?.Dispose();foreach(var watch in watches)watch.armed=false;enabled=false;}
        private void Update()=>Sample(SceneManager.GetActiveScene(),Time.realtimeSinceStartupAsDouble,Application.isFocused);
        internal void Sample(Scene scene,double now,bool focused)
        {
            foreach(var w in watches)
            {
                if(!focused || scene.path!=scenePath) {w.armed=false;w.pressed=true;continue;}
                var r=w.rule;if(r.kind==InteractionEffectKind.Unsupported)continue;
                if(w.owner==null)
                {w.owner=ComponentAt(scene,r.ownerPath,r.component);if(w.owner!=null){w.previousRotation=Rotation(w);w.previousTime=now;w.pressed=TesterInteractionCapture.Read(r.binding,out _);}}
                bool down=TesterInteractionCapture.Read(r.binding,out bool supported);
                if(!supported || w.owner==null || !w.owner.gameObject.activeInHierarchy || w.owner is Behaviour behaviour && !behaviour.enabled)
                {w.armed=false;w.pressed=down;continue;}
                if(Application.isPlaying && !string.IsNullOrEmpty(r.method) && !ProcedureMethodEvents.IsInstrumented(w.owner.GetType()))
                {w.armed=false;w.result.detail="Unsupported on this runtime: method observation hooks are unavailable. "+r.evidence;continue;}
                Quaternion currentRotation=Rotation(w);
                if(r.kind==InteractionEffectKind.Rotation && !down)
                {double elapsed=Math.Max(0,now-w.previousTime);w.quiet=Quaternion.Angle(w.previousRotation,currentRotation)<=.001*elapsed ? w.quiet+(float)elapsed : 0;}
                bool edge=r.binding.responsePhase==InteractionResponsePhase.Release ? !down&&w.pressed : down&&!w.pressed;
                edge|=inputClock.HasEdge(r.binding,r.binding.responsePhase!=InteractionResponsePhase.Release,w.previousTime,now);
                if(edge)
                {
                    inputClock.Bounds(r.binding,r.binding.responsePhase!=InteractionResponsePhase.Release,w.previousTime,now,out w.inputEarliest,out w.inputLatest,out w.timingSource);
                    w.start=w.inputLatest;w.armed=r.kind!=InteractionEffectKind.Rotation || w.quiet>=.12f;w.seen=false;w.before=Member(w.owner,r.member);w.rotation=currentRotation;
                    w.holdEligible=r.binding.responsePhase!=InteractionResponsePhase.Hold;
                    w.eligible=r.kind==InteractionEffectKind.ReferenceType ? w.before?.GetType().FullName!=r.expectedType : true;
                }
                w.pressed=down;
                w.previousRotation=currentRotation;w.previousTime=now;
                if(w.armed && r.binding.responsePhase==InteractionResponsePhase.Hold&&!down){w.armed=false;w.result.unexercisedAttempts++;}
                double intentional=r.binding.responsePhase==InteractionResponsePhase.Hold?r.binding.requiredHoldSeconds:0;
                if(w.armed&&!w.holdEligible&&now-w.start>=intentional)
                {w.holdEligible=true;w.before=Member(w.owner,r.member);w.rotation=currentRotation;}
                if(w.armed && now-w.start>intentional+Math.Max(r.binding.holdSeconds,r.binding.responseDeadlineMilliseconds/1000))
                {
                    // Context-dependent methods that never ran are unexercised, not failed gameplay.
                    if(w.seen || r.kind==InteractionEffectKind.ReferenceType && w.eligible)Record(w,false,double.PositiveInfinity,"Expected effect was not verified within the observation window.");
                    else
                    {
                        w.result.unexercisedAttempts++;
                        w.result.detail=w.attempts>0 ? w.scoredDetail+$" · {w.result.unexercisedAttempts} unexercised context windows (not failures)." :
                            "Supported but untested: input observed; required target/context was not exercised. "+r.evidence;
                    }
                    w.armed=false;
                }
            }
        }
        private void LateUpdate()
        {
            foreach(var w in watches.Where(w=>w.armed && w.owner!=null))
            {
                if(w.rule.binding.responsePhase==InteractionResponsePhase.Hold && Time.realtimeSinceStartupAsDouble-w.start<w.rule.binding.requiredHoldSeconds)continue;
                bool pass=w.rule.kind==InteractionEffectKind.Rotation ? RotationChange(w.rotation,Rotation(w),w.rule.rotationAxis)>=.1f :
                    w.rule.kind==InteractionEffectKind.ReferenceType && w.eligible && !ReferenceEquals(w.before,Member(w.owner,w.rule.member)) && Member(w.owner,w.rule.member)?.GetType().FullName==w.rule.expectedType;
                if(pass) {Record(w,true,Math.Max(.001,(Time.realtimeSinceStartupAsDouble-w.start)*1000),"Verified "+w.rule.kind+" on "+w.rule.ownerPath);w.armed=false;}
            }
        }
        private static Quaternion Rotation(Watch w)=>w.rule.localRotation?w.owner.transform.localRotation:w.owner.transform.rotation;
        internal static float RotationChange(Quaternion before,Quaternion after,Vector3 axis)
        {
            Quaternion delta=Quaternion.Inverse(before)*after;delta.ToAngleAxis(out float angle,out Vector3 direction);
            if(angle>180)angle=360-angle;
            return axis.sqrMagnitude<.5f ? Quaternion.Angle(before,after) : Mathf.Abs(Vector3.Dot(direction,axis.normalized))*angle;
        }
        private void Method(object receiver,string method,bool entering)
        {
            foreach(var w in watches.Where(w=>w.armed && w.owner!=null && w.rule.method==method))
            {
                var r=w.rule;
                if(r.binding.responsePhase==InteractionResponsePhase.Hold && Time.realtimeSinceStartupAsDouble-w.start<r.binding.requiredHoldSeconds)continue;
                object expected=string.IsNullOrEmpty(r.receiverPath) ? Member(w.owner,r.member) : ComponentAt(SceneManager.GetActiveScene(),r.receiverPath,method.Split(new[]{"::"},StringSplitOptions.None)[0]);
                if(!ReferenceEquals(expected,receiver))continue;
                if(!string.IsNullOrEmpty(r.receiverPath) && !ReferenceEquals(Member(w.owner,r.member),receiver))continue;
                if(r.kind==InteractionEffectKind.EventOutcome && !string.IsNullOrEmpty(r.outcome?.eventGuardMember))
                {
                    var guard=ComponentAt(SceneManager.GetActiveScene(),r.outcome.eventGuardPath,r.outcome.eventGuardComponent);
                    if(!(Member(guard,r.outcome.eventGuardMember) is bool value) || value!=r.outcome.eventGuardExpected)continue;
                }
                if(entering)
                {
                    w.seen=true;
                    if(receiver is Component c)w.parent=c.transform.parent;
                    if(r.kind==InteractionEffectKind.SpawnOrActivation)w.activeBodies=Bodies();
                    w.before=r.kind==InteractionEffectKind.EventOutcome ? ReadOutcome(r.outcome) : w.before;
                    continue;
                }
                bool pass=false;
                if(receiver is Component item)
                {
                    if(r.kind==InteractionEffectKind.Attachment)
                    {var parent=VisualOutputCapture.FindUnique(SceneManager.GetActiveScene(),r.parentPath);pass=parent!=null && item.transform.parent==parent.transform && w.parent!=parent.transform;}
                    if(r.kind==InteractionEffectKind.Detachment)pass=w.parent!=null && item.transform.parent==null;
                }
                if(r.kind==InteractionEffectKind.SpawnOrActivation)pass=w.activeBodies!=null && Bodies().Except(w.activeBodies).Any();
                if(r.kind==InteractionEffectKind.EventOutcome)pass=w.before is bool previous && previous!=r.outcome.expected && ReadOutcome(r.outcome) is bool current && current==r.outcome.expected;
                if(pass) {Record(w,true,Math.Max(.001,(Time.realtimeSinceStartupAsDouble-w.start)*1000),"Verified "+r.kind+" after "+method);w.armed=false;}
            }
        }
        private static HashSet<int> Bodies()=>new HashSet<int>(UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None).Where(b=>b.gameObject.activeInHierarchy && Moving(b)).Select(b=>b.GetInstanceID())
            .Concat(UnityEngine.Object.FindObjectsByType<Rigidbody2D>(FindObjectsSortMode.None).Where(b=>b.gameObject.activeInHierarchy && Moving(b)).Select(b=>b.GetInstanceID())));
        private static bool Moving(Rigidbody body)
        {
#if UNITY_6000_0_OR_NEWER
            return body.linearVelocity.sqrMagnitude>.0001f;
#else
            return body.velocity.sqrMagnitude>.0001f;
#endif
        }
        private static bool Moving(Rigidbody2D body)
        {
#if UNITY_6000_0_OR_NEWER
            return body.linearVelocity.sqrMagnitude>.0001f;
#else
            return body.velocity.sqrMagnitude>.0001f;
#endif
        }
        private static void Record(Watch w,bool pass,double latency,string detail)
        {
            var check=w.rule.binding;double now=Time.realtimeSinceStartupAsDouble;
            double intentional=check.responsePhase==InteractionResponsePhase.Hold?check.requiredHoldSeconds:0;
            var timing=InteractionTimingEvidence.Evaluate(check,w.inputEarliest+intentional,w.inputLatest+intentional,
                now,now,pass?1:0,w.timingSource??"poll-bounded input → method/state observation");
            InteractionTimingEvidence.Append(w.result,timing);
            if(timing.status=="untested"){w.result.unexercisedAttempts++;if(w.attempts==0)w.result.detail="Timing inconclusive. "+detail;return;}
            float score=timing.score;
            w.result.score=(w.result.score*w.attempts+score)/(w.attempts+1);w.attempts++;
            w.result.status=w.result.status=="fail" || !pass || score<1 ? "fail" : "pass";
            w.scoredDetail=$"{w.attempts} attempts · {detail}. Evidence: {w.rule.evidence}";
            w.result.detail=w.scoredDetail+$" · {w.result.unexercisedAttempts} unexercised context windows (not failures).";
        }
        internal static Component ComponentAt(Scene scene,string path,string type)=>VisualOutputCapture.FindUnique(scene,path)?.GetComponents<Component>().SingleOrDefault(c=>c!=null && (c.GetType().FullName==type || c.GetType().Name==type));
        internal static object Member(object owner,string name)
        {
            if(owner==null || string.IsNullOrEmpty(name))return null;
            for(var t=owner.GetType();t!=null;t=t.BaseType)
            {var field=t.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);if(field!=null)return field.GetValue(owner);}
            return owner.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)?.GetValue(owner);
        }
        private static object ReadOutcome(GameplayProcedureTrace.OutcomeCheck check)
        {
            if(check==null)return null;var c=ComponentAt(SceneManager.GetActiveScene(),check.targetPath,check.component);
            return c is Animator animator && check.animatorParameter ? animator.GetBool(check.member) : Member(c,check.member);
        }
    }
}
