#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEngine;

namespace SimulationFidelity
{
    public static class FrameTimingProbe
    {
        public const int DefaultSampleCount = 600;

        public static IEnumerator Measure(ScoredCheck check, double budget, double passingRate, float zeroScoreRate,
            Action<int> beforeSample = null, int sampleCount = DefaultSampleCount, Action<int> sampled = null)
        {
            var intervals = new double[sampleCount];
            double previous = Time.realtimeSinceStartupAsDouble;
            int overBudget = 0;
            int currentMissStreak = 0;
            int longestMissStreak = 0;
            for (int i = 0; i < intervals.Length; i++)
            {
                yield return null;
                beforeSample?.Invoke(i + 1);
                double now = Time.realtimeSinceStartupAsDouble;
                intervals[i] = (now - previous) * 1000;
                previous = now;
                if (intervals[i] > budget)
                {
                    overBudget++;
                    longestMissStreak = Math.Max(longestMissStreak, ++currentMissStreak);
                }
                else
                {
                    currentMissStreak = 0;
                sampled?.Invoke(i + 1);
                }
            }
            Array.Sort(intervals);
            double overBudgetFraction = (double)overBudget / intervals.Length;
            bool passed = overBudgetFraction <= passingRate;
            check.Record(passed, 1 - (float)overBudgetFraction / zeroScoreRate, null);
            check.observations = new[]
            {
                new ReportObservation($"{overBudget}/{sampleCount} intervals over budget ({overBudgetFraction:P1}).", check.status),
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
