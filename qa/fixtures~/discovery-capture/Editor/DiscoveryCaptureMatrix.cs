using System;
using System.IO;
using System.Linq;
using System.Reflection;
using SimulationFidelity;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class DiscoveryCaptureMatrix
{
    private const string Fixture = "Assets/XfamDiscoveryCapture";
    private const string CaptureSettings = "Assets/Resources/XfamDevicePerformanceCapture.asset";
    private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

    // Run in a disposable Unity project. Each invocation builds one pipeline/target pair.
    public static void Build()
    {
        string output = Argument("-xfamOutput");
        string pipelinePath = Argument("-xfamPipeline");
        var target = EditorUserBuildSettings.activeBuildTarget;
        Require(target == BuildTarget.StandaloneWindows64 || target == BuildTarget.Android, "Use Win64 or Android.");
        bool android = target == BuildTarget.Android;
        var pipeline = pipelinePath == "builtin" ? null : AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(pipelinePath);
        Require(pipelinePath == "builtin" || pipeline != null, "Pipeline asset is missing: " + pipelinePath);

        var originalGraphics = GraphicsSettings.defaultRenderPipeline;
        var originalQuality = QualitySettings.renderPipeline;
        var originalSettings = AssetDatabase.LoadAssetAtPath<DevicePerformanceSettings>(CaptureSettings);
        string settingsBackup = originalSettings == null ? null : EditorJsonUtility.ToJson(originalSettings);
        var originalBundle = EditorUserBuildSettings.buildAppBundle;
        var originalIdentifier = android ? PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android) : null;
        var originalArchitecture = PlayerSettings.Android.targetArchitectures;
        var originalBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android);
        var window = ScriptableObject.CreateInstance<FidelityWindow>();
        try
        {
            Directory.CreateDirectory(output);
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
            if (android)
            {
                EditorUserBuildSettings.buildAppBundle = false;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.simulationfidelity.discoveryfixture");
                if (Environment.GetCommandLineArgs().Contains("-xfamAndroidX64"))
                {
                    PlayerSettings.Android.targetArchitectures = AndroidArchitecture.X86_64;
                    PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                }
            }
            if (!AssetDatabase.IsValidFolder(Fixture)) AssetDatabase.CreateFolder("Assets", "XfamDiscoveryCapture");
            string configuration = target + "-" + (pipeline == null ? "BuiltIn" : pipeline.GetType().Name);
            string scenePath = Fixture + "/" + configuration + ".unity";
            string profilePath = Fixture + "/" + configuration + ".asset";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var relay = new GameObject("Relay").AddComponent<DiscoveryFixtureRelay>();
            var state = new GameObject("Receiver").AddComponent<DiscoveryFixtureState>();
            var counter = new GameObject("Direct owner").AddComponent<DiscoveryFixtureCounter>();
            UnityEventTools.AddPersistentListener(relay.activated, state.Activate);
            var driver = new GameObject("Fixture input driver").AddComponent<DiscoveryFixtureDriver>();
            driver.relay = relay;
            driver.counter = counter;
            Camera.main.transform.position = new Vector3(0, 0, -5);
            Camera.main.transform.rotation = Quaternion.identity;
            GameObject.CreatePrimitive(PrimitiveType.Cube);
            Require(EditorSceneManager.SaveScene(scene, scenePath), "Could not save fixture scene.");

            AssetDatabase.DeleteAsset(profilePath);
            var profile = ScriptableObject.CreateInstance<ProjectFidelityProfile>();
            profile.scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
            profile.frameSamples = Environment.GetCommandLineArgs().Contains("-xfamBenchmark")
                ? FrameTimingProbe.DefaultSampleCount : 30;
            AssetDatabase.CreateAsset(profile, profilePath);
            var discovery = typeof(FidelityWindow).Assembly.GetType("SimulationFidelity.ProjectProfileDiscovery", true);
            discovery.GetMethod("Generate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { profile });
            profile.mobileInputRequirement = MobileInputRequirement.TouchOrController;
            profile.checklist.interactionChecks = new[]
            {
                new MovementReplay
                {
                    name = "Move right on South", backend = ReplayBackend.InputSystem,
                    input = "<Gamepad>/buttonSouth", targetPath = driver.name,
                    expectation = ReplayExpectation.Movement, measure = MovementAxis.Right,
                    minimumDistance = .5f, holdSeconds = .15f
                }
            };
            var candidates = typeof(ProjectFidelityProfile).GetMethod("InteractionCandidates", Internal).Invoke(profile, null);
            typeof(ProjectFidelityProfile).GetMethod("ApproveInteractions", Internal).Invoke(profile, new[] { candidates });
            if (!Environment.GetCommandLineArgs().Contains("-xfamCollectReference"))
            {
                var prior = JsonUtility.FromJson<DevicePerformanceCapture.Report>(File.ReadAllText(Argument("-xfamReference")));
                var reference = prior.visualOutput;
                Require(prior.scenePath == scenePath && prior.intendedPlatform == target.ToString() &&
                    reference != null && reference.frames == VisualOutputCapture.ExpectedFrames &&
                    reference.nearUniformFrames == 0 && reference.errorColorFrames == 0 && reference.rasterScale > 0 &&
                    !string.IsNullOrEmpty(reference.capturedUtc) &&
                    reference.pipeline == (pipeline == null ? "Built-in" : pipeline.GetType().Name),
                    "Provide a complete independent reference from this fixture, platform and pipeline.");
                profile.renderedVisualReference = reference;
            }
            var outcomes = typeof(ProjectFidelityProfile).GetField("gameplayProcedureOutcomes", Internal);
            var checks = (GameplayProcedureTrace.OutcomeCheck[])outcomes.GetValue(profile);
            var handoff = checks.Single(check => check.component == typeof(DiscoveryFixtureState).FullName && check.member == "ready");
            var mutation = checks.Single(check => check.component == typeof(DiscoveryFixtureCounter).FullName && check.member == "count");
            Require(handoff.expectationReviewed && handoff.expected && !string.IsNullOrEmpty(handoff.triggerBinding) &&
                !string.IsNullOrEmpty(handoff.targetBinding), "Persistent UnityEvent hand-off was not discovered with stable bindings.");
            Require(mutation.expectationReviewed && mutation.observedDirection == 1 && !string.IsNullOrEmpty(mutation.targetBinding) &&
                mutation.methodTrigger == typeof(DiscoveryFixtureCounter).FullName + "::Advance", "Direct mutation adapter was not discovered.");

            // Review one generated expectation through the configured verification policy.
            var approved = JsonUtility.FromJson<GameplayProcedureTrace.OutcomeCheck>(JsonUtility.ToJson(handoff));
            approved.tracking = TrackingMode.NoCode;
            approved.noCodeState = NoCodeState.BooleanField;
            approved.observeAtCaptureStart = false;
            approved.acceptanceCriteria = "Receiver becomes ready after the relay fires.";
            approved.approvedRequirement = new ProcedureRequirementApproval
            {
                criteria = approved.acceptanceCriteria, approvedBy = "Integration fixture",
                approvedUtc = DateTime.UtcNow.ToString("O"), useConfiguredVerification = true
            };
            outcomes.SetValue(profile, new[] { handoff, mutation, approved });
            EditorUtility.SetDirty(profile);
            relay.name = "Renamed relay";
            state.name = "Renamed receiver";
            counter.name = "Renamed direct owner";
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "Could not save renamed fixture scene.");

            typeof(FidelityWindow).GetField("projectProfile", Internal).SetValue(window, profile);
            typeof(FidelityWindow).GetField("prepareGameplayProcedures", Internal).SetValue(window, true);
            var settings = (DevicePerformanceSettings)Call(window, "PrepareDeviceCapture", target.ToString(), true);
            Require(settings.procedureChecks.Length == 3, "Prepared build did not export the reviewed checks.");
            Require(settings.playerInteractions.Length == 1 && settings.requiredInteractionRoutes.Length == 1,
                "Prepared build did not export the approved controller response.");
            AssetDatabase.SaveAssets();
            string buildPath = Path.GetFullPath(Path.Combine(output, android ? "DiscoveryCapture.apk" : "DiscoveryCapture.exe"));
            var build = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath }, target = target, options = BuildOptions.Development, locationPathName = buildPath
            });
            Require(build.summary.result == BuildResult.Succeeded, "Development build failed: " + build.summary.result);
            File.WriteAllLines(Path.Combine(output, "fixture.txt"), new[]
            {
                profilePath, settings.captureToken, pipeline == null ? "Built-in" : pipeline.GetType().Name
            });
            Debug.Log("XFAM discovery assertions and build passed: " + buildPath);
        }
        finally
        {
            GraphicsSettings.defaultRenderPipeline = originalGraphics;
            QualitySettings.renderPipeline = originalQuality;
            if (android)
            {
                EditorUserBuildSettings.buildAppBundle = originalBundle;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, originalIdentifier);
                PlayerSettings.Android.targetArchitectures = originalArchitecture;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, originalBackend);
            }
            if (settingsBackup != null)
            {
                var restored = AssetDatabase.LoadAssetAtPath<DevicePerformanceSettings>(CaptureSettings);
                if (restored == null)
                {
                    restored = ScriptableObject.CreateInstance<DevicePerformanceSettings>();
                    AssetDatabase.CreateAsset(restored, CaptureSettings);
                }
                EditorJsonUtility.FromJsonOverwrite(settingsBackup, restored);
                EditorUtility.SetDirty(restored);
                AssetDatabase.SaveAssetIfDirty(restored);
            }
            else AssetDatabase.DeleteAsset(CaptureSettings);
            UnityEngine.Object.DestroyImmediate(window);
        }
    }

    public static void Import()
    {
        string output = Argument("-xfamOutput");
        var fixture = File.ReadAllLines(Path.Combine(output, "fixture.txt"));
        var profile = AssetDatabase.LoadAssetAtPath<ProjectFidelityProfile>(fixture[0]);
        string json = File.ReadAllText(Argument("-xfamReport"));
        var packet = JsonUtility.FromJson<DevicePerformanceCapture.Report>(json);
        Require(packet.captureToken == fixture[1], "Capture token does not match the generated build.");
        Require(packet.frames == profile.frameSamples, "Player did not sample the configured performance window.");
        var procedure = packet.gameplayProcedure;
        Require(procedure != null && procedure.procedureDefinition == packet.procedureDefinition &&
            procedure.scene == packet.scenePath && procedure.attempts.Count == 1, "Missing or incompatible captured procedure evidence.");
        Require(procedure.outcomes.Select(item => item.status).SequenceEqual(new[] { "pass", "pass", "pass" }),
            "Expected passed event, method and configured checks: " + string.Join(", ", procedure.outcomes.Select(item => item.status)));
        var timeline = procedure.events.Select(item => procedure.connections[item.connection]).ToArray();
        Require(timeline.Any(link => link.source.StartsWith("Renamed relay", StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(link.bindingId)), "No captured event for the bound, renamed emitter.");
        Require(timeline.Any(link => link.bindingMember == typeof(DiscoveryFixtureCounter).FullName + "::Advance"),
            "No instrumented method evidence.");
        Require(packet.visualOutput != null && packet.visualOutput.frames == VisualOutputCapture.ExpectedFrames &&
            packet.visualOutput.width > 0 && packet.visualOutput.height > 0 &&
            packet.visualOutput.pipeline.IndexOf(fixture[2], StringComparison.OrdinalIgnoreCase) >= 0,
            "Rendered evidence did not identify the configured pipeline: " + packet.visualOutput?.pipeline);
        Require(packet.visualOutput.nearUniformFrames == 0,
            $"Expected every captured frame to contain visible scene content. " +
            $"{packet.visualOutput.nearUniformFrames} of {packet.visualOutput.frames} frames were near-uniform.");

        var window = ScriptableObject.CreateInstance<FidelityWindow>();
        try
        {
            typeof(FidelityWindow).GetField("projectProfile", Internal).SetValue(window, profile);
            var tab = typeof(FidelityWindow).GetField("projectTab", Internal);
            tab.SetValue(window, Enum.Parse(tab.FieldType, "RunTest"));
            typeof(FidelityWindow).GetField("selectedReportHistoryId", Internal).SetValue(window, "older");
            Call(window, "StoreDeviceCapture", json, profile);
            Require(tab.GetValue(window).ToString() == "Report" &&
                typeof(FidelityWindow).GetField("reportSource", Internal).GetValue(window).ToString() == "Device" &&
                typeof(FidelityWindow).GetField("testMode", Internal).GetValue(window).ToString() == "Device" &&
                string.IsNullOrEmpty((string)typeof(FidelityWindow).GetField("selectedReportHistoryId", Internal).GetValue(window)),
                "Import did not open the live Device report.");
            string saved = SessionState.GetString("SimulationFidelity.DevicePerformance/" + packet.profileGuid, "");
            Require(saved == json, "The importer did not persist the original completed report.");
            var imported = (ScoredFidelityReport)Call(window, "EvaluateDevice", profile,
                JsonUtility.FromJson<DevicePerformanceCapture.Report>(saved));
            Require(imported.procedural.status == "pass" && Mathf.Approximately(imported.procedural.score, 1),
                "Imported approved procedure did not pass at full credit: " + imported.procedural.observed);
            Require(packet.inputObservations?.Length == 1 && packet.inputObservations[0].responseTimings?.Length > 0 &&
                imported.interaction.HasScore && imported.interaction.status == "pass",
                "Expected a measured button-to-motion response: " + imported.interaction.observed);
            Require(imported.visual.HasScore && imported.visual.status == "pass" &&
                packet.visualOutput.capturedUtc != profile.renderedVisualReference.capturedUtc,
                "Expected an independent visual verdict: " + imported.visual.observed);
            File.WriteAllText(Path.Combine(output, "imported-verdict.json"), JsonUtility.ToJson(imported, true));
            Debug.Log($"XFAM integration passed: {packet.platform}, {packet.visualOutput.pipeline}, three captured passes, imported Procedural 100/100.");
        }
        finally { UnityEngine.Object.DestroyImmediate(window); }
    }

    private static object Call(FidelityWindow window, string method, params object[] parameters) =>
        typeof(FidelityWindow).GetMethod(method, Internal).Invoke(window, parameters);

    private static string Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, name);
        if (index < 0 || index == args.Length - 1) throw new ArgumentException("Missing " + name);
        return args[index + 1];
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
