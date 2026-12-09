using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace SimulationFidelity.Tests
{
    public sealed class EffectTestOwner : MonoBehaviour { public object mode; public object held; }
    public sealed class EffectTestMode { }
    public sealed class InteractionEffectTests
    {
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
            }
            finally {InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(target);}
        }
        [Test] public void UnresolvedEffectKeepsInteractionScorePending()
        {
            var effect=new InteractionEffect {id="unknown",kind=InteractionEffectKind.Unsupported};
            var result=TesterInteractionCapture.Score(new[]{new PlayerInputObservation {route=effect.Route,status="untested",detail="unsupported"}},new[]{effect.Route});
            Assert.That(result.HasScore,Is.False);
        }
    }
}
