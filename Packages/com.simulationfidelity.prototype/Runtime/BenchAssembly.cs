using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed class BenchAssembly : MonoBehaviour
    {
        public const string EditorFolderKey = "SimulationFidelity.ReportFolder";
        public const string EditorTargetKey = "SimulationFidelity.Target";
        public const string ReportName = "report.json";

        private BenchProfile profile;
        private BenchProfile.Change change;
        private string state, feedback;
        private float angle;
        private int rotations;
        private bool running;
        private string reportPath, progress;
        private string error;
        private readonly System.Collections.Generic.HashSet<KeyCode> pressedKeys = new System.Collections.Generic.HashSet<KeyCode>();

        private void Start()
        {
            profile = BenchProfile.Load();
            ResetBench();
#if UNITY_EDITOR
            var folder = UnityEditor.SessionState.GetString(EditorFolderKey, "");
            if (!string.IsNullOrEmpty(folder))
                StartCoroutine(RunSuite(folder, UnityEditor.SessionState.GetString(EditorTargetKey, ""), true));
#endif
        }

        private void ResetBench()
        {
            state = "Unaligned";
            angle = profile.setup.initialAngleDeg;
            rotations = 0;
            feedback = "";
        }

        private void InputKey(string key)
        {
            var rotateKey = change?.kind == "rebind-key" ? change.to : profile.actions.rotate;
            if (key == rotateKey) Act("Rotate");
            if (key == profile.actions.seat) Act("Seat");
            if (key == profile.actions.@lock) Act("Lock");
            if (key == profile.actions.reset) ResetBench();
        }

        private string Act(string action)
        {
            if (action == "Rotate" && (state == "Aligned" || state == "Unaligned"))
            {
                rotations++;
                angle = Mathf.Repeat(angle + profile.setup.stepDeg, 360f);
                state = Mathf.Abs(Mathf.DeltaAngle(angle, profile.setup.targetAngleDeg)) <= profile.setup.toleranceDeg
                    ? "Aligned" : "Unaligned";
            }
            else if (action == "Seat" && state == "Aligned")
                state = "Seated";
            else if (action == "Lock" && (state == "Seated" ||
                (change?.kind == "relax-transition" && state == change.allowFrom)))
                state = "Locked";
            else
            {
                feedback = action == "Lock" ? "Seat the insert first." :
                    action == "Seat" ? "Align the insert first." : "The insert cannot rotate now.";
                return "rejected";
            }

            feedback = "";
            return "accepted";
        }

        private IEnumerator RunSuite(string folder, string target, bool allVariants)
        {
            running = true;
            if (!TryWrite(() => Directory.CreateDirectory(folder)))
            {
                FinishEditorRun();
                yield break;
            }

            var report = new FidelityReport
            {
                profileId = profile.id, profileVersion = profile.version, selectedTarget = target,
                observedEnvironment = Application.isEditor ? "Unity Editor Play Mode / " + Application.platform :
                    "Target player / " + Application.platform,
                buildVersion = Application.version + " / " + Application.buildGUID,
                unityVersion = Application.unityVersion,
                hardware = SystemInfo.operatingSystem + " / " + SystemInfo.processorType + " / " + SystemInfo.graphicsDeviceName,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                capturedUtc = DateTime.UtcNow.ToString("O"),
                width = Screen.width, height = Screen.height,
#if UNITY_2022_2_OR_NEWER
                refreshRateHz = Screen.currentResolution.refreshRateRatio.value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
#endif
                targetFrameRate = Application.targetFrameRate, vSyncCount = QualitySettings.vSyncCount,
                runs = new VariantResult[allVariants ? profile.runs.Length : 1]
            };

            for (int index = 0; index < report.runs.Length; index++)
            {
                var run = profile.runs[index];
                progress = $"{index + 1}/{report.runs.Length} · {run.id}";
                change = run.change;
                ResetBench();
                var result = new VariantResult { id = run.id, expectedFailures = run.expectedFailures };
                report.runs[index] = result;
                result.visual = new CheckResult("untested", profile.Find("VIS-01").passCondition,
                    "Review the inspection screenshot.");
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    yield return new WaitForEndOfFrame();
                    if (!TryWrite(() => Capture(folder, result)))
                    {
                        FinishEditorRun();
                        yield break;
                    }
                }
                else
                    result.visual.observed = "Screenshot unavailable with a null graphics device.";

                result.interaction = CheckInteraction();
                result.procedural = CheckProcedure();
                yield return MeasurePerformance(result);
            }

            change = null;
            ResetBench();
            var path = Path.Combine(folder, ReportName);
            if (TryWrite(() => File.WriteAllText(path, JsonUtility.ToJson(report, true))))
                reportPath = path;
            running = false;
            FinishEditorRun();
        }

        private static void FinishEditorRun()
        {
#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(UnityEditor.SessionState.GetString(EditorFolderKey, "")))
                UnityEditor.EditorApplication.ExitPlaymode();
#endif
        }

        private bool TryWrite(Action action)
        {
            try { action(); return true; }
            catch (Exception exception)
            {
                error = exception.Message;
                running = false;
                Debug.LogException(exception);
                return false;
            }
        }

        private static void Capture(string folder, VariantResult result)
        {
            var image = ScreenCapture.CaptureScreenshotAsTexture();
            if (image == null)
                return;

            try
            {
                string filename = result.id + ".png";
                File.WriteAllBytes(Path.Combine(folder, filename), image.EncodeToPNG());
                result.screenshot = filename;
            }
            finally { Destroy(image); }
        }

        private CheckResult CheckInteraction()
        {
            ResetBench();
            var check = profile.Find("INT-01");
            InputKey(check.inputKey);
            bool pass = rotations == check.expectedActionCount &&
                Mathf.Abs(Mathf.DeltaAngle(angle, check.expectedAngleDeg)) <= check.toleranceDeg;
            return new CheckResult(pass ? "pass" : "fail",
                $"{check.inputKey} → {check.expectedActionCount} {check.expectedAction} action, {check.expectedAngleDeg}° ± {check.toleranceDeg}°.",
                $"Simulated key {check.inputKey} through the sample binding. Rotate count {rotations}, angle {angle}°.");
        }

        private CheckResult CheckProcedure()
        {
            int passed = 0;
            var paths = profile.Find("PROC-01").expectedPaths;
            var findings = new System.Collections.Generic.List<string>();
            foreach (var path in paths)
            {
                ResetBench();
                string mismatch = null;
                foreach (var step in path.steps)
                {
                    string outcome = Act(step.action);
                    if (outcome == step.outcome && state == step.state)
                        continue;
                    mismatch = $"{path.id}, {step.action}: expected {step.outcome} / {step.state}, observed {outcome} / {state}.";
                    break;
                }
                if (mismatch == null)
                    passed++;
                else
                    findings.Add(mismatch);
            }

            return new CheckResult(passed == paths.Length ? "pass" : "fail",
                "Accept valid transitions and reject early lock and early seat.",
                $"{passed}/{paths.Length} paths matched. " + string.Join(" ", findings));
        }

        private IEnumerator MeasurePerformance(VariantResult result)
        {
            ResetBench();
            var check = profile.Find("PERF-01");
            yield return new WaitForSecondsRealtime(check.warmupSeconds);
            var samples = new double[check.sampleCount];
            int overBudget = 0;
            double previous = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < samples.Length; i++)
            {
                yield return null;
                if (change.kind == "inject-frame-delay" && (i + 1) % change.everyNthInterval == 0)
                {
                    double end = Time.realtimeSinceStartupAsDouble + change.delayMs / 1000.0;
                    while (Time.realtimeSinceStartupAsDouble < end) { }
                }
                double now = Time.realtimeSinceStartupAsDouble;
                samples[i] = (now - previous) * 1000.0;
                previous = now;
                if (samples[i] > check.budgetMs)
                    overBudget++;
            }
            Array.Sort(samples);
            double fraction = (double)overBudget / samples.Length;
            result.performance = new CheckResult(fraction <= check.maxOverBudgetFraction ? "pass" : "fail",
                $"At most {check.maxOverBudgetFraction:P0} of {samples.Length} intervals above {check.budgetMs:G8} ms.",
                $"{overBudget}/{samples.Length} over budget ({fraction:P1}). " +
                $"p95 {Percentile(samples, .95):F2} ms, p99 {Percentile(samples, .99):F2} ms. " +
                (Application.isEditor ? "Editor pacing only." : "Engine-observed player pacing."));
        }

        private static double Percentile(double[] sorted, double percentile) =>
            sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];

        private void OnGUI()
        {
            if (profile == null)
                return;
            var current = Event.current;
            if (!running && current.type == EventType.KeyDown && pressedKeys.Add(current.keyCode))
            {
                InputKey(current.keyCode.ToString());
                current.Use();
            }
            if (current.type == EventType.KeyUp)
                pressedKeys.Remove(current.keyCode);

            float scale = Mathf.Min(Screen.width / 640f, Screen.height / 360f);
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 640f * scale) / 2f,
                (Screen.height - 360f * scale) / 2f, 0), Quaternion.identity, new Vector3(scale, scale, 1));
            GUI.Box(new Rect(0, 0, 640, 360), GUIContent.none);
            GUI.Label(new Rect(32, 25, 576, 25), "Bench assembly");
            GUI.Label(new Rect(32, 54, 576, 24), $"State: {state}   |   Angle: {angle:0}°");
            GUI.Box(new Rect(100, 100, 165, 140), "Keyed insert");
            GUI.Box(new Rect(375, 100, 165, 140), "Socket");
            if (change?.kind != "hide-renderer")
            {
                var matrix = GUI.matrix;
                RotateCue(angle, new Vector3(182, 175, 0));
                DrawCue(new Rect(153, 171, 58, 8));
                DrawArrowWing(40);
                DrawArrowWing(-40);
                GUI.matrix = matrix;
            }
            DrawCue(new Rect(447, 157, 20, 8));
            DrawCue(new Rect(453, 165, 8, 18));
            GUI.Label(new Rect(32, 249, 576, 23), "E Rotate   •   Space Seat   •   L Lock   •   R Reset");
            GUI.Label(new Rect(32, 276, 576, 23), feedback);
            if (!running && !Application.isEditor && GUI.Button(new Rect(32, 303, 170, 28), "Capture target baseline"))
            {
                var folder = Path.Combine(Application.persistentDataPath, "SimulationFidelity",
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                StartCoroutine(RunSuite(folder, Application.platform.ToString(), false));
            }
            if (running) GUI.Label(new Rect(32, 306, 576, 24), "Collecting evidence · " + progress);
            if (!string.IsNullOrEmpty(reportPath)) GUI.TextField(new Rect(32, 332, 576, 22), reportPath);
            if (!string.IsNullOrEmpty(error)) GUI.Label(new Rect(32, 332, 576, 22), error);
            GUI.matrix = Matrix4x4.identity;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                pressedKeys.Clear();
        }

        private static void DrawCue(Rect rect)
        {
            var color = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = color;
        }

        private static void DrawArrowWing(float angle)
        {
            var matrix = GUI.matrix;
            RotateCue(angle, new Vector3(208, 175, 0));
            DrawCue(new Rect(188, 172, 23, 6));
            GUI.matrix = matrix;
        }

        private static void RotateCue(float angle, Vector3 pivot) =>
            GUI.matrix = GUI.matrix * Matrix4x4.Translate(pivot) *
                Matrix4x4.Rotate(Quaternion.Euler(0, 0, angle)) * Matrix4x4.Translate(-pivot);
    }
}
