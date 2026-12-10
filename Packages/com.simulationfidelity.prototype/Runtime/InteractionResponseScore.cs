using System;
using UnityEngine;

namespace SimulationFidelity
{
    public static class InteractionResponseScore
    {
        public static bool StableBaseline(float baseline, float required) => !float.IsNaN(baseline) && !float.IsInfinity(baseline) && required > 0 && baseline < required * .25f;
        // Shared by Editor and player: movement alone cannot establish a working binding.
        public static string Evaluate(MovementReplay replay, bool deliveryObservable, bool delivered, float baseline,
            float peak, double latencyMs, out float score)
        {
            score = 0;
            if (!StableBaseline(baseline, replay.minimumDistance) || !deliveryObservable) return "untested";
            if (!delivered || double.IsNaN(latencyMs) || latencyMs <= 0 || float.IsNaN(peak) || float.IsInfinity(peak)) return "fail";
            float distance = Mathf.Clamp01(peak / replay.minimumDistance);
            float response = InteractionTimingEvidence.Credit(latencyMs,replay.maximumResponseMilliseconds,replay.responseDeadlineMilliseconds);
            score = distance * response;
            return distance == 1 && response == 1 ? "pass" : "fail";
        }
    }
}
