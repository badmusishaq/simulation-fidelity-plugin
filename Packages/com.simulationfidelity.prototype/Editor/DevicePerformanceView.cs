using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private const string CaptureAssetPath = "Assets/Resources/" + DevicePerformanceSettings.ResourceName + ".asset";
        private enum AndroidCaptureDevice { ConnectedPhone, Emulator }
        [SerializeField] private bool showManualDeviceCapture;
        [SerializeField] private AndroidCaptureDevice androidCaptureDevice;
        private bool runningAndroidEmulator;
        private bool showPlayerVisualPreview;
        private Texture2D playerVisualThumbnail;
        private string playerVisualThumbnailKey;

        private string DeviceCaptureKey => "SimulationFidelity.DevicePerformance/" +
            AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile));

        private void DrawTargetDeviceCapture(string target)
        {
            bool android = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
            bool windows = EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64;
            using (new EditorGUI.IndentLevelScope())
            {
                prepareGameplayProcedures = EditorGUILayout.ToggleLeft(new GUIContent("Tester-led gameplay capture",
                    "Include gameplay recording in Android and manual builds. The automatic desktop gameplay build always records it."), prepareGameplayProcedures);
                if (windows)
                {
                    windowsPresentation = (WindowsPresentation)EditorGUILayout.EnumPopup("Presentation", windowsPresentation);
                    windowsWidth = Mathf.Clamp(EditorGUILayout.DelayedIntField("Width (px)", windowsWidth), 1, 16384);
                    windowsHeight = Mathf.Clamp(EditorGUILayout.DelayedIntField("Height (px)", windowsHeight), 1, 16384);
                    repeatWindows = EditorGUILayout.ToggleLeft("Benchmark · 3 consecutive player runs", repeatWindows);
                    if (repeatWindows)
                        EditorGUILayout.LabelField("Repeat the same route each time. After saving with F8, close the player to start the next run.", EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.LabelField("The desktop build records gameplay. Play the route and press F8 in the player to finish and import the report.",
                        EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("Build and test desktop gameplay"))
                    {
                        message = "Desktop capture queued.";
                        EditorApplication.delayCall += () => { if (this != null) RunDesktopGameplayCapture(target); };
                    }
                }
                else if (android)
                {
                    androidCaptureDevice = (AndroidCaptureDevice)EditorGUILayout.EnumPopup("Android device", androidCaptureDevice);
                    EditorGUILayout.LabelField(prepareGameplayProcedures
                        ? "Imports a startup report automatically. Play the route and use Finish gameplay in the player to import gameplay evidence."
                        : "Builds, installs, launches, and imports the startup report automatically.",
                        EditorStyles.wordWrappedMiniLabel);
                    using (new EditorGUI.DisabledScope(!XfamWeightPresets.IsValid(projectProfile.weights)))
                        if (GUILayout.Button("Build and test Android"))
                            RunAndroid(target, androidCaptureDevice == AndroidCaptureDevice.ConnectedPhone);
                    DrawRenderScaleRunButton(target);
                }
                else
                    EditorGUILayout.LabelField("Automatic builds use the Windows x64 or Android build target. Use manual capture for other targets.",
                        EditorStyles.wordWrappedMiniLabel);

                showManualDeviceCapture = EditorGUILayout.Foldout(showManualDeviceCapture, "Manual capture and import", true);
                if (!showManualDeviceCapture)
                    return;
                if (GUILayout.Button("1. Prepare device capture"))
                    WithErrorHandling(() => PrepareDeviceCapture(target));
                var prepared = AssetDatabase.LoadAssetAtPath<DevicePerformanceSettings>(CaptureAssetPath);
                EditorGUILayout.LabelField("2. Make a Development Build in Unity and capture in the running player.",
                    EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("3. Import device performance report"))
                    WithErrorHandling(ImportDeviceCapture);
                if (prepared != null && prepared.armed && GUILayout.Button("Disable capture for future builds"))
                {
                    Undo.RecordObject(prepared, "Disable XFAM device capture");
                    prepared.armed = false;
                    EditorUtility.SetDirty(prepared);
                    AssetDatabase.SaveAssetIfDirty(prepared);
                }
            }
        }

        private async void RunAndroid(string target, bool physical, bool recommend = false)
        {
            runningAndroidEmulator = true;
            var profile = projectProfile;
            bool locked = false;
            try
            {
                if (recommend && profile.ResolveVisualReference("Android")?.frames != VisualOutputCapture.ExpectedFrames)
                    throw new InvalidOperationException("Capture a visual reference before recommending a render scale.");
                var tool = AndroidEmulatorBenchmark.Find();
                message = physical ? "Looking for an authorized Android phone…" : "Starting or locating the Android emulator…";
                Repaint();
                string serial = await Task.Run(physical ? (Func<string>)tool.FindPhone : tool.EnsureRunning);
                if (this == null || profile != projectProfile || EditorApplication.isPlayingOrWillChangePlaymode ||
                    EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                    throw new InvalidOperationException("Keep this profile selected in Edit Mode with Android active during the emulator test.");
                EditorApplication.LockReloadAssemblies();
                locked = true;
                message = "Building the Android Development APK…";
                Repaint();
                string apk = BuildAndroidCapturePlayer(target, out string token, out string identifier, recommend);
                message = "Installing, launching and waiting for the automatic startup capture…";
                Repaint();
                if (recommend)
                {
                    await RecommendRenderScale(tool, serial, apk, identifier, token, profile);
                    return;
                }
                string data = await Task.Run(() => tool.DeployAndRead(serial, apk, identifier, token, physical));
                var report = JsonUtility.FromJson<DevicePerformanceCapture.Report>(data);
                if (report == null || report.captureToken != token)
                    throw new IOException("The Android report does not match this run.");
                report.emulatorDetected |= !physical;
                StoreDeviceCapture(JsonUtility.ToJson(report), profile);
                if (prepareGameplayProcedures)
                {
                    message = "Android companion capture imported. Gameplay is recording: play the route, then tap Finish gameplay in the player. Waiting for automatic import…";
                    Repaint();
                    double deadline = EditorApplication.timeSinceStartup + 1800;
                    while (EditorApplication.timeSinceStartup < deadline)
                    {
                        await Task.Delay(1000);
                        if (this == null) return;
                        string completed = await Task.Run(() => tool.ReadCurrentGameplayCapture(serial, identifier, token));
                        if (!completed.StartsWith("{", StringComparison.Ordinal)) continue;
                        DevicePerformanceCapture.Report candidate;
                        try { candidate = JsonUtility.FromJson<DevicePerformanceCapture.Report>(completed); } catch (ArgumentException) { continue; }
                        if (candidate?.captureToken != token || !HasCompletedGameplayCapture(candidate)) continue;
                        candidate.emulatorDetected |= !physical;
                        StoreDeviceCapture(JsonUtility.ToJson(candidate), profile);
                        message = "Android gameplay report imported using shared procedural scoring.";
                        return;
                    }
                    message = "Gameplay capture wait expired. Import the report manually when finished.";
                    return;
                }
                message = physical ? "Android phone capture imported." : "Android emulator startup capture imported.";
            }
            catch (Exception exception)
            {
                message = exception.Message;
                Debug.LogException(exception);
            }
            finally
            {
                runningAndroidEmulator = false;
                if (this != null) Repaint();
                if (locked) EditorApplication.UnlockReloadAssemblies();
            }
        }

        private string BuildAndroidCapturePlayer(string target, out string token, out string identifier, bool recommend = false)
        {
            string scene = AssetDatabase.GetAssetPath(projectProfile.scene);
            if (string.IsNullOrEmpty(scene))
                throw new InvalidOperationException("Assign the scene the development player should launch.");
            var original = AssetDatabase.LoadAssetAtPath<DevicePerformanceSettings>(CaptureAssetPath);
            string backup = original != null ? EditorJsonUtility.ToJson(original) : null;
            DevicePerformanceSettings prepared = null;
            bool appBundle = EditorUserBuildSettings.buildAppBundle;
            bool frameTimingStats = PlayerSettings.enableFrameTimingStats;
            string originalIdentifier = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            try
            {
                prepared = PrepareDeviceCapture(target, automatic: true);
                prepared.renderScaleSweep = recommend;
                EditorUtility.SetDirty(prepared);
                AssetDatabase.SaveAssetIfDirty(prepared);
                token = prepared.captureToken;
                identifier = string.IsNullOrWhiteSpace(projectProfile.androidCaptureApplicationId)
                    ? originalIdentifier + ".xfamcapture" : projectProfile.androidCaptureApplicationId.Trim();
                if (identifier == originalIdentifier || !System.Text.RegularExpressions.Regex.IsMatch(identifier,
                        @"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$"))
                    throw new InvalidOperationException("Use a valid Android test application ID distinct from the project application ID.");
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, identifier);
                string folder = Path.Combine(Path.GetTempPath(), "SimulationFidelity", "Android", token);
                Directory.CreateDirectory(folder);
                string apk = Path.Combine(folder, "XFAM-development.apk");
                EditorUserBuildSettings.buildAppBundle = false;
                PlayerSettings.enableFrameTimingStats = true;
                var scenes = new[] { scene }.Concat(EditorBuildSettings.scenes.Where(entry => entry.enabled && entry.path != scene)
                    .Select(entry => entry.path)).ToArray();
                var build = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes, target = BuildTarget.Android, locationPathName = apk,
                    options = BuildOptions.Development
                });
                if (build.summary.result != BuildResult.Succeeded)
                    throw new IOException($"The Android Development Build ended with {build.summary.result}. See Unity's Console.");
                return apk;
            }
            finally
            {
                EditorUserBuildSettings.buildAppBundle = appBundle;
                PlayerSettings.enableFrameTimingStats = frameTimingStats;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, originalIdentifier);
                if (original != null)
                {
                    EditorJsonUtility.FromJsonOverwrite(backup, original);
                    EditorUtility.SetDirty(original);
                    AssetDatabase.SaveAssetIfDirty(original);
                }
                else if (prepared != null && AssetDatabase.LoadMainAssetAtPath(CaptureAssetPath) == prepared)
                    AssetDatabase.DeleteAsset(CaptureAssetPath);
            }
        }

        private DevicePerformanceSettings PrepareDeviceCapture(string target, bool automatic = false)
        {
            var profile = projectProfile;
            if (profile == null || profile.scene == null || profile.geometryBenchmark == null)
                throw new InvalidOperationException("Select a profile with a saved scene.");
            var approvedInteractions = profile.ApprovedInteractions;
            if (approvedInteractions.replays.Any(check => !check.ValidResponseTiming) ||
                approvedInteractions.effects.Any(effect => effect.binding != null && !effect.binding.ValidResponseTiming))
                throw new InvalidOperationException("Interaction timing requires a positive full-credit budget, a larger reject deadline, and positive hold duration and speed threshold. Review the profile interaction checks.");
            if (!Finite(profile.geometryPerformanceWeight) || profile.geometryPerformanceWeight < 0 || profile.geometryPerformanceWeight > 100 ||
                !profile.Pacing.Valid || !Finite(profile.maximumMissPercent) || profile.maximumMissPercent < 0 || !Finite(profile.zeroScoreMissPercent) ||
                profile.zeroScoreMissPercent > 100 || profile.zeroScoreMissPercent <= profile.maximumMissPercent ||
                !Finite(profile.timingToleranceMs) || profile.timingToleranceMs < 0 || profile.timingToleranceMs > 5)
                throw new InvalidOperationException("Set valid performance weights and timing thresholds in the profile.");

            string scenePath = AssetDatabase.GetAssetPath(profile.scene);
            var platform = profile.geometryBenchmark.platform;
            var activeTarget = EditorUserBuildSettings.activeBuildTarget;
            if ((platform == GeometryPlatform.Android || platform == GeometryPlatform.StandaloneXR) && activeTarget != BuildTarget.Android ||
                platform == GeometryPlatform.iOS && activeTarget != BuildTarget.iOS ||
                platform == GeometryPlatform.Web && activeTarget != BuildTarget.WebGL ||
                platform == GeometryPlatform.Desktop && !activeTarget.ToString().StartsWith("Standalone", StringComparison.Ordinal))
                throw new InvalidOperationException("Switch Unity's active build target to the selected platform before preparing device capture.");
            var audit = CaptureGeometryBenchmark(target);
            var geometry = audit.Score();
            var capture = AssetDatabase.LoadMainAssetAtPath(CaptureAssetPath);
            if (capture != null && !(capture is DevicePerformanceSettings))
                throw new IOException("The capture resource path is already used by another asset.");
            var settings = capture as DevicePerformanceSettings;
            bool create = settings == null;
            if (create)
                settings = CreateInstance<DevicePerformanceSettings>();
            else
                Undo.RecordObject(settings, "Prepare XFAM device capture");
            settings.profileGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile));
            settings.armed = true;
            settings.scenePath = scenePath;
            settings.intendedPlatform = profile.geometryBenchmark.platform == GeometryPlatform.ActiveBuildTarget ||
                profile.geometryBenchmark.platform == GeometryPlatform.Custom
                ? target : profile.geometryBenchmark.platform.ToString();
            settings.targetFps = profile.targetHz;
            settings.timingToleranceMs = profile.timingToleranceMs;
            settings.pacing = profile.Pacing;
            settings.frameSamples = profile.frameSamples;
            var visualReference = profile.ResolveVisualReference(settings.intendedPlatform);
            settings.graphicPaths = visualReference == null ? profile.checklist?.Graphics : VisualOutputScore.ApprovedGraphicPaths(visualReference);
            settings.visualCaptureDelaySeconds = profile.visualCaptureDelaySeconds;
            settings.visualUiTimeoutSeconds = profile.visualUiTimeoutSeconds;
            settings.milestones = profile.checklist?.milestones;
            settings.milestoneTimeoutSeconds = profile.checklist?.milestoneTimeoutSeconds ?? 30;
            var interactionTarget = ResolveInteractionTarget(settings.intendedPlatform, profile.mobileInputRequirement);
            bool touchCandidate = (interactionTarget == InteractionTargetKind.Touch || interactionTarget == InteractionTargetKind.TouchOrController) &&
                TargetInputCoverage.HasTouchCandidate(profile.scene);
            settings.missingTargetInputRoutes = ProjectTimingProbe.MissingTargetInputRoutes(
                approvedInteractions.replays, interactionTarget, touchCandidate);
            settings.playerInteractions = approvedInteractions.replays
                .Where(replay => replay != null && replay.expectation != ReplayExpectation.InputDelivery &&
                    (replay.backend == ReplayBackend.InputSystem || prepareGameplayProcedures && replay.backend == ReplayBackend.WindowsKeyboard) && ProjectTimingProbe.MatchesTarget(replay, interactionTarget) &&
                    replay.HasSupportedInputSyntax && Positive(replay.holdSeconds) && Positive(replay.minimumDistance) &&
                    Positive(replay.maximumResponseMilliseconds)).ToArray();
            SynchronizeProcedureProfile();
            if (!ResolvePendingProcedureEdits(ResolveProcedureEdits)) throw new OperationCanceledException("Device capture preparation cancelled.");
            settings.procedureDefinition = JsonUtility.ToJson(CurrentOutcomeConfiguration());
            settings.procedureChecks = JsonUtility.FromJson<GameplayOutcomeConfiguration>(settings.procedureDefinition).checks;
            settings.measurementManifest = CreateManifest(scene: settings.scenePath, target: settings.intendedPlatform,
                timestamp: null, reference: profile.ResolveVisualReference(settings.intendedPlatform),
                weights: new[]{profile.weights.x, profile.weights.y, profile.weights.z, profile.weights.w},
                settings: JsonUtility.ToJson(new DeviceScoringSettings
                {
                    acceptance = profile.acceptance, pacing = profile.Pacing, matchedFrame = profile.requireMatchedVisualFrame,
                    rasterFloor = profile.ResolveVisualRasterFloor(settings.intendedPlatform),
                    interactionApprovalJson = JsonUtility.ToJson(approvedInteractions)
                }));
            settings.measurementManifest.sceneDependencyHash = AssetDatabase.GetAssetDependencyHash(settings.scenePath).ToString();
            settings.xfamWeights = new[] { profile.weights.x,profile.weights.y,profile.weights.z,profile.weights.w };
            settings.testerLedProcedures = prepareGameplayProcedures;
            settings.interactionEffects = approvedInteractions.effects;
            settings.requiredInteractionRoutes = approvedInteractions.Routes;
            settings.missingTargetInputRoutes = settings.missingTargetInputRoutes.Intersect(settings.requiredInteractionRoutes).ToArray();
            settings.unverifiedTargetInputRoutes = approvedInteractions.replays
                .Where(replay => replay != null && replay.expectation != ReplayExpectation.InputDelivery)
                .Select(replay => replay.GameplayRoute).Distinct(StringComparer.Ordinal)
                .Except(settings.playerInteractions.Select(replay => replay.GameplayRoute), StringComparer.Ordinal)
                .Except(settings.missingTargetInputRoutes, StringComparer.Ordinal).ToArray();
            settings.passingMissRate = profile.maximumMissPercent / 100;
            settings.zeroScoreMissRate = profile.zeroScoreMissPercent / 100;
            settings.geometryWeight = profile.geometryPerformanceWeight / 100;
            settings.geometryStatus = geometry.status;
            settings.geometryScore = geometry.score;
            (settings.renderedTriangleBudget, settings.renderedVertexBudget) =
                profile.geometryBenchmark.ResolveFrameCounterBudgets(activeTarget, profile.targetHz);
            settings.automaticStartupCapture = automatic;
            settings.renderScaleSweep = false;
            settings.captureToken = automatic ? Guid.NewGuid().ToString("N") : null;
            if (create)
            {
                if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                    AssetDatabase.CreateFolder("Assets", "Resources");
                AssetDatabase.CreateAsset(settings, CaptureAssetPath);
            }
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            message = "Device capture prepared. Build the assigned scene as a Development Build and capture when the workload is ready.";
            return settings;
        }

        private void ImportDeviceCapture()
        {
            if (projectProfile == null)
                throw new InvalidOperationException("Select the profile used to prepare the device capture.");
            string path = EditorUtility.OpenFilePanel("Import XFAM device performance", "", "json");
            if (string.IsNullOrEmpty(path))
                return;
            if (new FileInfo(path).Length > 1024 * 1024)
                throw new IOException("This file is too large for a device performance capture.");
            StoreDeviceCapture(File.ReadAllText(path), projectProfile);
        }

        private void StoreDeviceCapture(string data, ProjectFidelityProfile profile)
            => PublishDeviceCapture(data, profile, null, null);

        private static DevicePerformanceCapture.Report ValidateCapture(string data, ProjectFidelityProfile profile)
        {
            var report = JsonUtility.FromJson<DevicePerformanceCapture.Report>(data);
            if (report == null || report.schema != DevicePerformanceCapture.Schema ||
                report.profileGuid != AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile)) ||
                report.scenePath != AssetDatabase.GetAssetPath(profile.scene) || report.frames < 30 || report.frames > 3600 ||
                string.IsNullOrWhiteSpace(report.platform) || string.IsNullOrWhiteSpace(report.intendedPlatform) ||
                report.overBudget < 0 || report.overBudget > report.frames || !Finite(report.targetFps) || report.targetFps < 1 ||
                report.overPacingBudget < 0 || report.overPacingBudget > report.overBudget ||
                !Finite(report.timingToleranceMs) || report.timingToleranceMs < 0 || report.timingToleranceMs > 5 ||
                !Finite(report.passingMissRate) || report.passingMissRate < 0 || !Finite(report.zeroScoreMissRate) ||
                report.zeroScoreMissRate <= report.passingMissRate || report.zeroScoreMissRate > 1 ||
                !Finite(report.geometryWeight) || report.geometryWeight < 0 || report.geometryWeight > 1 ||
                !Finite(report.geometryScore) || report.geometryScore < 0 || report.geometryScore > 1)
                throw new IOException("The capture is invalid or was prepared from a different profile or scene.");
            return report;
        }

        private void PublishDeviceCapture(string data, ProjectFidelityProfile profile, string summary, string details)
        {
            var report = ValidateCapture(data, profile);
            string key = "SimulationFidelity.DevicePerformance/" + report.profileGuid;
            string previousData = SessionState.GetString(key, "");
            var previous = string.IsNullOrEmpty(previousData) ? null : JsonUtility.FromJson<DevicePerformanceCapture.Report>(previousData);
            if (previous != null && previous.timestamp != report.timestamp &&
                previous.scenePath == report.scenePath && previous.device == report.device && previous.graphicsApi == report.graphicsApi &&
                previous.emulatorDetected == report.emulatorDetected && SamePresentation(previous, report))
                SessionState.SetString(key + "/Previous", previousData);
            else if (previous == null || previous.timestamp != report.timestamp)
                SessionState.EraseString(key + "/Previous");
            ReadOrArchiveDevice(profile, report, data, summary, details);
            SessionState.SetString(key, data);
            string directory = Path.Combine("Library", "SimulationFidelity", "PlayerCaptures");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, report.profileGuid + ".json"), data);
            if (profile == projectProfile)
            {
                testMode = TestMode.Device;
                OpenLiveReport();
            }
        }

        private ScoredFidelityReport EvaluateDevice(ProjectFidelityProfile profile, DevicePerformanceCapture.Report report)
        {
            int overPacingBudget = report.timingToleranceMs > 0 ? report.overPacingBudget : report.overBudget;
            float missed = (float)overPacingBudget / report.frames;
            var timing = FramePacing.FromReport(report);
            var manifest = report.measurementManifest;
            bool currentPolicy = manifest?.scoringModel == MeasurementManifest.CurrentScoringModel;
            var renderedGeometry = RenderedGeometry.Score(report.renderedGeometry, report.renderedTriangleBudget, report.renderedVertexBudget, currentPolicy);
            bool measuredGeometry = renderedGeometry.HasScore;
            float geometryScore = measuredGeometry ? renderedGeometry.score : report.geometryScore;
            string geometryStatus = measuredGeometry ? renderedGeometry.status : report.geometryStatus;
            bool targetMatches = MatchesDevicePlatform(report.intendedPlatform, report.platform);
            bool geometryReady = report.geometryWeight == 0 || (measuredGeometry &&
                (report.renderedTriangleBudget <= 0 || report.renderedGeometry.triangleSamples > 0) &&
                (report.renderedVertexBudget <= 0 || report.renderedGeometry.vertexSamples > 0));
            var settings = manifest == null ? null : JsonUtility.FromJson<DeviceScoringSettings>(manifest.settingsJson);
            if (settings != null && settings.pacing.version != 0 && !settings.pacing.Equals(report.pacing))
                timing = default;
            var reference = manifest == null ? profile.ResolveVisualReference(report.intendedPlatform) :
                string.IsNullOrEmpty(manifest.referenceJson) ? null : JsonUtility.FromJson<VisualOutputCapture>(manifest.referenceJson);
            var visual = VisualOutputScore.Evaluate(reference, report.visualOutput,
                settings?.matchedFrame ?? profile.requireMatchedVisualFrame,
                settings?.rasterFloor ?? profile.ResolveVisualRasterFloor(report.intendedPlatform), currentPolicy);
            if (!targetMatches)
            {
                visual.status = "untested";
                visual.confirmedFailure = false;
                visual.observed = "Captured platform differs from the requested platform.";
                visual.evidenceConfidence = "Diagnostic capture from a different platform";
            }
            var performance = new ScoredCheck("Frame pacing and rendered work fit the selected target budgets.");
            performance.confirmedFailure = targetMatches && !report.emulatorDetected &&
                ((report.geometryWeight < 1 && timing.available && !timing.passed) ||
                 (report.geometryWeight > 0 && geometryReady && geometryStatus == "fail"));
            bool performanceFailed = (report.geometryWeight < 1 && !timing.passed) ||
                (report.geometryWeight > 0 && geometryStatus == "fail");
            if (targetMatches && !report.emulatorDetected && geometryReady && (report.geometryWeight == 1 || timing.available))
                performance.Record(!performanceFailed, timing.score * (1 - report.geometryWeight) + geometryScore * report.geometryWeight,
                    "Measured on the matching device.");
            if (currentPolicy)
            {
                performance.verificationCoverage = performance.HasScore ? "Required pacing and geometry checks complete" :
                    "Required target-device evidence incomplete";
                performance.evidenceConfidence = targetMatches && !report.emulatorDetected ?
                    $"Physical device capture · {report.frames} frame intervals · measured workload window" : "Diagnostic capture";
            }
            performance.observations = new[]
            {
                new ReportObservation($"Frame intervals · {overPacingBudget}/{report.frames} over {1000 / report.targetFps + report.timingToleranceMs:F2} ms · " +
                    $"p95 {report.frameP95Ms:F2} ms · p99 {report.frameP99Ms:F2} ms",
                    missed > report.passingMissRate ? "fail" : "pass"),
                new ReportObservation(timing.Describe(report.pacing), !timing.available ? "untested" : timing.passed ? "pass" : "fail"),
                new ReportObservation($"{(renderedGeometry.HasScore ? "Measured rendered geometry" : "Prepared geometry estimate (diagnostic)")} · " +
                    $"{geometryScore * 100:F2}/100 · {report.geometryWeight:P0} weight", geometryStatus)
            };
            if (report.geometryWeight <= 0)
                performance.observations = performance.observations.Take(2).ToArray();
            var procedure = currentPolicy && !targetMatches
                ? new ScoredCheck("Approved gameplay requirements are observed on the requested platform.") : SharedPlayerProcedure(report);
            var interaction = new ScoredCheck("Required input reaches a gameplay response on the selected target.");
            interaction.observed = "No compatible configured player gameplay response has been verified.";
            if (targetMatches && report.missingTargetInputRoutes != null && report.missingTargetInputRoutes.Length > 0)
            {
                interaction.Record(false, 0, "Required target input coverage is missing in the configured gameplay checks.");
                interaction.observations = report.missingTargetInputRoutes.Select(route =>
                    new ReportObservation($"No compatible target input route · {route}", "fail")).ToArray();
            }
            else if (targetMatches && report.inputObservations != null && report.inputObservations.Length > 0)
            {
                var inputChecks = report.inputObservations;
                if ((report.unverifiedTargetInputRoutes?.Length ?? 0) == 0 &&
                    inputChecks.All(row => row != null && (row.status == "pass" || row.status == "fail") && Finite(row.score)))
                    interaction.Record(inputChecks.All(row => row.status == "pass"),
                        inputChecks.Average(row => Mathf.Clamp01(row.score)), $"{inputChecks.Length} compatible virtual input responses scored on the player.");
                else
                    interaction.observed = "At least one configured player response lacks attributable input evidence.";
                interaction.observations = inputChecks.Where(row => row != null)
                    .Select(row => new ReportObservation($"{row.label} · {row.detail}", row.status)).ToArray();
            }
            if (targetMatches && report.unverifiedTargetInputRoutes?.Length > 0)
                interaction.observations = (interaction.observations ?? Array.Empty<ReportObservation>()).Concat(
                    report.unverifiedTargetInputRoutes.Select(route =>
                        new ReportObservation($"Needs a compatible runnable gameplay replay · {route}", "untested"))).ToArray();
            if(targetMatches && (currentPolicy || report.testerLedInteractions || report.requiredInteractionRoutes?.Length>0))
                interaction=TesterInteractionCapture.ScorePlayer(report);
            return new ScoredFidelityReport { scoringPolicy = manifest?.scoringModel,
                acceptance = settings?.acceptance ?? default,
                diagnosticOnly = report.emulatorDetected || !targetMatches,
                visual = visual, interaction = interaction, procedural = procedure,
                performance = performance, capturedUtc = report.timestamp, target = report.platform, unity = report.unity, graphics = report.graphicsApi };
        }

        private void DrawDeviceReport()
        {
            string data = SessionState.GetString(DeviceCaptureKey, "");
            if (string.IsNullOrEmpty(data))
            {
                string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile));
                string path = Path.Combine("Library", "SimulationFidelity", "PlayerCaptures", guid + ".json");
                if (File.Exists(path))
                {
                    try { data = File.ReadAllText(path); }
                    catch (IOException) { return; }
                    SessionState.SetString(DeviceCaptureKey, data);
                }
            }
            if (string.IsNullOrEmpty(data))
            {
                EditorGUILayout.HelpBox("Choose Run Test → Device to build a player or import a report.", MessageType.Info);
                return;
            }
            var report = JsonUtility.FromJson<DevicePerformanceCapture.Report>(data);
            if (report == null)
                return;
            EditorGUILayout.Space();
            string presentation = string.IsNullOrEmpty(report.presentationMode) ? "" : report.presentationMode + "  ·  ";
            string visual = report.visualOutput == null ? "" : $"  ·  {report.visualOutput.pipeline}  ·  {report.visualOutput.frames} frames";
            EditorGUILayout.LabelField($"{presentation}{report.width} × {report.height}{visual}", EditorStyles.wordWrappedMiniLabel);
            if (report.hasVSyncSetting)
                EditorGUILayout.LabelField($"{report.displayRefreshHz:0.##} Hz display  ·  VSync count {report.vSyncCount}  ·  {report.frames} intervals", EditorStyles.miniLabel);
            bool targetMatches = MatchesDevicePlatform(report.intendedPlatform, report.platform);
            var record = ReadOrArchiveDevice(projectProfile, report, data);
            var scores = record.savedScores;
            scores.diagnosticOnly |= report.emulatorDetected || !targetMatches;
            var weights = record.manifest.weights;
            var renderedGeometry = RenderedGeometry.Score(report.renderedGeometry, report.renderedTriangleBudget, report.renderedVertexBudget);
            DrawSceneResult(scores, weights?.Select(weight => weight / 100).ToArray(), $"{report.intendedPlatform} player · {report.device}", dimension =>
            {
                if (dimension == 0)
                {
                    DrawPlayerVisualPreview(report.visualOutput);
                    DrawLightingInventory(report.visualOutput?.lighting, false);
                }
                if (dimension == 3)
                {
                    EditorGUILayout.LabelField($"{report.platform} · {report.cpu} · {report.gpu} · {report.graphicsApi} · {report.quality}", EditorStyles.wordWrappedLabel);
                    DrawPlayerPerformance(report, renderedGeometry);
                }
                if (dimension == 2 && report.gameplayProcedure != null)
                    DrawGameplayProcedureCapture(report.gameplayProcedure, readOnly: true);
            });
            DrawRepeatMeasurement(report.frames);
            if (targetMatches && !report.emulatorDetected && report.visualOutput?.frames == VisualOutputCapture.ExpectedFrames &&
                report.visualOutput.rasterScale > 0 &&
                GUILayout.Button($"Approve this capture as {report.intendedPlatform} visual reference") &&
                EditorUtility.DisplayDialog("Approve platform reference?",
                    "Future captures will compare against this output. Use a capture that represents your intended visual quality.",
                    "Approve reference", "Cancel"))
            {
                Undo.RecordObject(projectProfile, "Approve platform visual reference");
                projectProfile.platformVisualReferences =
                    (projectProfile.platformVisualReferences ?? Array.Empty<ProjectFidelityProfile.PlatformVisualReference>())
                    .Where(reference => reference != null && reference.platform != report.intendedPlatform)
                    .Append(new ProjectFidelityProfile.PlatformVisualReference { platform = report.intendedPlatform, output = report.visualOutput })
                    .ToArray();
                EditorUtility.SetDirty(projectProfile);
                AssetDatabase.SaveAssetIfDirty(projectProfile);
            }
            if (!targetMatches || report.emulatorDetected)
                EditorGUILayout.HelpBox("This capture is from an emulator or a different platform. Target performance is unverified.", MessageType.Warning);
        }

        private void DrawPlayerPerformance(DevicePerformanceCapture.Report report, ScoredCheck renderedGeometry)
        {
            if (report.timingToleranceMs > 0)
                DrawObservation($"Raw deadline misses · {report.overBudget}/{report.frames} over {1000 / report.targetFps:F2} ms · pacing tolerance {report.timingToleranceMs:F2} ms", false);
            EditorGUILayout.LabelField("Average FPS", report.averageFps > 0
                ? $"{report.averageFps:F1} actual / {report.targetFps:F1} target" : $"Unavailable / {report.targetFps:F1} target");
            if (report.displayRefreshHz > 0)
                EditorGUILayout.LabelField("Unity FPS setting", $"{FormatApplicationTarget(report)} · {report.displayRefreshHz:F1} Hz display");
            string previousData = SessionState.GetString(DeviceCaptureKey + "/Previous", "");
            if (!string.IsNullOrEmpty(previousData))
            {
                var previous = JsonUtility.FromJson<DevicePerformanceCapture.Report>(previousData);
                if (previous != null && previous.averageFps > 0)
                {
                    EditorGUILayout.LabelField("Previous → current FPS", $"{previous.averageFps:F1} → {report.averageFps:F1} " +
                        $"({report.averageFps - previous.averageFps:+0.0;-0.0;0.0}) · {report.targetFps:F0} target");
                    EditorGUILayout.LabelField("Previous → current frame p95", $"{previous.frameP95Ms:F2} → {report.frameP95Ms:F2} ms");
                    if (ComparableLightingChange(previous, report))
                        DrawLightingGpuDelta(previous, report);
                    else if (previous.gpuSamples > 0 && report.gpuSamples > 0)
                        EditorGUILayout.LabelField("Previous → current GPU p95", $"{previous.gpuP95Ms:F2} → {report.gpuP95Ms:F2} ms");
                }
            }
            if (renderedGeometry.observations != null)
                foreach (var row in renderedGeometry.observations)
                    DrawObservation(row);
            EditorGUILayout.LabelField("CPU frame time p95", report.cpuSamples == 0 ? "Unavailable" : $"{report.cpuP95Ms:F2} ms ({report.cpuSamples} samples)");
            EditorGUILayout.LabelField("GPU frame time p95", report.gpuSamples == 0 ? "Unavailable" : $"{report.gpuP95Ms:F2} ms ({report.gpuSamples} samples)");
            if (report.mainThreadSamples > 0)
                EditorGUILayout.LabelField("CPU main-thread work p95", $"{report.mainThreadP95Ms:F2} ms");
            if (report.renderThreadSamples > 0)
                EditorGUILayout.LabelField("CPU render-thread work p95", $"{report.renderThreadP95Ms:F2} ms");
            if (report.presentWaitSamples > 0)
                EditorGUILayout.LabelField("Main-thread present wait p95", $"{report.presentWaitP95Ms:F2} ms");
            EditorGUILayout.LabelField("Peak Unity allocations", $"{report.peakUnityAllocationBytes / 1048576.0:F1} MiB");
            EditorGUILayout.LabelField("Peak system-used memory", report.peakSystemUsedMemoryBytes == 0 ? "Unavailable" :
                $"{report.peakSystemUsedMemoryBytes / 1048576.0:F1} MiB");
            EditorGUILayout.LabelField("Reported device memory", $"{report.systemMemoryMiB:N0} MiB system · {report.graphicsMemoryMiB:N0} MiB graphics");
        }

        private void DrawPlayerVisualPreview(VisualOutputCapture output)
        {
            if (string.IsNullOrEmpty(output?.thumbnailRgb))
                return;
            showPlayerVisualPreview = EditorGUILayout.Foldout(showPlayerVisualPreview, "Captured visual frame preview", true);
            if (!showPlayerVisualPreview)
                return;
            if (playerVisualThumbnailKey != output.capturedUtc || playerVisualThumbnail == null)
            {
                if (playerVisualThumbnail != null)
                    DestroyImmediate(playerVisualThumbnail);
                int edge = VisualOutputCapture.ThumbnailEdge;
                var rgb = new byte[edge * edge * 3];
                if (!Convert.TryFromBase64String(output.thumbnailRgb, rgb, out int count) || count != rgb.Length)
                    return;
                playerVisualThumbnail = new Texture2D(edge, edge, TextureFormat.RGB24, false)
                    { hideFlags = HideFlags.HideAndDontSave };
                playerVisualThumbnail.LoadRawTextureData(rgb);
                playerVisualThumbnail.Apply(false, true);
                playerVisualThumbnailKey = output.capturedUtc;
            }
            float aspect = output.height > 0 ? (float)output.width / output.height : 1;
            var area = GUILayoutUtility.GetRect(110, 110);
            Rect image = new Rect(area.x, area.y, Mathf.Min(area.width, 110 * aspect), area.height);
            GUI.DrawTexture(image, playerVisualThumbnail, ScaleMode.StretchToFill);
        }

        private static string FormatApplicationTarget(DevicePerformanceCapture.Report report) =>
            report.applicationTargetFps < 0 ? "Platform default" : $"{report.applicationTargetFps} FPS";

        private static bool MatchesDevicePlatform(string target, string actual)
        {
            switch (target)
            {
                case "Android": case "StandaloneXR": return actual == "Android";
                case "iOS": return actual == "IPhonePlayer";
                case "Web": case "WebGL": return actual == "WebGLPlayer";
                case "Desktop": return actual == "WindowsPlayer" || actual == "LinuxPlayer" || actual == "OSXPlayer";
                case "StandaloneWindows": case "StandaloneWindows64": return actual == "WindowsPlayer";
                case "StandaloneLinux64": return actual == "LinuxPlayer";
                case "StandaloneOSX": return actual == "OSXPlayer";
                case "Console": return actual == "PS4" || actual == "PS5" || actual == "XboxOne" ||
                    actual == "Switch" || actual.StartsWith("GameCore", StringComparison.Ordinal);
                default: return string.Equals(target, actual, StringComparison.Ordinal);
            }
        }
    }
}
