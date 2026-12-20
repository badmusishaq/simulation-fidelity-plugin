using NUnit.Framework;

namespace SimulationFidelity.Tests
{
    public sealed class ProcedureRepetitionTests
    {
        [Test] public void OptionalRuleDefaultsToInactiveAfterUnitySerialization()
        {
            var check = UnityEngine.JsonUtility.FromJson<GameplayProcedureTrace.OutcomeCheck>("{\"repetition\":{}}");
            Assert.That(check.repetition.enabled, Is.False);
            Assert.That(ProcedureRepetitionPattern.TryParse("count", "if(count==2){count=0;state=!state;}",out var rule), Is.True);
            Assert.That(rule.enabled, Is.True);
        }
        private static RepetitionRule Rule(int threshold) => new RepetitionRule { threshold = threshold, stateMember = "direction", flipScaleX = true };
        [TestCase("pass", "fail", true, 0f)]
        [TestCase("fail", "pass", true, 1f)]
        [TestCase("pass", "untested", true, 0f)]
        [TestCase("pass", "fail", false, 1f)]
        public void ScoringUsesOneVerdictPerOutcome(string inferred, string requirement, bool approved, float credit)
        {
            var capture = new GameplayProcedureTrace.Capture { proceduralScoringVersion = 2 };
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult
            {
                status = inferred,
                requirementVerdict = requirement,
                approvedRequirement = approved ? new ProcedureRequirementApproval
                {
                    approvedBy = "QA", criteria = "Reversal threshold", approvedUtc = "2026-12-17T12:00:00Z"
                } : null
            });
            var revised = GameplayCaptureHistory.Recalculate(capture);
            Assert.That(revised.procedural.score, Is.EqualTo(.4f * credit).Within(.0001f));
            Assert.That(GameplayProcedureTrace.Coverage(revised).automated, Is.EqualTo(approved && requirement == "untested" ? 0 : 1));
            Assert.That(revised.outcomes[0].status, Is.EqualTo(inferred));
            Assert.That(GameplayProcedureTrace.Verdict(capture.outcomes[0], 2), Is.EqualTo(inferred));
            Assert.That(capture.proceduralScoringVersion, Is.EqualTo(2));
        }

        [Test]
        public void PolicyKeepsDiscoveryOutOfQualityAndWaitsForApprovedVerdicts()
        {
            var capture = new GameplayProcedureTrace.Capture { proceduralScoringVersion = GameplayProcedureTrace.CurrentProcedureScoringVersion };
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult
            {
                requirementVerdict = "pass",
                approvedRequirement = new ProcedureRequirementApproval
                {
                    approvedBy = "QA", criteria = "Required reversal", approvedUtc = "2026-12-17T12:00:00Z"
                }
            });
            Assert.That(capture.QualityFor(currentPolicy: true).score, Is.EqualTo(1));

            var discovered = new GameplayProcedureTrace.OutcomeResult { status = "untested" };
            capture.outcomes.Add(discovered);
            var quality = capture.QualityFor(currentPolicy: true);
            Assert.That(quality.score, Is.EqualTo(1));
            Assert.That(quality.verificationCoverage, Does.Contain("1/2 tracked"));

            discovered.approvedRequirement = capture.outcomes[0].approvedRequirement;
            discovered.requirementVerdict = "untested";
            quality = capture.QualityFor(currentPolicy: true);
            Assert.That(quality.HasScore, Is.False);
            Assert.That(quality.verificationCoverage, Does.Contain("1/2 approved"));

            discovered.requirementVerdict = "fail";
            quality = capture.QualityFor(currentPolicy: true);
            Assert.That(quality.status, Is.EqualTo("fail"));
            Assert.That(quality.score, Is.EqualTo(.5f));
        }

        [Test]
        public void SameObservedReversalCanPassInferredRuleAndFailApprovedRule()
        {
            var inferred = new RepetitionTracker(Rule(3), 0);
            var approved = new RepetitionTracker(Rule(4), 0);
            foreach (var tracker in new[] { inferred, approved })
            {
                for (int cycle = 0; cycle < 2; cycle++)
                {
                    bool state = cycle == 0;
                    float scale = state ? 1 : -1;
                    for (int count = 1; count <= 3; count++)
                    {
                        tracker.Increment(count - 1, count);
                        bool reverses = count == 3;
                        tracker.Boundary(count, reverses ? 0 : count, state, reverses ? !state : state,
                            scale, reverses ? -scale : scale);
                    }
                }
            }
            Assert.That(inferred.Status, Is.EqualTo("pass"));
            Assert.That(approved.Status, Is.EqualTo("fail"));
        }
        [TestCase(2)] [TestCase(3)] [TestCase(4)]
        public void AuthoredThresholdControlsReversalAcrossTwoCompleteCycles(int threshold)
        {
            var tracker = new RepetitionTracker(Rule(threshold), 0); bool state = true; float scale = 1;
            for (int cycle = 0; cycle < 2; cycle++)
                for (int count = 1; count <= threshold; count++)
                {
                    tracker.Increment(count - 1, count);
                    bool boundary = count == threshold;
                    tracker.Boundary(count, boundary ? 0 : count, state, boundary ? !state : state, scale, boundary ? -scale : scale);
                    if (boundary) { state = !state; scale = -scale; }
                }
            Assert.That(tracker.Status, Is.EqualTo("pass")); Assert.That(tracker.cycles, Is.EqualTo(2));
            Assert.That(tracker.boundaries, Is.EqualTo(2 * threshold));
        }
        [TestCase(0, false, -1)] [TestCase(1, false, 1)] [TestCase(0, true, -1)] [TestCase(0, false, 1)]
        public void IncorrectResetStateOrScaleFails(int after, bool stateAfter, float scaleAfter)
        {
            var rule = Rule(1); var tracker = new RepetitionTracker(rule, 0);
            tracker.Increment(0,1); tracker.Boundary(1,after,true,stateAfter,1,scaleAfter);
            // Only reset=0, state=false, scale=-1 is correct.
            Assert.That(tracker.Status, Is.EqualTo(after == 0 && !stateAfter && scaleAfter == -1 ? "untested" : "fail"));
        }
        [Test] public void EarlyReversalAndMissingCompletionCannotBeHiddenByLaterSuccess()
        {
            var tracker = new RepetitionTracker(Rule(2),0);
            tracker.Increment(0,1); tracker.Boundary(1,1,true,false,1,-1);
            tracker.Increment(1,2); tracker.Boundary(2,0,false,true,-1,1);
            Assert.That(tracker.Status, Is.EqualTo("fail"));
            var missing = new RepetitionTracker(Rule(2),0); missing.Increment(0,1); missing.Increment(1,2);
            Assert.That(missing.Status, Is.EqualTo("fail"));
        }
        [Test] public void PartialCycleAndMidCycleAttachmentDoNotClaimFullCoverage()
        {
            var tracker = new RepetitionTracker(Rule(3),2);
            tracker.Increment(2,3); tracker.Boundary(3,0,true,false,1,-1);
            Assert.That(tracker.cycles, Is.Zero); Assert.That(tracker.Status, Is.EqualTo("untested"));
        }
        [Test] public void InequalityAndDescendingCountersUseTheConfiguredRule()
        {
            var rule = new RepetitionRule { threshold = 0, resetValue = 2, delta = -1, minimumCycles = 1, comparison = ThresholdComparison.AtMost };
            var tracker = new RepetitionTracker(rule,2);
            tracker.Increment(2,1); tracker.Boundary(1,1,false,false);
            tracker.Increment(1,0); tracker.Boundary(0,2,false,true);
            Assert.That(tracker.Status, Is.EqualTo("pass"));
        }
        [TestCase(2)] [TestCase(3)] [TestCase(4)]
        public void SourceAdapterExtractsProjectSpecificThresholdRatherThanAssumingThree(int threshold)
        {
            Assert.That(ProcedureRepetitionPattern.TryParse("repeats", $"if (repeats == {threshold}) {{ repeats = 0; Vector3 scale = transform.localScale; scale.x *= -1; transform.localScale = scale; left = !left; }}", out var rule), Is.True);
            Assert.That(rule.threshold, Is.EqualTo(threshold)); Assert.That(rule.stateMember, Is.EqualTo("left")); Assert.That(rule.flipScaleX, Is.True);
        }
        [Test] public void SourceAdapterRetainsFieldThresholdAndRejectsUnknownExpressionsOrExtraSideEffects()
        {
            Assert.That(ProcedureRepetitionPattern.TryParse("count", "if(count >= limit){count=0; state=!state;}",out var rule), Is.True);
            Assert.That(rule.thresholdMember, Is.EqualTo("limit")); Assert.That(rule.comparison, Is.EqualTo(ThresholdComparison.AtLeast));
            Assert.That(ProcedureRepetitionPattern.TryParse("count", "if(count == GetLimit()){count=0; state=!state;}",out _), Is.False);
            Assert.That(ProcedureRepetitionPattern.TryParse("count", "if(count==3){count=0; Unknown(); state=!state;}",out _), Is.False);
            Assert.That(ProcedureRepetitionPattern.TryParse("count", "// if(count==3){count=0; state=!state;}",out _), Is.False);
            Assert.That(ProcedureRepetitionPattern.TryParse("count", "var text=\"if(count==3){count=0; state=!state;}\";",out _), Is.False);
        }
    }
}
