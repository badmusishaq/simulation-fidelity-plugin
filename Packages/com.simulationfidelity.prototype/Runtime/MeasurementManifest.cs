using System;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class MeasurementManifest
    {
        public const string LegacyScoringModel = "XFAM-2026.12.17.2";
        public const string CurrentScoringModel = "XFAM-1.0";
        public string measurementUtc, gameplayUtc, configurationUtc, savedUtc;
        public string scene, target, unity, buildGuid, sceneDependencyHash, gameplaySceneDependencyHash;
        public string scoringModel, referenceHash, referenceJson, settingsJson;
        public string revisionOf, revisionReason;
        public float[] weights;
    }
}
