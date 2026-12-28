using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private StoredFidelityReports deviceRecord;
        private string deviceRecordKey;

        private static MeasurementManifest CreateManifest(string scene, string target, string timestamp,
            VisualOutputCapture reference, float[] weights, string settings)
        {
            string referenceJson = reference == null ? null : JsonUtility.ToJson(reference);
            return new MeasurementManifest
            {
                scene = scene, target = target, measurementUtc = timestamp,
                savedUtc = DateTime.UtcNow.ToString("O"), unity = Application.unityVersion,
                scoringModel = MeasurementManifest.CurrentScoringModel, weights = weights,
                referenceJson = referenceJson, referenceHash = referenceJson == null ? null : FidelityReportStore.Hash(referenceJson),
                settingsJson = settings
            };
        }

        private StoredFidelityReports ReadOrArchiveDevice(ProjectFidelityProfile profile,
            DevicePerformanceCapture.Report report, string data, string summary = null, string details = null)
        {
            string key = FidelityReportStore.Hash(report.profileGuid + data);
            if (key == deviceRecordKey && deviceRecord != null) return deviceRecord;
            var store = new FidelityReportStore(FidelityReportPersistence.StorageDirectory);
            foreach (var entry in store.ListHistory(report.profileGuid, out _).Where(e => e.kind == "Device" && e.capturedUtc == report.timestamp))
            {
                var saved = store.LoadHistory(report.profileGuid, entry);
                if (saved.evidenceJson == data) return Cache(saved);
            }
            var weights = profile.weights;
            var manifest = report.measurementManifest ?? CreateManifest(report.scenePath, report.intendedPlatform, report.timestamp,
                profile.ResolveVisualReference(report.intendedPlatform),
                report.xfamWeights?.Length == 4 ? report.xfamWeights : new[]{weights.x,weights.y,weights.z,weights.w},
                JsonUtility.ToJson(new DeviceScoringSettings
                {
                    matchedFrame = profile.requireMatchedVisualFrame,
                    rasterFloor = profile.ResolveVisualRasterFloor(report.intendedPlatform)
                }));
            manifest.measurementUtc = report.timestamp;
            manifest.savedUtc = DateTime.UtcNow.ToString("O");
            if (report.measurementManifest == null) manifest.scoringModel = MeasurementManifest.LegacyScoringModel;
            manifest.unity = report.unity;
            manifest.buildGuid = report.buildGuid;
            manifest.gameplayUtc = report.gameplayProcedure?.capturedUtc;
            if (report.measurementManifest == null) manifest.revisionReason = "Legacy import scored with the reference available when archived.";
            var record = new StoredFidelityReports
            {
                profileId = report.profileGuid, reportKind = "Device", savedUtc = manifest.savedUtc,
                manifest = manifest, evidenceJson = data, savedScores = EvaluateDevice(profile, report)
            };
            record.savedScores.benchmarkSummary = summary;
            record.savedScores.benchmarkDetails = details;
            store.Save(record, archiveOnly: true);
            historyProfile = null;
            return Cache(record);

            StoredFidelityReports Cache(StoredFidelityReports recordToCache)
            {
                deviceRecordKey = key;
                return deviceRecord = recordToCache;
            }
        }

        [Serializable]
        private sealed class DeviceScoringSettings
        {
            public AcceptancePolicy acceptance;
            public PacingPolicy pacing;
            public bool matchedFrame;
            public float rasterFloor;
            public string interactionApprovalJson;
        }

        private void DrawArchivedMeasurements(StoredFidelityReports record)
        {
            if (record.savedScores != null)
                DrawSceneResult(record.savedScores, record.manifest.weights?.Select(weight => weight / 100).ToArray(), "Saved device XFAM results", null);
            if (record.reportKind != "Render scale") return;
            var run = JsonUtility.FromJson<RenderScaleRun>(record.evidenceJson);
            DrawReportText(run.recommendation > 0 ? $"Recommended scale {run.recommendation}%"
                : run.complete ? "No scale qualified" : "Sweep incomplete", false);
            foreach (var trial in run.trials)
                DrawReportText($"{trial.percent}% · Visual {trial.visual:F2}/100 · {trial.fps:F1} FPS · {trial.reason}", !trial.passes);
        }

        private void DrawMeasurementManifest(MeasurementManifest manifest)
        {
            if (manifest == null)
            {
                DrawReportText("Legacy record · measurement manifest unavailable", false);
                return;
            }
            DrawReportText($"Scoring model {manifest.scoringModel} · {manifest.target} · Unity {manifest.unity}", false);
            DrawReportText($"Measurement {FormatLocalReportTime(manifest.measurementUtc)}", false);
            if (!string.IsNullOrEmpty(manifest.gameplayUtc))
                DrawReportText("Gameplay evidence " + FormatLocalReportTime(manifest.gameplayUtc), false);
            if (!string.IsNullOrEmpty(manifest.configurationUtc))
                DrawReportText("Configuration refreshed " + FormatLocalReportTime(manifest.configurationUtc), false);
            if (!string.IsNullOrEmpty(manifest.buildGuid)) DrawReportText("Build " + manifest.buildGuid, false);
            if (!string.IsNullOrEmpty(manifest.sceneDependencyHash)) DrawReportText("Scene dependency hash " + manifest.sceneDependencyHash, false);
            if (!string.IsNullOrEmpty(manifest.gameplaySceneDependencyHash) && manifest.gameplaySceneDependencyHash != manifest.sceneDependencyHash)
                DrawReportText("Gameplay scene dependency hash " + manifest.gameplaySceneDependencyHash, false);
            if (!string.IsNullOrEmpty(manifest.referenceHash)) DrawReportText("Visual reference SHA-256 " + manifest.referenceHash, false);
            if (!string.IsNullOrEmpty(manifest.revisionReason)) DrawReportText(manifest.revisionReason, false);
            if (!string.IsNullOrEmpty(manifest.revisionOf)) DrawReportText("Parent record " + manifest.revisionOf, false);
        }
    }
}
