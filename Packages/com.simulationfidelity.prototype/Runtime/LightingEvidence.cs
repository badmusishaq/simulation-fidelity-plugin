using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class LightingEvidence
    {
        public string scenePath;
        public int realtime, mixed, baked, unknown, inactive, shadowCasters, completedBakes;
        public int loadedLightmaps, loadedLightProbes, probeGroups, probePositions, probeEnabledRenderers;
        public int bakedReflections, customReflections, realtimeReflections, inactiveReflections;
        public int everyFrameReflections, disabledOrUnassignedReflections;
        public long loadedLightmapBytes;
        public LightEntry[] lights;

        [Serializable]
        public sealed class LightEntry
        {
            public string path, type, mode, shadows;
            public bool active, bakedOutput;
            public float intensity, range;
            public Color color;
        }

        public static LightingEvidence Collect(Scene scene, bool includeLoadedLighting = true)
        {
            var evidence = new LightingEvidence { scenePath = scene.path };
            var lights = new List<LightEntry>();
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var light in root.GetComponentsInChildren<Light>(true))
                {
                    var output = light.bakingOutput;
                    var mode = output.isBaked ? output.lightmapBakeType : (LightmapBakeType)0;
#if UNITY_EDITOR
                    if (!Application.isPlaying)
                        mode = light.lightmapBakeType;
#endif
                    bool active = light.isActiveAndEnabled;
                    if (!active) evidence.inactive++;
                    else if (mode == LightmapBakeType.Baked) evidence.baked++;
                    else if (mode == LightmapBakeType.Mixed) evidence.mixed++;
                    else if (mode == LightmapBakeType.Realtime) evidence.realtime++;
                    else evidence.unknown++;
                    if (active && (mode == LightmapBakeType.Realtime || mode == LightmapBakeType.Mixed) && light.shadows != LightShadows.None)
                        evidence.shadowCasters++;
                    if (output.isBaked) evidence.completedBakes++;
                    lights.Add(new LightEntry
                    {
                        path = PathOf(light.transform), type = light.type.ToString(), mode = mode == 0 ? "Unverified" : mode.ToString(),
                        shadows = light.shadows.ToString(), active = active, bakedOutput = output.isBaked,
                        intensity = light.intensity, range = light.range, color = light.color
                    });
                }
                foreach (var group in root.GetComponentsInChildren<LightProbeGroup>(true))
                {
                    evidence.probeGroups++;
                    evidence.probePositions += group.probePositions?.Length ?? 0;
                }
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                    if (renderer.enabled && renderer.lightProbeUsage != LightProbeUsage.Off)
                        evidence.probeEnabledRenderers++;
                foreach (var probe in root.GetComponentsInChildren<ReflectionProbe>(true))
                {
                    if (!probe.isActiveAndEnabled) evidence.inactiveReflections++;
                    else if (probe.mode == ReflectionProbeMode.Realtime)
                    {
                        evidence.realtimeReflections++;
                        if (probe.refreshMode == ReflectionProbeRefreshMode.EveryFrame)
                            evidence.everyFrameReflections++;
                    }
                    else if (probe.mode == ReflectionProbeMode.Baked) evidence.bakedReflections++;
                    else evidence.customReflections++;

                    if (probe.isActiveAndEnabled && probe.mode != ReflectionProbeMode.Realtime && probe.texture == null)
                        evidence.disabledOrUnassignedReflections++;
                }
            }
            if (includeLoadedLighting)
            {
                var maps = LightmapSettings.lightmaps ?? Array.Empty<LightmapData>();
                evidence.loadedLightmaps = maps.Count(map => map?.lightmapColor != null);
                evidence.loadedLightProbes = LightmapSettings.lightProbes?.count ?? 0;
                var textures = new HashSet<Texture>();
                foreach (var map in maps)
                {
                    if (map == null) continue;
                    textures.Add(map.lightmapColor);
                    textures.Add(map.lightmapDir);
                    textures.Add(map.shadowMask);
                }
                evidence.loadedLightmapBytes = textures.Where(texture => texture != null)
                    .Sum(texture => Profiler.GetRuntimeMemorySizeLong(texture));
            }
            evidence.lights = lights.OrderBy(light => light.path, StringComparer.Ordinal).ToArray();
            return evidence;
        }

        public static bool HasComparableChange(LightingEvidence previous, LightingEvidence current) =>
            previous?.lights != null && current?.lights != null &&
            (!previous.lights.Select(LightSignature).SequenceEqual(current.lights.Select(LightSignature)) ||
                previous.loadedLightmaps != current.loadedLightmaps ||
                previous.loadedLightProbes != current.loadedLightProbes ||
                previous.probePositions != current.probePositions ||
                previous.bakedReflections != current.bakedReflections ||
                previous.realtimeReflections != current.realtimeReflections ||
                previous.customReflections != current.customReflections ||
                previous.everyFrameReflections != current.everyFrameReflections);

        private static (string, string, string, string, bool, bool, float, float, Color) LightSignature(LightEntry light) =>
            (light.path, light.type, light.mode, light.shadows, light.active, light.bakedOutput, light.intensity, light.range, light.color);
        private static string PathOf(Transform transform)
        {
            var path = new Stack<string>();
            for (var item = transform; item != null; item = item.parent)
                path.Push(item.name);
            return string.Join("/", path);
        }
    }
}
