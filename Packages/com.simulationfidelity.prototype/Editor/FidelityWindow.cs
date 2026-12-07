using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow : EditorWindow
    {
        private const string ScenePath = "Packages/com.simulationfidelity.prototype/Sample/BenchAssembly.unity";
        private const string PreviousStartScene = "SimulationFidelity.PreviousStartScene";
        private static readonly string[] Targets = { "Active build target", "StandaloneWindows64", "WebGL", "Android", "iOS" };

        private int targetIndex;
        private enum View { Project, SampleScene, Bench }
        [SerializeField] private View view;
        private FidelityReport report;
        private string reportFile, message;
        private Vector2 scroll;
        private Texture2D preview;
        private string previewPath;

        [MenuItem("Window/Simulation Fidelity")]
        private static void Open() => OpenView(View.Project);

        [MenuItem("Window/Simulation Fidelity QA/SampleScene")]
        private static void OpenSampleScene() => OpenView(View.SampleScene);

        [MenuItem("Window/Simulation Fidelity QA/Bench Assembly")]
        private static void OpenBench() => OpenView(View.Bench);

        private static FidelityWindow OpenView(View requestedView)
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<FidelityWindow>())
            {
                if (window.view == requestedView)
                {
                    window.Focus();
                    return window;
                }
            }

            var created = CreateInstance<FidelityWindow>();
            created.view = requestedView;
            created.titleContent = new GUIContent(requestedView == View.Project ? "Simulation Fidelity" :
                requestedView == View.SampleScene ? "SampleScene QA" : "Bench Assembly QA");
            if (requestedView == View.Bench)
                created.LoadLatest();
            created.Show();
            return created;
        }

        [InitializeOnLoadMethod]
        private static void Register() => EditorApplication.playModeStateChanged += PlayModeChanged;

        private void OnEnable()
        {
            if (view == View.Bench)
                LoadLatest();
        }

        private void OnInspectorUpdate()
        {
            if (view == View.Project && EditorApplication.isPlayingOrWillChangePlaymode)
                Repaint();
        }

        private void OnDisable()
        {
            PreserveProcedureDraft();
            if (playerVisualThumbnail != null)
                DestroyImmediate(playerVisualThumbnail);
            if (preview != null)
                DestroyImmediate(preview);
            if (scenePreview != null)
                DestroyImmediate(scenePreview);
        }

        private static string ReportRoot => Path.GetFullPath("Library/SimulationFidelity");

        private void LoadLatest()
        {
            if (!Directory.Exists(ReportRoot))
                return;
            string[] reports = Directory.GetFiles(ReportRoot, BenchAssembly.ReportName, SearchOption.AllDirectories);
            Array.Sort(reports, StringComparer.Ordinal);
            if (reports.Length > 0)
                LoadReport(reports[reports.Length - 1]);
        }

        private void OnGUI()
        {
            if (view == View.Project)
            {
                DrawProjectProfile(EditorUserBuildSettings.activeBuildTarget.ToString());
                return;
            }
            targetIndex = EditorGUILayout.Popup("Report target", targetIndex, Targets);
            string target = targetIndex == 0 ? EditorUserBuildSettings.activeBuildTarget.ToString() : Targets[targetIndex];
            EditorGUILayout.LabelField("Selected target", target);
            if (view == View.SampleScene)
            {
                DrawSceneProfile(target);
                return;
            }
            EditorGUILayout.HelpBox("The Editor suite runs in Play Mode. Select a target to label the report. Target timing requires a player capture.", MessageType.Info);

            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("Run in Editor"))
                    StartSuite(target);
                if (GUILayout.Button("Locate sample scene"))
                    WithErrorHandling(() => EditorGUIUtility.PingObject(LoadSampleScene()));
            }

            if (GUILayout.Button("Import player report…"))
            {
                string path = EditorUtility.OpenFilePanel("Import fidelity report", "", "json");
                if (!string.IsNullOrEmpty(path))
                    LoadReport(path);
            }
            if (GUILayout.Button("Load latest Editor report"))
                LoadLatest();
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);
            if (report?.runs == null || report.runs.Length == 0)
                return;

            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField($"{report.profileId} / {report.profileVersion}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Report target", report.selectedTarget);
            EditorGUILayout.LabelField("Observed in", report.observedEnvironment);
            if (report.observedEnvironment.StartsWith("Unity Editor", StringComparison.Ordinal))
                EditorGUILayout.LabelField("Target player timing", "Untested");
            EditorGUILayout.LabelField("Captured (local time)", FormatLocalReportTime(report.capturedUtc));
            EditorGUILayout.LabelField("Unity and build", $"{report.unityVersion} / {report.buildVersion}");
            EditorGUILayout.LabelField("Hardware", report.hardware, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Display and pacing",
                $"{report.width} × {report.height}, {report.refreshRateHz} Hz, vSync {report.vSyncCount}, cap {report.targetFrameRate}, {report.graphicsApi}",
                EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("Show report files"))
                EditorUtility.RevealInFinder(reportFile);

            foreach (var run in report.runs)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(run.id, EditorStyles.boldLabel);
                string scenarioStatus = ScenarioStatus(run);
                DrawObservation($"Scenario result · {scenarioStatus}", IsFailure(scenarioStatus));
                EditorGUILayout.LabelField("Expected failures",
                    run.expectedFailures.Length == 0 ? "None" : string.Join(", ", run.expectedFailures));
                string fixtureStatus = FixtureStatus(run);
                DrawObservation($"Fixture expectation · {fixtureStatus}", fixtureStatus == "Unexpected result");
                DrawReportDetails(run.id, "Visual", "VIS-01 · Visual", run.visual, () => DrawBenchScreenshot(run));
                DrawReportDetails(run.id, "Interaction", "INT-01 · Interaction", run.interaction);
                DrawReportDetails(run.id, "Procedural", "PROC-01 · Procedural", run.procedural);
                DrawReportDetails(run.id, "Performance", "PERF-01 · Performance", run.performance);
            }
            EditorGUILayout.EndScrollView();
        }

        private static string ScenarioStatus(VariantResult run)
        {
            var checks = new[] { run.visual, run.interaction, run.procedural, run.performance };
            if (Array.Exists(checks, check => check.status == "fail")) return "Fail";
            return Array.TrueForAll(checks, check => check.status == "pass") ? "Pass" : "Incomplete";
        }

        private static string FixtureStatus(VariantResult run)
        {
            var checks = new[]
            {
                (id: "VIS-01", result: run.visual),
                (id: "INT-01", result: run.interaction),
                (id: "PROC-01", result: run.procedural),
                (id: "PERF-01", result: run.performance)
            };
            bool incomplete = false;
            foreach (var check in checks)
            {
                string status = check.result.status;
                if (status != "pass" && status != "fail")
                {
                    incomplete = true;
                    continue;
                }
                if ((status == "fail") != Array.Exists(run.expectedFailures, id => id == check.id))
                    return "Unexpected result";
            }
            return incomplete ? "Evidence pending" : "Matched";
        }

        private void DrawBenchScreenshot(VariantResult run)
        {
            string filename = run.screenshot;
            if (string.IsNullOrEmpty(filename) || Path.GetFileName(filename) != filename)
                return;
            string path = Path.Combine(Path.GetDirectoryName(reportFile), filename);
            if (!File.Exists(path))
                return;

            if (GUILayout.Button("View screenshot"))
                WithErrorHandling(() => LoadPreview(path));
            if (GUILayout.Button("Open full-size screenshot"))
                EditorUtility.OpenWithDefaultApp(path);
            if (preview != null && previewPath == path)
                GUILayout.Label(preview, GUILayout.Width(320), GUILayout.Height(180));
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Cue visible"))
                    Review(run.visual, true);
                if (GUILayout.Button("Cue obscured"))
                    Review(run.visual, false);
            }
        }

        private void Review(CheckResult result, bool visible)
        {
            WithErrorHandling(() =>
            {
                var previousStatus = result.status;
                var previousObservation = result.observed;
                result.status = visible ? "pass" : "fail";
                result.observed = visible ? "Reviewer confirmed both cues are visible." : "Reviewer marked a cue as obscured.";
                try { File.WriteAllText(reportFile, JsonUtility.ToJson(report, true)); }
                catch
                {
                    result.status = previousStatus;
                    result.observed = previousObservation;
                    throw;
                }
            });
        }

        private void LoadPreview(string path)
        {
            if (preview != null)
                DestroyImmediate(preview);
            preview = new Texture2D(2, 2);
            if (!ImageConversion.LoadImage(preview, File.ReadAllBytes(path)))
                throw new IOException("Could not decode the screenshot.");
            previewPath = path;
        }

        private void LoadReport(string path)
        {
            WithErrorHandling(() =>
            {
                var candidate = JsonUtility.FromJson<FidelityReport>(File.ReadAllText(path));
                if (candidate?.schemaVersion != 1 || string.IsNullOrEmpty(candidate.observedEnvironment) ||
                    candidate.runs == null || candidate.runs.Length == 0 ||
                    Array.Exists(candidate.runs, run => run?.expectedFailures == null || run.visual == null ||
                        run.interaction == null || run.procedural == null || run.performance == null))
                    throw new IOException("This file is not a supported fidelity report.");
                report = candidate;
                reportFile = path;
                if (preview != null)
                    DestroyImmediate(preview);
                previewPath = null;
                Repaint();
            });
        }

        private void StartSuite(string target)
        {
            WithErrorHandling(() =>
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    return;
                SceneAsset scene = LoadSampleScene();
                var folder = Path.Combine(ReportRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                if (!Application.isBatchMode)
                    GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
                SessionState.SetString(BenchAssembly.EditorFolderKey, folder);
                SessionState.SetString(BenchAssembly.EditorTargetKey, target);
                SessionState.SetString(PreviousStartScene, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
                EditorSceneManager.playModeStartScene = scene;
                EditorApplication.EnterPlaymode();
            });
        }

        private static SceneAsset LoadSampleScene() =>
            AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) ??
            throw new IOException("The bench assembly sample scene could not be loaded.");

        private static void PlayModeChanged(PlayModeStateChange state)
        {
            if (SceneRunLauncher.HandlePlayMode(state, out Type completedObserver))
            {
                if (completedObserver != null && !Application.isBatchMode)
                {
                    var windowForRun = OpenView(completedObserver == typeof(ProjectTimingProbe) ? View.Project : View.SampleScene);
                    if (completedObserver == typeof(ProjectTimingProbe))
                        windowForRun.CompleteProjectRun();
                    if (completedObserver == typeof(SampleSceneProbe))
                        windowForRun.CompleteSampleSceneRun();
                    windowForRun.Repaint();
                }
                return;
            }
            if (state != PlayModeStateChange.EnteredEditMode)
                return;
            string folder = SessionState.GetString(BenchAssembly.EditorFolderKey, "");
            if (string.IsNullOrEmpty(folder))
                return;
            EditorSceneManager.playModeStartScene =
                AssetDatabase.LoadAssetAtPath<SceneAsset>(SessionState.GetString(PreviousStartScene, ""));
            SessionState.EraseString(PreviousStartScene);
            SessionState.EraseString(BenchAssembly.EditorFolderKey);
            SessionState.EraseString(BenchAssembly.EditorTargetKey);
            if (Application.isBatchMode)
                return;
            var window = OpenView(View.Bench);
            string path = Path.Combine(folder, BenchAssembly.ReportName);
            if (File.Exists(path))
                window.LoadReport(path);
            else
                window.message = "The run ended before producing a report. Check the Unity Console or run the suite again.";
        }

        private void WithErrorHandling(Action action)
        {
            try { message = null; action(); }
            catch (Exception exception)
            {
                message = exception.Message;
                Debug.LogException(exception);
            }
        }
    }
}
