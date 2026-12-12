using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace SimulationFidelity.Tests
{
    public sealed class ModifierFixture : MonoBehaviour { public float modifier=1; public float boost=1.5f; }
    public sealed class AuditCommand { }
    public sealed class QueueFixture : MonoBehaviour { public Queue<AuditCommand> pending=new Queue<AuditCommand>(); public AuditCommand active; }
    public sealed class InteractionRouteAuditTests
    {
        [Test] public void QueueDiscoveryFollowsTheEnqueueAndDequeueHandoff()
        {
            var item=new GameObject("Generic queue");
            try
            {
                var owner=item.AddComponent<QueueFixture>();
                var result=InteractionDiscovery.InferQueueDispatch(owner,"void Process(){if(input.request){pending.Enqueue(new AuditCommand());}} void Tick(){ active = pending.Dequeue();}","input.request");
                Assert.That(result.HasValue,Is.True);Assert.That(result.Value.queue,Is.EqualTo("pending"));
                Assert.That(result.Value.handoff,Is.EqualTo("active"));Assert.That(result.Value.type,Is.EqualTo(typeof(AuditCommand).FullName));
                Assert.That(InteractionDiscovery.InferQueueDispatch(owner,"void Process(){pending.Clear();}","input.request"),Is.Null);
            }
            finally{UnityEngine.Object.DestroyImmediate(item);}
        }
        [TestCase(true,false,"pass")][TestCase(true,true,"pass")][TestCase(false,false,"untested")]
        public void QueueAcceptanceRequiresANewEntryOrHandoff(bool accepted,bool dequeued,string expected)
        {
            var item=new GameObject("Generic guarded queue");var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                var owner=item.AddComponent<QueueFixture>();var capture=item.AddComponent<InteractionEffectCapture>();var scene=SceneManager.GetActiveScene();double now=Time.realtimeSinceStartupAsDouble;
                capture.Configure(scene.path,new[]{new InteractionEffect{id="acceptance",kind=InteractionEffectKind.CollectionDispatch,ownerPath=item.name,
                    component=typeof(QueueFixture).FullName,member="pending",handoffMember="active",expectedType=typeof(AuditCommand).FullName,method="Generic::Process",
                    binding=new MovementReplay{input="<Keyboard>/q",backend=ReplayBackend.InputSystem}}});
                Action<double> sample=t=>typeof(InteractionEffectCapture).GetMethod("Sample",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,new object[]{scene,t,true});
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();sample(now);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Q));InputSystem.Update();sample(now+.01);
                ProcedureMethodEvents.Notify(owner,"Generic::Process",true);
                if(accepted){owner.pending.Enqueue(new AuditCommand());if(dequeued)owner.active=owner.pending.Dequeue();}
                ProcedureMethodEvents.Notify(owner,"Generic::Process",false);sample(now+1.2);
                Assert.That(capture.Snapshot()[0].status,Is.EqualTo(expected));
            }
            finally{InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(item);}
        }
        [Test] public void AlternativeBindingUsesExistingRequirementsWithoutCertifyingHardware()
        {
            var rule=new InteractionEffect{id="legacy joystick",kind=InteractionEffectKind.Unsupported,
                representedByRoutes=new[]{"move left","move right"},binding=new MovementReplay{input="joystick axis 1",backend=ReplayBackend.Unavailable}};
            CollectionAssert.AreEqual(new[]{"move left","move right"},rule.RequiredRoutes);
            Assert.That(rule.kind,Is.EqualTo(InteractionEffectKind.Unsupported));
            var score=TesterInteractionCapture.Score(new PlayerInputObservation[0],rule.RequiredRoutes);Assert.That(score.HasScore,Is.True);Assert.That(score.score,Is.Zero);
        }
        [TestCase(true,true)][TestCase(false,false)]
        public void ModifierDiscoveryRequiresActualUseInMovement(bool used,bool expected)
        {
            var item=new GameObject("Generic modifier");
            try
            {
                var owner=item.AddComponent<ModifierFixture>();item.AddComponent<CharacterController>();
                string text="void Tick(){modifier = controls.fast ? boost : 1; "+(used?"controller.Move(direction * modifier);":"Log(modifier);")+"}";
                var rule=InteractionDiscovery.InferSpeedModifier(owner,text,"controls.fast");
                Assert.That(rule.HasValue,Is.EqualTo(expected));
                if(expected){Assert.That(rule.Value.member,Is.EqualTo("modifier"));Assert.That(rule.Value.expected,Is.EqualTo(1.5f));}
            }
            finally{UnityEngine.Object.DestroyImmediate(item);}
        }
        [TestCase(1.5f,15,true)][TestCase(1.5f,10,false)][TestCase(1f,15,false)]
        public void ModifierStateAloneCannotProveSprint(float state,float speed,bool pass)
        {Assert.That(InteractionEffectCapture.SpeedResponseVerified(state,1.5f,10,speed,.9f),Is.EqualTo(pass));}
        [TestCase(true,"pass")][TestCase(false,"fail")]
        public void RuntimeModifierNeedsMeasuredAcceleration(bool accelerate,string expected)
        {
            var item=new GameObject("Generic speed response");var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                var owner=item.AddComponent<ModifierFixture>();var capture=item.AddComponent<InteractionEffectCapture>();var scene=SceneManager.GetActiveScene();
                capture.Configure(scene.path,new[]{new InteractionEffect{id="boost",kind=InteractionEffectKind.SpeedModifier,
                    ownerPath=item.name,component=typeof(ModifierFixture).FullName,member="modifier",expectedNumber=1.5f,
                    binding=new MovementReplay{input="<Keyboard>/leftShift",backend=ReplayBackend.InputSystem}}});
                double now=Time.realtimeSinceStartupAsDouble;
                Action<double> sample=t=>typeof(InteractionEffectCapture).GetMethod("Sample",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,new object[]{scene,t,true});
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();sample(now);
                var watch=((IList)typeof(InteractionEffectCapture).GetField("watches",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(capture))[0];
                Action<string,object> set=(name,value)=>watch.GetType().GetField(name).SetValue(watch,value);
                set("stableSpeed",10f);set("stableSeconds",.2f);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.LeftShift));InputSystem.Update();sample(now+.01);
                owner.modifier=1.5f;if(accelerate)item.transform.position=Vector3.forward*1.5f;
                set("speedTime",Time.realtimeSinceStartupAsDouble-.1);
                typeof(InteractionEffectCapture).GetMethod("LateUpdate",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,null);
                if(!accelerate)sample(now+1.2);
                Assert.That(capture.Snapshot()[0].status,Is.EqualTo(expected));
            }
            finally{InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(item);}
        }
    }
}
