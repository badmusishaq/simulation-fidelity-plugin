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
