#if UNITY_EDITOR
using System;
using UnityEngine;

namespace SimulationFidelity
{
    [Serializable]
    public class ScoredFidelityReport
    {
        public string target, unity, graphics, capturedUtc;
        public ScoredCheck visual, interaction, procedural, performance;
    }

    [Serializable]
    public sealed class ScoredCheck : CheckResult
    {
        public float score;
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
#endif
