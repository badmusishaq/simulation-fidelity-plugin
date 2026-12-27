using System;
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public enum InteractionEffectKind { Unsupported, Rotation, ReferenceType, Attachment, Detachment, SpawnOrActivation, EventOutcome, SpeedModifier, CollectionDispatch, DirectProjectileSpawn }
    [Serializable] public sealed class InteractionEffect
    {
        public MovementReplay binding;
        public string id,ownerPath,component,member,expectedType,method,receiverPath,parentPath,evidence,reason;
        public InteractionEffectKind kind;
        public GameplayProcedureTrace.OutcomeCheck outcome;
        public bool localRotation;
        public Vector3 rotationAxis;
        public float expectedNumber;
        public string handoffMember;
        [Range(.01f,1)] public float minimumSpeedFraction = .9f;
        public string[] representedByRoutes = Array.Empty<string>();
        public string[] RequiredRoutes => representedByRoutes!=null&&representedByRoutes.Length>0?representedByRoutes:new[]{Route};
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
            public Vector3 previousPosition;
            public float speed,stableSpeed,stableSeconds,baselineSpeed;
            public double speedTime;
            public HashSet<object> queuedBefore;
        }
        private Watch[] watches=Array.Empty<Watch>();
        private string scenePath;
        private InteractionInputClock inputClock;
        public void Configure(string scene,InteractionEffect[] definitions)
        {
            scenePath=scene;
            watches=(definitions??Array.Empty<InteractionEffect>()).Where(d=>d?.binding!=null).Select(d=>new Watch {rule=d,result=new PlayerInputObservation {
                label=d.binding.name+" · "+d.binding.input+" → "+d.id,route=d.Route,actionRoute="Effect · "+d.id,status="untested",detail=d.kind==InteractionEffectKind.Unsupported ?
                    (d.representedByRoutes?.Length>0?"Unverified alternative binding · ":"Unsupported · ")+d.reason+" · "+d.evidence : "Supported, not exercised · "+d.evidence }}).ToArray();
            ProcedureMethodEvents.Observed-=Method;ProcedureMethodEvents.Observed+=Method;
            inputClock?.Dispose();inputClock=new InteractionInputClock(watches.Select(w=>w.rule.binding));
        }
        public PlayerInputObservation[] Snapshot()=>watches.Select(w=>JsonUtility.FromJson<PlayerInputObservation>(JsonUtility.ToJson(w.result))).ToArray();
        public string Progress
        {
            get
            {
                var supported=watches.Where(w=>w.rule.kind!=InteractionEffectKind.Unsupported).GroupBy(w=>w.rule.Route).ToArray();
                return $"Gameplay effects · {supported.Count(group=>group.Any(w=>w.result.status=="pass" || w.result.status=="fail"))}/{supported.Length} responses measured · {watches.Count(w=>w.rule.kind==InteractionEffectKind.Unsupported&&(w.rule.representedByRoutes?.Length??0)==0)} unresolved bindings · {watches.Count(w=>(w.rule.representedByRoutes?.Length??0)>0)} unverified alternative bindings";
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
                {w.owner=ComponentAt(scene,r.ownerPath,r.component);if(w.owner!=null){w.previousRotation=Rotation(w);w.previousPosition=w.owner.transform.position;w.previousTime=w.speedTime=now;w.pressed=TesterInteractionCapture.Read(r.binding,out _);}}
                bool down=TesterInteractionCapture.Read(r.binding,out bool supported);
                if(!supported || w.owner==null || !w.owner.gameObject.activeInHierarchy || w.owner is Behaviour behaviour && !behaviour.enabled)
                {
                    w.armed=false;w.pressed=down;
                    if(w.attempts==0)w.result.detail="Observation unavailable: "+(!supported?"input control not resolved; ":"")+
                        (w.owner==null?$"component {r.component} not resolved at {r.ownerPath}; ":!w.owner.gameObject.activeInHierarchy?"target object inactive; ":w.owner is Behaviour disabled&&!disabled.enabled?"target component disabled; ":"")+r.evidence;
                    continue;
                }
                if(w.attempts==0&&w.result.unexercisedAttempts==0)w.result.detail=$"Ready: target/component and input resolved; {w.result.observedInputEdges} input edges observed. "+r.evidence;
                if(Application.isPlaying && !string.IsNullOrEmpty(r.method) && EffectReceiver(w, scene) is object receiver && !ProcedureMethodEvents.HasHook(receiver.GetType(), r.method))
                {w.armed=false;w.result.detail="Unsupported on this runtime: method observation hooks are unavailable. "+r.evidence;continue;}
                Quaternion currentRotation=Rotation(w);
                if(r.kind==InteractionEffectKind.Rotation && !down)
                {double elapsed=Math.Max(0,now-w.previousTime);w.quiet=Quaternion.Angle(w.previousRotation,currentRotation)<=.001*elapsed ? w.quiet+(float)elapsed : 0;}
                bool edge=r.binding.responsePhase==InteractionResponsePhase.Release ? !down&&w.pressed : down&&!w.pressed;
                edge|=inputClock.HasEdge(r.binding,r.binding.responsePhase!=InteractionResponsePhase.Release,w.previousTime,now);
                if(edge)
                {
                    w.result.observedInputEdges++;
                    inputClock.Bounds(r.binding,r.binding.responsePhase!=InteractionResponsePhase.Release,w.previousTime,now,out w.inputEarliest,out w.inputLatest,out w.timingSource);
                    w.start=w.inputLatest;w.armed=r.kind!=InteractionEffectKind.Rotation || w.quiet>=.12f;w.seen=false;w.before=Member(w.owner,r.member);w.rotation=currentRotation;
                    w.holdEligible=r.binding.responsePhase!=InteractionResponsePhase.Hold;
                    w.eligible=r.kind==InteractionEffectKind.ReferenceType ? w.before?.GetType().FullName!=r.expectedType : true;
                    if(r.kind==InteractionEffectKind.SpeedModifier)
                    {
                        w.baselineSpeed=w.stableSpeed;
                        w.eligible=w.stableSeconds>=.12f&&w.baselineSpeed>.1f&&w.before is float baseline&&Mathf.Abs(baseline-1)<.01f&&r.expectedNumber>1;
                        w.armed=w.eligible;
                        if(!w.eligible){w.result.unexercisedAttempts++;if(w.attempts==0)w.result.detail="Supported but untested: establish steady movement before applying the modifier. "+r.evidence;}
                    }
                }
                w.pressed=down;
                if(r.kind==InteractionEffectKind.SpeedModifier&&w.armed&&!down)
                {if(w.seen)Record(w,false,double.PositiveInfinity,"Modifier released before its speed response was verified.");w.armed=false;}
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
                if(w.rule.kind==InteractionEffectKind.SpeedModifier)
                {
                    double elapsed=Time.realtimeSinceStartupAsDouble-w.speedTime;
                    float speed=elapsed>0?Vector3.ProjectOnPlane(w.owner.transform.position-w.previousPosition,Vector3.up).magnitude/(float)elapsed:0;
                    pass=Member(w.owner,w.rule.member) is float value&&SpeedResponseVerified(value,w.rule.expectedNumber,w.baselineSpeed,speed,w.rule.minimumSpeedFraction);
                    // A changed modifier without the expected speed response is not a pass.
                    w.seen=true;
                }
                if(pass) {Record(w,true,Math.Max(.001,(Time.realtimeSinceStartupAsDouble-w.start)*1000),"Verified "+w.rule.kind+" on "+w.rule.ownerPath+
                    (w.rule.kind==InteractionEffectKind.SpeedModifier?$"; steady baseline {w.baselineSpeed:F2} units/s, expected ×{w.rule.expectedNumber:F2} at {w.rule.minimumSpeedFraction:P0} minimum fraction":""));w.armed=false;}
            }
            foreach(var w in watches.Where(w=>w.owner!=null&&w.rule.kind==InteractionEffectKind.SpeedModifier))
            {
                double now=Time.realtimeSinceStartupAsDouble,dt=now-w.speedTime;
                float speed=dt>0?Vector3.ProjectOnPlane(w.owner.transform.position-w.previousPosition,Vector3.up).magnitude/(float)dt:0;
                if(!w.pressed&&speed>.1f&&Mathf.Abs(speed-w.stableSpeed)<=Mathf.Max(.05f,w.stableSpeed*.1f))w.stableSeconds+=(float)dt;
                else if(!w.pressed)w.stableSeconds=0;
                if(!w.pressed)w.stableSpeed=speed;
                else w.stableSeconds=0;
                w.previousPosition=w.owner.transform.position;w.speedTime=now;
            }
        }
        internal static bool SpeedResponseVerified(float state,float multiplier,float baseline,float speed,float fraction)=>
            !float.IsNaN(speed)&&!float.IsInfinity(speed)&&baseline>.1f&&multiplier>1&&fraction>0&&fraction<=1&&
            Mathf.Abs(state-multiplier)<.01f&&speed>=baseline*multiplier*fraction;
        private static Quaternion Rotation(Watch w)=>w.rule.localRotation?w.owner.transform.localRotation:w.owner.transform.rotation;
        internal static float RotationChange(Quaternion before,Quaternion after,Vector3 axis)
        {
            Quaternion delta=Quaternion.Inverse(before)*after;delta.ToAngleAxis(out float angle,out Vector3 direction);
            if(angle>180)angle=360-angle;
            return axis.sqrMagnitude<.5f ? Quaternion.Angle(before,after) : Mathf.Abs(Vector3.Dot(direction,axis.normalized))*angle;
        }
        private static object EffectReceiver(Watch watch, Scene scene)
        {
            var rule = watch.rule;
            if (rule.kind == InteractionEffectKind.CollectionDispatch || rule.kind == InteractionEffectKind.DirectProjectileSpawn) return watch.owner;
            return string.IsNullOrEmpty(rule.receiverPath) ? Member(watch.owner, rule.member) :
                ComponentAt(scene, rule.receiverPath, rule.method.Split(new[] { "::" }, StringSplitOptions.None)[0]);
        }

        private void Method(object receiver,string method,bool entering)
        {
            foreach(var w in watches.Where(w=>w.armed && w.owner!=null && w.rule.method==method))
            {
                var r=w.rule;
                if(r.binding.responsePhase==InteractionResponsePhase.Hold && Time.realtimeSinceStartupAsDouble-w.start<r.binding.requiredHoldSeconds)continue;
                object expected = EffectReceiver(w, SceneManager.GetActiveScene());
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
                    if(r.kind==InteractionEffectKind.CollectionDispatch)w.queuedBefore=Queued(w);
                    if(receiver is Component c)w.parent=c.transform.parent;
                    if(r.kind==InteractionEffectKind.SpawnOrActivation)w.activeBodies=Bodies();
                    if(r.kind==InteractionEffectKind.DirectProjectileSpawn) w.activeBodies=ProjectileInstances(w);
                    w.before=r.kind==InteractionEffectKind.EventOutcome ? ReadOutcome(r.outcome) : w.before;
                    continue;
                }
                bool pass=false;
                if(r.kind==InteractionEffectKind.CollectionDispatch)
                {
                    pass=w.queuedBefore!=null&&Queued(w).Except(w.queuedBefore).Any();
                    if(!pass)w.seen=false; // A guarded method invocation is not evidence its guarded enqueue ran.
                }
                if(receiver is Component item)
                {
                    if(r.kind==InteractionEffectKind.Attachment)
                    {var parent=VisualOutputCapture.FindUnique(SceneManager.GetActiveScene(),r.parentPath);pass=parent!=null && item.transform.parent==parent.transform && w.parent!=parent.transform;}
                    if(r.kind==InteractionEffectKind.Detachment)pass=w.parent!=null && item.transform.parent==null;
                }
                if(r.kind==InteractionEffectKind.SpawnOrActivation)pass=w.activeBodies!=null && Bodies().Except(w.activeBodies).Any();
                if(r.kind==InteractionEffectKind.DirectProjectileSpawn)
                    pass = w.activeBodies != null && ProjectileInstances(w).Except(w.activeBodies).Any();
                if(r.kind==InteractionEffectKind.EventOutcome)pass=w.before is bool previous && previous!=r.outcome.expected && ReadOutcome(r.outcome) is bool current && current==r.outcome.expected;
                if(pass) {Record(w,true,Math.Max(.001,(Time.realtimeSinceStartupAsDouble-w.start)*1000),"Verified "+r.kind+" after "+method);w.armed=false;}
            }
        }
        private static HashSet<int> ProjectileInstances(Watch watch)
        {
            var prefab = Member(watch.owner, watch.rule.member) as GameObject;
            var marker = prefab ? prefab.GetComponent(watch.rule.expectedType) : null;
            if (!marker) return new HashSet<int>();
            return new HashSet<int>(UnityEngine.Object.FindObjectsByType(marker.GetType(), FindObjectsSortMode.None)
                .OfType<Component>().Where(c => c.gameObject.scene == watch.owner.gameObject.scene).Select(c => c.GetInstanceID()));
        }
        private static HashSet<object> Queued(Watch w)
        {
            var values=new HashSet<object>();
            if(Member(w.owner,w.rule.member) is IEnumerable items)
                foreach(var item in items)if(ExpectedType(item,w.rule.expectedType))values.Add(item);
            var active=Member(w.owner,w.rule.handoffMember);if(ExpectedType(active,w.rule.expectedType))values.Add(active);
            return values;
        }
        private static bool ExpectedType(object value,string expected)
        {for(var type=value?.GetType();type!=null;type=type.BaseType)if(type.FullName==expected)return true;return false;}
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
