using System;
using UnityEngine;

namespace SimulationFidelity
{
    // Version zero identifies archived frequency-only packets. Keep this separate
    // from the policy for visual, interaction and procedure approvals.
    [Serializable]
    public struct PacingPolicy
    {
        public const int MaximumPenalty = 1;
        public int version;
        public float passingRms, zeroRms, maximumIntervalMs;
        public int maximumStreak;

        public static PacingPolicy Default => new PacingPolicy
        {
            version = MaximumPenalty, passingRms = .05f, zeroRms = .50f
        };

        public bool Valid => version == MaximumPenalty && passingRms >= 0 && zeroRms > passingRms &&
            !float.IsInfinity(zeroRms) && maximumIntervalMs >= 0 && !float.IsInfinity(maximumIntervalMs) &&
            maximumStreak >= 0;
    }

    public struct FramePacing
    {
        public bool available, passed;
        public int misses, rawMisses, longestStreak;
        public double rms, worstMs;
        public float frequency, severity, score;

        public static float Credit(float value, float pass, float zero) =>
            Mathf.Clamp01((zero - value) / (zero - pass));

        public static FramePacing Measure(double[] intervals, double budgetMs, double toleranceMs,
            float passRate, float zeroRate, PacingPolicy policy)
        {
            if (!policy.Valid || intervals == null || intervals.Length == 0 ||
                !(budgetMs > 0 && budgetMs <= 1000) || !(toleranceMs >= 0 && toleranceMs <= 5) ||
                !(passRate >= 0 && passRate < zeroRate && zeroRate <= 1)) return default;
            double deadline = budgetMs + Math.Min(toleranceMs, budgetMs * .1);
            var result = new FramePacing();
            double sum = 0;
            int streak = 0;
            foreach (double ms in intervals)
            {
                if (!(ms > 0) || double.IsInfinity(ms)) return default;
                result.worstMs = Math.Max(result.worstMs, ms);
                if (ms > budgetMs) result.rawMisses++;
                if (ms <= deadline)
                {
                    streak = 0;
                    continue;
                }
                result.misses++;
                result.longestStreak = Math.Max(result.longestStreak, ++streak);
                double excess = (ms - deadline) / budgetMs;
                sum += excess * excess;
            }
            if (double.IsInfinity(sum)) return default;
            result.rms = Math.Sqrt(sum / intervals.Length);
            float rate = (float)result.misses / intervals.Length;
            result.frequency = Credit(rate, passRate, zeroRate);
            result.severity = Credit((float)result.rms, policy.passingRms, policy.zeroRms);
            result.score = Math.Min(result.frequency, result.severity);
            result.available = true;
            result.passed = rate <= passRate && (float)result.rms <= policy.passingRms &&
                (policy.maximumIntervalMs == 0 || result.worstMs <= policy.maximumIntervalMs) &&
                (policy.maximumStreak == 0 || result.longestStreak <= policy.maximumStreak);
            return result;
        }

        public static FramePacing FromReport(DevicePerformanceCapture.Report report)
        {
            if (report.pacing.version == 0)
            {
                int count = report.timingToleranceMs > 0 ? report.overPacingBudget : report.overBudget;
                float rate = (float)count / report.frames;
                return new FramePacing { available = report.frames > 0, misses = count,
                    passed = rate <= report.passingMissRate,
                    score = Credit(rate, report.passingMissRate, report.zeroScoreMissRate) };
            }
            if (report.frameIntervalsMs?.Length != report.frames) return default;
            var result = Measure(report.frameIntervalsMs, 1000d / report.targetFps, report.timingToleranceMs,
                report.passingMissRate, report.zeroScoreMissRate, report.pacing);
            return result.misses == report.overPacingBudget && result.rawMisses == report.overBudget ? result : default;
        }

        public string Describe(PacingPolicy policy)
        {
            if (policy.version == 0) return "Historical timing · frequency only";
            if (!available) return "Timing pending · incomplete or inconsistent intervals or unsupported policy";
            string max = policy.maximumIntervalMs > 0 ? $" / limit {policy.maximumIntervalMs:G} ms" : "";
            string streak = policy.maximumStreak > 0 ? $" / limit {policy.maximumStreak}" : "";
            return $"Maximum penalty · timing {score:P2} · frequency credit {frequency:P2} · severity credit {severity:P2}\n" +
                $"RMS overrun {rms:F5} frame budgets · pass ≤ {policy.passingRms:G}, zero ≥ {policy.zeroRms:G}\n" +
                $"Worst {worstMs:F2} ms{max} · longest late streak {longestStreak}{streak}";
        }
    }
}
