using System;
using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public sealed class DeviceProcedureParityTests
    {
        private static DevicePerformanceCapture.Report Packet()
        {
            var capture=new GameplayProcedureTrace.Capture { scene="Assets/Test.unity",editorTarget="WindowsPlayer",
                procedureDefinition="{\"checks\":[{\"tracking\":0},{\"tracking\":3}]}" };
            capture.configurationReport=new[]{new ReportObservation("valid","pass"),new ReportObservation("unsupported","untested")};
            capture.connectivityReport=new[]{new ReportObservation("ordered","pass"),new ReportObservation("ordered","pass")};
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { status="untested",occurrences=new[]{
                new GameplayProcedureTrace.OutcomeOccurrence { status="untested",resetWindow=true },
                new GameplayProcedureTrace.OutcomeOccurrence { status="pass",observedState="False",detail="2 seconds verified" } } });
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { status="untested",tracking=TrackingMode.NeedsReview });
            return new DevicePerformanceCapture.Report { scenePath=capture.scene,platform="WindowsPlayer",procedureDefinition=capture.procedureDefinition,
                gameplayProcedure=capture,xfamWeights=new[]{15f,35f,25f,25f} };
        }
        [Test] public void PlayerTransportAndEditorRecalculationProduceIdenticalScoresAndCoverage()
        {
            var report=Packet(); string original=JsonUtility.ToJson(report);
            var transported=JsonUtility.FromJson<DevicePerformanceCapture.Report>(original);
            var player=FidelityWindow.SharedPlayerProcedure(transported);
            var editor=GameplayCaptureHistory.Recalculate(report.gameplayProcedure);
            Assert.That(player.score,Is.EqualTo(editor.procedural.score)); Assert.That(player.status,Is.EqualTo(editor.procedural.status));
            Assert.That(player.score,Is.EqualTo(.8f).Within(.0001));
            Assert.That(GameplayProcedureTrace.CoverageBreakdown(editor).Count(ProcedureCoverageKind.Unsupported),Is.EqualTo(1));
            Assert.That(JsonUtility.ToJson(report),Is.EqualTo(original));
        }
        [Test] public void LegacyMilestonesCannotSubstituteForGameplayProceduralEvidence()
        {
            var report=Packet();report.gameplayProcedure=null;report.milestoneCount=3;report.milestonesInOrder=3;report.milestoneEvidenceStatus="pass";
            Assert.That(FidelityWindow.SharedPlayerProcedure(report).HasScore,Is.False);
        }
        [Test] public void MetricsOnlyPacketWithMaterializedEmptyCaptureIsNotComplete()
        {
            var report=Packet(); report.gameplayProcedure=new GameplayProcedureTrace.Capture();
            var transported=JsonUtility.FromJson<DevicePerformanceCapture.Report>(JsonUtility.ToJson(report));
            Assert.That(FidelityWindow.HasCompletedGameplayCapture(transported),Is.False);
            report=Packet(); report.gameplayProcedure.capturedUtc=DateTime.UtcNow.ToString("O");
            Assert.That(FidelityWindow.HasCompletedGameplayCapture(report),Is.True);
        }
        [TestCase("definition")] [TestCase("scene")] [TestCase("platform")]
        public void IncompatiblePlayerEvidenceRemainsPending(string mismatch)
        {
            var report=Packet(); if(mismatch=="definition")report.procedureDefinition="{}";
            if(mismatch=="scene")report.scenePath="Assets/Other.unity";
            if(mismatch=="platform")report.platform="Android";
            Assert.That(FidelityWindow.SharedPlayerProcedure(report).HasScore,Is.False);
        }
        [Test] public void PlayerFailuresCannotBeErasedByResetOrLaterPass()
        {
            var report=Packet(); var outcome=report.gameplayProcedure.outcomes[0];
            outcome.occurrences=new[]{new GameplayProcedureTrace.OutcomeOccurrence { status="fail",detail="Wrong state" },
                new GameplayProcedureTrace.OutcomeOccurrence { status="untested",resetWindow=true },new GameplayProcedureTrace.OutcomeOccurrence { status="pass" }};
            var result=GameplayCaptureHistory.Recalculate(report.gameplayProcedure);
            Assert.That(result.outcomes[0].status,Is.EqualTo("fail"));
            Assert.That(FidelityWindow.SharedPlayerProcedure(report).score,Is.EqualTo(result.procedural.score));
        }
    }
}
