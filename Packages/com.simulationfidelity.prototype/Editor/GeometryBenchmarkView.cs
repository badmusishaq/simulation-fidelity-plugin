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
        [SerializeField] private bool showGeometryAssets;

        private static string GeometryReportKey(ProjectFidelityProfile profile) =>
            "SimulationFidelity.GeometryBenchmark/" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile));

        private void RunGeometryBenchmark(string target)
        {
            WithErrorHandling(() =>
            {
                CaptureGeometryBenchmark(target);
                showGeometryReport = true;
                projectScroll = Vector2.zero;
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
            geometryReport = GeometryBenchmark.Run(projectProfile, buildTarget);
            geometryReportProfile = projectProfile;
            SessionState.SetString(GeometryReportKey(projectProfile), JsonUtility.ToJson(geometryReport));
            return geometryReport;
        }

        private void DrawGeometryBenchmark()
        {
            if (geometryReportProfile != projectProfile)
            {
                geometryReportProfile = projectProfile;
                string data = SessionState.GetString(GeometryReportKey(projectProfile), "");
                geometryReport = string.IsNullOrEmpty(data) ? null : JsonUtility.FromJson<GeometryBenchmark>(data);
            }
            if (geometryReport == null)
                return;

            showGeometryReport = EditorGUILayout.Foldout(showGeometryReport, "Performance · Geometry benchmark", true);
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
                    EditorGUILayout.HelpBox("No enabled scene cameras or configured checkpoints were available. The asset audit is still available.", MessageType.Info);
                else if (geometryReport.samples.Count < 20)
                    EditorGUILayout.HelpBox("Coverage is limited. With fewer than 20 samples, p95 equals the sampled peak.", MessageType.Info);
                foreach (var row in geometryReport.budgets)
                    DrawGeometryRow(row);
                var score = geometryReport.Score();
                if (score.HasScore)
                    EditorGUILayout.LabelField("Geometry score", $"{score.score * 100:F2}/100");

                showGeometrySamples = EditorGUILayout.Foldout(showGeometrySamples, "Camera sample details", true);
                if (showGeometrySamples)
                    foreach (var sample in geometryReport.samples)
                        DrawObservation($"{sample.name} {sample.position} · {sample.triangles:N0} tris · {sample.vertices:N0} verts" +
                            (sample.exceedsPeakBudget ? " · exceeds the peak limit" : ""), sample.exceedsPeakBudget);

                showGeometryAssets = EditorGUILayout.Foldout(showGeometryAssets, "Mesh, sprite and LOD audit", true);
                if (showGeometryAssets)
                    foreach (var row in geometryReport.assets)
                        DrawGeometryRow(row);
            }
        }

        private void DrawGeometryRow(GeometryBenchmark.Row row)
        {
            string label = string.IsNullOrEmpty(row.status) ? row.text : $"{row.text} · {ObjectNames.NicifyVariableName(row.status)}";
            DrawObservation(label, row.status == "fail");
        }
    }
}
