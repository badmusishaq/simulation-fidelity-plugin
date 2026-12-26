using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public sealed class ProcedureProfileSynchronizationTests
    {
        FidelityWindow window;
        ProjectFidelityProfile first, second;
        static readonly BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        List<GameplayProcedureTrace.OutcomeCheck> Draft => (List<GameplayProcedureTrace.OutcomeCheck>)typeof(FidelityWindow).GetField("gameplayOutcomes", Fields).GetValue(window);
        [SetUp] public void SetUp()
        {
            window = ScriptableObject.CreateInstance<FidelityWindow>();
            first = ScriptableObject.CreateInstance<ProjectFidelityProfile>();
            second = ScriptableObject.CreateInstance<ProjectFidelityProfile>();
            first.gameplayProcedureOutcomes = new[] { new GameplayProcedureTrace.OutcomeCheck { trigger = "first", targetPath = "Door", member = "isLocked" } };
            second.gameplayProcedureOutcomes = new[] { new GameplayProcedureTrace.OutcomeCheck { trigger = "second" } };
            window.SelectProcedureProfile(first, () => 1);
        }
        [TearDown] public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(window);
            UnityEngine.Object.DestroyImmediate(first);
            UnityEngine.Object.DestroyImmediate(second);
        }
        [TestCase(0, false)]
        [TestCase(30, true)]
        [TestCase(599, true)]
        [TestCase(600, false)]
        [TestCase(3600, false)]
        public void PerformanceWarningUsesRecordedWindow(int intervals, bool warn) =>
            Assert.That(FidelityWindow.ShortWindow(intervals), Is.EqualTo(warn));

        [Test] public void FinishedGameplayOpensLiveGameplayEvenAfterProbeClearsActiveFlag()
        {
            string request = SessionState.GetString(ProjectTimingProbe.ProjectRunKey, "");
            string progress = SessionState.GetString(ProjectTimingProbe.ProgressKey, "");
            bool active = SessionState.GetBool(GameplayProcedureTrace.ActiveKey, false);
            bool finish = SessionState.GetBool(GameplayProcedureTrace.FinishKey, false);
            try
            {
                SessionState.SetString(ProjectTimingProbe.ProjectRunKey,
                    JsonUtility.ToJson(new ProjectTimingProbe.ProjectRun { captureGameplayProcedure = true }));
                SessionState.SetBool(GameplayProcedureTrace.ActiveKey, false);
                SessionState.SetBool(GameplayProcedureTrace.FinishKey, true);
                var history = typeof(FidelityWindow).GetField("selectedReportHistoryId", Fields);
                history.SetValue(window, "previous");
                typeof(FidelityWindow).GetMethod("CompleteProjectRun", Fields).Invoke(window, null);
                Assert.That(typeof(FidelityWindow).GetField("projectTab", Fields).GetValue(window).ToString(), Is.EqualTo("Report"));
                Assert.That(typeof(FidelityWindow).GetField("reportSource", Fields).GetValue(window).ToString(), Is.EqualTo("Gameplay"));
                Assert.That(history.GetValue(window), Is.EqualTo(""));
            }
            finally
            {
                SessionState.SetString(ProjectTimingProbe.ProjectRunKey, request);
                SessionState.SetString(ProjectTimingProbe.ProgressKey, progress);
                SessionState.SetBool(GameplayProcedureTrace.ActiveKey, active);
                SessionState.SetBool(GameplayProcedureTrace.FinishKey, finish);
            }
        }
        [Test] public void SelectionLoadsSavedChecksWithoutSharingReferences()
        {
            Assert.That(Draft[0].trigger, Is.EqualTo("first"));
            Draft[0].member = "changed";
            Assert.That(first.gameplayProcedureOutcomes[0].member, Is.EqualTo("isLocked"));
            Assert.That(window.ProcedureEditsPending, Is.True);
        }
        [Test] public void CancelKeepsProfileAndUnsavedDraft()
        {
            Draft[0].trigger = "edited";
            Assert.That(window.SelectProcedureProfile(second, () => 1), Is.False);
            Assert.That(Draft[0].trigger, Is.EqualTo("edited"));
            Assert.That(window.ProcedureEditsPending, Is.True);
        }
        [Test] public void DiscardLoadsSelectedProfileAndLeavesOldAssetUnchanged()
        {
            Draft[0].trigger = "edited";
            Assert.That(window.SelectProcedureProfile(second, () => 2), Is.True);
            Assert.That(Draft[0].trigger, Is.EqualTo("second"));
            Assert.That(first.gameplayProcedureOutcomes[0].trigger, Is.EqualTo("first"));
            Assert.That(window.ProcedureEditsPending, Is.False);
        }
        [Test] public void SaveBeforeSwitchWritesOnlyPreviousProfile()
        {
            Draft[0].trigger = "saved edit";
            window.SelectProcedureProfile(second, () => 0);
            Assert.That(first.gameplayProcedureOutcomes[0].trigger, Is.EqualTo("saved edit"));
            Assert.That(second.gameplayProcedureOutcomes[0].trigger, Is.EqualTo("second"));
            Assert.That(Draft[0].trigger, Is.EqualTo("second"));
        }
        [Test] public void CleanDraftFollowsInspectorOrUndoChanges()
        {
            first.gameplayProcedureOutcomes[0].trigger = "external";
            window.SynchronizeProcedureProfile();
            Assert.That(Draft[0].trigger, Is.EqualTo("external"));
            Assert.That(window.ProcedureEditsPending, Is.False);
        }
        [Test] public void ExternalChangesCannotSilentlyReplaceUnsavedDraft()
        {
            Draft[0].trigger = "local";
            first.gameplayProcedureOutcomes[0].trigger = "external";
            window.SynchronizeProcedureProfile();
            Assert.That(Draft[0].trigger, Is.EqualTo("local"));
            Assert.That(window.ProcedureEditsPending, Is.True);
        }
        [Test] public void ClearingProfileClearsChecksAndDoesNotReusePreviousRules()
        {
            window.SelectProcedureProfile(null, () => 2);
            Assert.That(Draft, Is.Empty);
        }
        [Test] public void AddedSerializedFieldsDoNotCreateFalseUnsavedEditsAfterReload()
        {
            var field = typeof(FidelityWindow).GetField("procedureSavedSnapshot", Fields);
            string oldSchema = ((string)field.GetValue(window)).Replace("\"requireTransition\":false,", "");
            field.SetValue(window, oldSchema);
            Assert.That(window.ProcedureEditsPending, Is.False);
        }
        [Test] public void CaptureResolutionCancelRetainsEditsAndDiscardRestoresSavedRules()
        {
            Draft[0].trigger = "local";
            Assert.That(window.ResolvePendingProcedureEdits(() => 1), Is.False);
            Assert.That(Draft[0].trigger, Is.EqualTo("local"));
            Assert.That(window.ResolvePendingProcedureEdits(() => 2), Is.True);
            Assert.That(Draft[0].trigger, Is.EqualTo("first"));
        }
    }
}
