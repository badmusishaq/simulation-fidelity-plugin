using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private bool showVisualEvidence;

        private void DrawVisualEvidence(ProjectTimingProbe.ProjectRun run)
        {
            var evidence = run.visualEvidence;
            if (evidence == null)
                return;
            showVisualEvidence = EditorGUILayout.Foldout(showVisualEvidence, "Visual evidence and reference checks", true);
            if (!showVisualEvidence)
                return;
            EditorGUILayout.LabelField("Rendered frame", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"{evidence.triangles:N0} triangles · {evidence.vertices:N0} vertices",
                EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"{evidence.width} × {evidence.height} · {evidence.pipeline}", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Active-scene inventory", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"{evidence.meshes:N0} mesh assets · {evidence.materials:N0} materials · {evidence.textures:N0} textures",
                EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"{evidence.lights} active lights · {evidence.lodGroups} active LOD groups",
                EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"Largest edge {evidence.largestEdge:N0} px · {evidence.texturePixels:N0} total base-level 2D pixels",
                EditorStyles.wordWrappedLabel);
            foreach (var texture in evidence.largestTextures)
                EditorGUILayout.LabelField($"{texture.name} · {texture.width} × {texture.height} · {texture.format} · {texture.mipLevels} mip levels",
                    EditorStyles.wordWrappedLabel);
            if (run.visualReferences == null || run.visualReferences.Length == 0)
                EditorGUILayout.LabelField("These measurements are diagnostic. Add reference ranges in the profile to use them in the score.",
                    EditorStyles.wordWrappedLabel);
            else
                foreach (var reference in run.visualReferences)
                {
                    float value = evidence.Value(reference.metric);
                    float gap = reference.DistanceOutside(value);
                    float score = Mathf.Clamp01(1 - gap / reference.distanceToZero);
                    EditorGUILayout.LabelField(
                        $"{ObjectNames.NicifyVariableName(reference.metric.ToString())}: {value:N0} · reference {reference.referenceMinimum:N0}–{reference.referenceMaximum:N0} · {score:P0} · {(gap == 0 ? "pass" : "fail")}",
                        EditorStyles.wordWrappedLabel);
                }
        }
    }
}
