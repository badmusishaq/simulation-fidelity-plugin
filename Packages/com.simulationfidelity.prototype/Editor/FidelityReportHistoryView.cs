using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [SerializeField] private string selectedReportHistoryId = "", comparedReportHistoryId = "";
        [SerializeField] private bool compareReportHistory;
        [NonSerialized] private string historyProfile, historyRevision, historyError;
        private FidelityReportHistoryEntry[] reportHistory = Array.Empty<FidelityReportHistoryEntry>();
        private readonly Dictionary<string, HistoryView> historyViews = new Dictionary<string, HistoryView>();
        private sealed class HistoryView
        {
            internal GameplayProcedureTrace.Capture capture;
            internal ProjectTimingProbe.ProjectRun run;
            internal string savedUtc;
            internal StoredFidelityReports record;
        }
        private void RefreshReportHistory()
        {
            historyViews.Clear(); historyProfile = ProcedureProfileId; historyRevision = FidelityReportPersistence.Revision(historyProfile);
            try
            {
                reportHistory = new FidelityReportStore(FidelityReportPersistence.StorageDirectory).ListHistory(historyProfile, out historyError);
                if (!reportHistory.Any(entry => entry.id == selectedReportHistoryId)) selectedReportHistoryId = "";
                if (!reportHistory.Any(entry => entry.id == comparedReportHistoryId)) comparedReportHistoryId = reportHistory.LastOrDefault()?.id ?? "";
            }
            catch (Exception exception) { reportHistory = Array.Empty<FidelityReportHistoryEntry>(); historyError = exception.Message; selectedReportHistoryId = ""; }
        }
        private string HistoryLabel(FidelityReportHistoryEntry entry) =>
            $"{entry.kind ?? "Editor"} · {FormatLocalReportTime(entry.capturedUtc).Replace('/', '-')} · {Path.GetFileNameWithoutExtension(entry.scene)} · A{entry.automated} M{entry.manual} U{entry.untested}";
        private void DrawReportHistoryControls()
        {
            if (historyProfile != ProcedureProfileId || historyRevision != FidelityReportPersistence.Revision(ProcedureProfileId)) RefreshReportHistory();
            EditorGUILayout.LabelField($"Saved report history ({reportHistory.Length} versions)", EditorStyles.boldLabel);
            var ids = new[]{""}.Concat(reportHistory.Select(entry => entry.id)).ToArray();
            // Unity interprets slashes in popup labels as submenus. Keep dates flat and number revisions.
            var labels = new[]{"Current report (live)"}.Concat(reportHistory.Select((entry, index) => $"{index + 1}. {HistoryLabel(entry)}")).ToArray();
            selectedReportHistoryId = ids[EditorGUILayout.Popup("Report history", Math.Max(0, Array.IndexOf(ids, selectedReportHistoryId)), labels)];
            compareReportHistory = EditorGUILayout.Toggle("Compare saved reports", compareReportHistory);
            if (compareReportHistory)
                comparedReportHistoryId = ids[EditorGUILayout.Popup("Compare with", Math.Max(0, Array.IndexOf(ids, comparedReportHistoryId)), labels)];
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Refresh history")) RefreshReportHistory();
                if (GUILayout.Button(new GUIContent("Open Reports Folder", "Open this profile's saved reports in the file browser.")))
                    try
                    {
                        string folder = new FidelityReportStore(FidelityReportPersistence.StorageDirectory).ProfileDirectory(ProcedureProfileId);
                        Directory.CreateDirectory(folder);
                        string latest = Path.Combine(folder, "latest.json");
                        EditorUtility.RevealInFinder(File.Exists(latest) ? latest : folder);
                    }
                    catch (Exception exception) { historyError = exception.Message; }
            }
            if (!string.IsNullOrEmpty(historyError)) DrawReportText("Report history: " + historyError, true);
            if (GUILayout.Button(new GUIContent("Recalculate scores from saved evidence",
                "Apply current scoring to recorded outcomes. Keeps reset windows, untested coverage and real failures. Does not run gameplay.")))
                WithErrorHandling(() =>
                {
                    var original = ReadGameplayProcedureCapture();
                    if (original == null) throw new InvalidOperationException("No gameplay capture is saved for this profile.");
                    var updated = GameplayCaptureHistory.Recalculate(original);
                    RecordRevision(updated, original, "Recalculated from saved gameplay evidence");
                    SessionState.SetString(GameplayProcedureTrace.PreviousReportKey + ProcedureProfileId, JsonUtility.ToJson(original));
                    SessionState.SetString(GameplayProcedureTrace.ReportKey + ProcedureProfileId, JsonUtility.ToJson(updated));
                    FidelityReportPersistence.SaveSession(ProcedureProfileId);
                    selectedReportHistoryId = "";
                    message = "Scores recalculated from saved evidence. Unverified interaction routes receive zero; coverage labels are unchanged. No new gameplay observations were made.";
                    RefreshReportHistory();
                });
            using(new EditorGUI.DisabledScope(EditorApplication.isPlaying))
            if(GUILayout.Button(new GUIContent("Revalidate configuration and recalculate scores (Edit Mode)",
                "Read the current scene configuration. Archive the original report and retain gameplay evidence. Configuration is explicitly timestamped as a new Edit Mode observation.")))
                WithErrorHandling(()=>
                {
                    var original=ReadGameplayProcedureCapture();if(original==null)throw new InvalidOperationException("No gameplay capture is saved.");
                    original=GameplayCaptureHistory.RecoverArchivedInteractionEvidence(original,ReadGameplayProcedureCapture(previous:true));
                    foreach(var entry in reportHistory.Where(entry=>entry.capturedUtc==original.capturedUtc))
                    {
                        if((original.testerInteractionObservations?.Length??0)>0||(original.testerInteractionRoutes?.Length??0)>0)break;
                        original=GameplayCaptureHistory.RecoverArchivedInteractionEvidence(original,HistorySelection(entry.id,null,null).capture);
                    }
                    var definition=JsonUtility.FromJson<GameplayOutcomeConfiguration>(original.procedureDefinition);
                    if(definition?.checks==null)throw new InvalidOperationException("Saved capture lacks configuration definitions; run a new capture.");
                    var scene=UnityEngine.SceneManagement.SceneManager.GetSceneByPath(original.scene);
                    bool temporary=!scene.IsValid()||!scene.isLoaded;
                    if(temporary)scene=UnityEditor.SceneManagement.EditorSceneManager.OpenScene(original.scene,UnityEditor.SceneManagement.OpenSceneMode.Additive);
                    try
                    {
                        ProcedureConfigurationDiscovery.Populate(scene,definition.checks);
                        var validation=GameplayProcedureTrace.InspectConfiguration(scene,definition.checks,original.editorTarget);
                        var updated=GameplayCaptureHistory.WithConfiguration(original,validation.configurationReport,validation.objectConfigurationReport,
                            "Current scene revalidated in Edit Mode; gameplay observations retained from the original capture, not replayed.");
                        RecordRevision(updated, original, "Revalidated configuration in Edit Mode");
                        SessionState.SetString(GameplayProcedureTrace.PreviousReportKey+ProcedureProfileId,JsonUtility.ToJson(original));
                        SessionState.SetString(GameplayProcedureTrace.ReportKey+ProcedureProfileId,JsonUtility.ToJson(updated));
                        FidelityReportPersistence.SaveSession(ProcedureProfileId);selectedReportHistoryId="";
                        message="Configuration revalidated without scene edits. Original report retained; gameplay evidence unchanged.";RefreshReportHistory();
                    }
                    finally{if(temporary)UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene,true);}
                });
        }
        private static void RecordRevision(GameplayProcedureTrace.Capture updated, GameplayProcedureTrace.Capture original, string reason)
        {
            updated.revisionOf = FidelityReportStore.Hash(JsonUtility.ToJson(original));
            updated.revisionReason = reason;
        }

        private HistoryView HistorySelection(string id, ProjectTimingProbe.ProjectRun currentRun, GameplayProcedureTrace.Capture currentCapture)
        {
            if (string.IsNullOrEmpty(id)) return new HistoryView { run = currentRun, capture = currentCapture };
            if (historyViews.TryGetValue(id, out var cached)) return cached;
            var entry = reportHistory.First(item => item.id == id);
            var saved = new FidelityReportStore(FidelityReportPersistence.StorageDirectory).LoadHistory(ProcedureProfileId, entry);
            return historyViews[id] = new HistoryView { savedUtc = saved.savedUtc, record = saved,
                capture = string.IsNullOrEmpty(saved.currentCaptureJson) ? null : JsonUtility.FromJson<GameplayProcedureTrace.Capture>(saved.currentCaptureJson),
                run = string.IsNullOrEmpty(saved.projectResultJson) ? null : JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(saved.projectResultJson) };
        }
        private void DrawHistoryColumn(string title, HistoryView view)
        {
            if (!string.IsNullOrEmpty(view.record?.reportKind))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandWidth(true)))
                {
                    DrawReportText(title + " · " + view.record.reportKind, false, heading: true);
                    DrawMeasurementManifest(view.record.manifest);
                    DrawArchivedMeasurements(view.record);
                }
                return;
            }
            if (view.record?.savedScores != null)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandWidth(true)))
                {
                    DrawReportText(title, false, heading: true);
                    DrawMeasurementManifest(view.record.manifest);
                    DrawSceneResult(view.record.savedScores, view.record.manifest.weights, "Saved XFAM results", null);
                }
                return;
            }
            if (view.capture != null) { DrawProcedureComparisonColumn(title, view.run, view.capture, includeMeasurements: true); return; }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(Mathf.Max(80, (position.width - 48) / 2))))
            {
                reportTextWidth = Mathf.Max(40, (position.width - 72) / 2);
                DrawReportText(title, false, heading: true);
                DrawReportText("Project measurements only · no procedure capture", false);
                string total = "Pending";
                if (view.run?.result != null && TryWeightedScore(view.run.result.visual, view.run.result.interaction,
                    view.run.result.procedural, view.run.result.performance, view.run.weights, out float score)) total = $"{score * 100:F2}/100";
                DrawReportText("Total XFAM " + total, false); reportTextWidth = 0;
            }
        }
        // Returns true when a saved preview replaces the live report body. Session/latest data are never changed.
        private bool DrawSelectedReportHistory(ProjectTimingProbe.ProjectRun currentRun, GameplayProcedureTrace.Capture currentCapture)
        {
            bool archived = !string.IsNullOrEmpty(selectedReportHistoryId);
            if (!archived && !compareReportHistory) return false;
            try
            {
                var primary = HistorySelection(selectedReportHistoryId, currentRun, currentCapture);
                if (archived)
                {
                    DrawReportText("Read-only saved report · archived " + FormatLocalReportTime(primary.savedUtc), false, heading: true);
                    DrawReportText($"Scene {primary.capture?.scene ?? primary.run?.scenePath} · Target {primary.capture?.editorTarget ?? primary.run?.editorTarget}", false);
                    DrawReportText("Select Current report (live) to return to the latest capture and record assessments.", false);
                }
                if (compareReportHistory)
                {
                    var other = HistorySelection(comparedReportHistoryId, currentRun, currentCapture);
                    using (new EditorGUILayout.HorizontalScope()) { DrawHistoryColumn("Report A", primary); DrawHistoryColumn("Report B", other); }
                    DrawReportText("Totals combine each procedure capture with its saved companion project measurements and weights. These measurements may have been captured separately.", false);
                    if (primary.capture != null && other.capture != null && primary.capture.procedureDefinition != other.capture.procedureDefinition)
                        DrawReportText("Different procedure definitions: coverage denominators and scores are not directly comparable.", false);
                    if ((primary.capture?.scene ?? primary.run?.scenePath) != (other.capture?.scene ?? other.run?.scenePath) ||
                        (primary.capture?.editorTarget ?? primary.run?.editorTarget) != (other.capture?.editorTarget ?? other.run?.editorTarget))
                        DrawReportText("Different scenes or targets: these are separate results.", false);
                    if (primary.run?.weights != null && other.run?.weights != null && !primary.run.weights.SequenceEqual(other.run.weights))
                        DrawReportText("Different XFAM weights: each column uses its own saved weights and measurements.", false);
                }
                if (!archived) return false;
                DrawMeasurementManifest(primary.record?.manifest);
                if (!string.IsNullOrEmpty(primary.record?.reportKind))
                {
                    if (!compareReportHistory) DrawArchivedMeasurements(primary.record);
                    return true;
                }
                DrawGameplayProcedureCapture(primary.capture, readOnly: true);
                if (primary.run?.result != null)
                {
                    var run = primary.run;
                    if (primary.record?.savedScores != null)
                    {
                        DrawSceneResult(primary.record.savedScores, primary.record.manifest.weights, "Saved XFAM results", null);
                        return true;
                    }
                    if (!run.requiresPlayerCapture && primary.capture?.procedural != null &&
                        run.scenePath == primary.capture.scene && run.editorTarget == primary.capture.editorTarget)
                        run.result.procedural = primary.capture.procedural;
                    DrawSceneResult(run.result, run.weights, "Saved XFAM results", null);
                }
                return true;
            }
            catch (Exception exception)
            {
                DrawReportText("Saved report could not be loaded: " + exception.Message + " Refresh history to retry.", true);
                return archived;
            }
        }
    }
}
