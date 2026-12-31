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
    public enum GeometryPlatform { ActiveBuildTarget, Desktop, Android, iOS, Web, Console, StandaloneXR, Custom }

    [Serializable]
    public sealed class GeometryBenchmarkSettings
    {
        public string targetDevice;
        public GeometryPlatform platform;
        [Min(0), Tooltip("Provisional main-pass triangle budget. Zero leaves this check unscored.")]
        public int triangleBudget;
        [Min(0), Tooltip("Optional main-pass vertex budget. Zero leaves this check unscored.")]
        public int vertexBudget;
        [Min(1), Tooltip("Provisional multiplier from main-pass budgets to Unity's measured frame-counter budgets.")]
        public float frameCounterBudgetMultiplier = 2;
        [Min(1)] public int viewWidth = 1920;
        [Min(1)] public int viewHeight = 1080;
        [Tooltip("Optional world-space camera poses. Empty uses enabled scene cameras at their authored poses.")]
        public GeometryCheckpoint[] checkpoints = Array.Empty<GeometryCheckpoint>();

        internal GeometryBudget Resolve(BuildTarget target, float fps)
        {
            var selected = platform;
            if (selected == GeometryPlatform.ActiveBuildTarget)
                selected = target == BuildTarget.Android ? GeometryPlatform.Android :
                    target == BuildTarget.iOS ? GeometryPlatform.iOS : target == BuildTarget.WebGL ? GeometryPlatform.Web :
                    target.ToString().StartsWith("Standalone", StringComparison.Ordinal) ? GeometryPlatform.Desktop :
                    IsConsoleTarget(target.ToString()) ? GeometryPlatform.Console : GeometryPlatform.Custom;
            if (selected == GeometryPlatform.Custom)
                return new GeometryBudget(triangleBudget, vertexBudget, $"Custom · {targetDevice}".TrimEnd(' ', '·'));

            bool desktop = selected == GeometryPlatform.Desktop || selected == GeometryPlatform.Console;
            int low = fps == 30 ? (desktop ? 3000000 : 300000) : (desktop ? 1500000 : 150000);
            int high = fps == 30 ? (desktop ? 6000000 : 600000) : (desktop ? 4000000 : 350000);
            if (fps != 30 && fps != 60)
            {
                low = Mathf.RoundToInt(low * 60 / fps);
                high = Mathf.RoundToInt(high * 60 / fps);
            }
            int triangles = low + (high - low) / 2;
            bool proxy = selected == GeometryPlatform.Web || selected == GeometryPlatform.StandaloneXR;
            string origin = proxy ? "Mobile proxy" : desktop ? "PDF PC/console tier" : "PDF mid-range mobile tier";
            return new GeometryBudget(triangles, Mathf.RoundToInt(triangles * 1.15f),
                $"{selected} · Provisional · {origin} · {low:N0}–{high:N0} tris" +
                (fps == 30 || fps == 60 ? "" : " · scaled from 60 FPS") + " · vertex budget uses 1.15 verts/tri");
        }

        internal (long triangles, long vertices) ResolveFrameCounterBudgets(BuildTarget target, float fps)
        {
            var mainPass = Resolve(target, fps);
            double multiplier = float.IsNaN(frameCounterBudgetMultiplier) || float.IsInfinity(frameCounterBudgetMultiplier)
                ? 2 : Math.Max(1, frameCounterBudgetMultiplier);
            return ((long)Math.Min(long.MaxValue / 2, Math.Round(mainPass.triangles * multiplier)),
                (long)Math.Min(long.MaxValue / 2, Math.Round(mainPass.vertices * multiplier)));
        }

        private static bool IsConsoleTarget(string target) =>
            target == "PS4" || target == "PS5" || target == "XboxOne" || target == "Switch" ||
            target.StartsWith("GameCore", StringComparison.Ordinal);
    }

    internal readonly struct GeometryBudget
    {
        internal readonly int triangles, vertices;
        internal readonly string description;
        internal GeometryBudget(int triangles, int vertices, string description)
        {
            this.triangles = triangles;
            this.vertices = vertices;
            this.description = description;
        }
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
            public float score;
            public int weight;
            public bool meshRatio;
            public bool ratioMeasured;
            public double ratio;
            public SceneLink[] links;
        }

        [Serializable]
        internal sealed class Sample
        {
            public string name;
            public Vector3 position;
            public long triangles;
            public long vertices;
            public bool exceedsPeakBudget;
            public bool exceedsBudget;
            public Contribution[] contributors;
        }

        internal const int ContributorLimit = 10;

        [Serializable]
        internal sealed class Contribution
        {
            public SceneLink link;
            public long triangles, vertices;
        }

        [Serializable]
        internal sealed class SceneLink
        {
            public string id, path;
        }

        private static SceneLink Link(GameObject obj)
        {
            var names = new Stack<string>();
            for (var node = obj.transform; node != null; node = node.parent)
                names.Push(node.name);
            return new SceneLink { id = GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString(), path = string.Join("/", names) };
        }

        private sealed class Instance
        {
            internal Renderer renderer;
            internal SceneLink link;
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
            var meshLinks = new Dictionary<Mesh, List<SceneLink>>();
            var spriteLinks = new Dictionary<Sprite, List<SceneLink>>();
            var groups = new Dictionary<LODGroup, LOD[]>();
            var lodOwners = new Dictionary<Renderer, LODGroup>();
            foreach (var root in roots)
            {
                result.unsupportedTerrain += root.GetComponentsInChildren<Terrain>(true).Length;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh :
                        renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;
                    (long triangles, long vertices) counts;
                    if (mesh != null)
                    {
                        if (!meshCounts.TryGetValue(mesh, out counts))
                        {
                            counts = Count(mesh);
                            meshCounts.Add(mesh, counts);
                            meshLinks.Add(mesh, new List<SceneLink>());
                        }
                    }
                    else if (renderer is SpriteRenderer sprite && sprite.sprite != null)
                    {
                        if (!spriteCounts.TryGetValue(sprite.sprite, out counts))
                        {
                            counts = (sprite.sprite.triangles.Length / 3, sprite.sprite.vertices.Length);
                            spriteCounts.Add(sprite.sprite, counts);
                            spriteLinks.Add(sprite.sprite, new List<SceneLink>());
                        }
                    }
                    else
                    {
                        result.unsupportedRenderers++;
                        continue;
                    }

                    var links = mesh != null ? meshLinks[mesh] : spriteLinks[((SpriteRenderer)renderer).sprite];
                    var link = Link(renderer.gameObject);
                    links.Add(link);
                    if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.forceRenderingOff ||
                        renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                        continue;
                    placed.Add(new Instance { renderer = renderer, link = link, bounds = renderer.bounds, layer = renderer.gameObject.layer,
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
            string selectedTarget = settings.platform == GeometryPlatform.ActiveBuildTarget ? target.ToString() : settings.platform.ToString();
            result.context = $"{scene.name} · intended target {selectedTarget} · {targetHz:g} FPS · " +
                $"{settings.viewWidth} × {settings.viewHeight} · Editor quality {QualitySettings.names[QualitySettings.GetQualityLevel()]} · " +
                $"{(GraphicsSettings.currentRenderPipeline == null ? "Built-in" : GraphicsSettings.currentRenderPipeline.name)} · " +
                $"LOD bias {QualitySettings.lodBias:g}";
            var budget = settings.Resolve(target, targetHz);
            result.context += "\n" + budget.description;
            foreach (var entry in meshCounts.OrderByDescending(entry => entry.Value.triangles).ThenBy(entry => entry.Key.name, StringComparer.Ordinal))
            {
                var (tris, verts) = entry.Value;
                double ratio = tris == 0 ? 0 : (double)verts / tris;
                result.assets.Add(new Row
                {
                    text = $"{entry.Key.name} · {tris:N0} tris · {verts:N0} verts" +
                        (tris > 0 ? $" · V/T {ratio:F2}" : " · V/T unavailable"),
                    status = tris > 0 ? AssetStatus(ratio, 1, 1.75) : "untested",
                    meshRatio = true, ratioMeasured = tris > 0, ratio = ratio, links = meshLinks[entry.Key].ToArray()
                });
            }
            foreach (var entry in spriteCounts.OrderBy(entry => entry.Key.name, StringComparer.Ordinal))
                result.assets.Add(new Row { text = $"{entry.Key.name} · sprite · {entry.Value.triangles:N0} tris · {entry.Value.vertices:N0} verts", links = spriteLinks[entry.Key].ToArray() });

            foreach (var instance in placed.Where(instance => !(instance.renderer is SpriteRenderer) &&
                instance.triangles > 2000 && !lodOwners.ContainsKey(instance.renderer)))
                result.assets.Add(new Row { text = $"{instance.renderer.name} · {instance.triangles:N0} tris · no active LOD group. " +
                    "Review whether distant views would benefit from a simpler mesh.", status = "warning", links = new[] { Link(instance.renderer.gameObject) } });

            foreach (var entry in groups)
            {
                LOD[] levels = entry.Value;
                var links = new[] { Link(entry.Key.gameObject) };
                long previous = 0;
                for (int i = 0; i < levels.Length; i++)
                {
                    long triangles = CountLod(levels[i], meshCounts);
                    if (i == 0 || previous == 0 || triangles == 0)
                    {
                        result.assets.Add(new Row { text = $"{entry.Key.name} · LOD {i} · {triangles:N0} mesh tris", links = links });
                    }
                    else
                    {
                        double reduction = 1 - (double)triangles / previous;
                        result.assets.Add(new Row { text = $"{entry.Key.name} · LOD {i} · {triangles:N0} mesh tris · {reduction:P1} reduction",
                            status = reduction >= .50 ? "pass" : reduction >= .35 ? "warning" : "fail", links = links });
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
            var included = new List<Instance>();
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

                included.Clear();
                var sample = SampleView(checkpoint, (float)settings.viewWidth / settings.viewHeight, placed, lodOwners, lodMembers, included, i);
                sample.exceedsBudget = (budget.triangles > 0 && sample.triangles > budget.triangles) ||
                    (budget.vertices > 0 && sample.vertices > budget.vertices);
                if (sample.exceedsBudget)
                {
                    var objects = included.GroupBy(instance => instance.renderer.gameObject)
                        .Select(group => new Contribution
                        {
                            link = group.First().link,
                            triangles = group.Sum(instance => instance.triangles),
                            vertices = group.Sum(instance => instance.vertices)
                        }).ToArray();
                    sample.contributors = objects.OrderByDescending(item => item.triangles).Take(ContributorLimit)
                        .Union(objects.OrderByDescending(item => item.vertices).Take(ContributorLimit)).ToArray();
                }
                sample.exceedsPeakBudget = (budget.triangles > 0 && sample.triangles > budget.triangles * 1.25) ||
                    (budget.vertices > 0 && sample.vertices > budget.vertices * 1.25);
                result.samples.Add(sample);
            }
            if (result.samples.Count > 0)
            {
                AddBudgetRows(result.budgets, "Triangles", result.samples.Select(sample => sample.triangles), budget.triangles, 40, 20);
                AddBudgetRows(result.budgets, "Vertices", result.samples.Select(sample => sample.vertices), budget.vertices, 25, 15);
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
                    ? skinned.sharedMesh : renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;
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
            Dictionary<Renderer, LODGroup> owners, HashSet<Renderer> selectedLods, List<Instance> included, int index)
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
                included.Add(instance);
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

        internal ScoredCheck Score()
        {
            var check = new ScoredCheck("Estimated main-pass geometry fits the selected target budget.");
            var scored = budgets.Where(row => row.weight > 0).ToArray();
            if (scored.Length == 0)
            {
                check.observed = "Geometry needs a camera sample and a configured budget.";
                return check;
            }
            int totalWeight = scored.Sum(row => row.weight);
            check.Record(scored.All(row => row.status != "fail"), scored.Sum(row => row.score * row.weight) / totalWeight, context);
            check.observations = scored.Select(row => new ReportObservation(
                $"{row.text} · {row.status} · {row.score * 100:F1}/100 · {100f * row.weight / totalWeight:g3}% of geometry",
                row.status)).ToArray();
            return check;
        }

        private static void AddBudgetRows(List<Row> rows, string metric, IEnumerable<long> values, int budget,
            int percentileWeight, int peakWeight)
        {
            long[] counts = values.OrderBy(value => value).ToArray();
            long p95 = counts[(int)Math.Ceiling(.95 * counts.Length) - 1];
            long peak = counts[counts.Length - 1];
            rows.Add(BudgetRow($"{metric} p95", p95, budget, .85, 1, percentileWeight));
            rows.Add(BudgetRow($"{metric} sampled peak", peak, budget, 1.10, 1.25, peakWeight));
        }

        private static Row BudgetRow(string label, long count, int budget, double pass, double fail, int weight)
        {
            if (budget == 0)
                return new Row { text = $"{label} · {count:N0} · budget unset", status = "untested" };
            double ratio = (double)count / budget;
            return new Row
            {
                text = $"{label} · {count:N0} / {budget:N0} budget · pass ≤{pass:P0}, fail >{fail:P0}",
                status = AssetStatus(ratio, pass, fail),
                score = Mathf.Clamp01((float)(1 - (ratio - pass) / (2 * fail - pass))),
                weight = weight
            };
        }

        private static string AssetStatus(double value, double pass, double warn) =>
            value <= pass ? "pass" : value <= warn ? "warning" : "fail";
    }
}
