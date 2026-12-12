using System;
using System.Reflection;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace SimulationFidelity.Tests
{
    public sealed class EffectTestOwner : MonoBehaviour { public object mode; public object held; public bool ready; public InputAction testAction; }
    public sealed class EffectTestMode { }
    public sealed class InteractionEffectTests
    {
        [Test] public void AlternativeBindingsShareOneUnresolvedActionButKeepDistinctBindingEvidence()
        {
            var a=new MovementReplay {targetPath="Canvas",name="Navigate",input="<Keyboard>/w"};
            var b=new MovementReplay {targetPath="Canvas",name="Navigate",input="<Gamepad>/leftStick/up"};
            Assert.That(InteractionDiscovery.UnresolvedRouteId(a),Is.EqualTo(InteractionDiscovery.UnresolvedRouteId(b)));
            Assert.That(a.BindingIdentity,Is.Not.EqualTo(b.BindingIdentity));
            b.targetPath="Other Canvas";
            Assert.That(InteractionDiscovery.UnresolvedRouteId(a),Is.Not.EqualTo(InteractionDiscovery.UnresolvedRouteId(b)));
        }
        [Test] public void DisabledReadersAreScopeDiagnosticsNotExecutableRequirements()
        {
            var item=new GameObject("Generic reader");var owner=item.AddComponent<EffectTestOwner>();
            owner.testAction=new InputAction("Use",binding:"<Keyboard>/e");
            try
            {
                var discovery=new InteractionDiscovery(new[]{item});
                Assert.That(discovery.InputDeliveryChecks().Any(c=>c.name=="Use"),Is.True);
                owner.enabled=false;
                Assert.That(discovery.InputDeliveryChecks().Any(),Is.False);
                Assert.That(discovery.InputDiscoveryDiagnostics().Single(),Does.Contain("not a measured pass"));
                owner.enabled=true;item.SetActive(false);
                Assert.That(discovery.InputDeliveryChecks().Any(),Is.False);
            }
            finally {owner.testAction.Dispose();UnityEngine.Object.DestroyImmediate(item);}
        }
        [Test] public void PitchEvidenceCannotBeSatisfiedByYaw()
        {
            var method=typeof(InteractionEffectCapture).GetMethod("RotationChange",BindingFlags.Static|BindingFlags.NonPublic);
            Assert.That((float)method.Invoke(null,new object[]{Quaternion.identity,Quaternion.Euler(0,30,0),Vector3.right}),Is.LessThan(.001f));
            Assert.That((float)method.Invoke(null,new object[]{Quaternion.identity,Quaternion.Euler(30,0,0),Vector3.right}),Is.EqualTo(30).Within(.001f));
        }
        [TestCase(true,"pass")][TestCase(false,"untested")]
        public void ReferenceEffectNeedsMatchingInputAndRealStateChange(bool input,string expected)
        {
            var target=new GameObject("Generic effect test");var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                var owner=target.AddComponent<EffectTestOwner>();owner.mode=new object();
                var capture=target.AddComponent<InteractionEffectCapture>();var scene=SceneManager.GetActiveScene();
                capture.Configure(scene.path,new[]{new InteractionEffect {id="mode",kind=InteractionEffectKind.ReferenceType,ownerPath=target.name,
                    component=typeof(EffectTestOwner).FullName,member="mode",expectedType=typeof(EffectTestMode).FullName,
                    binding=new MovementReplay {input="<Keyboard>/1",backend=ReplayBackend.InputSystem} }});
                Action sample=()=>typeof(InteractionEffectCapture).GetMethod("Sample",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,new object[]{scene,Time.realtimeSinceStartupAsDouble,true});
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();sample();
                if(input) {InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Digit1));InputSystem.Update();sample();}
                owner.mode=new EffectTestMode();typeof(InteractionEffectCapture).GetMethod("LateUpdate",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,null);
                Assert.That(capture.Snapshot()[0].status,Is.EqualTo(expected));
                if(input)
                {
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();sample();
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Digit1));InputSystem.Update();sample();
                    typeof(InteractionEffectCapture).GetMethod("Sample",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,new object[]{scene,Time.realtimeSinceStartupAsDouble+1,true});
                    Assert.That(capture.Snapshot()[0].status,Is.EqualTo("pass"));
                    Assert.That(capture.Snapshot()[0].detail,Does.Contain("Verified ReferenceType"));
                    Assert.That(capture.Snapshot()[0].unexercisedAttempts,Is.EqualTo(1));
                }
            }
            finally {InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(target);}
        }
        [Test] public void UnresolvedEffectKeepsInteractionScorePending()
        {
            var effect=new InteractionEffect {id="unknown",kind=InteractionEffectKind.Unsupported};
            var result=TesterInteractionCapture.Score(new[]{new PlayerInputObservation {route=effect.Route,status="untested",detail="unsupported"}},new[]{effect.Route});
            Assert.That(result.HasScore,Is.True);Assert.That(result.score,Is.Zero);Assert.That(result.observations[0].status,Is.EqualTo("unverified"));
        }
        [TestCase(InteractionEffectKind.Attachment,true,true,"pass")]
        [TestCase(InteractionEffectKind.Attachment,true,false,"fail")]
        [TestCase(InteractionEffectKind.Attachment,false,true,"untested")]
        [TestCase(InteractionEffectKind.EventOutcome,true,true,"pass")]
        [TestCase(InteractionEffectKind.EventOutcome,true,false,"fail")]
        [TestCase(InteractionEffectKind.EventOutcome,false,true,"untested")]
        public void MethodEffectsRequireExactReceiverAndVerifiedOutcome(InteractionEffectKind kind,bool correctReceiver,bool change,string expected)
        {
            var root=new GameObject("Generic method effect test");var child=new GameObject("Generic receiver");var other=new GameObject("Other receiver");
            var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                var owner=root.AddComponent<EffectTestOwner>();owner.held=child.transform;
                var capture=root.AddComponent<InteractionEffectCapture>();var scene=SceneManager.GetActiveScene();double now=Time.realtimeSinceStartupAsDouble;
                capture.Configure(scene.path,new[]{new InteractionEffect {id="effect",kind=kind,ownerPath=root.name,component=typeof(EffectTestOwner).FullName,
                    member="held",method="Generic::Execute",parentPath=root.name,
                    outcome=new GameplayProcedureTrace.OutcomeCheck {targetPath=root.name,component=typeof(EffectTestOwner).FullName,member="ready",expected=true},
                    binding=new MovementReplay {input="<Keyboard>/e",backend=ReplayBackend.InputSystem,holdSeconds=.25f} }});
                Action<double> sample=t=>typeof(InteractionEffectCapture).GetMethod("Sample",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,new object[]{scene,t,true});
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();sample(now);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.E));InputSystem.Update();sample(now+.01);
                object receiver=correctReceiver?child.transform:other.transform;
                ProcedureMethodEvents.Notify(receiver,"Generic::Execute",true);
                if(change){child.transform.SetParent(root.transform);owner.ready=true;}
                ProcedureMethodEvents.Notify(receiver,"Generic::Execute",false);
                sample(now+1.1);
                Assert.That(capture.Snapshot()[0].status,Is.EqualTo(expected));
            }
            finally{InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(child);UnityEngine.Object.DestroyImmediate(other);UnityEngine.Object.DestroyImmediate(root);}
        }
    }
}
