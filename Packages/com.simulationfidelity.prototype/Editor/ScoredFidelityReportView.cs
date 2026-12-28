using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        private GUIStyle failedObservationStyle, wrappedHeadingStyle;
        private float reportTextWidth;
        private bool failureStylesUseDarkSkin;

        private static bool IsFailure(string status) =>
            string.Equals(status?.Trim(), "fail", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status?.Trim(), "failed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status?.Trim(), "error", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status?.Trim(), "exception", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status?.Trim(), "timeout", StringComparison.OrdinalIgnoreCase);

        private static string FormatLocalReportTime(string timestamp) =>
            DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant)
                ? instant.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)
                : "Unavailable";

        private static bool TryWeightedScore(ScoredCheck visual, ScoredCheck interaction, ScoredCheck procedural,
            ScoredCheck performance, float[] weights, out float score)
        {
            score = 0;
            if (weights?.Length != 4 || weights.Any(weight => float.IsNaN(weight) || float.IsInfinity(weight) || weight < 0) ||
                Mathf.Abs(weights.Sum() - 1) > .0001f)
                return false;
            var checks = new[] { visual, interaction, procedural, performance };
            for (int i = 0; i < checks.Length; i++)
            {
                if (weights[i] <= 0)
                    continue;
                if (checks[i]?.HasScore != true || float.IsNaN(checks[i].score) || float.IsInfinity(checks[i].score))
                    return false;
                score += weights[i] * checks[i].score;
            }
            return true;
        }

        private void DrawSceneResult(ScoredFidelityReport result, float[] weights, string title, Action<int> drawEvidence, string variant = null)
        {
            var checks = new[] { result.visual, result.interaction, result.procedural, result.performance };
            bool pending = !TryWeightedScore(result.visual, result.interaction, result.procedural, result.performance, weights, out float total)
                || result.diagnosticOnly;
            bool failed = checks.Any(check => IsFailure(check?.status) || check?.confirmedFailure == true);
            bool weighted = weights?.Length == checks.Length;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                if (!string.IsNullOrEmpty(variant))
                    EditorGUILayout.LabelField("QA variant", variant);
                EditorGUILayout.LabelField($"{result.target}  ·  {FormatLocalReportTime(result.capturedUtc)} (local)", EditorStyles.wordWrappedMiniLabel);
                string status = failed ? "Needs attention" : pending ? "Evidence pending" : "All checks passed";
                string score = pending ? "Pending" : $"{total * 100:0.##} / 100";
                if (!string.IsNullOrEmpty(result.benchmarkSummary))
                    status = failed ? "Run failed" : pending ? "Run pending" : "Run passed";
                EditorGUILayout.LabelField(status, $"XFAM   {score}", EditorStyles.boldLabel);
                string decision = result.acceptance.Evaluate(result, pending ? (float?)null : total * 100, out string reason);
                EditorGUILayout.LabelField("Mandatory requirement compliance", decision, EditorStyles.boldLabel);
                float? coverage = result.WeightedDimensionCoverage(weights);
                EditorGUILayout.LabelField("Weighted dimension coverage",
                    coverage.HasValue ? $"{coverage.Value:0.##}%" : "Unavailable");
                if (pending && decision == "Pass")
                    EditorGUILayout.LabelField("Selected requirements passed. Overall XFAM is still pending.", EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(reason, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(result.benchmarkSummary))
                {
                    EditorGUILayout.LabelField(result.benchmarkSummary, EditorStyles.wordWrappedLabel);
                    benchmarkExpanded = EditorGUILayout.Foldout(benchmarkExpanded, "Benchmark runs", true);
                    if (benchmarkExpanded)
                        EditorGUILayout.LabelField(result.benchmarkDetails, EditorStyles.wordWrappedLabel);
                }
                if (weighted)
                {
                    int required = weights.Count(weight => weight > 0);
                    int complete = checks.Where((check, index) => weights[index] > 0 && check?.HasScore == true).Count();
                    EditorGUILayout.LabelField($"{complete} of {required} weighted dimensions scored");
                }
                if (result.diagnosticOnly)
                    EditorGUILayout.LabelField("Diagnostic capture only. Target performance is unverified.", EditorStyles.wordWrappedLabel);
                if (!result.UsesCurrentPolicy)
                    EditorGUILayout.LabelField("Legacy scoring policy", EditorStyles.miniLabel);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Scores and evidence", EditorStyles.boldLabel);
            for (int i = 0; i < checks.Length; i++)
            {
                var check = checks[i] ?? new ScoredCheck("Capture the required evidence.");
                int dimension = i;
                DrawReportDetails(title, Dimensions[i], DimensionLabel(Dimensions[i], check), check, () =>
                {
                    if (weighted)
                    {
                        string points = check.HasScore ? $"   ·   {weights[dimension] * check.score * 100:0.##} points" : "";
                        EditorGUILayout.LabelField($"Weight {weights[dimension]:P1}{points}");
                    }
                    if (result.UsesCurrentPolicy) DrawEvidenceSummary(check, Dimensions[dimension]);
                    drawEvidence?.Invoke(dimension);
                });
                if (!check.HasScore)
                {
                    string reason = check.observed;
                    if (string.IsNullOrWhiteSpace(reason) || reason == "Evidence unavailable.")
                        reason = i switch
                        {
                            0 => "Capture a baseline in Setup and run a separate measurement.",
                            1 => "Approve a response in Setup and exercise its binding during capture.",
                            2 => "Review the required outcomes in Gameplay setup and capture the procedure.",
                            _ => "Collect timing and required geometry counters on the target device."
                        };
                    EditorGUILayout.LabelField(reason, EditorStyles.wordWrappedMiniLabel);
                }
            }
            EditorGUILayout.LabelField("Visual scores cover automated checks only. Expand a row to see its evidence and limits.", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField($"Unity {result.unity}  ·  {result.graphics}  ·  {result.scoringPolicy}", EditorStyles.wordWrappedMiniLabel);
        }

        private static string DimensionLabel(string dimension, ScoredCheck check)
        {
            string score = check.HasScore ? $"{check.score * 100:0.##} / 100" : "Score pending";
            string verdict = !check.HasScore && check.confirmedFailure
                ? "Requirement failed" : ObjectNames.NicifyVariableName(check.status ?? "");
            return $"{dimension}    ·    {score}" + (string.IsNullOrEmpty(verdict) || verdict == score ? "" : $"    ·    {verdict}");
        }

        private void DrawEvidenceSummary(ScoredCheck check, string dimension)
        {
            bool complete = check?.HasScore == true;
            string coverage = check?.verificationCoverage;
            if (string.IsNullOrWhiteSpace(coverage))
                coverage = complete ? "Required checks complete" : "Required evidence incomplete";

            string confidence = check?.evidenceConfidence;
            if (string.IsNullOrWhiteSpace(confidence))
                confidence = complete ? "Measured in the recorded capture" : "No complete qualifying evidence";
            DrawReportText($"{dimension} verification coverage · {coverage}", false);
            DrawReportText($"{dimension} evidence confidence · {confidence}", false);
        }

        private void DrawReportDetails(string report, string dimension, string heading, CheckResult check, Action drawEvidence = null)
        {
            using var row = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            bool visual = dimension.StartsWith("Visual", StringComparison.Ordinal);
            if (!(check is ScoredCheck))
                heading += $" — {ObjectNames.NicifyVariableName(check.status)}";
            var key = (report, dimension);
            if (!DrawReportFoldout(expandedReportDetails.Contains(key), heading, IsFailure(check.status)))
            {
                expandedReportDetails.Remove(key);
                return;
            }

            expandedReportDetails.Add(key);
            using (new EditorGUI.IndentLevelScope())
            {
                if (visual)
                {
                    var coverage = (check as ScoredCheck)?.visualCoverage;
                    if (coverage != null) DrawReportText(VisualCoverageReport.ScopeNotice, false);
                    DrawVisualCoverage(report, coverage);
                }
                EditorGUILayout.LabelField("Expected", EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField(check.expected, EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField("Observed", EditorStyles.miniBoldLabel);
                if (check is ScoredCheck scored && scored.observations?.Length > 0)
                {
                    DrawObservation(check.observed, IsFailure(check.status) &&
                        !scored.observations.Any(row => row != null && IsFailure(row.status)));
                    foreach (var observation in scored.observations)
                        DrawObservation(observation);
                }
                else
                    DrawLegacyObservations(check.observed, IsFailure(check.status));
                drawEvidence?.Invoke();
            }
        }

        private void DrawVisualCoverage(string report,VisualCoverageReport coverage)
        {
            if(coverage==null)
                DrawReportText("This saved/legacy report has no structured visual coverage snapshot. Do not infer perceptual coverage from its number; run a fresh capture for coverage metadata.",false);
            var automatic=coverage?.automated??Array.Empty<VisualCoverageItem>();
            var required=coverage?.needsAssessment?.Length>0?coverage.needsAssessment:VisualCoverageReport.AssessmentNeeds();
            void Group(string key,string label,VisualCoverageItem[] items)
            {
                var id=(report,key);
                bool open=DrawReportFoldout(expandedReportDetails.Contains(id),label,items.Any(item=>IsFailure(item.status)));
                if(!open){expandedReportDetails.Remove(id);return;}
                expandedReportDetails.Add(id);
                foreach(var item in items)DrawReportText($"{item.property} · {ObjectNames.NicifyVariableName(item.status)} · {item.detail}",IsFailure(item.status));
            }
            Group("Visual automated coverage",$"Automatically evaluated properties · {automatic.Count(item=>item.status=="pass"||item.status=="fail")}/{automatic.Count(item=>item.status!="not_applicable"&&item.status!="not_enabled")} with verdicts",automatic);
            Group("Visual assessment needs",$"Needs tester assessment · {required.Count(item=>item.status=="untested")} unassessed · not included in score",required);
        }

        private void DrawLegacyObservations(string text, bool failed = false)
        {
            if (string.IsNullOrEmpty(text))
                return;
            foreach (string line in text.Split('\n'))
            {
                bool markedFailed = line.IndexOf(" · fail:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.EndsWith(": not visible by the Canvas check.", StringComparison.Ordinal);
                bool hasIndividualStatus = line.IndexOf(" · pass:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf(" · untested:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.EndsWith(": active and intersects the viewport.", StringComparison.Ordinal);
                DrawObservation(line, markedFailed || (failed && !hasIndividualStatus));
            }
        }

        private void DrawObservation(ReportObservation observation)
        {
            if (observation != null)
                DrawObservation(observation.text, IsFailure(observation.status));
        }

        private bool DrawReportFoldout(bool expanded, string title, bool failed = false)
        {
            var style = new GUIStyle(EditorStyles.foldout)
                { wordWrap = true, fixedHeight = 0, richText = false, stretchWidth = true };
            if (failed) style = CreateFailureStyle(style, EditorGUIUtility.isProSkin);
            var content = new GUIContent(title);
            float width = reportTextWidth > 0 ? reportTextWidth : Mathf.Max(40, position.width - 100);
            float height = Mathf.Max(EditorGUIUtility.singleLineHeight, style.CalcHeight(content, width));
            var rect = GUILayoutUtility.GetRect(content, style, GUILayout.MinWidth(0),
                GUILayout.ExpandWidth(true), GUILayout.Height(height));
            var color = GUI.color;
            var contentColor = GUI.contentColor;
            float labelWidth = EditorGUIUtility.labelWidth;
            try
            {
                GUI.color = GUI.contentColor = Color.white;
                // EditorGUI otherwise draws foldout text only within the global Inspector label width.
                EditorGUIUtility.labelWidth = rect.width;
                return EditorGUI.Foldout(rect, expanded, content, true, style);
            }
            finally { GUI.color = color; GUI.contentColor = contentColor; EditorGUIUtility.labelWidth = labelWidth; }
        }

        private void DrawObservation(string text, bool failed) => DrawReportText(text, failed);

        private void DrawReportText(string text, bool failed, bool heading = false)
        {
            if (string.IsNullOrEmpty(text))
                return;
            var style = new GUIStyle(ReportLabelStyle(false, heading)) { wordWrap = true, fixedHeight = 0, richText = false };
            SetTextColor(style, EditorGUIUtility.isProSkin ? new Color(.82f, .82f, .82f) : new Color(.15f, .15f, .15f));
            if (failed) style = CreateFailureStyle(style, EditorGUIUtility.isProSkin);
            var originalContent = GUI.contentColor;
            var originalColor = GUI.color;
            try
            {
                GUI.color = GUI.contentColor = Color.white;
                GUILayout.Label(text, style, GUILayout.ExpandWidth(true), GUILayout.MinWidth(0),
                    GUILayout.Width(reportTextWidth > 0 ? reportTextWidth : Mathf.Max(40, position.width - 100)));
            }
            finally
            {
                GUI.contentColor = originalContent;
                GUI.color = originalColor;
            }
        }

        private GUIStyle ReportLabelStyle(bool failed, bool heading = false)
        {
            var baseStyle = heading
                ? wrappedHeadingStyle ??= new GUIStyle(EditorStyles.miniBoldLabel)
                    { wordWrap = true, fixedHeight = 0, clipping = TextClipping.Clip }
                : EditorStyles.wordWrappedLabel;
            if (!failed)
                return baseStyle;

            RefreshFailureStyles();
            if (heading)
                return CreateFailureStyle(baseStyle, EditorGUIUtility.isProSkin);
            if (failedObservationStyle == null)
            {
                failedObservationStyle = CreateFailureStyle(baseStyle, EditorGUIUtility.isProSkin);
                failedObservationStyle.wordWrap = true;
                failedObservationStyle.fixedHeight = 0;
                failedObservationStyle.clipping = TextClipping.Clip;
            }
            return failedObservationStyle;
        }

        private void RefreshFailureStyles()
        {
            bool darkSkin = EditorGUIUtility.isProSkin;
            if (failureStylesUseDarkSkin == darkSkin)
                return;
            failedObservationStyle = null;
            failureStylesUseDarkSkin = darkSkin;
        }

        private static GUIStyle CreateFailureStyle(GUIStyle baseStyle, bool darkSkin)
        {
            var style = new GUIStyle(baseStyle) { richText = false, wordWrap = true, fixedHeight = 0, stretchWidth = true, clipping = TextClipping.Clip };
            Color failureColor = darkSkin
                ? new Color(1f, 0.42f, 0.42f) : new Color(0.68f, 0.08f, 0.08f);
            SetTextColor(style, failureColor);
            return style;
        }

        private static void SetTextColor(GUIStyle style, Color color)
        {
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = color;
            style.onNormal.textColor = style.onHover.textColor = style.onActive.textColor = style.onFocused.textColor = color;
        }

    }
}
