#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimulationFidelity
{
    public static class VisualOutputScore
    {
        public static ScoredCheck Evaluate(VisualOutputCapture reference, VisualOutputCapture actual,
            bool requireMatchedFrame = false, float rasterFloor = 0, bool approvedOnly = false)
        {
            var check=EvaluateMeasurements(reference,actual,requireMatchedFrame,rasterFloor,approvedOnly);
            var rows=check.observations??Array.Empty<ReportObservation>();
            VisualCoverageItem FromRow(string property,string prefix,string meaning)
            {
                var row=rows.FirstOrDefault(item=>item!=null&&item.text.StartsWith(prefix,StringComparison.Ordinal));
                return new VisualCoverageItem(property,row?.status??"untested",meaning+(row==null?" Evidence unavailable in this capture.":" "+row.text));
            }
            var texture=FromRow("Texture resolution and mip policy","Global texture mip limit","Checks required reference texture identities/dimensions and global mip policy; not material appearance.");
            bool inventoryValid=reference?.textureInputs!=null&&actual?.textureInputs!=null&&!reference.textureInventoryIncomplete&&!actual.textureInventoryIncomplete&&
                reference.textureInputs.All(item=>item!=null&&!string.IsNullOrWhiteSpace(item.key)&&item.width>0&&item.height>0);
            if(texture.status!="fail"&&(!inventoryValid || !approvedOnly && reference.textureInputs.Length==0&&actual.textureInputs.Any(item=>item!=null)))texture.status="untested";
            else if(rows.Any(row=>row!=null&&row.text.StartsWith("Reduced texture input",StringComparison.Ordinal)&&row.status=="fail"))texture.status="fail";
            var canvas=FromRow("Required Canvas viewport coverage","Required Canvas graphics","Checks configured/reference UI paths intersecting the viewport; not text comprehension or legibility.");
            if(reference!=null&&actual!=null&&reference.graphicCount==0&&(reference.graphicSamples?.Length??0)==0&&
                (approvedOnly || actual.graphicCount==0&&(actual.graphicSamples?.Length??0)==0))
                canvas=new VisualCoverageItem("Required Canvas viewport coverage","not_applicable","No Canvas requirements in the reference/current configuration; this does not establish that the experience needs no UI.");
            else if(reference!=null&&reference.graphicCount>0&&(reference.graphicSamples?.Length??0)==0)
            {canvas.property="Canvas aggregate visibility (legacy)";canvas.detail+=" Individual reference paths were not recorded; aggregate counts do not prove object-level coverage.";}
            check.visualCoverage=new VisualCoverageReport {automated=new[]
            {
                FromRow("Internal raster density","Internal scene raster scale","Checks render scale relative to the reference/floor, not overall sharpness."),
                texture,canvas,
                FromRow("Persistent nearly uniform output heuristic","Persistent nearly uniform","Blank-output regression heuristic; not semantic scene completeness."),
                requireMatchedFrame?FromRow("Matched-frame RGB similarity proxy","Matched output mean RGB difference","Requires a comparable viewport/camera; image similarity is not perceptual correctness."):
                    new VisualCoverageItem("Matched-frame RGB similarity proxy","not_enabled","Not enabled; lighting changes remain diagnostic and do not automatically reduce the visual score.")
            }};
            // The blank-regression row uses a different message when the heuristic fails.
            var blankFailure=rows.FirstOrDefault(row=>row!=null&&row.text.StartsWith("Every captured frame was nearly uniform",StringComparison.Ordinal));
            if(blankFailure!=null){check.visualCoverage.automated[3].status="fail";check.visualCoverage.automated[3].detail=blankFailure.text+" Blank-output heuristic, not semantic completeness.";}
            if (approvedOnly)
            {
                var required = check.visualCoverage.automated.Where(item => item.status != "not_applicable" && item.status != "not_enabled").ToArray();
                check.confirmedFailure = required.Any(item => item.status == "fail");
                check.verificationCoverage = $"{required.Count(item => item.status == "pass" || item.status == "fail")}/{required.Length} automated checks adjudicated";
                check.evidenceConfidence = check.HasScore ? "Independent rendered samples against the approved reference" :
                    "Visual evidence incomplete for the approved reference";
            }
            return check;
        }

        public static string[] ApprovedGraphicPaths(VisualOutputCapture reference) =>
            (reference?.graphicSamples ?? Array.Empty<VisualOutputCapture.GraphicSample>())
                .Where(item => item != null && !string.IsNullOrWhiteSpace(item.path)).Select(item => item.path)
                .Concat(reference?.graphicsMissing ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();

        private static ScoredCheck EvaluateMeasurements(VisualOutputCapture reference, VisualOutputCapture actual,
            bool requireMatchedFrame,float rasterFloor,bool approvedOnly)
        {
            var check = new ScoredCheck("Automated visual checks meet the approved raster, texture-resolution/mip-policy and required Canvas-coverage reference. Perceptual assessment is separate.");
            var rows = new List<ReportObservation>();
            if (actual == null || actual.frames != VisualOutputCapture.ExpectedFrames)
            {
                check.observed = actual?.frames == 0 && !string.IsNullOrEmpty(actual.captureStage)
                    ? actual.captureStage : "A complete rendered frame capture is required.";
                return check;
            }

            rows.Add(new ReportObservation($"{actual.frames} rendered frames · {actual.width} × {actual.height} output · {actual.pipeline} · {actual.quality} · {actual.captureStage}", null));
            if (actual.safeArea.width > 0 && actual.safeArea.height > 0)
                rows.Add(new ReportObservation($"Device safe area · {actual.safeArea.width:N0} × {actual.safeArea.height:N0} at ({actual.safeArea.x:N0}, {actual.safeArea.y:N0})", null));
            rows.Add(new ReportObservation($"Nearly uniform frames: {actual.nearUniformFrames}/{actual.frames}. Shader-error-color candidates: {actual.errorColorFrames}/{actual.frames}.", null));
            if (reference == null || reference.frames != VisualOutputCapture.ExpectedFrames)
            {
                check.observed = "No complete approved baseline. Capture a rendered baseline in Setup or approve a matching player reference, then run again.";
                check.observations = rows.ToArray();
                return check;
            }
            if (!(reference.rasterScale > 0) || !(actual.rasterScale > 0) || float.IsInfinity(reference.rasterScale) || float.IsInfinity(actual.rasterScale))
            {
                bool hdrp = actual.pipeline == "HDRenderPipelineAsset" || reference?.pipeline == "HDRenderPipelineAsset";
                check.observed = hdrp ? "HDRP raster evidence requires rendered dimensions for one full-screen, non-stereo Game camera on every sampled frame." :
                    "The render pipeline must expose its internal resolution scale for a complete score.";
                check.observations = rows.ToArray();
                return check;
            }
            if (!string.IsNullOrEmpty(reference.capturedUtc) && reference.capturedUtc == actual.capturedUtc)
            {
                check.observed = "This capture is the approved reference. Run the player again for independent evidence.";
                check.observations = rows.ToArray();
                return check;
            }
            if (!string.IsNullOrEmpty(reference.scenePath) && !string.IsNullOrEmpty(actual.scenePath) &&
                reference.scenePath != actual.scenePath)
            {
                check.observed = "The approved reference is from a different scene. Capture a reference for this scene.";
                check.observations = rows.ToArray();
                return check;
            }
            var invalidTextures = (reference.textureInputs ?? Array.Empty<VisualOutputCapture.TextureInput>())
                .Select((input, index) => (input, index))
                .Where(item => item.input == null || string.IsNullOrWhiteSpace(item.input.key) || item.input.width <= 0 || item.input.height <= 0)
                .ToArray();
            if (invalidTextures.Length > 0)
            {
                check.observed = $"The approved reference contains {invalidTextures.Length} invalid texture requirements. Capture or repair the reference before scoring visual fidelity.";
                foreach (var item in invalidTextures.Take(8))
                    rows.Add(new ReportObservation($"Invalid reference texture entry {item.index + 1} · " +
                        (item.input == null ? "null entry" : string.IsNullOrWhiteSpace(item.input.key) ? "missing texture identity" :
                            $"{item.input.key} · invalid dimensions {item.input.width} × {item.input.height}"), "fail"));
                check.observations = rows.ToArray();
                return check;
            }
            if (reference.graphicSamples?.Length > 0 && actual.graphicSamples == null)
            {
                check.observed = "Per-object Canvas evidence is unavailable for the required reference paths. Capture a new observation.";
                check.observations = rows.ToArray();
                return check;
            }

            // Raster scale is a linear density ratio. Pacing and pixel throughput are scored separately.
            float expectedRaster = Mathf.Max(reference.rasterScale, Mathf.Clamp(rasterFloor, 0, 2));
            float raster = Mathf.Clamp01(actual.rasterScale / expectedRaster);
            // Each extra skipped mip halves the available linear texture resolution.
            float texture = Mathf.Pow(.5f, Mathf.Max(0, actual.mipLimit - reference.mipLimit));
            float textureInputs = CompareTextureInputs(reference, actual, rows, approvedOnly, out bool texturesVerified);
            bool persistentBlank = actual.nearUniformFrames == actual.frames &&
                reference.nearUniformFrames < reference.frames;
            int requiredGraphics = Math.Max(reference.graphicCount, reference.graphicSamples?.Length ?? 0);
            var approvedPaths = ApprovedGraphicPaths(reference);
            bool graphicsRequired = requiredGraphics > 0 || approvedPaths.Length > 0 || (!approvedOnly && actual.graphicCount > 0);
            float graphics = graphicsRequired ? Mathf.Clamp01((float)actual.graphicsVisible / Math.Max(requiredGraphics, Math.Max(1, actual.graphicCount))) : 1;
            rows.Add(new ReportObservation($"Internal scene raster scale · {actual.rasterScale:P1} actual / {expectedRaster:P1} required · {raster:P1} credit", raster < 1 ? "fail" : "pass"));
            rows.Add(new ReportObservation($"Approved reference · {reference.quality} · {reference.rasterScale:P1} raster density", null));
            rows.Add(new ReportObservation($"Global texture mip limit · {actual.mipLimit} actual / {reference.mipLimit} approved · {texture:P1} credit", texture < 1 ? "fail" : "pass"));
            texture = Mathf.Min(texture, textureInputs);
            if (graphicsRequired)
            {
                if (approvedOnly)
                {
                    var observedPaths = ApprovedGraphicPaths(actual);
                    if (approvedPaths.Length < requiredGraphics || approvedPaths.Except(observedPaths).Any())
                    {
                        check.observed = "Canvas path evidence is incomplete for the approved reference.";
                        check.observations = rows.ToArray();
                        return check;
                    }
                }
                graphics = CompareGraphics(reference, actual, graphics, rows, approvedOnly);
            }
            rows.Add(new ReportObservation(persistentBlank
                ? "Every captured frame was nearly uniform despite an approved reference with visible content."
                : "Persistent nearly uniform output regression was not detected.", persistentBlank ? "fail" : "pass"));
            float weighted = raster * .50f + texture * .25f + (graphicsRequired ? graphics * .25f : 0);
            float normalized = weighted / (graphicsRequired ? 1 : .75f);
            bool passed = raster == 1 && texture == 1 && graphics == 1;
            if (requireMatchedFrame && (approvedOnly || !persistentBlank))
            {
                if (!TryCompareFrames(reference, actual, out float difference))
                {
                    check.observed = "The required frame comparison needs a matching viewport aspect, camera pose and projection.";
                    check.observations = rows.ToArray();
                    return check;
                }
                float imageScore = Mathf.Clamp01((.20f - difference) / (.20f - .03f));
                normalized = .75f * normalized + .25f * imageScore;
                passed &= imageScore == 1;
                rows.Add(new ReportObservation($"Matched output mean RGB difference · {difference:P1} actual / 3% allowed · {imageScore:P1} credit",
                    imageScore == 1 ? "pass" : "fail"));
            }
            if (!requireMatchedFrame && LightingEvidence.HasComparableChange(reference.lighting, actual.lighting))
                rows.Add(new ReportObservation(TryCompareFrames(reference, actual, out float lightingDifference)
                    ? $"Lighting configuration changed · matched output mean RGB difference {lightingDifference:P1} (diagnostic)"
                    : "Lighting configuration changed · matched output unavailable for this viewport and camera", null));
            check.observations = rows.ToArray();
            if (!texturesVerified && (approvedOnly || passed && !persistentBlank))
            {
                check.observed = "Texture inventory evidence is incomplete. Capture a new reference/observation before claiming a complete visual score.";
                return check;
            }
            check.Record(!persistentBlank && passed,
                persistentBlank ? 0 : normalized,
                "Automated visual subset: raster density, texture resolution/mip policy and Canvas coverage use relative weights of 50:25:25. An enabled matched-image proxy adds 25% of the total. A persistent blank regression scores zero. Perceptual assessment is not included.");
            return check;
        }

        private static float CompareGraphics(VisualOutputCapture reference, VisualOutputCapture actual,
            float visibility, List<ReportObservation> rows, bool approvedOnly)
        {
            if (!approvedOnly) rows.Add(new ReportObservation($"Required Canvas graphics intersecting the viewport · {actual.graphicsVisible} observed / {Math.Max(reference.graphicCount, reference.graphicSamples?.Length ?? 0)} approved / {actual.graphicCount} currently configured", visibility < 1 ? "fail" : "pass"));
            if (actual.graphicSamples == null || actual.graphicSamples.Length == 0)
            {
                foreach (string path in actual.graphicsMissing ?? Array.Empty<string>())
                    rows.Add(new ReportObservation($"Required Canvas graphic missing from the viewport · {path}", "fail"));
                foreach (var item in reference.graphicSamples ?? Array.Empty<VisualOutputCapture.GraphicSample>())
                    if (item != null) rows.Add(new ReportObservation($"Required reference Canvas graphic has no captured path evidence · {item.path}", "fail"));
                return reference.graphicSamples?.Length > 0 ? 0 : visibility;
            }
            var approved = (reference.graphicSamples ?? Array.Empty<VisualOutputCapture.GraphicSample>())
                .Where(item => item != null && !string.IsNullOrEmpty(item.path) && item.viewportCoverage > 0)
                .GroupBy(item => item.path).ToDictionary(group => group.Key, group => group.Max(item => item.viewportCoverage));
            var observed = actual.graphicSamples.Where(item => item != null && !string.IsNullOrEmpty(item.path))
                .GroupBy(item => item.path).ToDictionary(group => group.Key, group => group.Min(item => item.viewportCoverage));
            var paths = approvedOnly ? ApprovedGraphicPaths(reference) :
                approved.Keys.Union(observed.Keys).Union(reference.graphicsMissing ?? Array.Empty<string>()).Distinct().ToArray();
            float sum = 0;
            foreach (string path in paths)
            {
                float expected = approved.TryGetValue(path, out float baselineCoverage) ? Mathf.Min(.95f, baselineCoverage) : .95f;
                float coverage = observed.TryGetValue(path, out float value) ? value : 0;
                float ratio = Mathf.Clamp01(coverage / expected);
                sum += ratio;
                rows.Add(new ReportObservation($"Canvas viewport coverage · {path} · {coverage:P1} actual / {expected:P1} required",
                    ratio < 1 ? "fail" : "pass"));
            }
            float credit = sum / Math.Max(1, paths.Length);
            if (approvedOnly) rows.Insert(0, new ReportObservation($"Required Canvas graphics · {paths.Length} approved paths adjudicated", credit < 1 ? "fail" : "pass"));
            return approvedOnly ? credit : Mathf.Min(visibility, credit);
        }

        public static bool TryCompareFrames(VisualOutputCapture reference, VisualOutputCapture actual, out float difference)
        {
            difference = 0;
            if (reference == null || actual == null || !reference.singleCamera || !actual.singleCamera ||
                reference.height <= 0 || actual.height <= 0 ||
                Mathf.Abs((float)reference.width / reference.height - (float)actual.width / actual.height) > .01f ||
                (reference.cameraPosition - actual.cameraPosition).sqrMagnitude > .0001f ||
                Quaternion.Angle(reference.cameraRotation, actual.cameraRotation) > .5f ||
                reference.orthographic != actual.orthographic ||
                Mathf.Abs(reference.cameraProjectionSize - actual.cameraProjectionSize) > .01f ||
                string.IsNullOrEmpty(reference.thumbnailRgb) || string.IsNullOrEmpty(actual.thumbnailRgb))
                return false;
            const int sampleBytes = VisualOutputCapture.ThumbnailEdge * VisualOutputCapture.ThumbnailEdge * 3;
            var expected = new byte[sampleBytes];
            var observed = new byte[sampleBytes];
            if (!Convert.TryFromBase64String(reference.thumbnailRgb, expected, out int expectedCount) ||
                !Convert.TryFromBase64String(actual.thumbnailRgb, observed, out int observedCount) ||
                expectedCount != sampleBytes || observedCount != sampleBytes)
                return false;
            long error = 0;
            for (int i = 0; i < sampleBytes; i++)
                error += Math.Abs(expected[i] - observed[i]);
            difference = (float)error / (255 * sampleBytes);
            return true;
        }

        private static float CompareTextureInputs(VisualOutputCapture reference, VisualOutputCapture actual, List<ReportObservation> rows, bool approvedOnly, out bool verified)
        {
            verified = reference.textureInputs != null && actual.textureInputs != null && !reference.textureInventoryIncomplete && !actual.textureInventoryIncomplete;
            var approved = (reference.textureInputs ?? Array.Empty<VisualOutputCapture.TextureInput>())
                .Where(input => input != null && !string.IsNullOrEmpty(input.key) && input.width > 0 && input.height > 0)
                .GroupBy(input => input.key).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            var compared = new List<(string key, float ratio, string dimensions)>();
            var observed = (actual.textureInputs ?? Array.Empty<VisualOutputCapture.TextureInput>()).Where(input => input != null && !string.IsNullOrEmpty(input.key))
                .GroupBy(input => input.key).ToDictionary(group => group.Key, group => group.OrderBy(input => (long)input.width * input.height).First());
            if (!approvedOnly && approved.Count == 0 && observed.Count > 0) verified = false;
            foreach (var expected in approved.Values)
            {
                if (observed.TryGetValue(expected.key, out var input) && input.width > 0 && input.height > 0)
                {
                    float ratio = Mathf.Clamp01(Mathf.Min((float)input.width / expected.width, (float)input.height / expected.height));
                    compared.Add((input.key, ratio, $"{input.width} × {input.height} actual / {expected.width} × {expected.height} approved"));
                }
                else if (verified)
                    compared.Add((expected.key, 0, $"missing from the captured material inputs / {expected.width} × {expected.height} approved"));
            }
            if (compared.Count == 0)
            {
                rows.Add(new ReportObservation(verified ? "The approved reference contains no required material textures. Texture policy is checked separately." : "Texture inventory unavailable or incomplete; a complete visual pass cannot be established.", verified ? null : "untested"));
                return 1;
            }
            rows.Add(new ReportObservation($"Matched active material texture inputs · {compared.Count}/{approved.Count}", null));
            foreach (var input in compared.Where(input => input.ratio < 1).OrderBy(input => input.ratio).Take(8))
                rows.Add(new ReportObservation($"Reduced texture input · {input.key} · {input.dimensions}", "fail"));
            return compared.Average(input => input.ratio);
        }
    }
}
#endif
