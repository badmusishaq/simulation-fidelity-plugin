using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [Serializable]
        private sealed class RenderScaleRun
        {
            public string device, graphicsApi, quality, scene, timestamp;
            public string pipelineAssetGuid, scenePath;
            public MeasurementManifest manifest;
            public float targetFps, minimumVisual, maximumMissPercent;
            public int recommendation;
            public bool complete;
            public List<RenderScaleTrial> trials = new List<RenderScaleTrial>();
        }

        [Serializable]
        private sealed class RenderScaleTrial
        {
            public int percent;
            public float actualScale, visual, misses;
            public double fps, p95;
            public bool passes;
            public string reason, evidenceJson;
        }

        private string RenderScaleKey => DeviceCaptureKey + "/RenderScale";
        private bool showFailedScaleTrials;
        private string archivedSweepKey;
        [SerializeField] private bool showRenderScaleReport;
        private int selectedScalePercent;
        private string selectedSweep;

        private void DrawRenderScaleRunButton(string target)
        {
            bool android = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
            bool hasScene = projectProfile.scene != null;
            bool hasReference = projectProfile.ResolveVisualReference("Android")?.frames == VisualOutputCapture.ExpectedFrames;
            bool validWeights = XfamWeightPresets.IsValid(projectProfile.weights);
            using (new EditorGUI.DisabledScope(!android || !hasScene || !hasReference || !validWeights))
                if (GUILayout.Button("Recommend Render Scale"))
                {
                    showRenderScaleReport = true;
                    RunAndroid(target, true, recommend: true);
                }
            string prerequisite = !android ? "Switch the active build target to Android to run the phone sweep."
                : !hasScene ? "Assign the scene to test."
                : !hasReference ? "Capture a rendered baseline before running the phone sweep." : null;
            if (prerequisite != null)
                EditorGUILayout.LabelField(prerequisite, EditorStyles.wordWrappedMiniLabel);
        }
        private static string RenderScaleReportPath(ProjectFidelityProfile profile) =>
            Path.Combine("Library", "SimulationFidelity", "RenderScale",
                AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile)) + ".json");

        private async Task RecommendRenderScale(AndroidEmulatorBenchmark tool, string serial, string apk,
            string identifier, string token, ProjectFidelityProfile profile)
        {
            var reference = profile.ResolveVisualReference("Android");
            bool requireImage = profile.requireMatchedVisualFrame;
            float rasterFloor = profile.ResolveVisualRasterFloor("Android");
            string key = RenderScaleKey;
            var result = new RenderScaleRun
            {
                scene = profile.scene.name, scenePath = AssetDatabase.GetAssetPath(profile.scene),
                targetFps = profile.targetHz, minimumVisual = 75,
                maximumMissPercent = profile.maximumMissPercent, timestamp = DateTime.UtcNow.ToString("O")
            };
            var weights = profile.weights;
            result.manifest = CreateManifest(result.scenePath, "Android", result.timestamp, reference,
                new[]{weights.x, weights.y, weights.z, weights.w}, JsonUtility.ToJson(new DeviceScoringSettings
                { pacing = profile.Pacing, matchedFrame = requireImage, rasterFloor = rasterFloor }));
            Save();
            var capture = await Task.Run(() => tool.Deploy(serial, apk, identifier, token, true));
            int attempt = 0;
            foreach (int percent in new[] { 100, 85, 70, 60, 55, 50 })
            {
                if (await Test(percent) && await Test(percent))
                {
                    result.recommendation = percent;
                    break;
                }
            }
            result.complete = true;
            Save();
            string profileId = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile));
            new FidelityReportStore(FidelityReportPersistence.StorageDirectory).Save(new StoredFidelityReports
            {
                profileId = profileId, reportKind = "Render scale", savedUtc = DateTime.UtcNow.ToString("O"),
                manifest = result.manifest, evidenceJson = JsonUtility.ToJson(result)
            }, archiveOnly: true);
            historyProfile = null;
            message = result.recommendation > 0 ? $"Recommended render scale: {result.recommendation / 100f:F2}." :
                "No tested render scale met both requirements on repeat.";

            void Save()
            {
                string json = JsonUtility.ToJson(result);
                SessionState.SetString(key, json);
                string path = RenderScaleReportPath(profile);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, json);
            }

            async Task<bool> Test(int percent)
            {
                int run = ++attempt;
                message = $"Render scale {percent}% · waiting for phone capture {run}";
                Repaint();
                string json = await Task.Run(() => capture(run, percent));
                var report = JsonUtility.FromJson<DevicePerformanceCapture.Report>(json);
                if (report == null || report.captureToken != token || report.sweepAttempt != run ||
                    report.requestedRasterPercent != percent || report.emulatorDetected || report.platform != "Android" || report.frames <= 0 ||
                    report.profileGuid != AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile)))
                    throw new IOException("The phone capture did not match the current render scale trial.");
                if (result.device != null && (result.device != report.device || result.graphicsApi != report.graphicsApi ||
                    result.quality != report.quality))
                    throw new IOException("The device, graphics API, or quality changed during the sweep.");
                result.manifest.buildGuid = report.buildGuid;
                result.manifest.sceneDependencyHash = report.measurementManifest?.sceneDependencyHash;
                result.device = report.device;
                result.graphicsApi = report.graphicsApi;
                result.quality = report.quality;
                if (string.IsNullOrEmpty(result.pipelineAssetGuid))
                    result.pipelineAssetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(ResolveScaleAsset(report.quality)));
                var evaluated = VisualOutputScore.Evaluate(reference, report.visualOutput, requireImage, rasterFloor, approvedOnly: true);
                float scale = report.visualOutput?.rasterScale ?? 0;
                if (Mathf.Abs(scale - percent / 100f) > .01f)
                    throw new IOException($"The player measured {scale:P1} after requesting {percent}%. A stable measurable URP render scale is required.");
                float misses = 100f * (report.timingToleranceMs > 0 ? report.overPacingBudget : report.overBudget) / report.frames;
                bool visualPass = evaluated.HasScore && evaluated.score * 100 >= result.minimumVisual &&
                    !((evaluated.observations ?? Array.Empty<ReportObservation>()).Any(row => row.status == "fail" &&
                        (row.text.StartsWith("Canvas viewport", StringComparison.Ordinal) ||
                         row.text.StartsWith("Matched output", StringComparison.Ordinal))));
                var pacing = FramePacing.FromReport(report);
                bool timingPass = pacing.available && pacing.passed && report.averageFps >= result.targetFps * .99;
                result.trials.Add(new RenderScaleTrial { percent = percent, actualScale = scale, visual = evaluated.score * 100,
                    evidenceJson = json, misses = misses, fps = report.averageFps, p95 = report.frameP95Ms, passes = visualPass && timingPass,
                    reason = visualPass ? timingPass ? "Pass" : "Frame-time requirement" : timingPass ? "Visual requirement" : "Visual and frame-time requirements" });
                Save();
                return visualPass && timingPass;
            }
        }

        private void DrawRenderScaleRecommendation()
        {
            string json = SessionState.GetString(RenderScaleKey, "");
            string path = RenderScaleReportPath(projectProfile);
            if (string.IsNullOrEmpty(json) && File.Exists(path))
            {
                json = File.ReadAllText(path);
                SessionState.SetString(RenderScaleKey, json);
            }
            if (string.IsNullOrEmpty(json))
                return;
            var run = JsonUtility.FromJson<RenderScaleRun>(json);
            string archiveKey = ProcedureProfileId + FidelityReportStore.Hash(json);
            if (run.complete && run.manifest == null && archivedSweepKey != archiveKey)
            {
                var legacy = CreateManifest(run.scenePath, "Android", run.timestamp, null, null, null);
                legacy.scoringModel = "Unknown (legacy sweep)";
                legacy.revisionReason = "Imported legacy sweep with its recorded trial scores.";
                var store = new FidelityReportStore(FidelityReportPersistence.StorageDirectory);
                if (!store.ListHistory(ProcedureProfileId, out _).Where(entry => entry.kind == "Render scale" && entry.capturedUtc == run.timestamp)
                    .Any(entry => store.LoadHistory(ProcedureProfileId, entry).evidenceJson == json))
                {
                    store.Save(new StoredFidelityReports { profileId = ProcedureProfileId, reportKind = "Render scale",
                        savedUtc = legacy.savedUtc, manifest = legacy, evidenceJson = json }, archiveOnly: true);
                    historyProfile = null;
                }
                archivedSweepKey = archiveKey;
            }
            bool noQualifyingScale = run.complete && run.recommendation <= 0;
            showRenderScaleReport = DrawReportFoldout(showRenderScaleReport, "Render scale recommendation report", noQualifyingScale);
            if (!showRenderScaleReport)
                return;
            EditorGUILayout.LabelField($"{run.scene} · {run.device} · {run.graphicsApi} · {run.quality}", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Run started (local time)", FormatLocalReportTime(run.timestamp));
            EditorGUILayout.LabelField($"Visual ≥ {run.minimumVisual:F0}/100 with required graphics and matched image checks passing. " +
                $"FPS ≥ {run.targetFps * .99:F1}; tolerated deadline misses ≤ {run.maximumMissPercent:F1}%. Captured timing limits must pass.",
                EditorStyles.wordWrappedLabel);
            DrawObservation(run.recommendation > 0
                ? $"Highest tested scale passing twice: {run.recommendation / 100f:F2}"
                : run.complete ? "No scale qualified." : runningAndroidEmulator ? "Sweep in progress" : "Sweep incomplete.", noQualifyingScale);
            DrawScaleApplication(run);
            foreach (var row in run.trials.Where(row => row.passes))
                DrawScaleTrial(row);
            int failed = run.trials.Count(row => !row.passes);
            if (failed > 0)
            {
                showFailedScaleTrials = DrawReportFoldout(showFailedScaleTrials, $"Failed trials ({failed})", failed: true);
                if (showFailedScaleTrials)
                    foreach (var row in run.trials.Where(row => !row.passes))
                        DrawScaleTrial(row);
            }
        }

        private void DrawScaleTrial(RenderScaleTrial row) =>
            DrawObservation($"{row.actualScale:P0} · Visual {row.visual:F1}/100 · {row.fps:F1} FPS · " +
                $"p95 {row.p95:F2} ms · {row.misses:F1}% misses · {row.reason}", !row.passes);

        private static RenderPipelineAsset ResolveScaleAsset(string quality)
        {
            int index = Array.IndexOf(QualitySettings.names, quality);
            return index < 0 ? null : QualitySettings.GetRenderPipelineAssetAt(index) ?? GraphicsSettings.defaultRenderPipeline;
        }

        private void DrawScaleApplication(RenderScaleRun run)
        {
            if (!run.complete || run.trials.Count == 0 || projectProfile.scene == null ||
                run.scene != projectProfile.scene.name ||
                (!string.IsNullOrEmpty(run.scenePath) && run.scenePath != AssetDatabase.GetAssetPath(projectProfile.scene)))
                return;
            var asset = ResolveScaleAsset(run.quality);
            string assetPath = AssetDatabase.GetAssetPath(asset);
            if (asset == null || asset.GetType().FullName != "UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset" ||
                !assetPath.StartsWith("Assets/", StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(run.pipelineAssetGuid) && AssetDatabase.AssetPathToGUID(assetPath) != run.pipelineAssetGuid))
            {
                EditorGUILayout.HelpBox("The tested quality level needs its original editable URP asset before a scale can be applied.", MessageType.Warning);
                return;
            }

            if (selectedSweep != run.timestamp)
            {
                selectedScalePercent = run.recommendation;
                selectedSweep = run.timestamp;
            }
            var candidates = run.trials.Where(row => row.percent >= 50 && row.percent <= 100)
                .GroupBy(row => row.percent).OrderByDescending(group => group.Key).ToArray();
            int[] values = new[] { 0 }.Concat(candidates.Select(group => group.Key)).ToArray();
            if (!values.Contains(selectedScalePercent))
                selectedScalePercent = 0;
            string[] labels = new[] { "Choose a tested scale" }.Concat(candidates.Select(group =>
                $"{group.Key / 100f:F2}")).ToArray();
            EditorGUILayout.LabelField($"Target URP asset · {run.quality} · {assetPath}", EditorStyles.wordWrappedMiniLabel);
            selectedScalePercent = EditorGUILayout.IntPopup("Tested render scale", selectedScalePercent, labels, values);
            var selection = candidates.SingleOrDefault(group => group.Key == selectedScalePercent);
            if (selection != null)
                DrawObservation(selection.Key == run.recommendation ? "Recommended scale" :
                    selection.All(row => row.passes) ? "Passed once" : "One or more trials failed", selection.Any(row => !row.passes));
            using (new EditorGUI.DisabledScope(selection == null || runningAndroidEmulator))
            {
                if (!GUILayout.Button("Apply to target URP asset"))
                    return;
                string outcome = selection.Key == run.recommendation ? "" :
                    $"This scale did not qualify for a recommendation. {string.Join("; ", selection.Where(row => !row.passes).Select(row => row.reason).Distinct())}\n\n";
                float value = selection.Key / 100f;
                if (EditorUtility.DisplayDialog("Apply tested render scale",
                    $"{outcome}Set Render Scale to {value:F2} in {assetPath}? This also affects quality levels that share the asset.",
                    "Apply render scale", "Cancel"))
                    WithErrorHandling(() =>
                    {
                        ApplyTestedRenderScale(asset, value);
                        message = $"Applied {value:F2} to {asset.name}.";
                    });
            }
        }

        private static void ApplyTestedRenderScale(RenderPipelineAsset asset, float value)
        {
            using var serialized = new SerializedObject(asset);
            var scale = serialized.FindProperty("m_RenderScale");
            if (scale == null || scale.propertyType != SerializedPropertyType.Float || !AssetDatabase.IsOpenForEdit(asset))
                throw new InvalidOperationException("The target URP Render Scale property is unavailable or read-only.");
            Undo.RecordObject(asset, "Apply tested XFAM render scale");
            scale.floatValue = value;
            serialized.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
}
