using System;
using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public sealed class VisualOutputScoreTests
    {
        private static VisualOutputCapture Capture(float raster = 1) => new VisualOutputCapture
        {
            frames = VisualOutputCapture.ExpectedFrames, rasterScale = raster, width = 1080, height = 1920,
            scenePath = "Assets/Reference.unity", graphicCount = 2, graphicsVisible = 2
        };

        [Test]
        public void ApprovedRasterAndGraphicsPass()
        {
            var result = VisualOutputScore.Evaluate(Capture(), Capture());
            Assert.That(result.status, Is.EqualTo("pass"));
            Assert.That(result.score, Is.EqualTo(1));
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
            var result = VisualOutputScore.Evaluate(Capture(), actual);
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
