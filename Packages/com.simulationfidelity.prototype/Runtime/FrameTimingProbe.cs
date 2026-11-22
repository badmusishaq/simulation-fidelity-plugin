#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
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
            for (int i = 0; i < intervals.Length; i++)
            {
                yield return null;
                beforeSample?.Invoke(i + 1);
                double now = Time.realtimeSinceStartupAsDouble;
                intervals[i] = (now - previous) * 1000;
                previous = now;
            }
            int over = intervals.Count(interval => interval > budget);
            Array.Sort(intervals);
            double overBudgetFraction = (double)over / intervals.Length;
            check.Record(overBudgetFraction <= passingRate,
                1 - (float)overBudgetFraction / zeroScoreRate,
                $"{over}/{FrameCount} intervals over budget ({overBudgetFraction:P1}). p95 {intervals[569]:F2} ms, p99 {intervals[593]:F2} ms.");

        }

    }
}
#endif
