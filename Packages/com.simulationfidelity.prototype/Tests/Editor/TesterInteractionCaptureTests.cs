using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace SimulationFidelity.Tests
{
    public sealed class TesterInteractionCaptureTests
    {
        [Test] public void AlternativeBindingCountCannotOverweightLogicalRoute()
        {
            var rows=new[]{new PlayerInputObservation {route="look",status="pass",score=1},
                new PlayerInputObservation {route="look",status="pass",score=1},
                new PlayerInputObservation {route="use",status="fail",score=0}};
            var result=TesterInteractionCapture.Score(rows,new[]{"look","use","look"});
            Assert.That(result.score,Is.EqualTo(.5f));
            Assert.That(result.status,Is.EqualTo("fail"));
        }
        [TestCase(true,false,"pass")]
        [TestCase(false,false,"untested")]
        [TestCase(true,true,"untested")]
        public void PassiveResponseRequiresObservedInput(bool input,bool drifting,string expected)
        {
            var target=new GameObject("XFAM passive test target");
            var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                var capture=target.AddComponent<TesterInteractionCapture>();var scene=SceneManager.GetActiveScene();
                // Keep this poll-only fixture's synthetic clock disjoint from real Input System event timestamps.
                double clockBase=Time.realtimeSinceStartupAsDouble+10000;
                System.Action<double> sample=time=>typeof(TesterInteractionCapture).GetMethod("Sample",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(capture,new object[]{scene,clockBase+time,true});
                capture.Configure(scene.path,new[]{new MovementReplay {targetPath=target.name,input="<Keyboard>/w",backend=ReplayBackend.InputSystem,measure=MovementAxis.Forward}});
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();
                sample(1);sample(1.2);
                if(drifting) { target.transform.position+=Vector3.forward*.0005f;sample(1.201); }
                if(input) { InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.W));InputSystem.Update(); }
                target.transform.position+=Vector3.forward*.3f;sample(1.3);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();sample(1.4);
                Assert.That(capture.Snapshot()[0].status,Is.EqualTo(expected));
            }
            finally { InputSystem.RemoveDevice(keyboard);Object.DestroyImmediate(target); }
        }
        [Test] public void MissingTesterRoutePreventsFinalScore()
        {
            var rows=new[]{new PlayerInputObservation {route="forward",status="pass",score=1}};
            Assert.That(TesterInteractionCapture.Score(rows,new[]{"forward","jump"}).HasScore,Is.False);
        }
        [Test] public void LegacyPacketRecoversRoutesButDoesNotDropOutstandingRequirements()
        {
            var packet=new DevicePerformanceCapture.Report {inputObservations=new[]{new PlayerInputObservation {route="forward",status="pass",score=1}}};
            Assert.That(TesterInteractionCapture.ScorePlayer(packet).score,Is.EqualTo(1));
            packet.unverifiedTargetInputRoutes=new[]{"jump"};
            Assert.That(TesterInteractionCapture.ScorePlayer(packet).HasScore,Is.False);
        }
        [Test] public void PlayerTransportAndEditorUseIdenticalInteractionScores()
        {
            var rows=new[]{new PlayerInputObservation {route="forward",status="pass",score=1},new PlayerInputObservation {route="jump",status="fail",score=.5f}};
            var packet=new DevicePerformanceCapture.Report {inputObservations=rows,requiredInteractionRoutes=new[]{"forward","jump"}};
            var transported=JsonUtility.FromJson<DevicePerformanceCapture.Report>(JsonUtility.ToJson(packet));
            var editor=TesterInteractionCapture.Score(rows,packet.requiredInteractionRoutes);
            var player=TesterInteractionCapture.Score(transported.inputObservations,transported.requiredInteractionRoutes);
            Assert.That(player.score,Is.EqualTo(.75f));Assert.That(player.score,Is.EqualTo(editor.score));Assert.That(player.status,Is.EqualTo("fail"));
        }
        [Test] public void MissingPlatformRouteCannotPassFromMotion()
        {
            Assert.That(TesterInteractionCapture.Score(new[]{new PlayerInputObservation {route="forward",status="pass",score=1}},new[]{"forward"},new[]{"touch forward"}).score,Is.Zero);
        }
    }
}
