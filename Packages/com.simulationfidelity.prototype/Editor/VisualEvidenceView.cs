using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private void DrawVisualEvidence(ProjectTimingProbe.ProjectRun run)
        {
            var evidence = run.visualEvidence;
            if (evidence == null)
                return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Active-scene inventory (diagnostic)", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"{evidence.meshes:N0} mesh assets · {evidence.materials:N0} materials · {evidence.textures:N0} textures",
                EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"{evidence.lights} active lights · {evidence.lodGroups} active LOD groups",
                EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"Largest edge {evidence.largestEdge:N0} px · {evidence.texturePixels:N0} total base-level 2D pixels",
                EditorStyles.wordWrappedLabel);
            foreach (var texture in evidence.largestTextures)
                EditorGUILayout.LabelField($"{texture.name} · {texture.width} × {texture.height} · {texture.format} · {texture.mipLevels} mip levels",
                    EditorStyles.wordWrappedLabel);
        }
    }
}
