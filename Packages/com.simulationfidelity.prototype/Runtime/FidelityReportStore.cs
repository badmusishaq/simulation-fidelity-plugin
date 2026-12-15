#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class StoredFidelityReports
    {
        public string profileId, savedUtc, currentCaptureJson, previousCaptureJson, projectResultJson;
        public MeasurementManifest manifest;
        public string reportKind, evidenceJson;
        public ScoredFidelityReport savedScores;
    }

    // Files contain observations only. Loading never invokes project code or applies scene/profile settings.
    public sealed partial class FidelityReportStore
    {
        [Serializable] private sealed class Document
        {
            public int version = 1;
            public string profileId, payload, checksum;
        }
        private readonly string root;
        public FidelityReportStore(string root) => this.root = Path.GetFullPath(root);
        public string ProfileDirectory(string profileId) => Path.Combine(root, Hash(profileId ?? throw new ArgumentNullException(nameof(profileId))));
        public static string Hash(string value)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }
        private static void Validate(StoredFidelityReports reports, string profileId)
        {
            if (reports == null || reports.profileId != profileId || string.IsNullOrWhiteSpace(profileId))
                throw new InvalidDataException("Stored XFAM profile identity does not match.");
            if (reports.reportKind == "Device" || reports.reportKind == "Render scale")
            {
                if (reports.manifest == null || string.IsNullOrEmpty(reports.evidenceJson)) throw new InvalidDataException("Incomplete measurement record.");
                return;
            }
            if (string.IsNullOrEmpty(reports.currentCaptureJson) && string.IsNullOrEmpty(reports.projectResultJson))
                throw new InvalidDataException("Stored XFAM report contains no capture or project measurements.");
            foreach (string json in new[]{reports.currentCaptureJson, reports.previousCaptureJson})
                if (!string.IsNullOrEmpty(json))
                {
                    var capture = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(json);
                    if (capture == null || string.IsNullOrEmpty(capture.scene) || !DateTime.TryParse(capture.capturedUtc, out _) || capture.outcomes == null)
                        throw new InvalidDataException("Stored XFAM capture is incomplete.");
                }
            if (!string.IsNullOrEmpty(reports.projectResultJson))
            {
                var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(reports.projectResultJson);
                if (run == null || run.profileId != profileId || run.result == null || run.weights == null || run.weights.Length != 4)
                    throw new InvalidDataException("Stored XFAM project measurements or weights are incomplete.");
            }
        }
        private StoredFidelityReports Read(string path, string profileId)
        {
            var document = JsonUtility.FromJson<Document>(File.ReadAllText(path, Encoding.UTF8));
            if (document == null || document.version != 1 || document.profileId != profileId || string.IsNullOrEmpty(document.payload) ||
                document.checksum != Hash(document.payload)) throw new InvalidDataException("Stored XFAM report version, identity or checksum is invalid.");
            var reports = JsonUtility.FromJson<StoredFidelityReports>(document.payload);
            Validate(reports, profileId); return reports;
        }
        public StoredFidelityReports Load(string profileId, out string warning)
        {
            warning = null;
            string path = Path.Combine(ProfileDirectory(profileId), "latest.json");
            if (!File.Exists(path) && !File.Exists(path + ".backup")) return null;
            try { return Read(path, profileId); }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is ArgumentException || exception is UnauthorizedAccessException)
            {
                warning = "Latest XFAM report could not be read: " + exception.Message;
                try { var restored = Read(path + ".backup", profileId); warning += " Restored the previous valid backup."; return restored; }
                catch (Exception backup) when (backup is IOException || backup is InvalidDataException || backup is ArgumentException || backup is UnauthorizedAccessException)
                { warning += " No valid backup is available. Existing session evidence has not been replaced."; return null; }
            }
        }
        private static void WriteNew(string path, string json)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            byte[] bytes = Encoding.UTF8.GetBytes(json); stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
        }
        public void Save(StoredFidelityReports reports, bool archiveOnly = false)
        {
            Validate(reports, reports?.profileId);
            string payload = JsonUtility.ToJson(reports);
            var document = new Document { profileId = reports.profileId, payload = payload, checksum = Hash(payload) };
            string json = JsonUtility.ToJson(document, true), directory = ProfileDirectory(reports.profileId);
            Directory.CreateDirectory(directory); Directory.CreateDirectory(Path.Combine(directory, "history"));
            string archive = Path.Combine(directory, "history", document.checksum + ".json");
            if (!File.Exists(archive)) WriteNew(archive, json);
            if (archiveOnly) return;
            string path = Path.Combine(directory, "latest.json"), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteNew(temporary, json);
                if (File.Exists(path))
                {
                    try
                    {
                        var existing = JsonUtility.FromJson<Document>(File.ReadAllText(path, Encoding.UTF8));
                        if (existing != null && existing.version > 1) throw new NotSupportedException("This XFAM report was written by a newer schema. It has not been overwritten.");
                    }
                    catch (ArgumentException) { /* A corrupt latest file can be repaired while preserving its valid backup. */ }
                    bool validLatest;
                    try { Read(path, reports.profileId); validLatest = true; }
                    catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is ArgumentException) { validLatest = false; }
                    File.Replace(temporary, path, validLatest ? path + ".backup" : null);
                }
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
#endif
