using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using PlayerReport = SimulationFidelity.DevicePerformanceCapture.Report;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [SerializeField] private bool prepareGameplayProcedures = true;
        private enum WindowsPresentation { Windowed, Borderless }
        [SerializeField] private WindowsPresentation windowsPresentation;
        [SerializeField] private int windowsWidth = 1280, windowsHeight = 720;
        [SerializeField] private bool repeatWindows;
        private bool benchmarkExpanded;

        internal static bool SamePresentation(PlayerReport a, PlayerReport b) =>
            a.width == b.width && a.height == b.height && (a.presentationMode ?? "") == (b.presentationMode ?? "") &&
            a.displayRefreshHz == b.displayRefreshHz && a.hasVSyncSetting == b.hasVSyncSetting &&
            a.vSyncCount == b.vSyncCount && a.applicationTargetFps == b.applicationTargetFps &&
            a.pacing.Equals(b.pacing) && a.timingToleranceMs == b.timingToleranceMs &&
            a.passingMissRate == b.passingMissRate && a.zeroScoreMissRate == b.zeroScoreMissRate &&
            a.targetFps == b.targetFps && (a.quality ?? "") == (b.quality ?? "");

        internal static int MedianRun(float[] totals) =>
            Enumerable.Range(0, totals.Length).OrderBy(i => totals[i]).ElementAt(totals.Length / 2);

        internal static bool LowRepeatability(float[] totals, float[] performance, bool[] failed) =>
            totals.Max() - totals.Min() > .050001f || performance.Max() - performance.Min() > .050001f ||
            failed.Any(value => value != failed[0]);

        private void PublishBenchmark(ProjectFidelityProfile profile, string[] packets)
        {
            var runs = packets.Select(data => ValidateCapture(data, profile)).ToArray();
            var scores = runs.Select(run => EvaluateDevice(profile, run)).ToArray();
            var totals = new float[runs.Length];
            bool comparable = runs.All(r => SamePresentation(runs[0], r) && r.frames == runs[0].frames &&
                r.buildGuid == runs[0].buildGuid && r.graphicsApi == runs[0].graphicsApi);
            var details = new string[runs.Length];
            for (int i = 0; i < runs.Length; i++)
            {
                var r = runs[i];
                var s = scores[i];
                var weights = r.measurementManifest?.weights?.Select(w => w / 100).ToArray();
                bool valid = TryWeightedScore(s.visual, s.interaction, s.procedural, s.performance, weights, out totals[i])
                    && !s.diagnosticOnly && s.performance.HasScore;
                comparable &= valid && s.acceptance.Equals(scores[0].acceptance) &&
                    weights != null && weights.SequenceEqual(runs[0].measurementManifest?.weights?.Select(w => w / 100) ?? Enumerable.Empty<float>());
                string points = valid ? $"XFAM {100 * totals[i]:F2} · Performance {100 * s.performance.score:F2}" : "Incomplete";
                float? coverage = s.WeightedDimensionCoverage(weights);
                if (coverage.HasValue) points += $" · Weighted coverage {coverage.Value:0.##}%";
                points += " · Acceptance " + s.acceptance.Evaluate(s, valid ? totals[i] * 100 : (float?)null, out _);
                string work = r.mainThreadSamples > 0 ? $"{r.mainThreadP95Ms:F2}" : "n/a";
                string wait = r.presentWaitSamples > 0 ? $"{r.presentWaitP95Ms:F2}" : "n/a";
                var pacing = FramePacing.FromReport(r);
                if (r.pacing.version != 0 && pacing.available)
                    points += $" · RMS {pacing.rms:F4} · longest streak {pacing.longestStreak}";
                details[i] = $"Run {i+1} · {points}\n{r.overPacingBudget}/{r.frames} late · CPU work {work} ms · present wait {wait} ms (p95)";
            }
            int selected = comparable ? MedianRun(totals) : runs.Length - 1;
            string summary = "Median unavailable · Low repeatability confidence\nIncomplete evidence or different settings. Showing the last run.";
            if (comparable)
            {
                var performance = scores.Select(s => s.performance.score).ToArray();
                var failed = scores.Select(s => new[]{s.visual,s.interaction,s.procedural,s.performance}.Any(c => IsFailure(c?.status) || c?.confirmedFailure == true)).ToArray();
                bool low = LowRepeatability(totals, performance, failed);
                summary = $"Median XFAM {totals[selected]*100:F2} · Run {selected+1} of {runs.Length} · {(low ? "Low" : "High")} repeatability confidence\n" +
                    $"XFAM range {totals.Min()*100:F2}–{totals.Max()*100:F2} · spread {(totals.Max()-totals.Min())*100:F2} points\n" +
                    $"Performance range {performance.Min()*100:F2}–{performance.Max()*100:F2}";
            }
            for (int i = 0; i < runs.Length; i++)
                if (i != selected) ReadOrArchiveDevice(profile, runs[i], packets[i]);
            PublishDeviceCapture(packets[selected], profile, summary, string.Join("\n", details) +
                "\nConfidence drops when XFAM or Performance varies by over 5 points, or the overall verdict changes.");
        }
        internal static bool HasCompletedGameplayCapture(DevicePerformanceCapture.Report report) =>
            report?.gameplayProcedure != null &&
            !string.IsNullOrEmpty(report.gameplayProcedure.capturedUtc) &&
            !string.IsNullOrEmpty(report.gameplayProcedure.scene) &&
            report.gameplayProcedure.procedureDefinition == report.procedureDefinition;
        internal static ScoredCheck SharedPlayerProcedure(DevicePerformanceCapture.Report report)
        {
            var pending = new ScoredCheck("Gameplay outcomes use the same definitions, evaluator and scoring as the Editor.");
            var capture = report.gameplayProcedure;
            if (capture == null) { pending.observed = "No gameplay outcome capture. Activation milestones are diagnostics and cannot substitute for Procedural Fidelity."; return pending; }
            if (string.IsNullOrEmpty(report.procedureDefinition) || capture.procedureDefinition != report.procedureDefinition || capture.scene != report.scenePath || capture.editorTarget != report.platform)
            { pending.observed = "Player gameplay evidence does not match its exported procedure snapshot or scene."; return pending; }
            var evaluated = GameplayCaptureHistory.Recalculate(capture);
            return report.measurementManifest?.scoringModel == MeasurementManifest.CurrentScoringModel
                ? evaluated.approvedQuality : evaluated.procedural;
        }
        private async void RunDesktopGameplayCapture(string target)
        {
            runningAndroidEmulator = true;
            var profile = projectProfile;
            var original = AssetDatabase.LoadAssetAtPath<DevicePerformanceSettings>(CaptureAssetPath);
            string backup = original != null ? EditorJsonUtility.ToJson(original) : null;
            DevicePerformanceSettings prepared = null;
            bool locked = false;
            try
            {
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                    throw new InvalidOperationException("Switch to Windows x64 to use this desktop development-player launcher.");
                if(EditorApplication.isCompiling||EditorApplication.isUpdating)
                    throw new InvalidOperationException("Unity is still compiling or refreshing scripts. Wait for the Editor reload to finish, then start the desktop capture again.");
                EditorApplication.LockReloadAssemblies(); locked = true;
                prepared = PrepareDeviceCapture(target, automatic:true);
                prepared.testerLedProcedures = true;
                EditorUtility.SetDirty(prepared); AssetDatabase.SaveAssetIfDirty(prepared);
                string token = prepared.captureToken;
                string folder = Path.Combine(Path.GetTempPath(),"SimulationFidelity","Desktop",token);
                Directory.CreateDirectory(folder);
                string executable = Path.Combine(folder,"XFAM-Gameplay.exe");
                string scene = AssetDatabase.GetAssetPath(profile.scene);
                message = "Building the desktop Development Player with the exported procedure profile…"; Repaint();
                var build=BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes=new[]{scene}.Concat(EditorBuildSettings.scenes.Where(item=>item.enabled && item.path!=scene).Select(item=>item.path)).ToArray(),
                    target=BuildTarget.StandaloneWindows64,locationPathName=executable,options=BuildOptions.Development });
                if (build.summary.result != BuildResult.Succeeded) throw new IOException("Desktop Development Build failed; see Unity Console.");
                string persistent = Application.persistentDataPath;
                string reportFile=Path.Combine(persistent,$"xfam-device-performance-{token}.json");
                string arguments = $"-screen-fullscreen 0 -screen-width {windowsWidth} -screen-height {windowsHeight}";
                if (windowsPresentation == WindowsPresentation.Borderless) arguments += " -popupwindow";
                var packets = new string[repeatWindows ? 3 : 1];
                for (int i = 0; i < packets.Length; i++)
                {
                    using var player = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        { FileName=executable, Arguments=arguments, UseShellExecute=true });
                    message = $"Run {i+1} of {packets.Length}. Play the route, then press F8 to save."; Repaint();
                    double deadline = EditorApplication.timeSinceStartup + 1800;
                    while (EditorApplication.timeSinceStartup < deadline)
                    {
                        await Task.Delay(1000);
                        if (this == null) return;
                        bool exited = player.HasExited;
                        if (File.Exists(reportFile))
                        {
                            try
                            {
                                string data = File.ReadAllText(reportFile);
                                var report = JsonUtility.FromJson<PlayerReport>(data);
                                if (report?.captureToken == token && HasCompletedGameplayCapture(report))
                                {
                                    packets[i] = data;
                                    break;
                                }
                            }
                            catch (IOException) when (!exited) { continue; }
                            catch (ArgumentException) when (!exited) { continue; }
                        }
                        if (exited) break;
                    }
                    if (packets[i] == null) { message = $"Run {i+1} did not finish. No benchmark median."; return; }
                    if (i+1 == packets.Length) break;
                    message = $"Run {i+1} saved. Close the player to continue."; Repaint();
                    while (!player.HasExited && EditorApplication.timeSinceStartup < deadline)
                    {
                        await Task.Delay(500);
                        if (this == null) return;
                    }
                    if (!player.HasExited) { message = "Timed out waiting for player exit."; return; }
                    File.Move(reportFile, Path.Combine(persistent, $"xfam-device-performance-{token}-run{i+1}.json"));
                }
                if (packets.Length == 1) StoreDeviceCapture(packets[0],profile);
                else PublishBenchmark(profile, packets);
                message = packets.Length == 1 ? "Desktop gameplay report imported." : "Three Windows runs archived. Expand Benchmark runs to compare.";
            }
            catch(Exception error) { message=error.Message; Debug.LogException(error); }
            finally
            {
                if(original!=null) { EditorJsonUtility.FromJsonOverwrite(backup,original);EditorUtility.SetDirty(original);AssetDatabase.SaveAssetIfDirty(original); }
                else if(prepared!=null) { prepared.armed=false;EditorUtility.SetDirty(prepared);AssetDatabase.SaveAssetIfDirty(prepared); }
                runningAndroidEmulator=false;
                if(locked)EditorApplication.UnlockReloadAssemblies();
                if(this!=null)Repaint();
            }
        }
    }
}
