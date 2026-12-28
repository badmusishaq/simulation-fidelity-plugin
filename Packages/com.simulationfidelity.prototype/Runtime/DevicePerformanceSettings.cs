using UnityEngine;

namespace SimulationFidelity
{
    public sealed class DevicePerformanceSettings : ScriptableObject
    {
        public const string ResourceName = "XfamDevicePerformanceCapture";
        public bool armed;
        public string profileGuid, scenePath, intendedPlatform;
        public float targetFps;
        public float timingToleranceMs;
        public PacingPolicy pacing;
        public int frameSamples;
        public float passingMissRate, zeroScoreMissRate, geometryWeight, geometryScore;
        public string geometryStatus;
        public long renderedTriangleBudget, renderedVertexBudget;
        public bool automaticStartupCapture;
        public bool renderScaleSweep;
        public string captureToken;
        public string[] graphicPaths, milestones;
        public float milestoneTimeoutSeconds;
        public float visualCaptureDelaySeconds, visualUiTimeoutSeconds;
        public string[] missingTargetInputRoutes;
        public string[] unverifiedTargetInputRoutes;
        public MovementReplay[] playerInteractions;
        public string[] requiredInteractionRoutes;
        public InteractionEffect[] interactionEffects;
        public bool testerLedProcedures;
        public string procedureDefinition;
        public GameplayProcedureTrace.OutcomeCheck[] procedureChecks;
        public float[] xfamWeights;
        public MeasurementManifest measurementManifest;
    }
}
