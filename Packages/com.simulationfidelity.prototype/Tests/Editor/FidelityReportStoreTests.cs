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
        [Test]
        public void UnifiedHistoryKeepsDeviceAndSweepSnapshotsAlongsideEditorReports()
        {
            var editor = Snapshot();
            store.Save(editor);
            var manifest = new MeasurementManifest
            {
                measurementUtc = DateTime.UtcNow.ToString("O"), target = "Android",
                referenceHash = "capture-reference", weights = new[] { .1f, .2f, .3f, .4f },
                scoringModel = MeasurementManifest.CurrentScoringModel
            };
            foreach (string kind in new[] { "Device", "Render scale" })
            {
                var visual = new ScoredCheck("Visual");
                visual.Record(true, .82f, "Original evidence");
                store.Save(new StoredFidelityReports
                {
                    profileId = editor.profileId, reportKind = kind, evidenceJson = "{}",
                    manifest = manifest, savedScores = new ScoredFidelityReport { visual = visual }
                }, archiveOnly: true);
            }
            manifest.weights[0] = .9f;
            var entries = store.ListHistory(editor.profileId, out _);
            Assert.That(entries.Select(entry => entry.kind), Does.Contain("Editor"));
            var device = store.LoadHistory(editor.profileId, entries.Single(entry => entry.kind == "Device"));
            Assert.That(device.manifest.weights[0], Is.EqualTo(.1f));
            Assert.That(device.manifest.referenceHash, Is.EqualTo("capture-reference"));
            Assert.That(device.savedScores.visual.score, Is.EqualTo(.82f));
            Assert.That(entries.Count(entry => entry.kind == "Render scale"), Is.EqualTo(1));
            Assert.That(store.Load(editor.profileId, out _).currentCaptureJson, Is.EqualTo(editor.currentCaptureJson));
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
        [Test] public void HistoryDeduplicatesCopiesButRetainsAssessmentRevisions()
        {
            var first = Snapshot(); store.Save(first);
            Assert.That(store.ListHistory(first.profileId, out _).Length, Is.EqualTo(1));
            var changed = Snapshot(); changed.previousCaptureJson = first.currentCaptureJson;
            var capture = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(first.currentCaptureJson);
            capture.outcomes[1].assessments[0].notes = "Revised observation";
            changed.currentCaptureJson = JsonUtility.ToJson(capture); changed.projectResultJson = first.projectResultJson;
            store.Save(changed);
            var entries = store.ListHistory(first.profileId, out string warning);
            Assert.That(warning, Is.Null);
            Assert.That(entries.Length, Is.EqualTo(2));
            Assert.That(entries.Select(entry => entry.capturedUtc).Distinct().Count(), Is.EqualTo(1));
            Assert.That(entries.All(entry => entry.automated == 1 && entry.manual == 1 && entry.untested == 1), Is.True);
        }
        [Test] public void LoadingOlderHistoryKeepsItsOwnWeightsAndDoesNotReplaceLatest()
        {
            var first = Snapshot(); store.Save(first);
            var entry = store.ListHistory(first.profileId, out _).Single();
            var next = Snapshot(); var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(next.projectResultJson);
            run.weights = new[]{.25f,.25f,.25f,.25f}; next.projectResultJson = JsonUtility.ToJson(run); store.Save(next);
            string path = Path.Combine(store.ProfileDirectory(first.profileId), "latest.json");
            string before = File.ReadAllText(path); var modified = File.GetLastWriteTimeUtc(path);
            var selected = store.LoadHistory(first.profileId, entry);
            Assert.That(selected.currentCaptureJson, Is.EqualTo(first.currentCaptureJson));
            Assert.That(selected.projectResultJson, Is.EqualTo(first.projectResultJson));
            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            Assert.That(File.GetLastWriteTimeUtc(path), Is.EqualTo(modified));
        }
        [Test] public void HistoryRejectsUnsafePathsAndStaleLatestSelections()
        {
            var first = Snapshot(); store.Save(first);
            var entry = store.ListHistory(first.profileId, out _).Single();
            entry.source = "../latest.json";
            Assert.Throws<ArgumentException>(() => store.LoadHistory(first.profileId, entry));
            entry.source = "latest.json";
            store.Save(Snapshot());
            Assert.Throws<InvalidDataException>(() => store.LoadHistory(first.profileId, entry));
        }
        [Test] public void HistorySkipsCorruptDocumentsAndHandlesEmptyAndProjectOnlyReports()
        {
            Assert.That(store.ListHistory("empty", out _), Is.Empty);
            var saved = Snapshot(); saved.currentCaptureJson = saved.previousCaptureJson = null; store.Save(saved);
            string folder = Path.Combine(store.ProfileDirectory(saved.profileId), "history");
            File.WriteAllText(Path.Combine(folder, new string('a',64) + ".json"), "broken");
            var entries = store.ListHistory(saved.profileId, out string warning);
            Assert.That(warning, Does.Contain("1 invalid"));
            Assert.That(entries.Length, Is.EqualTo(1));
            Assert.That(entries[0].slot, Is.EqualTo(2));
            Assert.That(store.LoadHistory(saved.profileId, entries[0]).projectResultJson, Is.EqualTo(saved.projectResultJson));
        }
    }
}
