using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class VisualOutputCapture
    {
        public const int ExpectedFrames = 3;
        public int frames, width, height, mipLimit, graphicCount, graphicsVisible, nearUniformFrames, errorColorFrames;
        public float rasterScale;
        public string pipeline, quality, captureStage, capturedUtc, scenePath;
        public string thumbnailRgb;
        public bool singleCamera, orthographic;
        public Vector3 cameraPosition;
        public Quaternion cameraRotation;
        public float cameraProjectionSize;
        public Rect safeArea;
        public string[] graphicsMissing;
        public TextureInput[] textureInputs;
        public bool textureInventoryIncomplete;
        public LightingEvidence lighting;
        public GraphicSample[] graphicSamples;

        public static IEnumerator WaitForStartupPresentation(Scene scene, float timeoutSeconds, Action<bool> completed)
        {
            // Let play-on-awake directors start and apply their initial bindings.
            yield return null;
            if (SceneManager.GetActiveScene() != scene)
            {
                completed(false);
                yield break;
            }
            var directors = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<PlayableDirector>())
                .Where(director => director.isActiveAndEnabled && director.playOnAwake &&
                    director.extrapolationMode != DirectorWrapMode.Loop && director.duration > 0 &&
                    !double.IsInfinity(director.duration)).ToArray();
            double deadline = Time.realtimeSinceStartupAsDouble + Mathf.Clamp(timeoutSeconds, 1, 120);
            while (SceneManager.GetActiveScene() == scene)
            {
                if (!directors.Any(director => director != null && director.isActiveAndEnabled &&
                    director.state == PlayState.Playing && director.time < director.duration))
                {
                    completed(true);
                    yield break;
                }
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                    break;
                yield return null;
            }
            completed(false);
        }

        [Serializable]
        public sealed class GraphicSample
        {
            public string path;
            public float viewportCoverage;
        }

        [Serializable]
        public sealed class TextureInput
        {
            public string key;
            public int width, height;
        }

        public static IEnumerator Measure(Scene scene, string[] graphics, string stage, Action<VisualOutputCapture> completed,
            float delaySeconds = 0, float uiTimeoutSeconds = 0)
        {
            if (delaySeconds > 0)
                yield return new WaitForSecondsRealtime(Mathf.Min(delaySeconds, 120));
            graphics = (graphics ?? Array.Empty<string>()).Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.Ordinal).ToArray();
            if (uiTimeoutSeconds > 0 && graphics.Length > 0)
            {
                double start = Time.realtimeSinceStartupAsDouble;
                double deadline = start + Mathf.Min(uiTimeoutSeconds, 120);
                double visibleSince = double.NaN;
                bool ready = false;
                while (SceneManager.GetActiveScene() == scene)
                {
                    yield return new WaitForEndOfFrame();
                    if (SceneManager.GetActiveScene() != scene)
                        break;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (graphics.All(path => GetGraphicCoverage(scene, path) > 0))
                    {
                        if (double.IsNaN(visibleSince)) visibleSince = now;
                        if (now - visibleSince >= .2)
                        {
                            ready = true;
                            break;
                        }
                    }
                    else
                        visibleSince = double.NaN;
                    if (now >= deadline)
                        break;
                }
                stage += ready ? $" · required UI ready after {Time.realtimeSinceStartupAsDouble - start:F1}s"
                    : " · UI readiness window expired; scoring the captured state";
            }
            if (delaySeconds > 0)
                stage += $" · {Mathf.Min(delaySeconds, 120):F1}s configured delay";
            var sample = new VisualOutputCapture
            {
                captureStage = stage, scenePath = scene.path, rasterScale = float.PositiveInfinity,
                capturedUtc = DateTime.UtcNow.ToString("O")
            };
            var missing = new HashSet<string>();
            var coverage = new Dictionary<string, float>(StringComparer.Ordinal);
            int rasterSamples = 0;
            sample.graphicCount = graphics.Length;
            for (int index = 0; index < ExpectedFrames; index++)
            {
                var expectedPipeline = GraphicsSettings.currentRenderPipeline;
                var hdrpCamera = IsHdrp(expectedPipeline) ? FindFullscreenGameCamera() : null;
                Vector2Int hdrpSize = default;
                int hdrpFrame = -1;
                void ObserveHdrpCamera(ScriptableRenderContext context, Camera camera)
                {
                    if (camera != hdrpCamera || camera.stereoEnabled ||
                        GraphicsSettings.currentRenderPipeline != expectedPipeline)
                        return;
                    hdrpSize = ReadHdrpRenderSize(expectedPipeline, camera);
                    hdrpFrame = Time.frameCount;
                }
                if (hdrpCamera != null)
                    RenderPipelineManager.endCameraRendering += ObserveHdrpCamera;
                try { yield return new WaitForEndOfFrame(); }
                finally
                {
                    if (!ReferenceEquals(hdrpCamera, null))
                        RenderPipelineManager.endCameraRendering -= ObserveHdrpCamera;
                }
                if (SceneManager.GetActiveScene() != scene)
                    break;
                Texture2D frame = null;
                try
                {
                    frame = ScreenCapture.CaptureScreenshotAsTexture();
                    if (frame == null || frame.width <= 0 || frame.height <= 0)
                        continue;
                    Color32[] pixels = frame.GetPixels32();
                    Analyze(pixels, sample);
                    if (sample.thumbnailRgb == null)
                    {
                        sample.thumbnailRgb = MakeThumbnail(pixels, frame.width, frame.height);
                        RecordCamera(sample);
                    }

                    sample.width = frame.width;
                    sample.height = frame.height;
                    sample.safeArea = Screen.safeArea;
                    sample.mipLimit = Mathf.Max(sample.mipLimit, QualitySettings.globalTextureMipmapLimit);
                    var asset = GraphicsSettings.currentRenderPipeline;
                    sample.pipeline = asset == null ? "Built-in" : asset.GetType().Name;
                    sample.quality = QualitySettings.names[QualitySettings.GetQualityLevel()];
                    float scale = float.NaN;
                    if (!IsHdrp(asset))
                        scale = ResolveRasterScale(asset);
                    else if (asset == expectedPipeline && hdrpFrame == Time.frameCount &&
                        hdrpCamera != null && hdrpCamera == FindFullscreenGameCamera())
                        scale = RasterScaleFromDimensions(hdrpSize, frame.width, frame.height);
                    if (scale > 0 && !float.IsInfinity(scale))
                    {
                        rasterSamples++;
                        sample.rasterScale = Mathf.Min(sample.rasterScale, scale);
                    }
                    foreach (string path in graphics)
                    {
                        coverage.TryGetValue(path, out float best);
                        coverage[path] = Mathf.Max(best, GetGraphicCoverage(scene, path));
                    }
                    sample.frames++;
                }
                catch (Exception error)
                {
                    Debug.LogWarning("XFAM rendered frame capture failed: " + error.Message);
                }
                finally
                {
                    if (frame != null) UnityEngine.Object.Destroy(frame);
                }
                if (index + 1 < ExpectedFrames)
                    yield return new WaitForSecondsRealtime(.15f);
            }
            if (rasterSamples != ExpectedFrames)
                sample.rasterScale = 0;
            if (sample.frames > 0 && SceneManager.GetActiveScene() == scene)
            {
                try { sample.textureInputs = CollectTextureInputs(scene, out sample.textureInventoryIncomplete); }
                catch (Exception error) { sample.textureInventoryIncomplete = true; Debug.LogWarning("XFAM texture inventory unavailable: " + error.Message); }
                try { sample.lighting = LightingEvidence.Collect(scene); }
                catch (Exception error) { Debug.LogWarning("XFAM lighting inventory unavailable: " + error.Message); }
            }
            foreach (string path in graphics)
                if (!coverage.TryGetValue(path, out float visible) || visible <= 0)
                    missing.Add(path);
            sample.graphicsVisible = graphics.Length - missing.Count;
            sample.graphicsMissing = new List<string>(missing).ToArray();
            sample.graphicSamples = graphics.Select(path => new GraphicSample
                { path = path, viewportCoverage = coverage.TryGetValue(path, out float visible) ? visible : 0 }).ToArray();
            completed(sample);
        }

        public const int ThumbnailEdge = 96;

        private static void RecordCamera(VisualOutputCapture output)
        {
            var camera = FindFullscreenGameCamera();
            if (camera == null)
                return;
            output.singleCamera = true;
            output.cameraPosition = camera.transform.position;
            output.cameraRotation = camera.transform.rotation;
            output.orthographic = camera.orthographic;
            output.cameraProjectionSize = camera.orthographic ? camera.orthographicSize : camera.fieldOfView;
        }

        private static Camera FindFullscreenGameCamera()
        {
            var cameras = Camera.allCameras.Where(camera => camera.cameraType == CameraType.Game &&
                camera.targetTexture == null && camera.targetDisplay == 0).ToArray();
            if (cameras.Length != 1)
                return null;
            Camera camera = cameras[0];
            Rect rect = camera.rect;
            return rect.x == 0 && rect.y == 0 && rect.width == 1 && rect.height == 1 ? camera : null;
        }

        private static string MakeThumbnail(Color32[] pixels, int width, int height)
        {
            var image = new byte[ThumbnailEdge * ThumbnailEdge * 3];
            int index = 0;
            for (int y = 0; y < ThumbnailEdge; y++)
                for (int x = 0; x < ThumbnailEdge; x++)
                {
                    var pixel = pixels[(int)((long)y * height / ThumbnailEdge) * width +
                        (int)((long)x * width / ThumbnailEdge)];
                    image[index++] = pixel.r;
                    image[index++] = pixel.g;
                    image[index++] = pixel.b;
                }
            return Convert.ToBase64String(image);
        }

        private static TextureInput[] CollectTextureInputs(Scene scene, out bool incomplete)
        {
            const int limit = 256;
            var materials = new HashSet<Material>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                    if (renderer.enabled && renderer.isVisible)
                        foreach (var material in renderer.sharedMaterials)
                            if (material != null && material.shader != null)
                                materials.Add(material);

            var inputs = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            foreach (var root in scene.GetRootGameObjects())
                foreach (var sprite in root.GetComponentsInChildren<SpriteRenderer>())
                    if (sprite.enabled && sprite.isVisible && sprite.sprite?.texture != null)
                    {
                        var names = new Stack<string>();
                        for (var item = sprite.transform; item != null; item = item.parent) names.Push(item.name);
                        inputs["Sprite/" + string.Join("/", names) + "/" + sprite.sprite.texture.name] = sprite.sprite.texture;
                    }
            foreach (var material in materials)
                foreach (string property in material.GetTexturePropertyNames())
                    if (material.GetTexture(property) is Texture2D texture)
                    {
                        string key = $"{material.shader.name}/{property}/{texture.name}";
                        if (inputs.TryGetValue(key, out var existing) && existing != texture)
                            inputs[key] = null; // Ambiguous runtime names cannot establish identity across builds.
                        else
                            inputs[key] = texture;
                    }
            incomplete = inputs.Any(pair => pair.Value == null) || inputs.Count > limit;
            return inputs.Where(pair => pair.Value != null)
                .OrderByDescending(pair => (long)pair.Value.width * pair.Value.height)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal).Take(limit)
                .Select(pair => new TextureInput { key = pair.Key, width = pair.Value.width, height = pair.Value.height })
                .ToArray();
        }

        private static void Analyze(Color32[] pixels, VisualOutputCapture sample)
        {
            int nearFirst = 0, errorColor = 0, count = 0;
            if (pixels.Length == 0)
                return;
            int step = Mathf.Max(1, pixels.Length / 12000);
            Color32 first = pixels[0];
            for (int index = 0; index < pixels.Length; index += step)
            {
                Color32 pixel = pixels[index];
                if (Math.Abs(pixel.r - first.r) <= 3 && Math.Abs(pixel.g - first.g) <= 3 && Math.Abs(pixel.b - first.b) <= 3)
                    nearFirst++;
                if (pixel.r >= 248 && pixel.g <= 7 && pixel.b >= 248)
                    errorColor++;
                count++;
            }
            if (nearFirst >= .995 * count) sample.nearUniformFrames++;
            if (errorColor >= .01 * count) sample.errorColorFrames++;
        }

        private static bool IsHdrp(RenderPipelineAsset pipeline) =>
            pipeline != null && pipeline.GetType().FullName == "UnityEngine.Rendering.HighDefinition.HDRenderPipelineAsset";

        private static Vector2Int ReadHdrpRenderSize(RenderPipelineAsset pipeline, Camera camera)
        {
            // Read the camera HDRP just rendered. Its dimensions already include dynamic resolution.
            try
            {
                var type = pipeline.GetType().Assembly.GetType("UnityEngine.Rendering.HighDefinition.HDCamera");
                var getCamera = type?.GetMethod("GetOrCreate", new[] { typeof(Camera), typeof(int) });
                var hdCamera = getCamera?.Invoke(null, new object[] { camera, 0 });
                if (hdCamera != null && type.GetProperty("actualWidth")?.GetValue(hdCamera) is int width &&
                    type.GetProperty("actualHeight")?.GetValue(hdCamera) is int height)
                    return new Vector2Int(width, height);
            }
            catch (Exception error) when (error is TargetInvocationException || error is MemberAccessException)
            {
                Debug.LogWarning("XFAM could not read the HDRP camera render dimensions: " + error.Message);
            }
            return default;
        }

        internal static float RasterScaleFromDimensions(Vector2Int size, int outputWidth, int outputHeight) =>
            size.x > 0 && size.y > 0 && outputWidth > 0 && outputHeight > 0
                ? Mathf.Min((float)size.x / outputWidth, (float)size.y / outputHeight) : float.NaN;

        private static float ResolveRasterScale(RenderPipelineAsset pipeline)
        {
            float scale = 1;
            if (pipeline != null)
            {
                // SRPs own internal resolution. Until a pipeline exposes it, leave this observation unverified.
                if (pipeline.GetType().GetProperty("renderScale", BindingFlags.Instance | BindingFlags.Public)
                        ?.GetValue(pipeline) is not float configured || configured <= 0)
                    return float.NaN;
                scale = configured;
            }
            return scale * Mathf.Min(ScalableBufferManager.widthScaleFactor, ScalableBufferManager.heightScaleFactor);
        }

        public static GameObject FindUnique(Scene scene, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            string[] parts = path.Split('/');
            GameObject item = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != parts[0]) continue;
                if (item != null) return null;
                item = root;
            }
            for (int i = 1; i < parts.Length && item != null; i++)
            {
                GameObject child = null;
                foreach (Transform transform in item.transform)
                {
                    if (transform.name != parts[i]) continue;
                    if (child != null) return null;
                    child = transform.gameObject;
                }
                item = child;
            }
            return item;
        }

        private static float GetGraphicCoverage(Scene scene, string path)
        {
            var item = FindUnique(scene, path);
            if (item == null || !item.activeInHierarchy || item.transform is not RectTransform rect ||
                !item.TryGetComponent<CanvasRenderer>(out var renderer))
                return 0;
            var canvas = item.GetComponentInParent<Canvas>();
            if (canvas == null || !canvas.isActiveAndEnabled || renderer.cull ||
                renderer.GetInheritedAlpha() * renderer.GetAlpha() <= 0)
                return 0;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? Camera.main;
            if (canvas.renderMode != RenderMode.ScreenSpaceOverlay && camera == null)
                return 0;
            if (camera != null && camera.WorldToScreenPoint(rect.position).z <= 0)
                return 0;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var bounds = new Bounds(RectTransformUtility.WorldToScreenPoint(camera, corners[0]), Vector3.zero);
            for (int i = 1; i < corners.Length; i++)
                bounds.Encapsulate(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
            if (bounds.size.x <= 0 || bounds.size.y <= 0)
                return 0;
            float width = Mathf.Max(0, Mathf.Min(bounds.max.x, Screen.width) - Mathf.Max(bounds.min.x, 0));
            float height = Mathf.Max(0, Mathf.Min(bounds.max.y, Screen.height) - Mathf.Max(bounds.min.y, 0));
            return Mathf.Clamp01(width / bounds.size.x * (height / bounds.size.y));
        }
    }
}
