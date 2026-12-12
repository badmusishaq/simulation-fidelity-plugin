#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public enum VisualMetric
    {
        DrawnTriangles, DrawnVertices, UniqueMeshAssets, UniqueMaterials, UniqueTextures,
        LargestTextureEdge, TexturePixels, ActiveLights, ViewWidth, ViewHeight
    }

    [Serializable]
    public sealed class VisualReferenceCheck
    {
        public VisualMetric metric;
        [Min(0)] public float referenceMinimum;
        [Min(0)] public float referenceMaximum;
        [Min(0.001f)] public float distanceToZero = 100;

        public float DistanceOutside(float value) =>
            Mathf.Max(0, referenceMinimum - value, value - referenceMaximum);
    }

    [Serializable]
    public sealed class VisualEvidence
    {
        public int triangles, vertices, meshes, materials, textures, largestEdge, lights, lodGroups, width, height;
        public long texturePixels;
        public string pipeline;
        public TextureSummary[] largestTextures;

        [Serializable]
        public sealed class TextureSummary
        {
            public string name, kind, format;
            public int width, height, mipLevels;
        }

        public float Value(VisualMetric metric) => metric switch
        {
            VisualMetric.DrawnTriangles => triangles,
            VisualMetric.DrawnVertices => vertices,
            VisualMetric.UniqueMeshAssets => meshes,
            VisualMetric.UniqueMaterials => materials,
            VisualMetric.UniqueTextures => textures,
            VisualMetric.LargestTextureEdge => largestEdge,
            VisualMetric.TexturePixels => texturePixels,
            VisualMetric.ActiveLights => lights,
            VisualMetric.ViewWidth => width,
            VisualMetric.ViewHeight => height,
            _ => throw new ArgumentOutOfRangeException(nameof(metric))
        };

        // Inventory diagnostic ranges, never visual-score weights or perceptual geometry verdicts.
        public VisualReferenceCheck[] CreateBaselineReferences(bool includeGeometry = true)
        {
            var metrics = includeGeometry
                ? new[] { VisualMetric.TexturePixels, VisualMetric.DrawnTriangles, VisualMetric.DrawnVertices }
                : new[] { VisualMetric.TexturePixels };
            return Array.ConvertAll(metrics, metric =>
            {
                float baseline = Value(metric);
                float tolerance = Mathf.Max(1, Mathf.Ceil(baseline * 0.05f));
                return new VisualReferenceCheck
                {
                    metric = metric,
                    referenceMinimum = Mathf.Max(0, baseline - tolerance),
                    referenceMaximum = baseline + tolerance,
                    distanceToZero = Mathf.Max(1, Mathf.Ceil(baseline * 0.25f))
                };
            });
        }

        public static VisualEvidence Collect()
        {
            var scene = SceneManager.GetActiveScene();
            var meshAssets = new HashSet<Mesh>();
            var materialAssets = new HashSet<Material>();
            var textureAssets = new HashSet<Texture>();
            var result = new VisualEvidence
            {
                triangles = UnityEditor.UnityStats.triangles,
                vertices = UnityEditor.UnityStats.vertices,
                width = Screen.width,
                height = Screen.height,
                pipeline = GraphicsSettings.currentRenderPipeline == null
                    ? "Built-in" : GraphicsSettings.currentRenderPipeline.GetType().Name
            };

            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>())
                    if (filter.sharedMesh != null) meshAssets.Add(filter.sharedMesh);
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.enabled) continue;
                    if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                        meshAssets.Add(skinned.sharedMesh);
                    if (renderer is SpriteRenderer sprite && sprite.sprite != null)
                        textureAssets.Add(sprite.sprite.texture);
                    foreach (var material in renderer.sharedMaterials)
                        if (material != null) materialAssets.Add(material);
                }
                foreach (var canvas in root.GetComponentsInChildren<CanvasRenderer>())
                    for (int i = 0; i < canvas.materialCount; i++)
                    {
                        var material = canvas.GetMaterial(i);
                        if (material != null) materialAssets.Add(material);
                    }
                foreach (var behaviour in root.GetComponentsInChildren<Behaviour>())
                {
                    if (!behaviour.isActiveAndEnabled) continue;
                    if (behaviour is Light) result.lights++;
                    if (behaviour.GetType().Namespace == "UnityEngine.UI" && behaviour.GetComponent<CanvasRenderer>() != null &&
                        behaviour.GetType().GetProperty("mainTexture")?.GetValue(behaviour) is Texture uiTexture)
                        textureAssets.Add(uiTexture);
                }
                foreach (var group in root.GetComponentsInChildren<LODGroup>())
                    if (group.enabled) result.lodGroups++;
                foreach (var terrain in root.GetComponentsInChildren<Terrain>())
                {
                    if (terrain.terrainData == null) continue;
                    foreach (var layer in terrain.terrainData.terrainLayers)
                    {
                        if (layer == null) continue;
                        textureAssets.Add(layer.diffuseTexture);
                        textureAssets.Add(layer.normalMapTexture);
                        textureAssets.Add(layer.maskMapTexture);
                    }
                }
            }
            foreach (var material in materialAssets)
                foreach (string property in material.GetTexturePropertyNames())
                    textureAssets.Add(material.GetTexture(property));
            foreach (var lightmap in LightmapSettings.lightmaps)
            {
                textureAssets.Add(lightmap.lightmapColor);
                textureAssets.Add(lightmap.lightmapDir);
                textureAssets.Add(lightmap.shadowMask);
            }
            textureAssets.RemoveWhere(texture => texture == null);

            result.meshes = meshAssets.Count;
            result.materials = materialAssets.Count;
            result.textures = textureAssets.Count;
            var ranked = new List<Texture>(textureAssets);
            ranked.Sort((a, b) => Pixels(b).CompareTo(Pixels(a)));
            foreach (var texture in ranked)
            {
                result.largestEdge = Math.Max(result.largestEdge, Math.Max(texture.width, texture.height));
                result.texturePixels += Pixels(texture);
            }
            result.largestTextures = ranked.GetRange(0, Math.Min(8, ranked.Count)).ConvertAll(texture => new TextureSummary
            {
                name = texture.name, kind = texture.dimension.ToString(), format = texture.graphicsFormat.ToString(),
                width = texture.width, height = texture.height, mipLevels = texture.mipmapCount
            }).ToArray();
            return result;
        }

        private static long Pixels(Texture texture) => (long)texture.width * texture.height;
    }
}
#endif
