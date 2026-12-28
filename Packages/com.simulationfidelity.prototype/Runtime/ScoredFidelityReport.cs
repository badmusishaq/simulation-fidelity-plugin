using System;
using UnityEngine;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class ReportObservation
    {
        public string text;
        public string status;

        public ReportObservation(string text, string status)
        {
            this.text = text;
            this.status = status;
        }
    }

    [Serializable]
    public class ScoredFidelityReport
    {
        public string target, unity, graphics, capturedUtc, scoringPolicy;
        public bool diagnosticOnly;
        public AcceptancePolicy acceptance;
        public string benchmarkSummary, benchmarkDetails;
        public bool UsesCurrentPolicy => scoringPolicy == MeasurementManifest.CurrentScoringModel;
        public ScoredCheck visual, interaction, procedural, performance;

        // Accept either normalized weights or the percentages stored in device manifests.
        public float? WeightedDimensionCoverage(float[] weights)
        {
            if (weights?.Length != 4) return null;
            var checks = new[] { visual, interaction, procedural, performance };
            double total = 0, covered = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                float weight = weights[i];
                if (!(weight >= 0) || float.IsInfinity(weight)) return null;
                total += weight;
                if (checks[i]?.HasScore == true && checks[i].score >= 0 && checks[i].score <= 1)
                    covered += weight;
            }
            return total > 0 ? (float?)(100 * covered / total) : null;
        }
    }

    [Serializable]
    public sealed class ScoredCheck : CheckResult
    {
        public float score;
        // Only adjudicated requirements count, never diagnostic rows or missing observations.
        public bool confirmedFailure;
        public string verificationCoverage, evidenceConfidence;
        public ReportObservation[] observations;
        public VisualCoverageReport visualCoverage;
        public bool HasScore => status == "pass" || status == "fail";

        public ScoredCheck(string expected) : base("untested", expected, "Evidence unavailable.") { }

        public void Record(bool pass, float normalizedScore, string evidence)
        {
            confirmedFailure = false; // A complete verdict is represented by status.
            status = pass ? "pass" : "fail";
            score = Mathf.Clamp01(normalizedScore);
            observed = evidence;
        }
    }

}
