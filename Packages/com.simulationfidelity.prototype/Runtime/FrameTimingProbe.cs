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
            Mathf.Clamp01((zeroRate - missRate) / (zeroRate - passRate));

        public static IEnumerator Measure(ScoredCheck check, double budget, double passingRate, float zeroScoreRate,
            Action<int> beforeSample = null, int sampleCount = DefaultSampleCount, Action<int> sampled = null, float toleranceMs = 0)
        {
            var intervals = new double[sampleCount];
            double previous = Time.realtimeSinceStartupAsDouble;
            int overBudget = 0;
            int rawMisses = 0;
            double allowedBudget = budget + Math.Min(toleranceMs, budget * .1);
            int currentMissStreak = 0;
            int longestMissStreak = 0;
            double totalMs = 0;
            for (int i = 0; i < intervals.Length; i++)
            {
                yield return null;
                beforeSample?.Invoke(i + 1);
                double now = Time.realtimeSinceStartupAsDouble;
                intervals[i] = (now - previous) * 1000;
                totalMs += intervals[i];
                previous = now;
                if (intervals[i] > budget) rawMisses++;
                if (intervals[i] > allowedBudget)
                {
                    overBudget++;
                    longestMissStreak = Math.Max(longestMissStreak, ++currentMissStreak);
                }
                else
                    currentMissStreak = 0;
                sampled?.Invoke(i + 1);
            }
            Array.Sort(intervals);
            double overBudgetFraction = (double)overBudget / intervals.Length;
            bool passed = overBudgetFraction <= passingRate;
            check.Record(passed, ScoreMissRate((float)overBudgetFraction, (float)passingRate, zeroScoreRate), null);
            check.observations = new[]
            {
                new ReportObservation($"Average FPS · {1000 * sampleCount / totalMs:F1} actual / {1000 / budget:F1} target", null),
                new ReportObservation($"{overBudget}/{sampleCount} intervals over {allowedBudget:F2} ms after tolerance ({overBudgetFraction:P1}).", check.status),
                new ReportObservation($"Raw intervals over the {budget:F2} ms target period · {rawMisses}/{sampleCount}", null),
                new ReportObservation($"p50 {Percentile(intervals, .50):F2} ms, p95 {Percentile(intervals, .95):F2} ms, " +
                    $"p99 {Percentile(intervals, .99):F2} ms, worst {intervals[sampleCount - 1]:F2} ms. " +
                    $"Longest over-budget streak: {longestMissStreak}.", null)
            };
        }

        private static double Percentile(double[] sorted, double fraction) =>
            sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];

    }
}
#endif
