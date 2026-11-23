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
                if (GUILayout.Button(new GUIContent("Generate profile in Edit Mode",
                    "Discover Canvas graphics, milestone candidates, movement targets and project input bindings without entering Play Mode.")))
                    GenerateProjectProfile();
                using (new EditorGUI.DisabledScope(projectProfile == null || projectProfile.scene == null))
                    if (GUILayout.Button("Run geometry benchmark in Edit Mode"))
                        RunGeometryBenchmark(target);
                bool validWeights = projectProfile == null || XfamWeightPresets.IsValid(projectProfile.weights);
                if (!validWeights)
                    XfamWeightPresets.DrawTotalWarning(projectProfile.weights);
                using (new EditorGUI.DisabledScope(!validWeights))
                {
                    if (GUILayout.Button(new GUIContent("Capture rendered baseline",
                        "Capture the selected scene in Game view, save visual reference ranges, and use them to score this run.")))
                        GenerateProjectBaseline(target);
                    if (projectProfile != null && GUILayout.Button("Run project profile"))
                        RunProjectProfile(target);
                }
            }
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                string progress = SessionState.GetString(ProjectTimingProbe.ProgressKey, "");
                if (!string.IsNullOrEmpty(progress))
                    EditorGUILayout.HelpBox(progress, MessageType.Info);
            }
            if (projectProfile == null || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            string data = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            var run = string.IsNullOrEmpty(data) ? null : JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            if (run != null && run.profileId != AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile)))
                run = null;
            projectScroll = EditorGUILayout.BeginScrollView(projectScroll);
            try
            {
                DrawGeometryBenchmark();
                if (run == null)
                    return;
                DrawSceneResult(run.result, run.weights, $"{run.scene} results", dimension =>
                {
                    if (dimension == 0)
                        DrawVisualEvidence(run);
                    if (dimension != 1 || (run.inputObservations?.Length ?? run.inputEvidence?.Length ?? 0) == 0)
                        return;
                    EditorGUILayout.LabelField("Input delivery diagnostics", EditorStyles.boldLabel);
                    if (run.inputObservations != null)
                        foreach (var evidence in run.inputObservations)
                            DrawObservation(evidence.text, evidence.status == "fail");
                    else
                        foreach (string evidence in run.inputEvidence)
                            DrawLegacyObservations(evidence);
                });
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
                    "Capturing replaces the generated visual ranges. Existing triangle and vertex ranges are kept when visual geometry scoring is off.",
                    "Generate", "Cancel"))
                return;
            RunProjectProfile(target, generateBaseline: true);
        }

        private void GenerateProjectProfile()
        {
            if (projectProfile == null)
                CreateProjectProfile();
            if (projectProfile == null)
                return;
            if (projectProfile.scene == null)
            {
                message = "Assign a saved scene in the profile Inspector before generating.";
                return;
            }
            WithErrorHandling(() =>
            {
                ProjectProfileDiscovery.Generate(projectProfile);
                Selection.activeObject = projectProfile;
                message = "Discovery saved. Review the generated interaction, graphic, and milestone checks in the Inspector.";
            });
        }

        private void RunProjectProfile(string target, bool generateBaseline = false)
        {
            var p = projectProfile;
            var references = generateBaseline ? Array.Empty<VisualReferenceCheck>()
                : p.visualReferences ?? Array.Empty<VisualReferenceCheck>();
            if (!p.scoreVisualGeometry)
                references = references.Where(reference => reference == null ||
                    (reference.metric != VisualMetric.DrawnTriangles && reference.metric != VisualMetric.DrawnVertices)).ToArray();
            float[] weights = { p.weights.x, p.weights.y, p.weights.z, p.weights.w };
            if (!XfamWeightPresets.IsValid(p.weights))
            {
                message = XfamWeightPresets.TotalWarning;
                return;
            }
            if (p.scene == null || !ValidChecklist(p.checklist) ||
                (p.useWarmup && (!Finite(p.warmupSeconds) || p.warmupSeconds < 0)) ||
                p.frameSamples < 30 || p.frameSamples > 3600 || !Finite(p.targetHz) || p.targetHz < 1 ||
                !Finite(p.maximumMissPercent) || !Finite(p.zeroScoreMissPercent) ||
                p.maximumMissPercent < 0 || p.zeroScoreMissPercent > 100 || p.zeroScoreMissPercent <= p.maximumMissPercent ||
                references.Any(r => r == null || !Finite(r.referenceMinimum) || !Finite(r.referenceMaximum) ||
                    !Finite(r.distanceToZero) || r.referenceMinimum < 0 || r.referenceMaximum < r.referenceMinimum || r.distanceToZero <= 0))
            {
                message = "Choose a scene and complete the configured checks. Each movement check needs a target, a supported input path or key, and positive thresholds.";
                return;
            }
            float budget = 1000 / p.targetHz;
            var run = new ProjectTimingProbe.ProjectRun
            {
                scene = p.scene.name,
                profileId = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(p)),
                generateBaseline = generateBaseline,
                scoreVisualGeometry = p.scoreVisualGeometry,
                warmup = p.useWarmup ? p.warmupSeconds : 0,
                frameSamples = p.frameSamples,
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
                    visual = new ScoredCheck("Configured Canvas graphics intersect the viewport and reference ranges pass."),
                    interaction = new ScoredCheck("Configured inputs produce the required movement within their response limits."),
                    procedural = new ScoredCheck("Configured scene objects become active in order."),
                    performance = new ScoredCheck($"At most {p.maximumMissPercent:G}% of frame intervals exceed {budget:F2} ms.")
                }
            };
            WithErrorHandling(() => SceneRunLauncher.Start(p.scene, target, typeof(ProjectTimingProbe), () =>
            {
                string data = JsonUtility.ToJson(run);
                SessionState.SetString(ProjectTimingProbe.ProjectRunKey, data);
                SessionState.SetString(ProjectTimingProbe.ProjectResultKey, data);
                SessionState.SetString(ProjectTimingProbe.ProgressKey, "Preparing the scene in Play Mode");
            }));
        }

        private void CompleteProjectRun()
        {
            SessionState.EraseString(ProjectTimingProbe.ProjectRunKey);
            SessionState.EraseString(ProjectTimingProbe.ProgressKey);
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
                var savedGeometry = (profile.visualReferences ?? Array.Empty<VisualReferenceCheck>()).Where(reference =>
                    reference != null && (reference.metric == VisualMetric.DrawnTriangles || reference.metric == VisualMetric.DrawnVertices));
                profile.visualReferences = run.scoreVisualGeometry ? run.visualReferences : run.visualReferences.Concat(savedGeometry).ToArray();
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
                message = "Baseline ranges saved to the profile.";
            });
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool ValidChecklist(ProjectReplayChecklist checklist) =>
            checklist != null &&
            checklist.Graphics.All(path => !string.IsNullOrWhiteSpace(path)) &&
            (checklist.milestones ?? Array.Empty<string>()).All(path => !string.IsNullOrWhiteSpace(path)) &&
            Positive(checklist.milestoneTimeoutSeconds) &&
            checklist.Interactions.All(replay => replay != null && !string.IsNullOrWhiteSpace(replay.targetPath) &&
                replay.HasSupportedInputSyntax && Positive(replay.holdSeconds) && Positive(replay.minimumDistance) &&
                Positive(replay.maximumResponseMilliseconds) && Finite(replay.controlValue.x) && Finite(replay.controlValue.y));

        private static bool Positive(float value) => Finite(value) && value > 0;
    }
}
