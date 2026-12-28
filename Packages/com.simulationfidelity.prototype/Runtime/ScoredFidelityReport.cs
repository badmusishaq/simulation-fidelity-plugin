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
    }

    [Serializable]
    public sealed class ScoredCheck : CheckResult
    {
        public float score;
        public string verificationCoverage, evidenceConfidence;
        public ReportObservation[] observations;
        public VisualCoverageReport visualCoverage;
        public bool HasScore => status == "pass" || status == "fail";

        public ScoredCheck(string expected) : base("untested", expected, "Evidence unavailable.") { }

        public void Record(bool pass, float normalizedScore, string evidence)
        {
            status = pass ? "pass" : "fail";
            score = Mathf.Clamp01(normalizedScore);
            observed = evidence;
        }
    }

}
