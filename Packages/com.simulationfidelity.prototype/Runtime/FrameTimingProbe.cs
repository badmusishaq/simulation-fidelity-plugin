#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEngine;

namespace SimulationFidelity
{
    public static class FrameTimingProbe
    {
        public const int DefaultSampleCount = 600;

        public static float ScoreMissRate(float missRate, float passRate, float zeroRate) =>
            FramePacing.Credit(missRate, passRate, zeroRate);

        public static IEnumerator Measure(ScoredCheck check, double budget, double passingRate, float zeroScoreRate,
            Action<int> beforeSample = null, int sampleCount = DefaultSampleCount, Action<int> sampled = null, float toleranceMs = 0,
            PacingPolicy? policy = null, Action<double[]> retain = null)
        {
            var intervals = new double[sampleCount];
            double previous = Time.realtimeSinceStartupAsDouble;
            double allowedBudget = budget + Math.Min(toleranceMs, budget * .1);
            double totalMs = 0;
            for (int i = 0; i < intervals.Length; i++)
            {
                yield return null;
                beforeSample?.Invoke(i + 1);
                double now = Time.realtimeSinceStartupAsDouble;
                intervals[i] = (now - previous) * 1000;
                totalMs += intervals[i];
                previous = now;
                sampled?.Invoke(i + 1);
            }
            var limits = policy ?? PacingPolicy.Default;
            var timing = FramePacing.Measure(intervals, budget, toleranceMs, (float)passingRate, zeroScoreRate, limits);
            retain?.Invoke((double[])intervals.Clone());
            if (!timing.available)
            {
                check.observed = timing.Describe(limits);
                yield break;
            }
            Array.Sort(intervals);
            double overBudgetFraction = (double)timing.misses / intervals.Length;
            check.Record(timing.passed, timing.score, timing.Describe(limits));
            check.observations = new[]
            {
                new ReportObservation($"Average FPS · {1000 * sampleCount / totalMs:F1} actual / {1000 / budget:F1} target", null),
                new ReportObservation($"{timing.misses}/{sampleCount} intervals over {allowedBudget:F2} ms after tolerance ({overBudgetFraction:P1}).", overBudgetFraction > passingRate ? "fail" : "pass"),
                new ReportObservation(timing.Describe(limits), check.status),
                new ReportObservation($"Raw intervals over the {budget:F2} ms target period · {timing.rawMisses}/{sampleCount}", null),
                new ReportObservation($"p50 {Percentile(intervals, .50):F2} ms, p95 {Percentile(intervals, .95):F2} ms, " +
                    $"p99 {Percentile(intervals, .99):F2} ms, worst {intervals[sampleCount - 1]:F2} ms. " +
                    $"Longest over-budget streak: {timing.longestStreak}.", null)
            };
        }

        private static double Percentile(double[] sorted, double fraction) =>
            sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];

    }
}
#endif
