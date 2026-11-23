using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [SerializeField] private ProjectFidelityProfile projectProfile;
        private Vector2 projectScroll;

        private void DrawProjectProfile(string target)
        {
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                projectProfile = (ProjectFidelityProfile)EditorGUILayout.ObjectField("Profile", projectProfile, typeof(ProjectFidelityProfile), false);
                if (GUILayout.Button("Create profile asset"))
                    CreateProjectProfile();
                if (projectProfile != null && GUILayout.Button("Edit profile in Inspector"))
                    Selection.activeObject = projectProfile;
                bool validWeights = projectProfile == null || XfamWeightPresets.IsValid(projectProfile.weights);
                if (!validWeights)
                    XfamWeightPresets.DrawTotalWarning(projectProfile.weights);
                using (new EditorGUI.DisabledScope(!validWeights))
                {
                    if (GUILayout.Button(new GUIContent("Generate · Capture Baseline",
                        "Capture the selected scene in Game view, save visual reference ranges, and use them to score this run.")))
                        GenerateProjectBaseline(target);
                    if (projectProfile != null && GUILayout.Button("Run project profile"))
                        RunProjectProfile(target);
                }
            }
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);
            if (projectProfile == null || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            string data = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            if (string.IsNullOrEmpty(data))
                return;
            var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            if (run.profileId != AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile)))
                return;
            projectScroll = EditorGUILayout.BeginScrollView(projectScroll);
            try
            {
                DrawVisualEvidence(run);
                DrawSceneResult(run.result, run.weights, $"{run.scene} results", null);
            }
            finally { EditorGUILayout.EndScrollView(); }
        }

        private void CreateProjectProfile()
        {
            string path = EditorUtility.SaveFilePanelInProject("Create fidelity profile", "FidelityProfile", "asset",
                "Choose where to save the profile in this project.");
            if (string.IsNullOrEmpty(path))
                return;
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                message = "Choose a new filename for the profile.";
                return;
            }
            projectProfile = CreateInstance<ProjectFidelityProfile>();
            projectProfile.scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            AssetDatabase.CreateAsset(projectProfile, path);
            Selection.activeObject = projectProfile;
        }

        private void GenerateProjectBaseline(string target)
        {
            if (projectProfile == null)
                CreateProjectProfile();
            if (projectProfile == null || !XfamWeightPresets.IsValid(projectProfile.weights))
                return;
            if (projectProfile.scene == null)
            {
                var activeScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
                if (activeScene == null)
                {
                    message = "Save the active scene or assign a scene asset before generating a baseline.";
                    return;
                }
                Undo.RecordObject(projectProfile, "Assign baseline scene");
                projectProfile.scene = activeScene;
                EditorUtility.SetDirty(projectProfile);
                AssetDatabase.SaveAssetIfDirty(projectProfile);
            }
            if (projectProfile.visualReferences?.Length > 0 &&
                !EditorUtility.DisplayDialog("Replace visual references?",
                    "Generating a baseline replaces this profile's visual reference ranges. Checklist items and XFAM weights are retained.",
                    "Generate", "Cancel"))
                return;
            RunProjectProfile(target, generateBaseline: true);
        }

        private void RunProjectProfile(string target, bool generateBaseline = false)
        {
            var p = projectProfile;
            var references = generateBaseline ? Array.Empty<VisualReferenceCheck>()
                : p.visualReferences ?? Array.Empty<VisualReferenceCheck>();
            float[] weights = { p.weights.x, p.weights.y, p.weights.z, p.weights.w };
            if (!XfamWeightPresets.IsValid(p.weights))
            {
                message = XfamWeightPresets.TotalWarning;
                return;
            }
            if (p.scene == null || !ValidChecklist(p.checklist) ||
                !Finite(p.warmupSeconds) || p.warmupSeconds < 0 || !Finite(p.targetHz) || p.targetHz < 1 ||
                !Finite(p.maximumMissPercent) || !Finite(p.zeroScoreMissPercent) ||
                p.maximumMissPercent < 0 || p.zeroScoreMissPercent > 100 || p.zeroScoreMissPercent <= p.maximumMissPercent ||
                references.Any(r => r == null || !Finite(r.referenceMinimum) || !Finite(r.referenceMaximum) ||
                    !Finite(r.distanceToZero) || r.referenceMinimum < 0 || r.referenceMaximum < r.referenceMinimum || r.distanceToZero <= 0))
            {
                message = "Choose a scene and fill the automatic checklist with hierarchy paths, one keyboard letter, and positive thresholds. Check the timing and visual reference ranges.";
                return;
            }
            float budget = 1000 / p.targetHz;
            var run = new ProjectTimingProbe.ProjectRun
            {
                scene = p.scene.name,
                profileId = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(p)),
                generateBaseline = generateBaseline,
                warmup = p.warmupSeconds,
                frameBudget = budget,
                passingMissRate = p.maximumMissPercent / 100,
                zeroScoreMissRate = p.zeroScoreMissPercent / 100,
                weights = weights.Select(w => w / 100).ToArray(),
                checklist = p.checklist,
                visualReferences = references,
                result = new ScoredFidelityReport
                {
                    target = target, unity = Application.unityVersion,
                    graphics = SystemInfo.graphicsDeviceType.ToString(), capturedUtc = DateTime.UtcNow.ToString("O"),
                    visual = new ScoredCheck("The Canvas graphic intersects the viewport and configured reference ranges pass."),
                    interaction = new ScoredCheck("Replay produces the required planar travel within the response limit."),
                    procedural = new ScoredCheck("Configured scene objects become active in order."),
                    performance = new ScoredCheck($"At most {p.maximumMissPercent:G}% of frame intervals exceed {budget:F2} ms.")
                }
            };
            WithErrorHandling(() => SceneRunLauncher.Start(p.scene, target, typeof(ProjectTimingProbe), () =>
            {
                string data = JsonUtility.ToJson(run);
                SessionState.SetString(ProjectTimingProbe.ProjectRunKey, data);
                SessionState.SetString(ProjectTimingProbe.ProjectResultKey, data);
            }));
        }

        private void CompleteProjectRun()
        {
            SessionState.EraseString(ProjectTimingProbe.ProjectRunKey);
            projectScroll = Vector2.zero;
            string data = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            if (string.IsNullOrEmpty(data))
                return;
            var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            if (!run.generateBaseline)
                return;
            if (run.visualEvidence == null || run.visualReferences == null || run.visualReferences.Length == 0)
            {
                message = "Baseline capture ended before visual evidence was ready. Wait for Timing captured in Game view.";
                return;
            }

            var profile = AssetDatabase.LoadAssetAtPath<ProjectFidelityProfile>(AssetDatabase.GUIDToAssetPath(run.profileId));
            if (profile == null)
            {
                message = "Baseline captured, but the profile asset could not be found.";
                return;
            }
            WithErrorHandling(() =>
            {
                Undo.RecordObject(profile, "Generate visual reference ranges");
                profile.visualReferences = run.visualReferences;
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
                message = "Baseline ranges saved to the profile.";
            });
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool ValidChecklist(ProjectReplayChecklist checklist) =>
            checklist != null &&
            !string.IsNullOrWhiteSpace(checklist.graphicPath) &&
            !string.IsNullOrWhiteSpace(checklist.movementPath) &&
            checklist.milestones != null && checklist.milestones.Length > 0 &&
            checklist.milestones.All(path => !string.IsNullOrWhiteSpace(path)) &&
            checklist.replayKey != null && checklist.replayKey.Length == 1 &&
            char.ToUpperInvariant(checklist.replayKey[0]) >= 'A' && char.ToUpperInvariant(checklist.replayKey[0]) <= 'Z' &&
            Positive(checklist.milestoneTimeoutSeconds) && Positive(checklist.holdSeconds) &&
            Positive(checklist.minimumDistance) && Positive(checklist.maximumResponseMilliseconds);

        private static bool Positive(float value) => Finite(value) && value > 0;
    }
}
