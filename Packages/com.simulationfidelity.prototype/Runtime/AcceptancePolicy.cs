using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimulationFidelity
{
    [Flags]
    public enum RequiredChecks { None = 0, Visual = 1, Interaction = 2, Procedural = 4, Performance = 8 }

    [Serializable]
    public struct AcceptancePolicy
    {
        [Tooltip("Require the existing check verdicts, even for dimensions with zero weight.")]
        public RequiredChecks mandatory;
        [Tooltip("Optional score floors in points. Zero disables an individual floor.")]
        [Range(0,100)] public float visualMinimum, interactionMinimum, proceduralMinimum, performanceMinimum;
        [Range(0,100)] public float overallMinimum;

        public string Evaluate(ScoredFidelityReport report, float? totalPoints, out string reason)
        {
            var failures = new List<string>();
            var missing = new List<string>();
            var selected = mandatory;
            bool configured = selected != 0;
            if (((int)mandatory & ~15) != 0) missing.Add("Unknown mandatory check");
            void Check(RequiredChecks flag, ScoredCheck check, float floor)
            {
                bool required = (selected & flag) != 0;
                if (!required && floor == 0) return;
                configured = true;
                if (check?.HasScore != true)
                {
                    if (required && check?.confirmedFailure == true)
                        failures.Add(flag + " requirement failed");
                    missing.Add(flag + " evidence");
                    return;
                }
                if (required && check.status == "fail") failures.Add(flag + " check failed");
                if (!(check.score >= 0 && check.score <= 1)) missing.Add(flag + " invalid score");
                else Floor(flag.ToString(), check.score * 100, floor);
            }
            void Floor(string name, float? points, float floor)
            {
                if (floor == 0) return;
                configured = true;
                if (!(floor > 0 && floor <= 100)) missing.Add(name + " invalid minimum");
                else if (!(points >= 0 && points <= 100.0001f)) missing.Add(name + " score");
                else if (points.Value < floor) failures.Add($"{name} {points.Value:G8} below {floor:G8}");
            }
            Check(RequiredChecks.Visual, report?.visual, visualMinimum);
            Check(RequiredChecks.Interaction, report?.interaction, interactionMinimum);
            Check(RequiredChecks.Procedural, report?.procedural, proceduralMinimum);
            Check(RequiredChecks.Performance, report?.performance, performanceMinimum);
            Floor("XFAM", totalPoints, overallMinimum);
            if (!configured) { reason = "No mandatory checks or minimums selected."; return "Unconfigured"; }
            if (report == null || report.diagnosticOnly || !report.UsesCurrentPolicy)
                missing.Add("Current verified target required");
            bool failed = failures.Count > 0;
            failures.AddRange(missing.ConvertAll(item => "Pending — " + item));
            reason = failures.Count == 0 ? "All configured requirements satisfied." : string.Join("\n", failures);
            return failed ? "Fail" : missing.Count > 0 ? "Pending" : "Pass";
        }
    }
}
