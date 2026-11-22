using System;
using UnityEngine;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class BenchProfile
    {
        public string id, version;
        public Target target;
        public Setup setup;
        public Bindings actions;
        public Check[] checks;
        public Run[] runs;

        [Serializable] public sealed class Target { public int nominalHz; public int[] resolution; }
        [Serializable] public sealed class Setup { public float initialAngleDeg, stepDeg, targetAngleDeg, toleranceDeg; }
        [Serializable] public sealed class Bindings { public string rotate, seat, @lock, reset; }
        [Serializable] public sealed class Run { public string id; public Change change; public string[] expectedFailures; }
        [Serializable]
        public sealed class Change
        {
            public string kind, target, action, from, to, allowFrom;
            public int everyNthInterval, delayMs;
        }
        [Serializable]
        public sealed class Check
        {
            public string id, inputKey, expectedAction, passCondition;
            public int expectedActionCount, warmupSeconds, sampleCount;
            public float expectedAngleDeg, toleranceDeg;
            public double budgetMs, maxOverBudgetFraction;
            public Path[] expectedPaths;
        }
        [Serializable] public sealed class Path { public string id; public Step[] steps; }
        [Serializable] public sealed class Step { public string action, outcome, state; }

        public static BenchProfile Load() =>
            JsonUtility.FromJson<BenchProfile>(Resources.Load<TextAsset>("XfamBenchProfile").text);

        public Check Find(string id) => Array.Find(checks, check => check.id == id);
    }

    [Serializable]
    public sealed class FidelityReport
    {
        public int schemaVersion = 1;
        public string profileId, profileVersion, selectedTarget, observedEnvironment, buildVersion, unityVersion;
        public string hardware, graphicsApi, capturedUtc, refreshRateHz;
        public int width, height, targetFrameRate, vSyncCount;
        public VariantResult[] runs;
    }

    [Serializable]
    public sealed class VariantResult
    {
        public string id, screenshot;
        public string[] expectedFailures;
        public CheckResult visual, interaction, procedural, performance;
    }

    [Serializable]
    public sealed class CheckResult
    {
        public string status, expected, observed;

        public CheckResult(string status, string expected, string observed)
        {
            this.status = status;
            this.expected = expected;
            this.observed = observed;
        }
    }
}
