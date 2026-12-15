#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed class FidelityReportHistoryEntry
    {
        public string id, source, scene, target, capturedUtc, savedUtc, kind;
        public int slot, automated, manual, untested;
        public float proceduralScore;
        public bool hasProceduralScore;
    }

    public sealed partial class FidelityReportStore
    {
        private static string SelectedCapture(StoredFidelityReports reports, int slot) => slot == 0 ? reports.currentCaptureJson : slot == 1 ? reports.previousCaptureJson : null;
        private static string EntryIdentity(StoredFidelityReports reports, int slot) => slot == 3 ? Hash(JsonUtility.ToJson(reports)) : Hash((SelectedCapture(reports, slot) ?? "") + "\n" + (reports.projectResultJson ?? ""));
        public FidelityReportHistoryEntry[] ListHistory(string profileId, out string warning)
        {
            warning = null;
            string directory = ProfileDirectory(profileId), history = Path.Combine(directory, "history");
            if (!Directory.Exists(directory)) return Array.Empty<FidelityReportHistoryEntry>();
            var sources = new List<string>();
            if (Directory.Exists(history)) sources.AddRange(Directory.GetFiles(history, "*.json").Select(path => "history/" + Path.GetFileName(path)));
            sources.Add("latest.json"); sources.Add("latest.json.backup");
            var entries = new Dictionary<string, FidelityReportHistoryEntry>();
            int rejected = 0;
            foreach (string source in sources)
            {
                string path = Path.Combine(directory, source);
                if (!File.Exists(path)) continue;
                try
                {
                    var reports = Read(path, profileId);
                    foreach (int slot in string.IsNullOrEmpty(reports.reportKind) ? new[]{0, 1, 2} : new[]{3})
                    {
                        string json = SelectedCapture(reports, slot);
                        if (slot < 2 && string.IsNullOrEmpty(json)) continue;
                        if (slot == 2 && (!string.IsNullOrEmpty(reports.currentCaptureJson) || string.IsNullOrEmpty(reports.projectResultJson))) continue;
                        string id = EntryIdentity(reports, slot);
                        if (entries.ContainsKey(id)) continue;
                        var capture = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<GameplayProcedureTrace.Capture>(json);
                        var run = string.IsNullOrEmpty(reports.projectResultJson) ? null : JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(reports.projectResultJson);
                        var coverage = capture == null ? (automated: 0, manual: 0, untested: 0) : GameplayProcedureTrace.Coverage(capture);
                        entries[id] = new FidelityReportHistoryEntry { id = id, source = source, slot = slot, savedUtc = reports.savedUtc,
                            kind = slot == 3 ? reports.reportKind : string.IsNullOrEmpty(capture?.revisionOf) ? "Editor" : "Editor revision", capturedUtc = capture?.capturedUtc ?? run?.result?.capturedUtc ?? reports.manifest?.measurementUtc, scene = capture?.scene ?? run?.scenePath ?? reports.manifest?.scene,
                            target = capture?.editorTarget ?? run?.editorTarget, automated = coverage.automated, manual = coverage.manual, untested = coverage.untested,
                            hasProceduralScore = capture?.procedural?.HasScore == true, proceduralScore = capture?.procedural?.score ?? 0 };
                    }
                }
                catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is ArgumentException || exception is UnauthorizedAccessException)
                { rejected++; }
            }
            if (rejected > 0) warning = $"{rejected} invalid or unreadable saved report document(s) were excluded. Existing reports were not changed.";
            return entries.Values.OrderByDescending(entry => entry.capturedUtc, StringComparer.Ordinal)
                .ThenByDescending(entry => entry.savedUtc, StringComparer.Ordinal).ThenBy(entry => entry.id, StringComparer.Ordinal).ToArray();
        }

        // Loading is a read-only preview. It does not replace latest, session evidence or profile configuration.
        public StoredFidelityReports LoadHistory(string profileId, FidelityReportHistoryEntry entry)
        {
            if (entry == null || entry.slot < 0 || entry.slot > 3 || string.IsNullOrEmpty(entry.source)) throw new ArgumentException("Choose a saved report.");
            bool archive = entry.source.StartsWith("history/", StringComparison.Ordinal) && entry.source.Length == 13 + 64 &&
                entry.source.EndsWith(".json", StringComparison.Ordinal) && entry.source.Substring(8, 64).All(character => "0123456789abcdef".Contains(character));
            if (!archive && entry.source != "latest.json" && entry.source != "latest.json.backup") throw new ArgumentException("Invalid report history location.");
            var reports = Read(Path.Combine(ProfileDirectory(profileId), entry.source), profileId);
            if (EntryIdentity(reports, entry.slot) != entry.id) throw new InvalidDataException("This saved report changed. Refresh report history and select it again.");
            if (entry.slot == 3) return reports;
            return new StoredFidelityReports { manifest = entry.slot == 1 ? null : reports.manifest, savedScores = entry.slot == 1 ? null : reports.savedScores, profileId = profileId, savedUtc = reports.savedUtc,
                currentCaptureJson = SelectedCapture(reports, entry.slot), projectResultJson = reports.projectResultJson };
        }
    }
}
#endif
