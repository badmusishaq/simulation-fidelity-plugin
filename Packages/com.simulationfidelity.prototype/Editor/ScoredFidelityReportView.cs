using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private static readonly string[] Dimensions = { "Visual", "Interaction", "Procedural", "Performance" };
        private static readonly string[] VisualVerdicts = { "Not reviewed", "Pass", "Fail" };
        private readonly HashSet<(string report, string dimension)> expandedReportDetails =
            new HashSet<(string report, string dimension)>();
        private GUIStyle failedObservationStyle;
        private GUIStyle failedHeadingStyle;
        private bool failureStylesUseDarkSkin;

        private static string FormatLocalReportTime(string timestamp) =>
            DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant)
                ? instant.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)
                : "Unavailable";

        private void DrawSceneResult(ScoredFidelityReport result, float[] weights, string title, Action<int> drawEvidence, string variant = null)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(variant))
                EditorGUILayout.LabelField("QA variant", variant);
            EditorGUILayout.LabelField($"Unity {result.unity} · {result.graphics} · Editor Play Mode", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"Report target {result.target}. Captured {FormatLocalReportTime(result.capturedUtc)} (local time).", EditorStyles.wordWrappedLabel);
            var checks = new[] { result.visual, result.interaction, result.procedural, result.performance };
            float total = 0;
            bool pending = false, failed = false;
            for (int i = 0; i < checks.Length; i++)
            {
                pending |= !checks[i].HasScore && (weights == null || weights[i] > 0);
                failed |= checks[i].status == "fail";
                if (weights != null && checks[i].HasScore)
                    total += weights[i] * checks[i].score;
            }
            EditorGUILayout.LabelField("Checks", failed ? "Needs attention" : pending ? "Evidence pending" : "All checks passed");
            EditorGUILayout.LabelField("XFAM score", weights == null || pending ? "Pending" : $"{total * 100:F2} / 100");
            EditorGUILayout.LabelField("Each contribution is the dimension score multiplied by its weight. See Performance details for timing evidence.", EditorStyles.wordWrappedLabel);
            for (int i = 0; i < checks.Length; i++)
            {
                string summary = checks[i].HasScore ? $"{checks[i].score * 100:F2}/100" : "Pending";
                if (weights != null && checks[i].HasScore)
                    summary += $" · {weights[i] * checks[i].score * 100:F2}/{weights[i] * 100:F2} points";
                EditorGUILayout.LabelField(Dimensions[i], summary);
            }

            for (int i = 0; i < checks.Length; i++)
            {
                EditorGUILayout.Space();
                string label = weights == null ? Dimensions[i] : $"{Dimensions[i]} ({weights[i]:P1} weight)";
                int dimension = i;
                DrawReportDetails(title, Dimensions[i], label, checks[i], () => drawEvidence?.Invoke(dimension));
            }
        }

        private void DrawReportDetails(string report, string dimension, string heading, CheckResult check, Action drawEvidence = null)
        {
            EditorGUILayout.LabelField($"{heading} — {ObjectNames.NicifyVariableName(check.status)}",
                ReportLabelStyle(check.status == "fail", heading: true));

            var key = (report, dimension);
            if (!EditorGUILayout.Foldout(expandedReportDetails.Contains(key), $"{dimension} report details", true))
            {
                expandedReportDetails.Remove(key);
                return;
            }

            expandedReportDetails.Add(key);
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.LabelField("Expected", EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField(check.expected, EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField("Observed", EditorStyles.miniBoldLabel);
                if (check is ScoredCheck scored && scored.observations != null)
                {
                    DrawObservation(check.observed, false);
                    foreach (var observation in scored.observations)
                        DrawObservation(observation.text, observation.status == "fail");
                }
                else
                    DrawLegacyObservations(check.observed, check.status == "fail");
                drawEvidence?.Invoke();
            }
        }

        private void DrawLegacyObservations(string text, bool failed = false)
        {
            if (string.IsNullOrEmpty(text))
                return;
            foreach (string line in text.Split('\n'))
            {
                bool markedFailed = line.IndexOf(" · fail:", StringComparison.Ordinal) >= 0 ||
                    line.EndsWith(": not visible by the Canvas check.", StringComparison.Ordinal);
                bool hasIndividualStatus = line.IndexOf(" · pass:", StringComparison.Ordinal) >= 0 ||
                    line.IndexOf(" · untested:", StringComparison.Ordinal) >= 0 ||
                    line.EndsWith(": active and intersects the viewport.", StringComparison.Ordinal);
                DrawObservation(line, markedFailed || (failed && !hasIndividualStatus));
            }
        }

        private void DrawObservation(string text, bool failed)
        {
            if (!string.IsNullOrEmpty(text))
                EditorGUILayout.LabelField(text, ReportLabelStyle(failed));
        }

        private GUIStyle ReportLabelStyle(bool failed, bool heading = false)
        {
            var baseStyle = heading ? EditorStyles.miniBoldLabel : EditorStyles.wordWrappedLabel;
            if (!failed)
                return baseStyle;

            bool darkSkin = EditorGUIUtility.isProSkin;
            if (failureStylesUseDarkSkin != darkSkin)
            {
                failedHeadingStyle = null;
                failedObservationStyle = null;
                failureStylesUseDarkSkin = darkSkin;
            }
            if (heading)
                return failedHeadingStyle ??= CreateFailureStyle(baseStyle, darkSkin);
            return failedObservationStyle ??= CreateFailureStyle(baseStyle, darkSkin);
        }

        private static GUIStyle CreateFailureStyle(GUIStyle baseStyle, bool darkSkin)
        {
            var style = new GUIStyle(baseStyle);
            Color failureColor = darkSkin
                ? new Color(1f, 0.42f, 0.42f) : new Color(0.68f, 0.08f, 0.08f);
            style.normal.textColor = failureColor;
            style.hover.textColor = failureColor;
            style.active.textColor = failureColor;
            style.focused.textColor = failureColor;
            style.onNormal.textColor = failureColor;
            style.onHover.textColor = failureColor;
            style.onActive.textColor = failureColor;
            style.onFocused.textColor = failureColor;
            return style;
        }

    }
}
