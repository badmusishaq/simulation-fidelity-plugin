using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public sealed class DevicePerformanceCapture : MonoBehaviour
    {
        public const int Schema = 1;
        public const string ReportFileName = "xfam-device-performance.json";

        [Serializable]
        public sealed class Report
        {
            public int schema, frames, overBudget, cpuSamples, gpuSamples;
            public string profileGuid, scenePath, intendedPlatform, platform, device, cpu, gpu, graphicsApi, unity, quality, timestamp;
            public int width, height, systemMemoryMiB, graphicsMemoryMiB;
            public string presentationMode;
            public bool hasVSyncSetting;
            public int vSyncCount;
            public float targetFps;
            public float timingToleranceMs;
            public int overPacingBudget;
            public PacingPolicy pacing;
            public double[] frameIntervalsMs;
            public double averageFps;
            public long renderedTriangleBudget, renderedVertexBudget;
            public RenderedGeometry renderedGeometry;
            public string captureToken;
            public int sweepAttempt, requestedRasterPercent;
            public float passingMissRate, zeroScoreMissRate, geometryWeight, geometryScore;
            public string geometryStatus;
            public bool emulatorDetected;
            public double frameP95Ms, frameP99Ms, cpuP95Ms, gpuP95Ms;
            public int applicationTargetFps, mainThreadSamples, renderThreadSamples, presentWaitSamples;
            public double displayRefreshHz, mainThreadP95Ms, renderThreadP95Ms, presentWaitP95Ms;
            public VisualOutputCapture visualOutput;
            public int milestoneCount, milestonesInOrder;
            public string milestoneEvidenceStatus;
            public string[] missingTargetInputRoutes;
            public string[] unverifiedTargetInputRoutes;
            public PlayerInputObservation[] inputObservations;
            public long peakUnityAllocationBytes, peakSystemUsedMemoryBytes;
            public GameplayProcedureTrace.Capture gameplayProcedure;
            public string procedureDefinition;
            public float[] xfamWeights;
            public MeasurementManifest measurementManifest; public string buildGuid;
            public bool testerLedInteractions;
            public string[] requiredInteractionRoutes;
        }

#if DEVELOPMENT_BUILD && !UNITY_EDITOR
        private DevicePerformanceSettings settings;
        private bool capturing;
        private bool startupPresentationReady = true;
        private int milestoneCount, milestonesInOrder;
        private string milestoneEvidenceStatus;
        private string notice, reportPath;
        private int sweepAttempt, requestedRasterPercent;
        private Report lastReport;
        private DeviceProcedureCapture procedures;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            var asset = Resources.Load<DevicePerformanceSettings>(DevicePerformanceSettings.ResourceName);
            if (asset == null || !asset.armed) return;
            var observer = new GameObject("XFAM device performance capture").AddComponent<DevicePerformanceCapture>();
            observer.settings = asset;
            if (asset.renderScaleSweep && !observer.ConfigureSweep())
                return;
            DontDestroyOnLoad(observer.gameObject);
            if (asset.testerLedProcedures && !asset.renderScaleSweep)
            {
                observer.procedures = observer.gameObject.AddComponent<DeviceProcedureCapture>();
                observer.procedures.Configure(asset, capture => observer.SaveGameplayCapture(capture), () => observer.lastReport != null && !observer.capturing);
            }
            if (asset.automaticStartupCapture)
                observer.StartCoroutine(observer.CaptureOnStartup());
        }

        private bool ConfigureSweep()
        {
#if UNITY_ANDROID
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var intent = activity.Call<AndroidJavaObject>("getIntent");
            sweepAttempt = intent.Call<int>("getIntExtra", "xfam_scale_attempt", 0);
            requestedRasterPercent = intent.Call<int>("getIntExtra", "xfam_scale_percent", 0);
            if (sweepAttempt <= 0 || requestedRasterPercent < 50 || requestedRasterPercent > 100)
                return false;
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            var property = pipeline?.GetType().GetProperty("renderScale");
            if (property != null && property.CanWrite && property.PropertyType == typeof(float))
                property.SetValue(pipeline, requestedRasterPercent / 100f);
            return true;
#else
            return false;
#endif
        }

        private IEnumerator CaptureOnStartup()
        {
            int originalSleepTimeout = Screen.sleepTimeout;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            try
            {
                double deadline = Time.realtimeSinceStartupAsDouble + 120;
                while (SceneManager.GetActiveScene().path != settings.scenePath)
                {
                    if (Time.realtimeSinceStartupAsDouble >= deadline)
                        yield break;
                    yield return null;
                }
                if (settings.milestones != null && settings.milestones.Length > 0)
                    yield return ObserveMilestones();
                if (SceneManager.GetActiveScene().path == settings.scenePath)
                    yield return VisualOutputCapture.WaitForStartupPresentation(SceneManager.GetActiveScene(),
                        settings.milestoneTimeoutSeconds, ready => startupPresentationReady = ready);
                if (SceneManager.GetActiveScene().path == settings.scenePath && !capturing)
                    yield return Capture();
            }
            finally
            {
                if (Screen.sleepTimeout == SleepTimeout.NeverSleep)
                    Screen.sleepTimeout = originalSleepTimeout;
            }
        }

        private IEnumerator ObserveMilestones()
        {
            var scene = SceneManager.GetActiveScene();
            milestoneCount = settings.milestones.Length;
            bool[] Read() => Array.ConvertAll(settings.milestones, path => VisualOutputCapture.FindUnique(scene, path) is GameObject item && item.activeInHierarchy);
            var tracker = new ActivationOrderEvidence(Read());
            double deadline = Time.realtimeSinceStartupAsDouble + Mathf.Clamp(settings.milestoneTimeoutSeconds, 1, 120);
            while (!tracker.Finished && SceneManager.GetActiveScene() == scene && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
                tracker.Sample(Read(), Time.frameCount);
            }
            milestonesInOrder = tracker.Passed;
            milestoneEvidenceStatus = tracker.Status;
        }

        private void OnGUI()
        {
            if (capturing || settings == null || settings.automaticStartupCapture ||
                SceneManager.GetActiveScene().path != settings.scenePath)
                return;
            GUILayout.BeginArea(new Rect(10, Screen.height - 115, Mathf.Min(Screen.width - 20, 640), 110), GUI.skin.box);
            if (GUILayout.Button("Capture XFAM device performance", GUILayout.Height(36)))
                StartCoroutine(Capture());
            if (!string.IsNullOrEmpty(notice))
                GUILayout.Label(notice);
            if (!string.IsNullOrEmpty(reportPath) && GUILayout.Button("Copy capture path"))
                GUIUtility.systemCopyBuffer = reportPath;
            GUILayout.EndArea();
        }

        private IEnumerator Capture()
        {
            capturing = true;
            notice = null;
            reportPath = null;
            var scene = SceneManager.GetActiveScene();
            VisualOutputCapture visualOutput = null;
            if (startupPresentationReady)
                yield return VisualOutputCapture.Measure(scene, settings.graphicPaths,
                    settings.automaticStartupCapture ? "After startup Timeline and activation checkpoint" : "At manual capture checkpoint",
                    output => visualOutput = output, settings.visualCaptureDelaySeconds, settings.visualUiTimeoutSeconds);
            else
                visualOutput = new VisualOutputCapture { captureStage = "Startup presentation did not finish before the checkpoint deadline." };
            if (settings.automaticStartupCapture)
                yield return new WaitForSecondsRealtime(2);
            if (SceneManager.GetActiveScene() != scene)
            {
                notice = "Capture interrupted by a scene change.";
                capturing = false;
                yield break;
            }
            int sampleCount = Mathf.Clamp(settings.frameSamples, 30, 3600);
            var interval = new List<double>(sampleCount);
            var cpu = new List<double>(sampleCount);
            var gpu = new List<double>(sampleCount);
            var mainThread = new List<double>(sampleCount);
            var renderThread = new List<double>(sampleCount);
            var presentWait = new List<double>(sampleCount);
            int applicationTarget = Application.targetFrameRate;
            double refreshHz = Screen.currentResolution.refreshRateRatio.value;
            var triangles = new List<long>(sampleCount);
            var vertices = new List<long>(sampleCount);
            var timing = new FrameTiming[1];
            ulong lastTiming = 0;
            int missed = 0, overPacingBudget = 0;
            double targetMs = 1000.0 / settings.targetFps;
            float tolerance = (float)Math.Min(settings.timingToleranceMs, targetMs * .1);
            double totalMs = 0;
            long peakUnity = 0, peakSystem = 0;
            using var memory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "System Used Memory");
            using var triangleCounter = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            using var vertexCounter = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
            yield return null;
            double previous = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < sampleCount; i++)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                if (SceneManager.GetActiveScene().path != settings.scenePath)
                {
                    notice = "Capture interrupted by a scene change.";
                    capturing = false;
                    yield break;
                }
                double now = Time.realtimeSinceStartupAsDouble;
                double elapsed = (now - previous) * 1000;
                previous = now;
                interval.Add(elapsed);
                totalMs += elapsed;
                if (elapsed > targetMs) missed++;
                if (elapsed > targetMs + Math.Min(tolerance, targetMs * .1)) overPacingBudget++;
                if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].frameStartTimestamp != lastTiming)
                {
                    lastTiming = timing[0].frameStartTimestamp;
                    if (timing[0].cpuFrameTime > 0) cpu.Add(timing[0].cpuFrameTime);
                    if (timing[0].gpuFrameTime > 0) gpu.Add(timing[0].gpuFrameTime);
                    if (timing[0].cpuMainThreadFrameTime > 0) mainThread.Add(timing[0].cpuMainThreadFrameTime);
                    if (timing[0].cpuRenderThreadFrameTime > 0) renderThread.Add(timing[0].cpuRenderThreadFrameTime);
                    if (timing[0].cpuMainThreadFrameTime > 0) presentWait.Add(timing[0].cpuMainThreadPresentWaitTime);
                }
                peakUnity = Math.Max(peakUnity, Profiler.GetTotalAllocatedMemoryLong());
                if (memory.Valid) peakSystem = Math.Max(peakSystem, memory.LastValue);
                if (triangleCounter.Valid && triangleCounter.Count > 0) triangles.Add(triangleCounter.LastValue);
                if (vertexCounter.Valid && vertexCounter.Count > 0) vertices.Add(vertexCounter.LastValue);
            }

            var report = new Report
            {
                schema = Schema, profileGuid = settings.profileGuid, scenePath = settings.scenePath,
                intendedPlatform = settings.intendedPlatform, platform = Application.platform.ToString(),
                device = SystemInfo.deviceModel, cpu = SystemInfo.processorType, gpu = SystemInfo.graphicsDeviceName,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(), unity = Application.unityVersion,
                quality = QualitySettings.names[QualitySettings.GetQualityLevel()], timestamp = DateTime.UtcNow.ToString("O"),
                width = Screen.width, height = Screen.height, targetFps = settings.targetFps,
                hasVSyncSetting = true, vSyncCount = QualitySettings.vSyncCount,
                presentationMode = Application.platform == RuntimePlatform.WindowsPlayer
                    ? Screen.fullScreenMode == FullScreenMode.Windowed &&
                      System.Array.Exists(System.Environment.GetCommandLineArgs(), arg => string.Equals(arg, "-popupwindow", System.StringComparison.OrdinalIgnoreCase))
                        ? "Borderless" : Screen.fullScreenMode.ToString()
                    : null,
                timingToleranceMs = tolerance, overPacingBudget = overPacingBudget,
                pacing = settings.pacing, frameIntervalsMs = interval.ToArray(),
                systemMemoryMiB = SystemInfo.systemMemorySize, graphicsMemoryMiB = SystemInfo.graphicsMemorySize,
                passingMissRate = settings.passingMissRate, zeroScoreMissRate = settings.zeroScoreMissRate,
                geometryWeight = settings.geometryWeight, geometryScore = settings.geometryScore, geometryStatus = settings.geometryStatus,
                captureToken = settings.captureToken, averageFps = 1000 * sampleCount / totalMs,
                renderedTriangleBudget = settings.renderedTriangleBudget, renderedVertexBudget = settings.renderedVertexBudget,
                renderedGeometry = RenderedGeometry.Summarize(triangles, vertices),
                emulatorDetected = AndroidEmulatorDetected(),
                frames = interval.Count, overBudget = missed, cpuSamples = cpu.Count, gpuSamples = gpu.Count,
                frameP95Ms = Percentile(interval, .95), frameP99Ms = Percentile(interval, .99),
                cpuP95Ms = Percentile(cpu, .95), gpuP95Ms = Percentile(gpu, .95),
                applicationTargetFps = applicationTarget, displayRefreshHz = refreshHz,
                mainThreadSamples = mainThread.Count, renderThreadSamples = renderThread.Count, presentWaitSamples = presentWait.Count,
                mainThreadP95Ms = Percentile(mainThread, .95), renderThreadP95Ms = Percentile(renderThread, .95),
                presentWaitP95Ms = Percentile(presentWait, .95),
                peakUnityAllocationBytes = peakUnity, peakSystemUsedMemoryBytes = peakSystem
            };
            report.milestoneEvidenceStatus = milestoneEvidenceStatus;
            report.milestoneCount = milestoneCount;
            report.milestonesInOrder = milestonesInOrder;
            report.missingTargetInputRoutes = settings.missingTargetInputRoutes;
            report.unverifiedTargetInputRoutes = settings.unverifiedTargetInputRoutes;
            report.requiredInteractionRoutes=settings.requiredInteractionRoutes;
            report.visualOutput = visualOutput;
            report.sweepAttempt = sweepAttempt;
            report.requestedRasterPercent = requestedRasterPercent;
            report.procedureDefinition = settings.procedureDefinition;
            report.measurementManifest = settings.measurementManifest;
            report.xfamWeights = settings.xfamWeights; report.buildGuid = Application.buildGUID;
            if (settings.automaticStartupCapture && !settings.renderScaleSweep && !settings.testerLedProcedures && settings.playerInteractions != null)
            {
                var inputs = new List<PlayerInputObservation>();
                foreach (var replay in settings.playerInteractions)
                {
                    if (SceneManager.GetActiveScene().path != settings.scenePath)
                        break;
                    yield return PlayerInputObservation.Measure(SceneManager.GetActiveScene(), replay, inputs.Add);
                }
                if (inputs.Count == settings.playerInteractions.Length)
                    report.inputObservations = inputs.ToArray();
            }
            try
            {
                reportPath = Path.Combine(Application.persistentDataPath, string.IsNullOrEmpty(settings.captureToken) ?
                    ReportFileName : $"xfam-device-performance-{settings.captureToken}.json");
                if (settings.renderScaleSweep)
                    reportPath = Path.Combine(Application.persistentDataPath,
                        $"xfam-device-performance-{settings.captureToken}-{sweepAttempt}.json");
                File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
                lastReport = report;
                notice = "Capture saved. Import the JSON into Simulation Fidelity.";
                Debug.Log($"XFAM device performance report: {reportPath}");
            }
            catch (Exception exception)
            {
                reportPath = null;
                notice = exception.Message;
            }
            capturing = false;
        }

        private void SaveGameplayCapture(GameplayProcedureTrace.Capture capture)
        {
            if (lastReport == null || string.IsNullOrEmpty(reportPath)) throw new InvalidOperationException("Wait for companion measurements before finishing gameplay capture.");
            capture.scoringPolicy = settings.measurementManifest?.scoringModel;
            lastReport.gameplayProcedure = capture;
            lastReport.testerLedInteractions=true;
            lastReport.requiredInteractionRoutes=settings.requiredInteractionRoutes;
            lastReport.inputObservations=procedures.InteractionEvidence;
            lastReport.unverifiedTargetInputRoutes=Array.FindAll(settings.requiredInteractionRoutes ?? Array.Empty<string>(),
                route=>!Array.Exists(lastReport.inputObservations ?? Array.Empty<PlayerInputObservation>(),row=>row.route==route && (row.status=="pass" || row.status=="fail")));
            lastReport.timestamp = DateTime.UtcNow.ToString("O");
            File.WriteAllText(reportPath, JsonUtility.ToJson(lastReport, true));
            notice = "Gameplay capture saved with shared procedural scoring.";
            Debug.Log($"XFAM device gameplay report: {reportPath}");
        }

        private static double Percentile(List<double> values, double percentile)
        {
            if (values.Count == 0) return 0;
            values.Sort();
            return values[(int)Math.Ceiling(values.Count * percentile) - 1];
        }

        private static bool AndroidEmulatorDetected()
        {
#if UNITY_ANDROID
            string model = SystemInfo.deviceModel ?? "";
            return model.IndexOf("sdk_gphone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                model.IndexOf("emulator", StringComparison.OrdinalIgnoreCase) >= 0 ||
                model.IndexOf("goldfish", StringComparison.OrdinalIgnoreCase) >= 0 ||
                model.IndexOf("ranchu", StringComparison.OrdinalIgnoreCase) >= 0;
#else
            return false;
#endif
        }
#endif
    }
}
