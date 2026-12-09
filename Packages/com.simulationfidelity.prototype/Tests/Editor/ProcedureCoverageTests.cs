using System;
using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public sealed class ProcedureCoverageTests
    {
        [Serializable] private sealed class Definitions { public GameplayProcedureTrace.OutcomeCheck[] checks; }
        private static GameplayProcedureTrace.Capture Capture(params GameplayProcedureTrace.OutcomeCheck[] checks)
        {
            var result = new GameplayProcedureTrace.Capture { procedureDefinition = JsonUtility.ToJson(new Definitions { checks=checks }) };
            foreach(var check in checks) result.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { status="untested",tracking=check.tracking });
            return result;
        }
        [Test] public void UnsupportedAndConfiguredUntestedAreDifferentAndExhaustive()
        {
            var capture = Capture(new GameplayProcedureTrace.OutcomeCheck { tracking=TrackingMode.NeedsReview },
                new GameplayProcedureTrace.OutcomeCheck { observedDirection=1,expectationReviewed=false },
                new GameplayProcedureTrace.OutcomeCheck { expected=true });
            var split = GameplayProcedureTrace.CoverageBreakdown(capture);
            Assert.That(split.Count(ProcedureCoverageKind.Unsupported), Is.EqualTo(2));
            Assert.That(split.Count(ProcedureCoverageKind.SupportedUntested), Is.EqualTo(1));
            Assert.That(split.remaining.Length, Is.EqualTo(GameplayProcedureTrace.Coverage(capture).untested));
        }
        [Test] public void MissingDefinitionsAreUnknownRatherThanAssumedSupported()
        {
            var capture = Capture(new GameplayProcedureTrace.OutcomeCheck()); capture.procedureDefinition=null;
            Assert.That(GameplayProcedureTrace.CoverageBreakdown(capture).Count(ProcedureCoverageKind.Unknown), Is.EqualTo(1));
        }
        [Test] public void TesterAssessmentAndIncompleteNoCodeAreNotCalledSupportedAutomatic()
        {
            var capture = Capture(new GameplayProcedureTrace.OutcomeCheck { tracking=TrackingMode.Tester,acceptanceCriteria="Observe result" },
                new GameplayProcedureTrace.OutcomeCheck { tracking=TrackingMode.NoCode,expectationReviewed=false });
            var split = GameplayProcedureTrace.CoverageBreakdown(capture);
            Assert.That(split.Count(ProcedureCoverageKind.AwaitingTester), Is.EqualTo(1));
            Assert.That(split.Count(ProcedureCoverageKind.Unsupported), Is.EqualTo(1));
        }
        [Test] public void RealPassesAndFailuresAreMeasuredAndNotInRemainingGroups()
        {
            var capture = Capture(new GameplayProcedureTrace.OutcomeCheck(),new GameplayProcedureTrace.OutcomeCheck());
            capture.outcomes[0].status="pass"; capture.outcomes[1].status="fail";
            var split = GameplayProcedureTrace.CoverageBreakdown(capture);
            Assert.That(split.automated, Is.EqualTo(2)); Assert.That(split.remaining, Is.Empty);
        }
        [Test] public void ActorIdentityAndTriggerEvidenceAreKeptWithoutMutatingReport()
        {
            var capture = Capture(new GameplayProcedureTrace.OutcomeCheck { trigger="signal",approachActorPath="Actor B" });
            capture.connections.Add(new GameplayProcedureTrace.Connection { source="signal" });
            capture.events.Add(new GameplayProcedureTrace.Occurrence { connection=0 });
            string original=JsonUtility.ToJson(capture);
            var row=GameplayProcedureTrace.CoverageBreakdown(capture).remaining[0];
            Assert.That(row.actor, Is.EqualTo("Actor B")); StringAssert.Contains("Trigger observed",row.reason);
            Assert.That(JsonUtility.ToJson(capture), Is.EqualTo(original));
        }
        [Test] public void DefinitionCountMismatchCannotAssignTheWrongSupportCategory()
        {
            var capture = Capture(new GameplayProcedureTrace.OutcomeCheck { tracking=TrackingMode.NeedsReview });
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { status="untested" });
            Assert.That(GameplayProcedureTrace.CoverageBreakdown(capture).Count(ProcedureCoverageKind.Unknown), Is.EqualTo(2));
        }
    }
}
