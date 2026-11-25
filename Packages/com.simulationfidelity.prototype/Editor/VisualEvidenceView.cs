using System.Linq;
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

        private bool showDiscoveredLighting, showCapturedLighting;

        private void DrawLightingInventory(LightingEvidence evidence, bool editMode)
        {
            if (evidence == null)
                return;
            ref bool expanded = ref (editMode ? ref showDiscoveredLighting : ref showCapturedLighting);
            expanded = EditorGUILayout.Foldout(expanded,
                editMode ? "Discovered scene lighting and probes" : "Captured lighting and probes", true);
            if (!expanded)
                return;
            if (editMode)
                DrawObservation($"Active authored lights · {evidence.realtime} realtime · {evidence.baked} baked · {evidence.mixed} mixed · " +
                    $"{evidence.unknown} unknown mode · {evidence.inactive} inactive", false);
            else
            {
                var active = (evidence.lights ?? System.Array.Empty<LightingEvidence.LightEntry>()).Where(light => light.active).ToArray();
                DrawObservation($"Active lights · {active.Count(light => light.bakedOutput && light.mode == "Baked")} with baked output · " +
                    $"{active.Count(light => light.bakedOutput && light.mode == "Mixed")} with mixed bake output · " +
                    $"{active.Count(light => !light.bakedOutput)} without recorded bake output · {evidence.inactive} inactive", false);
            }
            DrawObservation($"Bake output recorded on {evidence.completedBakes} lights", false);
            DrawObservation($"Classic light probes · {evidence.probeGroups} authored groups · {evidence.probePositions} authored positions · " +
                $"{evidence.probeEnabledRenderers} active renderers configured for light probes", false);
            if (!editMode)
                DrawObservation($"Loaded scene set · {evidence.loadedLightmaps} lightmaps · " +
                    $"{evidence.loadedLightmapBytes / 1048576.0:F1} MiB estimated lightmap texture memory · " +
                    $"{evidence.loadedLightProbes} classic light probes", false);
            DrawObservation($"Reflection probes · {evidence.bakedReflections} baked · {evidence.realtimeReflections} realtime " +
                $"({evidence.everyFrameReflections} every frame) · {evidence.customReflections} custom · " +
                $"{evidence.inactiveReflections} inactive · {evidence.disabledOrUnassignedReflections} active baked/custom without a texture", false);
            var authored = projectProfile.discoveredLighting;
            var authoredModes = !editMode && !string.IsNullOrEmpty(evidence.scenePath) && authored?.lights != null && authored.scenePath == evidence.scenePath
                ? authored.lights.GroupBy(light => light.path).Where(group => group.Count() == 1)
                    .ToDictionary(group => group.Key, group => group.First().mode)
                : null;
            foreach (var group in (evidence.lights ?? System.Array.Empty<LightingEvidence.LightEntry>()).GroupBy(light => light.path))
            {
                foreach (var light in group)
                {
                    string mode = editMode ? $"{light.mode} authored" : light.bakedOutput ? $"{light.mode} bake output" : "no recorded bake output";
                    if (group.Count() == 1 && authoredModes != null && authoredModes.TryGetValue(light.path, out string authoredMode))
                        mode = $"{authoredMode} authored · {mode}";
                    DrawObservation($"{light.path} · {light.type} · {mode} · {(light.active ? "active" : "inactive")} · " +
                        $"intensity {light.intensity:G4} · shadows {light.shadows}", false);
                }
            }
            DrawObservation("Lighting affects the Visual score when Require matching visual frame is enabled.", false);
        }

        private static bool ComparableLightingChange(DevicePerformanceCapture.Report previous, DevicePerformanceCapture.Report current)
        {
            var before = previous.visualOutput;
            var after = current.visualOutput;
            return before?.lighting?.lights != null && after?.lighting?.lights != null &&
                before.frames == VisualOutputCapture.ExpectedFrames && after.frames == VisualOutputCapture.ExpectedFrames &&
                previous.intendedPlatform == current.intendedPlatform && previous.platform == current.platform &&
                previous.unity == current.unity && previous.gpu == current.gpu && before.pipeline == after.pipeline &&
                previous.quality == current.quality && before.width == after.width && before.height == after.height &&
                Mathf.Abs(before.rasterScale - after.rasterScale) < .001f &&
                LightingEvidence.HasComparableChange(before.lighting, after.lighting) &&
                VisualOutputScore.TryCompareFrames(before, after, out _);
        }

        private void DrawLightingGpuDelta(DevicePerformanceCapture.Report previous, DevicePerformanceCapture.Report current)
        {
            DrawObservation(previous.gpuSamples > 0 && current.gpuSamples > 0
                ? $"GPU p95 with lighting changes · {previous.gpuP95Ms:F2} → {current.gpuP95Ms:F2} ms " +
                    $"({current.gpuP95Ms - previous.gpuP95Ms:+0.00;-0.00;0.00} ms, whole frame)"
                : "GPU p95 with lighting changes · timing unavailable in one or both captures", false);
            DrawObservation("Whole-frame comparison is diagnostic. Frame pacing already contributes to Performance Fidelity.", false);
        }
    }
}
