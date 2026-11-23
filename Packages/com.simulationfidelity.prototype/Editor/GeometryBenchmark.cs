using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class GeometryBenchmarkSettings
    {
        [Tooltip("Minimum hardware or device the budget is intended for.")]
        public string targetDevice;
        [Tooltip("Source of this provisional budget, such as a hardware test or team specification.")]
        public string budgetSource;
        [Min(0), Tooltip("Provisional main-pass triangle budget. Zero leaves this check unscored.")]
        public int triangleBudget;
        [Min(0), Tooltip("Optional main-pass vertex budget. Zero leaves this check unscored.")]
        public int vertexBudget;
        [Min(1)] public int viewWidth = 1920;
        [Min(1)] public int viewHeight = 1080;
        [Tooltip("Optional world-space camera poses. Empty uses enabled scene cameras at their authored poses.")]
        public GeometryCheckpoint[] checkpoints = Array.Empty<GeometryCheckpoint>();
    }

    [Serializable]
    public sealed class GeometryCheckpoint
    {
        public string name;
        public Vector3 position;
        public Vector3 rotation;
        [Range(1, 179)] public float fieldOfView = 60;
        public bool orthographic;
        [Min(0.01f)] public float orthographicSize = 5;
        [Min(0.01f)] public float near = 0.3f;
        [Min(0.02f)] public float far = 1000;
        public LayerMask layers = -1;
    }

    [Serializable]
    internal sealed class GeometryBenchmark
    {
        [Serializable]
        internal sealed class Row
        {
            public string text;
            public string status;
        }

        [Serializable]
        internal sealed class Sample
        {
            public string name;
            public Vector3 position;
            public long triangles;
            public long vertices;
            public bool exceedsPeakBudget;
        }

        private sealed class Instance
        {
            internal Renderer renderer;
            internal Bounds bounds;
            internal int layer;
            internal long triangles;
            internal long vertices;
        }

        public List<Row> assets = new List<Row>();
        public List<Sample> samples = new List<Sample>();
        public List<Row> budgets = new List<Row>();
        public string context;
        public int instances, unsupportedRenderers;
        public int unsupportedTerrain;
        public int lodGroups;

        internal static GeometryBenchmark Run(ProjectFidelityProfile profile, BuildTarget target)
        {
            string path = AssetDatabase.GetAssetPath(profile.scene);
            Scene scene = SceneManager.GetSceneByPath(path);
            bool temporary = !scene.IsValid() || !scene.isLoaded;
            if (temporary)
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                return Scan(scene, profile.geometryBenchmark, profile.targetHz, target);
            }
            finally
            {
                if (temporary)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static GeometryBenchmark Scan(Scene scene, GeometryBenchmarkSettings settings, float targetHz, BuildTarget target)
        {
            var result = new GeometryBenchmark();
            var roots = scene.GetRootGameObjects();
            var meshCounts = new Dictionary<Mesh, (long triangles, long vertices)>();
            var spriteCounts = new Dictionary<Sprite, (long triangles, long vertices)>();
            var placed = new List<Instance>();
            var groups = new Dictionary<LODGroup, LOD[]>();
            var lodOwners = new Dictionary<Renderer, LODGroup>();
            foreach (var root in roots)
            {
                result.unsupportedTerrain += root.GetComponentsInChildren<Terrain>(true).Length;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh :
                        renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
                    (long triangles, long vertices) counts;
                    if (mesh != null)
                    {
                        if (!meshCounts.TryGetValue(mesh, out counts))
                        {
                            counts = Count(mesh);
                            meshCounts.Add(mesh, counts);
                        }
                    }
                    else if (renderer is SpriteRenderer sprite && sprite.sprite != null)
                    {
                        if (!spriteCounts.TryGetValue(sprite.sprite, out counts))
                        {
                            counts = (sprite.sprite.triangles.Length / 3, sprite.sprite.vertices.Length);
                            spriteCounts.Add(sprite.sprite, counts);
                        }
                    }
                    else
                    {
                        result.unsupportedRenderers++;
                        continue;
                    }

                    if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.forceRenderingOff ||
                        renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                        continue;
                    placed.Add(new Instance { renderer = renderer, bounds = renderer.bounds, layer = renderer.gameObject.layer,
                        triangles = counts.triangles, vertices = counts.vertices });
                }
                foreach (var group in root.GetComponentsInChildren<LODGroup>(true))
                {
                    LOD[] levels = group.GetLODs();
                    groups.Add(group, levels);
                    if (group.enabled && group.gameObject.activeInHierarchy)
                        foreach (var level in levels)
                            foreach (var renderer in level.renderers)
                                if (renderer != null && !lodOwners.ContainsKey(renderer))
                                    lodOwners.Add(renderer, group);
                }
            }

            result.instances = placed.Count;
            result.lodGroups = groups.Count;
            result.context = $"{scene.name} · intended target {target} · {targetHz:g} FPS · " +
                $"{settings.viewWidth} × {settings.viewHeight} · {QualitySettings.names[QualitySettings.GetQualityLevel()]} · " +
                $"{(GraphicsSettings.currentRenderPipeline == null ? "Built-in" : GraphicsSettings.currentRenderPipeline.name)} · " +
                $"LOD bias {QualitySettings.lodBias:g}";
            if (settings.triangleBudget > 0 || settings.vertexBudget > 0)
                result.context += $"\nProvisional budget · {settings.targetDevice} · {settings.budgetSource}".TrimEnd(' ', '·');
            foreach (var entry in meshCounts.OrderByDescending(entry => entry.Value.triangles).ThenBy(entry => entry.Key.name, StringComparer.Ordinal))
            {
                var (tris, verts) = entry.Value;
                double ratio = tris == 0 ? 0 : (double)verts / tris;
                result.assets.Add(new Row
                {
                    text = $"{entry.Key.name} · {tris:N0} tris · {verts:N0} verts" +
                        (tris > 0 ? $" · V/T {ratio:F2}" : " · V/T unavailable"),
                    status = tris > 0 ? AssetStatus(ratio, 1, 1.75) : "untested"
                });
            }
            foreach (var entry in spriteCounts.OrderBy(entry => entry.Key.name, StringComparer.Ordinal))
                result.assets.Add(new Row { text = $"{entry.Key.name} · sprite · {entry.Value.triangles:N0} tris · {entry.Value.vertices:N0} verts" });

            foreach (var instance in placed.Where(instance => !(instance.renderer is SpriteRenderer) &&
                instance.triangles > 2000 && !lodOwners.ContainsKey(instance.renderer)))
                result.assets.Add(new Row { text = $"{instance.renderer.name} · {instance.triangles:N0} tris · no active LOD group. " +
                    "Review whether distant views would benefit from a simpler mesh.", status = "warning" });

            foreach (var entry in groups)
            {
                LOD[] levels = entry.Value;
                long previous = 0;
                for (int i = 0; i < levels.Length; i++)
                {
                    long triangles = CountLod(levels[i], meshCounts);
                    if (i == 0 || previous == 0 || triangles == 0)
                    {
                        result.assets.Add(new Row { text = $"{entry.Key.name} · LOD {i} · {triangles:N0} mesh tris" });
                    }
                    else
                    {
                        double reduction = 1 - (double)triangles / previous;
                        result.assets.Add(new Row { text = $"{entry.Key.name} · LOD {i} · {triangles:N0} mesh tris · {reduction:P1} reduction",
                            status = reduction >= .50 ? "pass" : reduction >= .35 ? "warning" : "fail" });
                    }
                    previous = triangles;
                }
            }
            var lodMembers = new HashSet<Renderer>();
            var checkpoints = settings.checkpoints?.Length > 0 ? settings.checkpoints :
                roots.SelectMany(root => root.GetComponentsInChildren<Camera>()).Where(camera => camera.isActiveAndEnabled)
                    .Select(camera => new GeometryCheckpoint { name = camera.name, position = camera.transform.position,
                        rotation = camera.transform.eulerAngles, fieldOfView = camera.fieldOfView,
                        orthographic = camera.orthographic, orthographicSize = camera.orthographicSize,
                        near = camera.nearClipPlane, far = camera.farClipPlane, layers = camera.cullingMask }).ToArray();
            for (int i = 0; i < checkpoints.Length; i++)
            {
                var checkpoint = checkpoints[i];
                if (!IsValid(checkpoint))
                    throw new ArgumentException($"Geometry checkpoint {i + 1} has an invalid pose or lens.");

                lodMembers.Clear();
                foreach (var entry in groups)
                {
                    if (!entry.Key.enabled || !entry.Key.gameObject.activeInHierarchy)
                        continue;
                    int level = SelectLod(entry.Key, entry.Value, checkpoint);
                    if (level >= 0)
                        foreach (var renderer in entry.Value[level].renderers)
                            if (renderer != null && lodOwners.TryGetValue(renderer, out var owner) && owner == entry.Key)
                                lodMembers.Add(renderer);
                }

                var sample = SampleView(checkpoint, (float)settings.viewWidth / settings.viewHeight, placed, lodOwners, lodMembers, i);
                sample.exceedsPeakBudget = (settings.triangleBudget > 0 && sample.triangles > settings.triangleBudget * 1.25) ||
                    (settings.vertexBudget > 0 && sample.vertices > settings.vertexBudget * 1.25);
                result.samples.Add(sample);
            }
            if (result.samples.Count > 0)
            {
                AddBudgetRows(result.budgets, "Triangles", result.samples.Select(sample => sample.triangles), settings.triangleBudget);
                AddBudgetRows(result.budgets, "Vertices", result.samples.Select(sample => sample.vertices), settings.vertexBudget);
            }
            return result;
        }

        internal static (long triangles, long vertices) Count(Mesh mesh)
        {
            long triangles = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                var topology = mesh.GetTopology(i);
                if (topology == MeshTopology.Triangles)
                    triangles += mesh.GetIndexCount(i) / 3;
                if (topology == MeshTopology.Quads)
                    triangles += mesh.GetIndexCount(i) / 4 * 2L;
            }
            return (triangles, mesh.vertexCount);
        }

        private static long CountLod(LOD level, Dictionary<Mesh, (long triangles, long vertices)> counts)
        {
            long total = 0;
            foreach (var renderer in level.renderers.Distinct())
            {
                Mesh mesh = renderer == null ? null : renderer is SkinnedMeshRenderer skinned
                    ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh != null && counts.TryGetValue(mesh, out var count))
                    total += count.triangles;
            }
            return total;
        }

        private static int SelectLod(LODGroup group, LOD[] levels, GeometryCheckpoint camera)
        {
            Vector3 scale = group.transform.lossyScale;
            float size = group.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            float distance = Vector3.Distance(camera.position, group.transform.TransformPoint(group.localReferencePoint));
            float height = camera.orthographic ? 2 * camera.orthographicSize :
                2 * Mathf.Max(distance, .001f) * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f);
            float relativeHeight = size / height * QualitySettings.lodBias;
            for (int i = Mathf.Clamp(QualitySettings.maximumLODLevel, 0, levels.Length); i < levels.Length; i++)
                if (relativeHeight >= levels[i].screenRelativeTransitionHeight)
                    return i;
            return -1;
        }

        private static Sample SampleView(GeometryCheckpoint camera, float aspect, List<Instance> instances,
            Dictionary<Renderer, LODGroup> owners, HashSet<Renderer> selectedLods, int index)
        {
            var projection = camera.orthographic
                ? Matrix4x4.Ortho(-camera.orthographicSize * aspect, camera.orthographicSize * aspect,
                    -camera.orthographicSize, camera.orthographicSize, camera.near, camera.far)
                : Matrix4x4.Perspective(camera.fieldOfView, aspect, camera.near, camera.far);
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) *
                Matrix4x4.TRS(camera.position, Quaternion.Euler(camera.rotation), Vector3.one).inverse;
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(projection * view);
            var sample = new Sample { name = string.IsNullOrWhiteSpace(camera.name) ? $"Checkpoint {index + 1}" : camera.name,
                position = camera.position };
            foreach (var instance in instances)
            {
                if ((camera.layers.value & (1 << instance.layer)) == 0 || !GeometryUtility.TestPlanesAABB(planes, instance.bounds))
                    continue;
                if (owners.ContainsKey(instance.renderer) && !selectedLods.Contains(instance.renderer))
                    continue;
                sample.triangles += instance.triangles;
                sample.vertices += instance.vertices;
            }
            return sample;
        }

        private static bool IsValid(GeometryCheckpoint camera) => camera != null &&
            (camera.orthographic ? camera.orthographicSize > 0 : camera.fieldOfView > 0 && camera.fieldOfView < 180) &&
            camera.near > 0 && camera.far > camera.near && Finite(camera.far) &&
            Finite(camera.position.sqrMagnitude) && Finite(camera.rotation.sqrMagnitude) && Finite(camera.orthographicSize);

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void AddBudgetRows(List<Row> rows, string metric, IEnumerable<long> values, int budget)
        {
            long[] counts = values.OrderBy(value => value).ToArray();
            long p95 = counts[(int)Math.Ceiling(.95 * counts.Length) - 1];
            long peak = counts[counts.Length - 1];
            rows.Add(new Row { text = $"{metric} p95 · {p95:N0}" + (budget > 0 ? $" / {budget:N0} budget · pass ≤85%, fail >100%" : " · budget unset"),
                status = budget > 0 ? AssetStatus((double)p95 / budget, .85, 1) : "untested" });
            rows.Add(new Row { text = $"{metric} sampled peak · {peak:N0}" + (budget > 0 ? $" / {budget:N0} budget · pass ≤110%, fail >125%" : " · budget unset"),
                status = budget > 0 ? AssetStatus((double)peak / budget, 1.10, 1.25) : "untested" });
        }

        private static string AssetStatus(double value, double pass, double warn) =>
            value <= pass ? "pass" : value <= warn ? "warning" : "fail";
    }
}
