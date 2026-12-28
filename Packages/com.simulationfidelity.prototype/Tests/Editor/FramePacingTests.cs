using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public class FramePacingTests
    {
        static FramePacing Score(double[] values, PacingPolicy? policy = null) =>
            FramePacing.Measure(values, 1000d / 60, .75, .05f, .20f, policy ?? PacingPolicy.Default);

        [TestCase(0, 6, 1)]
        [TestCase(30, 18, 1)]
        [TestCase(60, 18, .666667)]
        [TestCase(60, 30, .580551)]
        [TestCase(60, 100, 0)]
        [TestCase(120, 18, 0)]
        [TestCase(1, 100, .661584)]
        [TestCase(1, 500, 0)]
        public void WeakerCreditLimitsTiming(int count, double duration, double expected)
        {
            var t = Score(Enumerable.Repeat(duration,count).Concat(Enumerable.Repeat(6d,600-count)).ToArray());
            Assert.IsTrue(t.available);
            Assert.AreEqual(count,t.misses);
            Assert.AreEqual(expected,t.score,.00001);
            Assert.AreEqual(expected == 1,t.passed);
        }

        [Test]
        public void HardLimitsOnlyAffectVerdicts()
        {
            var trace = Enumerable.Repeat(6d,600).ToArray();
            trace[1] = trace[2] = 18;
            var policy = PacingPolicy.Default;
            policy.maximumStreak = 1;
            var t = Score(trace,policy);
            Assert.AreEqual(1,t.score);
            Assert.IsFalse(t.passed);
            trace[2] = 6;
            trace[3] = 18;
            Assert.IsTrue(Score(trace,policy).passed);
            policy.maximumIntervalMs = 17.8f;
            Assert.IsFalse(Score(trace,policy).passed);
        }

        [Test]
        public void RejectMissingOrInvalidEvidence()
        {
            Assert.IsFalse(Score(null).available);
            Assert.IsFalse(Score(new double[0]).available);
            foreach (double invalid in new[]{0d,-1,double.NaN,double.PositiveInfinity})
                Assert.IsFalse(Score(new[]{invalid}).available);
            var policy = PacingPolicy.Default;
            policy.zeroRms = policy.passingRms;
            Assert.IsFalse(Score(new[]{10d},policy).available);
        }

        [Test]
        public void PacketRoundTripDistinguishesLegacyFromMissingNewData()
        {
            var report = new DevicePerformanceCapture.Report { frames=600, targetFps=60,
                overBudget=1, overPacingBudget=1, timingToleranceMs=.75f,
                passingMissRate=.05f, zeroScoreMissRate=.2f };
            Assert.AreEqual(1,FramePacing.FromReport(report).score);
            report.pacing = PacingPolicy.Default;
            Assert.IsFalse(FramePacing.FromReport(report).available);
            report.frameIntervalsMs = Enumerable.Repeat(6d,600).ToArray();
            report.frameIntervalsMs[5] = 100;
            var copy = JsonUtility.FromJson<DevicePerformanceCapture.Report>(JsonUtility.ToJson(report));
            Assert.AreEqual(.661584,FramePacing.FromReport(copy).score,.00001);
            copy.overPacingBudget = 0;
            Assert.IsFalse(FramePacing.FromReport(copy).available);
        }

        [Test]
        public void ToleranceCappedAndDeadlineInclusive()
        {
            var result = FramePacing.Measure(new[]{10d,11d,11.1},10,5,.05f,.20f,PacingPolicy.Default);
            Assert.AreEqual(2,result.rawMisses);
            Assert.AreEqual(1,result.misses);
        }
    }
}
