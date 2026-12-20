using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class RenderedGeometry
    {
        public int triangleSamples, vertexSamples;
        public long trianglesP95, trianglesPeak, verticesP95, verticesPeak;

        internal static RenderedGeometry Summarize(List<long> triangles, List<long> vertices)
        {
            triangles.Sort();
            vertices.Sort();
            return new RenderedGeometry
            {
                triangleSamples = triangles.Count, vertexSamples = vertices.Count,
                trianglesP95 = Percentile(triangles, .95), trianglesPeak = Percentile(triangles, 1),
                verticesP95 = Percentile(vertices, .95), verticesPeak = Percentile(vertices, 1)
            };
        }

        private static long Percentile(List<long> values, double percentile) =>
            values.Count == 0 ? 0 : values[(int)Math.Ceiling(values.Count * percentile) - 1];

#if UNITY_EDITOR
        public static ScoredCheck Score(RenderedGeometry samples, long triangleBudget, long vertexBudget, bool requireCompleteEvidence = false)
        {
            var result = new ScoredCheck("Rendered geometry fits the selected frame-counter budgets.");
            if (samples == null)
                return result;
            var rows = new List<ReportObservation>();
            bool passed = true;
            int weight = 0;
            float points = 0;
            Add("Triangles p95", samples.trianglesP95, triangleBudget, samples.triangleSamples, .85, 1, 40);
            Add("Triangles peak", samples.trianglesPeak, triangleBudget, samples.triangleSamples, 1.10, 1.25, 20);
            Add("Vertices p95", samples.verticesP95, vertexBudget, samples.vertexSamples, .85, 1, 25);
            Add("Vertices peak", samples.verticesPeak, vertexBudget, samples.vertexSamples, 1.10, 1.25, 15);
            result.observations = rows.ToArray();
            int requiredWeight = (triangleBudget > 0 ? 60 : 0) + (vertexBudget > 0 ? 40 : 0);
            if (weight == 0 || requireCompleteEvidence && weight != requiredWeight)
            {
                result.observed = "Rendered geometry needs a budget and available frame counters.";
                return result;
            }
            result.Record(passed, points / weight, "Measured rendered geometry. Frame-counter budgets include a provisional allowance for extra render passes.");
            return result;

            void Add(string label, long actual, long budget, int count, double passAt, double failAt, int share)
            {
                if (budget <= 0 || count == 0 || actual < 0)
                {
                    rows.Add(new ReportObservation($"{label} · {(count > 0 ? actual.ToString("N0") : "Unavailable")} / " +
                        $"{(budget > 0 ? budget.ToString("N0") : "Unset")} budget", "untested"));
                    return;
                }
                double ratio = (double)actual / budget;
                string status = ratio <= passAt ? "pass" : ratio <= failAt ? "warning" : "fail";
                float score = Mathf.Clamp01((float)(1 - (ratio - passAt) / (2 * failAt - passAt)));
                rows.Add(new ReportObservation($"{label} · {actual:N0} / {budget:N0} budget · " +
                    $"{status} · {score * 100:F1}/100 · {count:N0} samples", status));
                passed &= status != "fail";
                points += score * share;
                weight += share;
            }
        }
#endif
    }
}
