#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEngine;

namespace SimulationFidelity
{
    public static class FrameTimingProbe
    {
        private const int FrameCount = 600;

        public static IEnumerator Measure(ScoredCheck check, double budget, double passingRate, float zeroScoreRate, Action<int> beforeSample = null)
        {
            var intervals = new double[FrameCount];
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
                }
            }
            Array.Sort(intervals);
            double overBudgetFraction = (double)overBudget / intervals.Length;
            check.Record(overBudgetFraction <= passingRate,
                1 - (float)overBudgetFraction / zeroScoreRate,
                $"{overBudget}/{FrameCount} intervals over budget ({overBudgetFraction:P1}). " +
                $"p50 {intervals[299]:F2} ms, p95 {intervals[569]:F2} ms, p99 {intervals[593]:F2} ms, " +
                $"worst {intervals[599]:F2} ms. Longest over-budget streak: {longestMissStreak}.");
        }

    }
}
#endif
