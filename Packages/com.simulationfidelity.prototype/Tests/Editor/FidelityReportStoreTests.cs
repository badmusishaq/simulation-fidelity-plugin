using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public sealed class FidelityReportStoreTests
    {
        private string root;
        private FidelityReportStore store;
        [SetUp] public void Setup()
        {
            root = Path.Combine(Path.GetTempPath(), "XFAM-report-store-" + Guid.NewGuid().ToString("N"));
            store = new FidelityReportStore(root);
        }
        [TearDown] public void Cleanup()
        {
            if (root != null && root.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(root).StartsWith("XFAM-report-store-", StringComparison.Ordinal) && Directory.Exists(root)) Directory.Delete(root, true);
        }
        private StoredFidelityReports Snapshot(string profile = "profile-one")
        {
            var capture = new GameplayProcedureTrace.Capture { scene = "Assets/Gameplay.unity", capturedUtc = DateTime.UtcNow.ToString("O"), editorTarget = "StandaloneWindows64",
                procedural = new ScoredCheck("Procedures") };
            capture.procedural.Record(false, .65238095f, "Mixed evidence");
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { status = "pass", description = "Automatic" });
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { status = "untested", tracking = TrackingMode.Tester, acceptanceCriteria = "Observe hand-off",
                assessments = new System.Collections.Generic.List<TesterAssessment> { new TesterAssessment { id = "assessment", tester = "Tester_One", verdict = "pass", credit = 1,
                    notes = "Observed the hand-off", evidence = "Tester observation", attempt = 1, captureSession = capture.capturedUtc, recordedUtc = DateTime.UtcNow.ToString("O") } } });
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { status = "untested" });
            var context = new ProjectTimingProbe.ProjectRun { profileId = profile, scenePath = capture.scene, editorTarget = capture.editorTarget,
                weights = new[]{.15f, .35f, .25f, .25f}, result = new ScoredFidelityReport {
                    visual = new ScoredCheck("Visual"), interaction = new ScoredCheck("Interaction"), performance = new ScoredCheck("Performance"), procedural = capture.procedural } };
            foreach (var dimension in new[]{context.result.visual, context.result.interaction, context.result.performance}) dimension.Record(true, 1, "Measured");
            return new StoredFidelityReports { profileId = profile, savedUtc = DateTime.UtcNow.ToString("O"), currentCaptureJson = JsonUtility.ToJson(capture),
                previousCaptureJson = JsonUtility.ToJson(capture), projectResultJson = JsonUtility.ToJson(context) };
        }
        [Test] public void FreshStoreInstanceRestoresEvidenceCoverageWeightsAndScoreExactly()
        {
            var original = Snapshot(); store.Save(original);
            var restored = new FidelityReportStore(root).Load(original.profileId, out string warning);
            Assert.That(warning, Is.Null);
            Assert.That(restored.currentCaptureJson, Is.EqualTo(original.currentCaptureJson));
            Assert.That(restored.previousCaptureJson, Is.EqualTo(original.previousCaptureJson));
            Assert.That(restored.projectResultJson, Is.EqualTo(original.projectResultJson));
            var capture = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(restored.currentCaptureJson);
            Assert.That(GameplayProcedureTrace.Coverage(capture), Is.EqualTo((1, 1, 1)));
            Assert.That(capture.outcomes[1].assessments[0].tester, Is.EqualTo("Tester_One"));
            var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(restored.projectResultJson);
            float total = run.weights[0] * run.result.visual.score + run.weights[1] * run.result.interaction.score +
                run.weights[2] * capture.procedural.score + run.weights[3] * run.result.performance.score;
            Assert.That(total * 100, Is.EqualTo(91.30952f).Within(.0001f));
        }
        [Test] public void CorruptedLatestRestoresThePreviousValidBackupAndKeepsHistory()
        {
            var first = Snapshot(); store.Save(first); var second = Snapshot(); second.savedUtc = DateTime.UtcNow.AddSeconds(1).ToString("O"); store.Save(second);
            File.WriteAllText(Path.Combine(store.ProfileDirectory(first.profileId), "latest.json"), "{ broken json");
            var restored = new FidelityReportStore(root).Load(first.profileId, out string warning);
            Assert.That(restored.savedUtc, Is.EqualTo(first.savedUtc));
            Assert.That(warning, Does.Contain("backup"));
            Assert.That(Directory.GetFiles(Path.Combine(store.ProfileDirectory(first.profileId), "history")).Length, Is.EqualTo(2));
        }
        [Test] public void ProfilesCannotReadEachOthersMeasurements()
        {
            store.Save(Snapshot("first"));
            Assert.That(store.Load("second", out _), Is.Null);
        }
        [Test] public void ForeignProjectContextCannotBeSavedUnderAnotherProfile()
        {
            var snapshot = Snapshot(); snapshot.profileId = "different";
            Assert.Throws<InvalidDataException>(() => store.Save(snapshot));
        }
        [Test] public void UnknownSchemaAndCorruptChecksumAreNotPresentedAsResults()
        {
            var snapshot = Snapshot(); store.Save(snapshot);
            string path = Path.Combine(store.ProfileDirectory(snapshot.profileId), "latest.json");
            string json = File.ReadAllText(path);
            File.WriteAllText(path, json.Replace("\"version\": 1", "\"version\": 99"));
            Assert.That(store.Load(snapshot.profileId, out string warning), Is.Null);
            Assert.That(warning, Does.Contain("invalid"));
            Assert.Throws<NotSupportedException>(() => store.Save(snapshot));
            File.WriteAllText(path, json.Replace("Tester_One", "Tampered"));
            Assert.That(store.Load(snapshot.profileId, out _), Is.Null);
        }
        [Test] public void ProfileIdentityCannotEscapeTheStorageDirectory()
        {
            string path = store.ProfileDirectory("../../escape");
            Assert.That(path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal), Is.True);
            Assert.That(Path.GetFileName(path).Length, Is.EqualTo(64));
        }
    }
}
