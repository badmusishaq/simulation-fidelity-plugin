using System.Linq;
using System;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [NonSerialized] private GeometryBenchmark geometryReport;
        [NonSerialized] private ProjectFidelityProfile geometryReportProfile;
        [SerializeField] private bool showGeometryReport;
        [SerializeField] private bool showGeometrySamples;
        [SerializeField] private bool showGeometryAssets, showAllGeometryFindings;
        private readonly System.Collections.Generic.HashSet<GeometryBenchmark.Row> expandedGeometryInstances = new();

        private GeometryBenchmark.Sample expandedContributorSample;

        private static string GeometryReportKey(ProjectFidelityProfile profile) =>
            "SimulationFidelity.GeometryBenchmark/" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile));

        private void RunGeometryBenchmark(string target)
        {
            WithErrorHandling(() =>
            {
                CaptureGeometryBenchmark(target);
                showGeometryReport = true;
                OpenLiveReport();
                showReportDiagnostics = true;
            });
        }

        private GeometryBenchmark CaptureGeometryBenchmark(string target)
        {
            var settings = projectProfile.geometryBenchmark;
            if (settings == null || settings.viewWidth < 1 || settings.viewHeight < 1 ||
                settings.triangleBudget < 0 || settings.vertexBudget < 0 ||
                !Finite(projectProfile.targetHz) || projectProfile.targetHz < 1)
                throw new ArgumentException("Set a target FPS of at least 1, positive view resolution, and non-negative geometry budgets.");

            if (!Enum.TryParse(target, out BuildTarget buildTarget))
                buildTarget = EditorUserBuildSettings.activeBuildTarget;
            expandedGeometryInstances.Clear();
            expandedContributorSample = null;
            geometryReport = GeometryBenchmark.Run(projectProfile, buildTarget);
            geometryReportProfile = projectProfile;
            SessionState.SetString(GeometryReportKey(projectProfile), JsonUtility.ToJson(geometryReport));
            return geometryReport;
        }

        private void DrawGeometryBenchmark()
        {
            if (geometryReportProfile != projectProfile)
            {
                expandedGeometryInstances.Clear();
                expandedContributorSample = null;
                geometryReportProfile = projectProfile;
                string data = SessionState.GetString(GeometryReportKey(projectProfile), "");
                geometryReport = string.IsNullOrEmpty(data) ? null : JsonUtility.FromJson<GeometryBenchmark>(data);
            }
            if (geometryReport == null)
                return;

            var score = geometryReport.Score();
            showGeometryReport = DrawReportFoldout(showGeometryReport, "Geometry benchmark report", IsFailure(score.status));
            if (!showGeometryReport)
                return;

            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.LabelField(geometryReport.context, EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField($"{geometryReport.instances:N0} active renderer instances · {geometryReport.lodGroups:N0} LOD groups · " +
                    $"{geometryReport.samples.Count:N0} camera samples", EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(
                    $"Main-pass estimates from renderer bounds and LODs. Occlusion, extra render passes, Canvas geometry and runtime spawning are outside this estimate. " +
                    $"{geometryReport.unsupportedRenderers:N0} unsupported renderers and {geometryReport.unsupportedTerrain:N0} terrain components were skipped.",
                    EditorStyles.wordWrappedMiniLabel);
                if (geometryReport.samples.Count == 0)
                    EditorGUILayout.HelpBox("No enabled scene cameras or configured checkpoints were available. Geometry Diagnostics is still available.", MessageType.Info);
                else if (geometryReport.samples.Count < 20)
                    EditorGUILayout.HelpBox("Coverage is limited. With fewer than 20 samples, p95 equals the sampled peak.", MessageType.Info);
                EditorGUILayout.LabelField("Performance Fidelity · Geometry budget checks", EditorStyles.boldLabel);
                float weight = projectProfile.geometryPerformanceWeight;
                DrawObservation(weight > 0
                    ? $"Geometry carries {weight:G}% of Performance Fidelity. The p95 and peak triangle and vertex budget checks determine this component. " +
                        "XFAM uses measured frame counts when available and uses these estimates as an Editor fallback."
                    : "Geometry scoring is disabled in this profile. Budget checks are shown for review.", false);
                int budgetWeight = geometryReport.budgets.Sum(row => row.weight);
                foreach (var row in geometryReport.budgets)
                    DrawObservation(budgetWeight > 0 && row.weight > 0
                        ? $"{GeometryRowLabel(row)} · {100f * row.weight / budgetWeight:G3}% of geometry"
                        : GeometryRowLabel(row), IsFailure(row.status));
                if (score.HasScore)
                    DrawObservation($"Geometry score · {score.score * 100:F2}/100", IsFailure(score.status));

                showGeometrySamples = DrawReportFoldout(showGeometrySamples, "Camera sample details", geometryReport.samples.Any(sample => sample.exceedsPeakBudget));
                if (showGeometrySamples)
                    foreach (var sample in geometryReport.samples)
                        DrawGeometrySample(sample);

                showGeometryAssets = DrawReportFoldout(showGeometryAssets, "Geometry Diagnostics", geometryReport.assets.Any(row => IsFailure(row.status)));
                if (showGeometryAssets)
                    DrawGeometryAudit();
            }
        }

        private void DrawGeometrySample(GeometryBenchmark.Sample sample)
        {
            string label = $"{sample.name} {sample.position} · {sample.triangles:N0} tris · {sample.vertices:N0} verts";
            if (sample.exceedsPeakBudget)
                label += " · exceeds the peak limit";
            else if (sample.exceedsBudget)
                label += " · over target budget";

            if ((sample.contributors?.Length ?? 0) == 0)
            {
                DrawObservation(label, sample.exceedsPeakBudget);
                return;
            }

            bool expanded = expandedContributorSample == sample;
            if (DrawReportFoldout(expanded, label, sample.exceedsPeakBudget) != expanded)
                expandedContributorSample = expanded ? null : sample;
            if (expandedContributorSample != sample)
                return;

            using (new EditorGUI.IndentLevelScope())
            {
                DrawObservation("Estimated main-pass contributions at this viewpoint. Shares are relative to the checkpoint totals.", false);
                DrawTopContributors("Top triangle contributors", sample.contributors.OrderByDescending(item => item.triangles), sample.triangles, true);
                DrawTopContributors("Top vertex contributors", sample.contributors.OrderByDescending(item => item.vertices), sample.vertices, false);
            }
        }

        private void DrawTopContributors(string title, System.Collections.Generic.IEnumerable<GeometryBenchmark.Contribution> contributors,
            long total, bool rankByTriangles)
        {
            if (total <= 0)
                return;
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            int rank = 0;
            foreach (var item in contributors.Take(GeometryBenchmark.ContributorLimit))
            {
                long count = rankByTriangles ? item.triangles : item.vertices;
                if (count == 0)
                    break;
                DrawGeometryLink(item.link, $"{item.link.path} · {item.triangles:N0} tris · {item.vertices:N0} verts · {(double)count / total:P1} of view",
                    false, ++rank);
            }
        }

        private void DrawGeometryAudit()
        {
            DrawObservation("Per-object and per-asset findings for investigation. These rows carry zero Performance Fidelity weight.", false);
            var rows = geometryReport.assets;
            var meshes = rows.Where(row => row.meshRatio).ToArray();
            var measured = meshes.Where(row => row.ratioMeasured).ToArray();
            if (meshes.Length > 0)
            {
                int failed = meshes.Count(row => IsFailure(row.status));
                string average = measured.Length > 0 ? $" · mean V/T {measured.Average(row => row.ratio):F2} across {measured.Length} measured" : "";
                DrawObservation($"Unique mesh V/T · {meshes.Count(row => row.status == "pass")} passed · " +
                    $"{meshes.Count(row => row.status == "warning")} warned · {failed} failed · " +
                    $"{meshes.Length - measured.Length} untested{average}", failed > 0);
            }
            else if (rows.Count > 0 && rows.All(row => (row.links?.Length ?? 0) == 0))
            {
                DrawObservation("This older report has no scene links.", false);
                using (new EditorGUI.DisabledScope(runningAndroidEmulator || projectProfile.scene == null))
                    if (GUILayout.Button("Refresh geometry audit"))
                        RunGeometryBenchmark(EditorUserBuildSettings.activeBuildTarget.ToString());
            }

            showAllGeometryFindings = EditorGUILayout.ToggleLeft("Show all audit rows", showAllGeometryFindings);
            var visible = rows.Where(row => showAllGeometryFindings || IsFailure(row.status) || row.status == "warning").ToArray();
            if (visible.Length == 0)
                DrawObservation(showAllGeometryFindings ? "No audit rows." : "No failed or warning audit rows.", false);
            foreach (var row in visible)
            {
                string label = GeometryRowLabel(row);
                bool failed = IsFailure(row.status);
                int count = row.links?.Length ?? 0;
                if (count == 1)
                {
                    DrawGeometryLink(row.links[0], label, failed);
                }
                else if (count > 1)
                {
                    bool expanded = expandedGeometryInstances.Contains(row);
                    string action = expanded ? "Hide scene instances" : $"Choose from {count} scene instances";
                    if (DrawGeometryAction($"{label} · {action}", "Show or hide the exact scene instances", failed))
                    {
                        if (expanded)
                            expandedGeometryInstances.Remove(row);
                        else
                            expandedGeometryInstances.Add(row);
                    }
                    if (expandedGeometryInstances.Contains(row))
                        using (new EditorGUI.IndentLevelScope())
                            for (int i = 0; i < count; i++)
                                DrawGeometryLink(row.links[i], row.links[i].path, failed, i + 1);
                }
                else
                {
                    DrawGeometryRow(row);
                }
            }
        }

        private bool DrawGeometryAction(string label, string tooltip, bool failed)
        {
            var content = new GUIContent(label, tooltip);
            var style = ReportLabelStyle(failed);
            Rect rect = GUILayoutUtility.GetRect(content, style, GUILayout.ExpandWidth(true));
            rect = EditorGUI.IndentedRect(rect);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            return GUI.Button(rect, content, style);
        }

        private void DrawGeometryLink(GeometryBenchmark.SceneLink link, string label, bool failed, int instance = 0)
        {
            string action = instance == 0 ? "Select" : $"Select {instance}";
            if (!DrawGeometryAction($"{action} · {label}", $"Select in Hierarchy: {link.path}", failed))
                return;
            if (!SelectGeometryObject(link))
                ShowNotification(new GUIContent("Scene object unavailable. Open its saved scene or refresh the geometry audit."));
        }

        private static bool SelectGeometryObject(GeometryBenchmark.SceneLink link)
        {
            if (!GlobalObjectId.TryParse(link.id, out var id) ||
                !(GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is GameObject obj))
                return false;
            Selection.activeGameObject = obj;
            EditorGUIUtility.PingObject(obj);
            return true;
        }

        private void DrawGeometryRow(GeometryBenchmark.Row row) =>
            DrawObservation(GeometryRowLabel(row), IsFailure(row.status));

        private static string GeometryRowLabel(GeometryBenchmark.Row row) =>
            string.IsNullOrEmpty(row.status) ? row.text : $"{row.text} · {ObjectNames.NicifyVariableName(row.status)}";
    }
}
