using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public class AcceptanceTests
    {
        ScoredFidelityReport r;
        [SetUp] public void Setup()
        {
            r = new ScoredFidelityReport { scoringPolicy = MeasurementManifest.CurrentScoringModel,
                procedural = new ScoredCheck("receiver"), performance = new ScoredCheck("frame") };
        }
        [Test] public void CoverageIncludesFailuresAndExcludesUnmeasuredWeight()
        {
            r.performance.Record(false,0,"late");
            Assert.AreEqual(15f,r.WeightedDimensionCoverage(new float[]{15,20,50,15}));
            r.procedural.Record(true,1,"ready");
            Assert.AreEqual(65f,r.WeightedDimensionCoverage(new float[]{.15f,.2f,.5f,.15f}).Value,.0001f);
            Assert.AreEqual(100f,r.WeightedDimensionCoverage(new float[]{0,0,50,50}));
            Assert.IsNull(r.WeightedDimensionCoverage(new float[4]));
            Assert.IsNull(r.WeightedDimensionCoverage(new float[]{1,1,1,float.NaN}));
            Assert.IsNull(r.WeightedDimensionCoverage(new float[]{1,-1,1,1}));
            Assert.IsNull(r.WeightedDimensionCoverage(null));
        }
        [Test] public void UnscoredFailureSurvivesSerializationWithoutGrantingCredit()
        {
            r.procedural.confirmedFailure = true;
            r.acceptance.mandatory = RequiredChecks.Procedural;
            var copy=JsonUtility.FromJson<ScoredFidelityReport>(JsonUtility.ToJson(r));
            Assert.AreEqual("Fail",copy.acceptance.Evaluate(copy,null,out var reason));
            StringAssert.Contains("Pending",reason);
            Assert.IsFalse(copy.procedural.HasScore);
            Assert.AreEqual(0f,copy.WeightedDimensionCoverage(new float[]{0,0,100,0}));
            r.acceptance.mandatory = RequiredChecks.None;
            r.acceptance.proceduralMinimum = 70;
            Assert.AreEqual("Pending",r.acceptance.Evaluate(r,null,out _));
        }
        [Test] public void MissingPrerequisiteAndPrematureActionFailWithoutProducingAScore()
        {
            var capture = new GameplayProcedureTrace.Capture
                { proceduralScoringVersion = GameplayProcedureTrace.CurrentProcedureScoringVersion };
            foreach (string step in new[] {"A","B","C","D"})
                capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult {
                    approvedRequirement = new ProcedureRequirementApproval {
                        approvedBy = "QA", criteria = step, approvedUtc = "2026-12-17T12:00:00Z"
                    },
                    requirementVerdict = step == "C" ? "untested" : step == "D" ? "fail" : "pass"
                });
            r.procedural = capture.QualityFor(true);
            r.acceptance.mandatory = RequiredChecks.Procedural;
            Assert.IsFalse(r.procedural.HasScore);
            StringAssert.Contains("3/4 approved", r.procedural.verificationCoverage);
            Assert.AreEqual("Fail", r.acceptance.Evaluate(r,null,out _));
            capture.outcomes[3].requirementVerdict = "untested";
            r.procedural = capture.QualityFor(true);
            Assert.AreEqual("Pending", r.acceptance.Evaluate(r,null,out _));
        }
        [Test] public void DiagnosticFailureIsNotAMandatoryVerdict()
        {
            r.procedural.observations = new[]{new ReportObservation("diagnostic","fail")};
            r.acceptance.mandatory=RequiredChecks.Procedural;
            Assert.AreEqual("Pending",r.acceptance.Evaluate(r,null,out _));
        }
        [Test] public void LegacyUnconfigured() => Assert.AreEqual("Unconfigured", r.acceptance.Evaluate(r,100,out _));
        [Test] public void RequiredEvenWithoutTotal()
        {
            r.acceptance.mandatory = RequiredChecks.Procedural;
            Assert.AreEqual("Pending",r.acceptance.Evaluate(r,null,out _));
            r.procedural.Record(true,1,"ready");
            Assert.AreEqual("Pass",r.acceptance.Evaluate(r,null,out _));
            r.procedural.Record(false,1,"late");
            Assert.AreEqual("Fail",r.acceptance.Evaluate(r,100,out _));
        }
        [Test] public void FailurePrecedesMissing()
        {
            r.acceptance.mandatory = RequiredChecks.Performance | RequiredChecks.Procedural;
            r.performance.Record(false,.3f,"stall");
            Assert.AreEqual("Fail",r.acceptance.Evaluate(r,null,out var reason));
            StringAssert.Contains("Performance",reason);
            StringAssert.Contains("Procedural",reason);
        }
        [Test] public void SnapshotAndFloors()
        {
            r.acceptance.performanceMinimum = 75;
            r.acceptance.overallMinimum = 80;
            r.performance.Record(false,.75f,"partial");
            var saved = JsonUtility.FromJson<ScoredFidelityReport>(JsonUtility.ToJson(r));
            r.acceptance.performanceMinimum = 76;
            Assert.AreEqual("Fail",r.acceptance.Evaluate(r,100,out _));
            Assert.AreEqual("Pass",saved.acceptance.Evaluate(saved,80,out _));
            Assert.AreEqual("Fail",saved.acceptance.Evaluate(saved,79.99f,out _));
            Assert.AreEqual("Pending",saved.acceptance.Evaluate(saved,null,out _));
            saved.diagnosticOnly = true;
            Assert.AreEqual("Pending",saved.acceptance.Evaluate(saved,90,out _));
        }
    }
}
