using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [SerializeField] private bool prepareGameplayProcedures = true;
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
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName=executable,Arguments="-screen-fullscreen 0 -screen-width 1280 -screen-height 720",UseShellExecute=true });
                message = "Desktop XFAM is recording gameplay. Play the route, then press F8 in the player. The report imports automatically."; Repaint();
                double deadline=EditorApplication.timeSinceStartup+1800;
                while(EditorApplication.timeSinceStartup<deadline)
                {
                    await Task.Delay(1000);
                    if (this == null) return;
                    if (!File.Exists(reportFile)) continue;
                    string data;
                    try { data=File.ReadAllText(reportFile); } catch(IOException) { continue; }
                    DevicePerformanceCapture.Report report;
                    try { report=JsonUtility.FromJson<DevicePerformanceCapture.Report>(data); } catch(ArgumentException) { continue; }
                    if(report?.captureToken!=token || !HasCompletedGameplayCapture(report))continue;
                    StoreDeviceCapture(data,profile);
                    message="Desktop gameplay report imported. Procedural scoring uses the shared evaluator; unsupported checks remain labelled."; return;
                }
                message="Player capture wait expired. You can still import the saved report manually.";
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
