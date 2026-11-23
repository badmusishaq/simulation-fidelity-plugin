using System;
using UnityEditor;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private static readonly string[] Dimensions = { "Visual", "Interaction", "Procedural", "Performance" };
        private static readonly string[] VisualVerdicts = { "Not reviewed", "Pass", "Fail" };

        private void DrawSceneResult(ScoredFidelityReport result, float[] weights, string title, Action<int> drawEvidence, string variant = null)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(variant))
                EditorGUILayout.LabelField("QA variant", variant);
            EditorGUILayout.LabelField($"Unity {result.unity} · {result.graphics} · Editor Play Mode", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"Report target {result.target}. Captured {result.capturedUtc}.", EditorStyles.wordWrappedLabel);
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
            EditorGUILayout.LabelField("Each contribution is the dimension score multiplied by its weight. Performance uses Editor timing.", EditorStyles.wordWrappedLabel);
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
                ShowCheck(label, checks[i]);
                drawEvidence?.Invoke(i);
            }
        }

    }
}
