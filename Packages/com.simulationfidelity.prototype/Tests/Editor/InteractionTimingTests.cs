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
    public sealed class InteractionTimingTests
    {
        [Test] public void EventClockPreservesPressAndReleaseTimestamps()
        {
            var keyboard=InputSystem.AddDevice<Keyboard>();var binding=new MovementReplay{input="<Keyboard>/w",backend=ReplayBackend.InputSystem};
            try
            {
                using(var clock=new InteractionInputClock(new[]{binding}))
                {
                    double t=Time.realtimeSinceStartupAsDouble;
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.W),t);InputSystem.Update();
                    clock.Bounds(binding,true,t-.001,t+.001,out double a,out double b,out string source);
                    Assert.That(a,Is.EqualTo(t).Within(.000001));Assert.That(b,Is.EqualTo(t).Within(.000001));Assert.That(source,Does.Contain("event timestamp"));
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState(),t+.01);InputSystem.Update();
                    clock.Bounds(binding,false,t+.009,t+.011,out a,out b,out source);
                    Assert.That(a,Is.EqualTo(t+.01).Within(.000001));Assert.That(b,Is.EqualTo(a));
                    clock.Bounds(binding,true,t+1,t+1.01,out a,out b,out source);
                    Assert.That(a,Is.EqualTo(t+1));Assert.That(b,Is.EqualTo(t+1.01));Assert.That(source,Does.Contain("poll-bounded"));
                }
            }
            finally{InputSystem.RemoveDevice(keyboard);}
        }
        [Test] public void TimingCreditActuallyChangesTheSharedInteractionScore()
        {
            var e=InteractionTimingEvidence.Evaluate(new MovementReplay(),1,1,1.625,1.625,1,"fixture");
            var row=new PlayerInputObservation{route="action",status=e.status,score=e.score,responseTimings=new[]{e}};
            var report=TesterInteractionCapture.Score(new[]{row},new[]{"action"});
            Assert.That(report.score,Is.EqualTo(.5f));Assert.That(report.status,Is.EqualTo("fail"));
            Assert.That(report.observations.Any(row=>row.text.Contains("625.0")),Is.True);
        }
        [Test] public void PressAndReleaseBetweenPollsDoNotLoseThePressResponse()
        {
            var item=new GameObject("Generic short tap target");var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                var capture=item.AddComponent<TesterInteractionCapture>();var scene=SceneManager.GetActiveScene();double t=Time.realtimeSinceStartupAsDouble;
                capture.Configure(scene.path,new[]{new MovementReplay{targetPath=item.name,input="<Keyboard>/w",backend=ReplayBackend.InputSystem,measure=MovementAxis.Forward}});
                Action<double> sample=time=>typeof(TesterInteractionCapture).GetMethod("Sample",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,new object[]{scene,time,true});
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(),t);InputSystem.Update();sample(t);sample(t+.2);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.W),t+.25);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(),t+.26);InputSystem.Update();
                item.transform.position+=Vector3.forward*.3f;sample(t+.3);
                Assert.That(capture.Snapshot()[0].status,Is.EqualTo("pass"));
                Assert.That(capture.Snapshot()[0].responseTimings[0].source,Does.Contain("event timestamp"));
            }
            finally{InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(item);}
        }
        [Test] public void ExtraResponsePhasesDoNotOverweightAnAction()
        {
            var rows=new[]{new PlayerInputObservation{route="move",actionRoute="move",status="pass",score=1},
                new PlayerInputObservation{route="move release",actionRoute="move",status="pass",score=1},
                new PlayerInputObservation{route="move hold",actionRoute="move",status="pass",score=1},
                new PlayerInputObservation{route="shoot",actionRoute="shoot",status="fail",score=0}};
            Assert.That(TesterInteractionCapture.Score(rows,new[]{"move","move release","move hold","shoot"}).score,Is.EqualTo(.5f));
        }
        [Test] public void PressReleaseAndHoldHaveSeparateCoverageIdentities()
        {
            var a=new MovementReplay{targetPath="Actor",input="W"};var old=a.GameplayRoute;
            a.responsePhase=InteractionResponsePhase.Release;Assert.That(a.GameplayRoute,Is.Not.EqualTo(old));var release=a.BindingIdentity;
            a.responsePhase=InteractionResponsePhase.Hold;Assert.That(a.BindingIdentity,Is.Not.EqualTo(release));
        }
        [TestCase(50,1,"pass")][TestCase(625,.5f,"fail")][TestCase(1000,0,"fail")]
        public void CorrectResponseLosesCreditWithDelay(double ms,float score,string status)
        {
            var e=InteractionTimingEvidence.Evaluate(new MovementReplay(),1,1,1+ms/1000,1+ms/1000,1,"fixture");
            Assert.That(e.score,Is.EqualTo(score).Within(.0001));Assert.That(e.status,Is.EqualTo(status));
        }
        [Test] public void UncertaintyCrossingFullCreditBoundaryIsInconclusive()
        {
            var e=InteractionTimingEvidence.Evaluate(new MovementReplay(),1,1.1,1.3,1.3,1,"poll bounded");
            Assert.That(e.minimumMilliseconds,Is.EqualTo(200).Within(.001));
            Assert.That(e.maximumMilliseconds,Is.EqualTo(300).Within(.001));Assert.That(e.status,Is.EqualTo("untested"));
        }
        [Test] public void WrongResponseCannotReceiveTimingCredit()
        {
            var e=InteractionTimingEvidence.Evaluate(new MovementReplay(),1,1,1.01,1.01,0,"fixture");
            Assert.That(e.score,Is.Zero);Assert.That(e.status,Is.EqualTo("fail"));
        }
        [Test] public void InvalidBudgetDoesNotBecomeAPass()
        {
            Assert.That(InteractionTimingEvidence.Evaluate(new MovementReplay{responseDeadlineMilliseconds=200},1,1,1.01,1.01,1,"fixture").status,Is.EqualTo("untested"));
        }
        [TestCase(InteractionResponsePhase.Release,true,"pass")]
        [TestCase(InteractionResponsePhase.Hold,true,"pass")]
        [TestCase(InteractionResponsePhase.Hold,false,"untested")]
        public void PassivePhasesObserveReleaseAndIntentionalHold(InteractionResponsePhase phase,bool complete,string expected)
        {
            var item=new GameObject("Generic response target");var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                var capture=item.AddComponent<TesterInteractionCapture>();var scene=SceneManager.GetActiveScene();
                capture.Configure(scene.path,new[]{new MovementReplay{targetPath=item.name,input="<Keyboard>/w",backend=ReplayBackend.InputSystem,responsePhase=phase,measure=MovementAxis.Forward}});
                Action<double> sample=t=>typeof(TesterInteractionCapture).GetMethod("Sample",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(capture,new object[]{scene,t,true});
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(), time: 1);
                InputSystem.Update();
                sample(1);
                sample(1.2);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W), time: 1.25);
                InputSystem.Update();
                item.transform.position += Vector3.forward * .3f;
                sample(1.3);

                if (complete)
                {
                    item.transform.position += Vector3.forward * .1f;
                    sample(1.6);
                }

                double releaseSample = complete ? 1.7 : 1.4;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(), time: releaseSample - .05);
                InputSystem.Update();
                sample(releaseSample);
                sample(1.8);
                var row=capture.Snapshot()[0];Assert.That(row.status,Is.EqualTo(expected));
                if(expected=="pass")
                {
                    Assert.That(row.responseTimings[0].phase,Is.EqualTo(phase));
                    Assert.That(row.ReportDetail,Does.Contain("correctness"));
                    var packet=new DevicePerformanceCapture.Report{inputObservations=new[]{row},requiredInteractionRoutes=new[]{row.route}};
                    var transported=JsonUtility.FromJson<DevicePerformanceCapture.Report>(JsonUtility.ToJson(packet));
                    Assert.That(TesterInteractionCapture.ScorePlayer(transported).score,Is.EqualTo(TesterInteractionCapture.Score(new[]{row},new[]{row.route}).score));
                }
            }
            finally{InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(item);}
        }
        [Test] public void TimingEvidenceIsBoundedAndTransportedWithoutLosingAggregatedVerdict()
        {
            var row=new PlayerInputObservation{status="fail",score=.5f};
            for(int i=0;i<140;i++)InteractionTimingEvidence.Append(row,new InteractionTimingEvidence{source=i.ToString()});
            var restored=JsonUtility.FromJson<PlayerInputObservation>(JsonUtility.ToJson(row));
            Assert.That(restored.responseTimings.Length,Is.EqualTo(128));Assert.That(restored.status,Is.EqualTo("fail"));Assert.That(restored.score,Is.EqualTo(.5f));
        }
    }
}
