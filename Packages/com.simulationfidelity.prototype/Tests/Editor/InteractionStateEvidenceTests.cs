using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SimulationFidelity.Tests
{
    public sealed class StateEvidenceOwner:MonoBehaviour {public bool responding;public float multiplier=1;public object mode;}
    public sealed class InteractionStateEvidenceTests
    {
        private GameObject item;
        private StateEvidenceOwner owner;
        private MovementReplay check;
        [SetUp] public void Setup()
        {
            item=new GameObject("Generic state attribution target");owner=item.AddComponent<StateEvidenceOwner>();
            check=new MovementReplay {targetPath=item.name,responseStates=new[]{new InteractionStateRequirement {
                targetPath=item.name,component=typeof(StateEvidenceOwner).FullName,member="responding",kind=InteractionStateKind.Boolean,expectedBoolean=true}}};
        }
        [TearDown] public void Cleanup()=>UnityEngine.Object.DestroyImmediate(item);
        [TestCase(false,"fail")][TestCase(true,"pass")]
        public void UnrelatedMotionCannotReplaceExpectedState(bool transition,string expected)
        {
            var evidence=new InteractionStateEvidence(SceneManager.GetActiveScene(),check);
            item.transform.position=Vector3.right*5;owner.responding=transition;evidence.Sample();
            string status="pass";float score=1;string detail=evidence.Apply(ref status,ref score);
            Assert.That(status,Is.EqualTo(expected));Assert.That(score,Is.EqualTo(transition?1:0));
            Assert.That(detail,Does.Contain("responding"));
        }
        [TestCase("disabled")][TestCase("missing")][TestCase("already expected")][TestCase("unknown field")]
        public void UnavailableOrAlreadySatisfiedStateCannotEstablishTransition(string reason)
        {
            if(reason=="disabled")owner.enabled=false;
            if(reason=="missing")check.responseStates[0].component="AbsentComponent";
            if(reason=="already expected")owner.responding=true;
            if(reason=="unknown field")check.responseStates[0].member="absent";
            var evidence=new InteractionStateEvidence(SceneManager.GetActiveScene(),check);owner.responding=true;evidence.Sample();
            string status="pass";float score=1;evidence.Apply(ref status,ref score);
            Assert.That(status,Is.EqualTo("untested"));Assert.That(score,Is.Zero);
        }
        [Test] public void NewAttemptDoesNotReuseAnEarlierTransition()
        {
            var first=new InteractionStateEvidence(SceneManager.GetActiveScene(),check);owner.responding=true;first.Sample();Assert.That(first.Verified,Is.True);
            owner.responding=false;var second=new InteractionStateEvidence(SceneManager.GetActiveScene(),check);second.Sample();Assert.That(second.Verified,Is.False);
        }
        [Test] public void MissingStateDoesNotHideKnownInputFailure()
        {
            check.responseStates[0].member="missing";var evidence=new InteractionStateEvidence(SceneManager.GetActiveScene(),check);
            string status="fail";float score=0;evidence.Apply(ref status,ref score);Assert.That(status,Is.EqualTo("fail"));
        }
        [Test] public void StateLatencyIncludesSlowerTransitionInsteadOfEarlyUnrelatedMotion()
        {
            var evidence=new InteractionStateEvidence(SceneManager.GetActiveScene(),check);double start=Time.realtimeSinceStartupAsDouble;
            evidence.Sample(start+.01);Assert.That(evidence.Verified,Is.False);
            owner.responding=true;evidence.Sample(start+.4);
            Assert.That(evidence.ResponseLatency(start,5),Is.EqualTo(400).Within(.01));
            Assert.That(evidence.ConfirmedEarliest,Is.EqualTo(start+.01));
        }
        [Test] public void NumericAndReferenceStateRequirementsRoundTripAndRequireActualChanges()
        {
            check.responseStates=new[]{new InteractionStateRequirement {targetPath=item.name,component=typeof(StateEvidenceOwner).FullName,member="multiplier",kind=InteractionStateKind.Number,expectedNumber=2},
                new InteractionStateRequirement {targetPath=item.name,component=typeof(StateEvidenceOwner).FullName,member="mode",kind=InteractionStateKind.ReferenceType,expectedType=typeof(EffectTestMode).FullName}};
            check=JsonUtility.FromJson<MovementReplay>(JsonUtility.ToJson(check));
            var evidence=new InteractionStateEvidence(SceneManager.GetActiveScene(),check);
            owner.multiplier=2;evidence.Sample();Assert.That(evidence.Verified,Is.False);
            owner.mode=new EffectTestMode();evidence.Sample();Assert.That(evidence.Verified,Is.True);
        }
        [Test] public void DiscoveryMatchesExactTargetControlAndPhaseAndPreservesUserRequirements()
        {
            check.backend=ReplayBackend.WindowsKeyboard;check.input="W";
            var effect=new InteractionEffect {kind=InteractionEffectKind.SpeedModifier,ownerPath=item.name,component=typeof(StateEvidenceOwner).FullName,
                member="multiplier",expectedNumber=2,binding=new MovementReplay {backend=ReplayBackend.InputSystem,input="<Keyboard>/w"}};
            InteractionDiscovery.AttachDiscoveredResponseStates(new[]{check},new[]{effect});
            Assert.That(check.responseStates.Length,Is.EqualTo(2));Assert.That(check.responseStates[1].discovered,Is.True);
            effect.binding.input="<Keyboard>/s";InteractionDiscovery.AttachDiscoveredResponseStates(new[]{check},new[]{effect});
            Assert.That(check.responseStates.Length,Is.EqualTo(1));
            effect.binding.input="<Keyboard>/w";effect.ownerPath="Other target";InteractionDiscovery.AttachDiscoveredResponseStates(new[]{check},new[]{effect});
            Assert.That(check.responseStates.Length,Is.EqualTo(1));
            effect.ownerPath=item.name;check.responsePhase=InteractionResponsePhase.Release;InteractionDiscovery.AttachDiscoveredResponseStates(new[]{check},new[]{effect});
            Assert.That(check.responseStates.Length,Is.EqualTo(1));
        }
        [TestCase(false,false,"fail")][TestCase(true,false,"pass")][TestCase(true,true,"untested")]
        public void EditorAndPlayerReplayRequireTheSameStateTransition(bool transition,bool missing,string expected)
        {
            if(missing)check.responseStates[0].member="missing";
            check.backend=ReplayBackend.InputSystem;check.input="<Keyboard>/w";check.measure=MovementAxis.Forward;
            check.holdSeconds=.06f;check.minimumDistance=.25f;check.maximumResponseMilliseconds=1000;check.responseDeadlineMilliseconds=2000;
            var probe=item.AddComponent<ProjectTimingProbe>();probe.enabled=false;
            var editor=new ScoredCheck("response");
            var routine=(IEnumerator)typeof(ProjectTimingProbe).GetMethod("MeasureInteraction",BindingFlags.NonPublic|BindingFlags.Instance)
                .Invoke(probe,new object[]{check,editor});
            Pump(routine,transition);
            item.transform.position=Vector3.zero;owner.responding=false;
            PlayerInputObservation player=null;
            Pump(PlayerInputObservation.Measure(SceneManager.GetActiveScene(),check,row=>player=row,()=>true),transition);
            Assert.That(player,Is.Not.Null);Assert.That(editor.status,Is.EqualTo(expected),editor.observed);
            Assert.That(player.status,Is.EqualTo(editor.status),player.detail);Assert.That(player.score,Is.EqualTo(editor.score).Within(.0001));
            Assert.That(player.detail,Does.Contain(missing?"unverified":"state transition"));Assert.That(editor.observed,Does.Contain(missing?"unverified":"state transition"));
        }
        [TestCase(false,"fail")][TestCase(true,"pass")]
        public void PassiveCaptureCannotPassOnMotionWithoutExpectedState(bool transition,string expected)
        {
            var keyboard=InputSystem.AddDevice<Keyboard>();var capture=item.AddComponent<TesterInteractionCapture>();
            try
            {
                check.backend=ReplayBackend.InputSystem;check.input="<Keyboard>/w";check.measure=MovementAxis.Forward;
                capture.Configure(SceneManager.GetActiveScene().path,new[]{check});
                double clockBase=Time.realtimeSinceStartupAsDouble+10000;
                Action<double> sample=now=>typeof(TesterInteractionCapture).GetMethod("Sample",BindingFlags.NonPublic|BindingFlags.Instance)
                    .Invoke(capture,new object[]{SceneManager.GetActiveScene(),clockBase+now,true});
                InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());InputSystem.Update();sample(1);sample(1.2);
                InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.W));InputSystem.Update();
                item.transform.position=Vector3.forward*.5f;owner.responding=transition;sample(1.3);
                InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());InputSystem.Update();sample(1.4);
                var row=capture.Snapshot()[0];Assert.That(row.status,Is.EqualTo(expected),row.detail);
                Assert.That(row.score,Is.EqualTo(transition?1:0));
                var packet=JsonUtility.FromJson<DevicePerformanceCapture.Report>(JsonUtility.ToJson(new DevicePerformanceCapture.Report {
                    inputObservations=capture.Snapshot(),requiredInteractionRoutes=new[]{check.GameplayRoute}}));
                var editor=TesterInteractionCapture.Score(capture.Snapshot(),packet.requiredInteractionRoutes);
                var player=TesterInteractionCapture.ScorePlayer(packet);
                Assert.That(player.status,Is.EqualTo(editor.status));Assert.That(player.score,Is.EqualTo(editor.score));
            }
            finally {InputSystem.RemoveDevice(keyboard);}
        }
        private void Pump(IEnumerator routine,bool transition)
        {
            double deadline=Time.realtimeSinceStartupAsDouble+2;
            try
            {
                while(routine.MoveNext())
                {
                    Assert.That(Time.realtimeSinceStartupAsDouble,Is.LessThan(deadline),"Replay did not terminate.");
                    InputSystem.Update();
                    if(Keyboard.current!=null&&Keyboard.current.wKey.isPressed)
                    {item.transform.position=Vector3.forward*.5f;owner.responding=transition;}
                    System.Threading.Thread.Sleep(10);
                }
            }
            finally {(routine as IDisposable)?.Dispose();InputSystem.Update();}
        }
    }
}
