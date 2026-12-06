#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    [InitializeOnLoad]
    public static class FidelityReportPersistence
    {
        public static string StorageDirectory => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserSettings", "XFAM", "Reports"));
        private static readonly Dictionary<string, StoredFidelityReports> loaded = new Dictionary<string, StoredFidelityReports>();
        private static readonly Dictionary<string, string> statuses = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> lastContents = new Dictionary<string, string>();
        static FidelityReportPersistence() => EditorApplication.quitting += SaveKnownProfiles;
        private static bool MatchesProfile(string json, string id)
        {
            if (string.IsNullOrEmpty(json)) return false;
            try { return JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(json)?.profileId == id; }
            catch (ArgumentException) { return false; }
        }
        private static bool FileBackedCapture(string json) => !string.IsNullOrEmpty(json) &&
            !string.IsNullOrEmpty(JsonUtility.FromJson<GameplayProcedureTrace.Capture>(json)?.scene);
        public static void EnsureLoaded(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId) || loaded.ContainsKey(profileId)) return;
            try
            {
                var stored = new FidelityReportStore(StorageDirectory).Load(profileId, out string warning);
                loaded[profileId] = stored ?? new StoredFidelityReports { profileId = profileId };
                if (stored != null) lastContents[profileId] = Contents(stored);
                statuses[profileId] = warning ?? (stored != null ? "Restored saved report history from this project." : "Report history will be saved automatically in this project.");
                foreach (var pair in new[]{(GameplayProcedureTrace.ReportKey, stored?.currentCaptureJson), (GameplayProcedureTrace.PreviousReportKey, stored?.previousCaptureJson)})
                    if (string.IsNullOrEmpty(SessionState.GetString(pair.Item1 + profileId, "")) && !string.IsNullOrEmpty(pair.Item2))
                        SessionState.SetString(pair.Item1 + profileId, pair.Item2);
                // Migrate the session-only prototype reports while they are still available.
                SaveSession(profileId);
            }
            catch (Exception exception) { loaded[profileId] = new StoredFidelityReports { profileId = profileId }; statuses[profileId] = "XFAM report storage error: " + exception.Message; }
        }
        public static string Status(string profileId) { EnsureLoaded(profileId); return statuses.TryGetValue(profileId, out var status) ? status : ""; }
        public static string Revision(string profileId) { EnsureLoaded(profileId); return loaded.TryGetValue(profileId, out var report) ? report.savedUtc : ""; }
        private static string Contents(StoredFidelityReports stored) => (stored.currentCaptureJson ?? "") + "\n" + (stored.previousCaptureJson ?? "") + "\n" + (stored.projectResultJson ?? "");
        public static string ProjectResult(string profileId)
        {
            EnsureLoaded(profileId);
            string session = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            return MatchesProfile(session, profileId) ? session : loaded.TryGetValue(profileId, out var stored) ? stored.projectResultJson : null;
        }
        public static void SaveSession(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId)) return;
            if (!loaded.ContainsKey(profileId)) { EnsureLoaded(profileId); return; }
            var stored = loaded[profileId];
            string current = SessionState.GetString(GameplayProcedureTrace.ReportKey + profileId, "");
            string previous = SessionState.GetString(GameplayProcedureTrace.PreviousReportKey + profileId, "");
            string context = SessionState.GetString(ProjectTimingProbe.ProjectResultKey, "");
            if (FileBackedCapture(current)) stored.currentCaptureJson = current;
            if (FileBackedCapture(previous)) stored.previousCaptureJson = previous;
            if (MatchesProfile(context, profileId))
            {
                var run = JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(context);
                if (run.result != null && run.weights?.Length == 4) stored.projectResultJson = context;
            }
            if (string.IsNullOrEmpty(stored.currentCaptureJson) && string.IsNullOrEmpty(stored.projectResultJson)) return;
            string contents = Contents(stored);
            if (lastContents.TryGetValue(profileId, out var last) && last == contents) return;
            stored.savedUtc = DateTime.UtcNow.ToString("O");
            try
            {
                new FidelityReportStore(StorageDirectory).Save(stored); lastContents[profileId] = contents;
                if (!statuses.TryGetValue(profileId, out var status) || !status.StartsWith("Restored", StringComparison.Ordinal))
                    statuses[profileId] = "Report history saved locally · UserSettings/XFAM/Reports";
            }
            catch (Exception exception) { statuses[profileId] = "XFAM report storage error: " + exception.Message; Debug.LogError(statuses[profileId]); }
        }
        private static void SaveKnownProfiles()
        {
            foreach (string id in new List<string>(loaded.Keys)) SaveSession(id);
        }
    }
}
#endif
