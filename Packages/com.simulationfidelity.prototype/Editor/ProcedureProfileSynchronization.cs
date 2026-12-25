using System;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        [SerializeField] private ProjectFidelityProfile procedureProfile;
        [SerializeField] private string procedureSavedSnapshot;

        private string ProcedureDraftKey => "XFAM.ProcedureDraft/" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(projectProfile));

        private void PreserveProcedureDraft()
        {
            if (projectProfile == null || !AssetDatabase.Contains(projectProfile)) return;
            SessionState.SetString(ProcedureDraftKey, ProcedureEditsPending ? ProcedureDraftJson : "");
            SessionState.SetString(ProcedureDraftKey + "/baseline", procedureSavedSnapshot ?? "");
        }

        private string ProcedureDraftJson => JsonUtility.ToJson(new ProcedureReplayConfiguration
        { checks = gameplayOutcomes.ToArray(), steps = procedureSteps.ToArray() });

        private static string SavedProcedureJson(ProjectFidelityProfile profile) => JsonUtility.ToJson(new ProcedureReplayConfiguration
        { checks = profile?.gameplayProcedureOutcomes ?? Array.Empty<GameplayProcedureTrace.OutcomeCheck>(),
          steps = profile?.gameplayProcedureReplay ?? Array.Empty<ProjectTimingProbe.ProcedureStep>() });

        private static string NormalizeProcedureJson(string json) => string.IsNullOrEmpty(json) ? json :
            JsonUtility.ToJson(JsonUtility.FromJson<ProcedureReplayConfiguration>(json));

        internal bool ProcedureEditsPending => procedureProfile != null && ProcedureDraftJson != NormalizeProcedureJson(procedureSavedSnapshot);

        internal void SynchronizeProcedureProfile()
        {
            if (procedureProfile != projectProfile || string.IsNullOrEmpty(procedureSavedSnapshot))
            {
                string draft = projectProfile != null && AssetDatabase.Contains(projectProfile) ? SessionState.GetString(ProcedureDraftKey, "") : "";
                string baseline = SessionState.GetString(ProcedureDraftKey + "/baseline", "");
                LoadProcedureProfile();
                if (projectProfile != null && AssetDatabase.Contains(projectProfile))
                {
                    if (!string.IsNullOrEmpty(draft))
                    {
                        var restored = JsonUtility.FromJson<ProcedureReplayConfiguration>(draft);
                        gameplayOutcomes.Clear(); gameplayOutcomes.AddRange(restored.checks);
                        procedureSteps.Clear(); procedureSteps.AddRange(restored.steps);
                        if (!string.IsNullOrEmpty(baseline)) procedureSavedSnapshot = baseline;
                        message = "Restored unsaved procedure edits from this Editor session. Save or discard before capturing.";
                    }
                }
            }
            else if (!ProcedureEditsPending && NormalizeProcedureJson(procedureSavedSnapshot) != SavedProcedureJson(projectProfile))
                LoadProcedureProfile(); // Inspector changes, Undo and external asset edits.
        }

        internal bool SelectProcedureProfile(ProjectFidelityProfile next, Func<int> resolve)
        {
            if (next == projectProfile) return true;
            if (!ResolvePendingProcedureEdits(resolve)) return false;
            projectProfile = next;
            SynchronizeProcedureProfile();
            discoveredProcedureScenePath = null;
            procedureConfiguration = null;
            selectedReportHistoryId = "";
            return true;
        }

        private int ResolveProcedureEdits() => EditorUtility.DisplayDialogComplex("Unsaved XFAM procedure edits",
            $"Save procedure edits to {procedureProfile?.name} before continuing? Discard reloads the saved checks. Cancel keeps your edits and stops this action.",
            "Save", "Cancel", "Discard");

        internal bool ResolvePendingProcedureEdits(Func<int> resolve)
        {
            if (!ProcedureEditsPending) return true;
            int choice = resolve();
            if (choice == 1) return false;
            if (choice == 0) SaveProcedureProfile();
            else LoadProcedureProfile();
            return true;
        }

        internal void LoadProcedureProfile()
        {
            var copy = JsonUtility.FromJson<ProcedureReplayConfiguration>(SavedProcedureJson(projectProfile));
            gameplayOutcomes.Clear(); gameplayOutcomes.AddRange(copy.checks);
            procedureSteps.Clear(); procedureSteps.AddRange(copy.steps);
            procedureProfile = projectProfile;
            procedureSavedSnapshot = ProcedureDraftJson;
            if (projectProfile != null && AssetDatabase.Contains(projectProfile)) SessionState.SetString(ProcedureDraftKey, "");
            procedureConfiguration = null;
        }

        internal void SaveProcedureProfile()
        {
            if (procedureProfile == null) return;
            // Refuse to overwrite Inspector/Undo changes with an older window draft silently.
            if (SavedProcedureJson(procedureProfile) != NormalizeProcedureJson(procedureSavedSnapshot) &&
                !EditorUtility.DisplayDialog("XFAM profile changed", "This profile's saved procedure changed while the window had unsaved edits. Replace the saved procedure with this window's edits?", "Replace", "Cancel"))
                throw new InvalidOperationException("Save cancelled; procedure edits remain in the window.");
            Undo.RecordObject(procedureProfile, "Save gameplay procedure");
            var copy = JsonUtility.FromJson<ProcedureReplayConfiguration>(ProcedureDraftJson);
            bool sceneNeedsSave = ProcedureBindingAuthoring.Persist(procedureProfile, copy.checks, copy.steps);
            gameplayOutcomes.Clear();
            var draft = JsonUtility.FromJson<ProcedureReplayConfiguration>(JsonUtility.ToJson(copy));
            gameplayOutcomes.AddRange(draft.checks);
            procedureSteps.Clear();
            procedureSteps.AddRange(draft.steps);
            procedureProfile.gameplayProcedureOutcomes = copy.checks;
            procedureProfile.gameplayProcedureReplay = copy.steps;
            EditorUtility.SetDirty(procedureProfile);
            AssetDatabase.SaveAssetIfDirty(procedureProfile);
            procedureSavedSnapshot = ProcedureDraftJson;
            if (projectProfile != null && AssetDatabase.Contains(projectProfile)) SessionState.SetString(ProcedureDraftKey, "");
            message = sceneNeedsSave ? "Saved gameplay procedure. Save the scene to persist its binding table." : "Saved gameplay procedure to the selected profile.";
        }
    }
}
