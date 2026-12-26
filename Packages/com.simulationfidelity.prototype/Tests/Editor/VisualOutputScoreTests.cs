using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public sealed class VisualOutputScoreTests
    {
        [TestCase(1920, 1080, 1f)]
        [TestCase(1440, 810, .75f)]
        [TestCase(1920, 540, .5f)]
        public void CameraRasterScaleUsesTheLowerDimensionRatio(int width, int height, float expected)
        {
            Assert.That(VisualOutputCapture.RasterScaleFromDimensions(new Vector2Int(width, height), 1920, 1080),
                Is.EqualTo(expected));
        }

        [Test]
        public void MissingCameraDimensionsDoNotSupplyRasterEvidence()
        {
            Assert.That(float.IsNaN(VisualOutputCapture.RasterScaleFromDimensions(Vector2Int.zero, 1920, 1080)), Is.True);
            var actual = Capture(0);
            actual.pipeline = "HDRenderPipelineAsset";
            Assert.That(VisualOutputScore.Evaluate(Capture(), actual, approvedOnly: true).HasScore, Is.False);
        }

        private static VisualOutputCapture Capture(float raster = 1) => new VisualOutputCapture
        {
            frames = VisualOutputCapture.ExpectedFrames, rasterScale = raster, width = 1080, height = 1920,
            scenePath = "Assets/Reference.unity", graphicCount = 2, graphicsVisible = 2,
            textureInputs = Array.Empty<VisualOutputCapture.TextureInput>()
        };

        [TestCase(null)]
        [TestCase("Built-in")]
        [TestCase("HDRenderPipelineAsset")]
        public void MissingBaselineIsDistinctFromMissingRasterEvidence(string pipeline)
        {
            var actual = Capture();
            actual.pipeline = pipeline;
            var reference = pipeline == null ? null : JsonUtility.FromJson<VisualOutputCapture>("{}");
            var check = VisualOutputScore.Evaluate(reference, actual, approvedOnly: true);
            Assert.That(check.HasScore, Is.False);
            Assert.That(check.observed, Does.Contain("baseline").And.Contain("Setup"));
            Assert.That(check.observations, Is.Not.Empty);
        }

        [Test] public void FullAutomatedCreditDoesNotClaimPerceptualCoverage()
        {
            var check=VisualOutputScore.Evaluate(Capture(),Capture());
            Assert.That(check.score,Is.EqualTo(1));Assert.That(check.expected,Does.Contain("Automated visual checks"));
            Assert.That(check.visualCoverage.needsAssessment.Length,Is.EqualTo(6));
            Assert.That(check.visualCoverage.needsAssessment.All(item=>item.status=="untested"),Is.True);
            Assert.That(check.visualCoverage.automated.Single(item=>item.property.Contains("RGB")).status,Is.EqualTo("not_enabled"));
            Assert.That(check.visualCoverage.automated.Single(item=>item.property.Contains("legacy")).detail,Does.Contain("aggregate counts"));
        }
        [TestCase(false,"untested")][TestCase(true,"fail")]
        public void UnavailableTextureEvidenceIsNotLabelledAutomaticallyVerified(bool reduceMips,string expected)
        {
            var actual=Capture();actual.textureInputs=null;actual.mipLimit=reduceMips?1:0;
            var check=VisualOutputScore.Evaluate(Capture(),actual);
            Assert.That(check.visualCoverage.automated.Single(item=>item.property.StartsWith("Texture")).status,Is.EqualTo(expected));
        }
        [Test] public void CoverageSnapshotSurvivesSavedReportSerialization()
        {
            var check=VisualOutputScore.Evaluate(Capture(),Capture());
            var restored=JsonUtility.FromJson<ScoredCheck>(JsonUtility.ToJson(check));
            Assert.That(restored.visualCoverage.needsAssessment.Length,Is.EqualTo(6));
            Assert.That(restored.visualCoverage.needsAssessment.All(item=>item.status=="untested"),Is.True);
            Assert.That(restored.score,Is.EqualTo(check.score));
        }
        [Test] public void MissingCaptureStillDisclosesAssessmentNeeds()
        {
            var check=VisualOutputScore.Evaluate(null,null);
            Assert.That(check.status,Is.EqualTo("untested"));
            Assert.That(check.visualCoverage.automated.All(item=>item.status=="untested"||item.status=="not_enabled"),Is.True);
            Assert.That(check.visualCoverage.needsAssessment.All(item=>item.status=="untested"),Is.True);
        }
        [Test] public void LegacyGeometryFlagMigratesAsInventoryOnly()
        {
            var run=JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>("{\"scoreVisualGeometry\":true}");
            Assert.That(run.includeLegacyGeometryInventory,Is.True);
            var profile=ScriptableObject.CreateInstance<ProjectFidelityProfile>();
            string path="Assets/XFAM-LegacyVisualGeometry-"+Guid.NewGuid().ToString("N")+".asset";
            var serialization=UnityEditor.EditorSettings.serializationMode;
            try
            {
                // Exercise actual profile-asset migration, not EditorJsonUtility's different overwrite semantics.
                UnityEditor.EditorSettings.serializationMode=UnityEditor.SerializationMode.ForceText;
                UnityEditor.AssetDatabase.CreateAsset(profile,path);UnityEditor.AssetDatabase.SaveAssets();
                string yaml=System.IO.File.ReadAllText(path);
                Assert.That(yaml,Does.Contain("includeLegacyGeometryInventory: 0"));
                System.IO.File.WriteAllText(path,yaml.Replace("includeLegacyGeometryInventory: 0","scoreVisualGeometry: 1"));
                UnityEditor.AssetDatabase.ImportAsset(path,UnityEditor.ImportAssetOptions.ForceUpdate|UnityEditor.ImportAssetOptions.ForceSynchronousImport);
                Assert.That(UnityEditor.AssetDatabase.LoadAssetAtPath<ProjectFidelityProfile>(path).includeLegacyGeometryInventory,Is.True);
            }
            finally {UnityEditor.AssetDatabase.DeleteAsset(path);UnityEditor.EditorSettings.serializationMode=serialization;if(profile!=null)UnityEngine.Object.DestroyImmediate(profile);}
        }
        [Test] public void OutOfRangeGeometryInventoryCannotChangeAppearanceScore()
        {
            var run=new ProjectTimingProbe.ProjectRun {approvedOutput=Capture(),renderedOutput=Capture(),result=new ScoredFidelityReport(),
                includeLegacyGeometryInventory=true,visualEvidence=new VisualEvidence{triangles=10000},
                visualReferences=new[]{new VisualReferenceCheck{metric=VisualMetric.DrawnTriangles,referenceMinimum=1,referenceMaximum=10}}};
            typeof(ProjectTimingProbe).GetMethod("MeasureVisual",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{run});
            Assert.That(run.result.visual.score,Is.EqualTo(1));
            Assert.That(run.result.visual.observations.Any(row=>row.text.Contains("Diagnostic inventory (unscored)")),Is.True);
            Assert.That(run.result.visual.visualCoverage.needsAssessment.Any(item=>item.property.Contains("Geometry")&&item.status=="untested"),Is.True);
        }

        [Test]
        public void ApprovedRasterAndGraphicsPass()
        {
            var result = VisualOutputScore.Evaluate(Capture(), Capture());
            Assert.That(result.status, Is.EqualTo("pass"));
            Assert.That(result.score, Is.EqualTo(1));
        }
        [Test]
        public void CurrentPolicyUsesOnlyApprovedCanvasPathsAndRequiresTheirEvidence()
        {
            var reference = Capture();
            var health = new VisualOutputCapture.GraphicSample { path = "Health", viewportCoverage = 1 };
            reference.graphicCount = 1;
            reference.graphicSamples = new[] { health };

            var actual = Capture();
            actual.graphicCount = 2;
            actual.graphicsVisible = 1;
            actual.graphicSamples = new[] { health, new VisualOutputCapture.GraphicSample { path = "New HUD" } };
            Assert.That(VisualOutputScore.Evaluate(reference, actual, approvedOnly: true).score, Is.EqualTo(1));

            actual.graphicSamples = Array.Empty<VisualOutputCapture.GraphicSample>();
            Assert.That(VisualOutputScore.Evaluate(reference, actual, approvedOnly: true).HasScore, Is.False);

            actual.graphicSamples = new[] { new VisualOutputCapture.GraphicSample { path = "Health" } };
            var measuredFailure = VisualOutputScore.Evaluate(reference, actual, approvedOnly: true);
            Assert.That(measuredFailure.status, Is.EqualTo("fail"));
            Assert.That(measuredFailure.score, Is.EqualTo(.75f));
        }

        [Test] public void RemovingRequiredGraphicsCannotRemoveTheirWeight()
        {
            var reference = Capture(); reference.graphicSamples = new[]{new VisualOutputCapture.GraphicSample { path = "HUD/Health", viewportCoverage = 1 }};
            reference.graphicCount = 1;
            var actual = Capture(); actual.graphicCount = actual.graphicsVisible = 0; actual.graphicSamples = Array.Empty<VisualOutputCapture.GraphicSample>();
            var result = VisualOutputScore.Evaluate(reference, actual);
            Assert.That(result.status, Is.EqualTo("fail")); Assert.That(result.score, Is.EqualTo(.75f));
        }
        [Test] public void OnlyPresentGraphicsCannotHideMissingReferencePaths()
        {
            var reference = Capture(); reference.graphicSamples = new[]{new VisualOutputCapture.GraphicSample { path="Health",viewportCoverage=1 },new VisualOutputCapture.GraphicSample { path="Aim",viewportCoverage=1 }};
            var actual = Capture(); actual.graphicCount = actual.graphicsVisible = 1;
            actual.graphicSamples = new[]{new VisualOutputCapture.GraphicSample { path="Health",viewportCoverage=1 }};
            var result = VisualOutputScore.Evaluate(reference,actual);
            Assert.That(result.status,Is.EqualTo("fail")); Assert.That(result.score,Is.EqualTo(.875f));
        }
        [TestCase(true)] [TestCase(false)] public void MissingReferenceTexturesCannotReceiveFullCredit(bool includeOne)
        {
            var reference=Capture(); reference.textureInputs=new[]{new VisualOutputCapture.TextureInput { key="Ground",width=1024,height=1024 },new VisualOutputCapture.TextureInput { key="Wall",width=512,height=512 }};
            var actual=Capture(); actual.textureInputs=includeOne ? new[]{reference.textureInputs[0]} : Array.Empty<VisualOutputCapture.TextureInput>();
            var result=VisualOutputScore.Evaluate(reference,actual);
            Assert.That(result.status,Is.EqualTo("fail")); Assert.That(result.score,Is.EqualTo(includeOne ? .875f : .75f));
        }
        [TestCase("Ground",0,1024)]
        [TestCase("Ground",1024,0)]
        [TestCase("Ground",-1,1024)]
        [TestCase("Ground",1024,-1)]
        [TestCase("",1024,1024)]
        [TestCase(null,1024,1024)]
        [TestCase("   ",1024,1024)]
        public void MalformedReferenceTextureCannotBecomeAnEmptyRequirementSet(string key,int width,int height)
        {
            var reference=Capture();reference.textureInputs=new[]{new VisualOutputCapture.TextureInput{key=key,width=width,height=height}};
            var result=VisualOutputScore.Evaluate(reference,Capture());
            Assert.That(result.status,Is.EqualTo("untested"));Assert.That(result.HasScore,Is.False);
            Assert.That(result.observed,Does.Contain("invalid texture requirements"));
            Assert.That(Array.Exists(result.observations,row=>row.status=="fail"&&row.text.Contains("Invalid reference texture entry")),Is.True);
        }
        [TestCase(true)][TestCase(false)] public void MalformedReferenceEntryCannotHideAmongValidMatches(bool nullEntry)
        {
            var good=new VisualOutputCapture.TextureInput{key="Ground",width=1024,height=1024};
            var reference=Capture();reference.textureInputs=new[]{good,nullEntry?null:new VisualOutputCapture.TextureInput{key="Wall",width=0,height=512}};
            var actual=Capture();actual.textureInputs=new[]{good};
            var result=VisualOutputScore.Evaluate(reference,actual);
            Assert.That(result.status,Is.EqualTo("untested"));Assert.That(result.HasScore,Is.False);
            Assert.That(result.observations[result.observations.Length-1].text,Does.Contain("entry 2"));
        }
        [Test] public void TrulyEmptyReferenceTextureInventoryRemainsValid()
        {
            var result=VisualOutputScore.Evaluate(Capture(),Capture());
            Assert.That(result.status,Is.EqualTo("pass"));Assert.That(result.score,Is.EqualTo(1));
        }
        [Test] public void MissingOrTruncatedTextureInventoryIsUntested()
        {
            var reference=Capture(); var actual=Capture(); actual.textureInputs=null;
            Assert.That(VisualOutputScore.Evaluate(reference,actual).status,Is.EqualTo("untested"));
            actual.textureInputs=Array.Empty<VisualOutputCapture.TextureInput>(); actual.textureInventoryIncomplete=true;
            Assert.That(VisualOutputScore.Evaluate(reference,actual).status,Is.EqualTo("untested"));
        }
        [Test] public void EmptyLegacyReferenceCannotCertifyNewlyObservedTextureInputs()
        {
            var actual=Capture();actual.textureInputs=new[]{new VisualOutputCapture.TextureInput {key="Sprite/Player",width=512,height=512}};
            Assert.That(VisualOutputScore.Evaluate(Capture(),actual).status,Is.EqualTo("untested"));
        }
        [Test] public void MissingPerObjectGraphicEvidenceCannotClaimAVisualPass()
        {
            var reference=Capture(); reference.graphicSamples=new[]{new VisualOutputCapture.GraphicSample {path="HUD",viewportCoverage=1}};
            var actual=Capture(); actual.graphicSamples=null;
            Assert.That(VisualOutputScore.Evaluate(reference,actual).status,Is.EqualTo("untested"));
            actual.graphicSamples=Array.Empty<VisualOutputCapture.GraphicSample>();
            Assert.That(VisualOutputScore.Evaluate(reference,actual).status,Is.EqualTo("fail"));
        }

        [Test]
        public void SharedRasterFloorDetectsMobileUpscalingEvenWhenReferenceUsesMobileQuality()
        {
            var result = VisualOutputScore.Evaluate(Capture(.544f), Capture(.544f), rasterFloor: 1);
            Assert.That(result.status, Is.EqualTo("fail"));
            Assert.That(result.score, Is.EqualTo(.772f).Within(.0001f));
        }

        [Test]
        public void TextureMipReductionAndClippedGraphicsBothContribute()
        {
            var actual = Capture();
            actual.mipLimit = 1;
            actual.graphicCount = 1;
            actual.graphicSamples = new[] { new VisualOutputCapture.GraphicSample { path = "Canvas/Label", viewportCoverage = .475f } };
            var reference = Capture(); reference.graphicCount = 1;
            var result = VisualOutputScore.Evaluate(reference, actual);
            Assert.That(result.status, Is.EqualTo("fail"));
            Assert.That(result.score, Is.EqualTo(.75f).Within(.0001f));
        }

        [Test]
        public void BlankRegressionFailsEvenWhenTheOptionalCameraCannotBeMatched()
        {
            var blank = Capture();
            blank.nearUniformFrames = blank.frames;
            var result = VisualOutputScore.Evaluate(Capture(), blank, requireMatchedFrame: true);
            Assert.That(result.status, Is.EqualTo("fail"));
            Assert.That(result.score, Is.Zero);
            var coverage=result.visualCoverage.automated.Single(item=>item.property.Contains("uniform"));
            Assert.That(coverage.status,Is.EqualTo("fail"));Assert.That(coverage.detail,Does.Contain("Every captured frame"));
        }

        [Test]
        public void ReferenceCannotScoreItself()
        {
            var approved = Capture();
            approved.capturedUtc = "2026-11-23T00:00:00Z";
            Assert.That(VisualOutputScore.Evaluate(approved, approved).status, Is.EqualTo("untested"));
        }

        [Test]
        public void RequiredFrameComparisonNeedsMatchingAspectAndCamera()
        {
            var approved = Capture();
            var observed = Capture();
            approved.singleCamera = observed.singleCamera = true;
            approved.cameraRotation = observed.cameraRotation = Quaternion.identity;
            approved.thumbnailRgb = observed.thumbnailRgb =
                Convert.ToBase64String(new byte[VisualOutputCapture.ThumbnailEdge * VisualOutputCapture.ThumbnailEdge * 3]);
            Assert.That(VisualOutputScore.Evaluate(approved, observed, true).status, Is.EqualTo("pass"));
            observed.width = 1920;
            Assert.That(VisualOutputScore.Evaluate(approved, observed, true).status, Is.EqualTo("untested"));
        }

        [Test]
        public void LightingRegressionUsesTheExistingMatchedImageWeightOnce()
        {
            var approved = Capture();
            var observed = Capture();
            approved.singleCamera = observed.singleCamera = true;
            approved.cameraRotation = observed.cameraRotation = Quaternion.identity;
            var pixels = new byte[VisualOutputCapture.ThumbnailEdge * VisualOutputCapture.ThumbnailEdge * 3];
            observed.thumbnailRgb = Convert.ToBase64String(pixels);
            Array.Fill(pixels, (byte)128);
            approved.thumbnailRgb = Convert.ToBase64String(pixels);
            approved.lighting = new LightingEvidence
            {
                lights = new[] { new LightingEvidence.LightEntry { path = "Key", active = true } }
            };
            observed.lighting = new LightingEvidence
            {
                lights = new[] { new LightingEvidence.LightEntry { path = "Key", active = false } }
            };

            var diagnostic = VisualOutputScore.Evaluate(approved, observed);
            Assert.That(diagnostic.score, Is.EqualTo(1));
            Assert.That(diagnostic.observations, Has.Some.Matches<ReportObservation>(
                row => row.text.StartsWith("Lighting configuration changed", StringComparison.Ordinal)));
            var scored = VisualOutputScore.Evaluate(approved, observed, requireMatchedFrame: true);
            Assert.That(scored.status, Is.EqualTo("fail"));
            Assert.That(scored.score, Is.EqualTo(.75f));
            Assert.That(scored.visualCoverage.automated.Single(item=>item.property.Contains("RGB")).status,Is.EqualTo("fail"));
            Assert.That(scored.visualCoverage.needsAssessment.Single(item=>item.property=="Lighting correctness").status,Is.EqualTo("untested"));
        }

        [TestCase(.05f, 1)]
        [TestCase(.125f, .5f)]
        [TestCase(.20f, 0)]
        public void TimingCreditMatchesItsPassAndZeroBoundaries(float measured, float expected)
        {
            Assert.That(FrameTimingProbe.ScoreMissRate(measured, .05f, .20f), Is.EqualTo(expected).Within(.0001f));
        }
    }
}
