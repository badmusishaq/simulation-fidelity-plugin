using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    internal sealed class ProcedureAssessmentWindow : EditorWindow
    {
        private GameplayProcedureTrace.Capture capture;
        private Action<GameplayProcedureTrace.Capture> save;
        private int selectedAttempt, selectedOutcome, verdict;
        private string tester = "", notes = "", evidence = "", error;
        private float credit = .5f;
        private Vector2 scroll;
        internal static void Open(GameplayProcedureTrace.Capture capture, Action<GameplayProcedureTrace.Capture> save)
        {
            var window = CreateInstance<ProcedureAssessmentWindow>(); window.titleContent = new GUIContent("Tester assessment");
            window.minSize = new Vector2(480, 440); window.capture = capture; window.save = save; window.Show();
        }
        private void OnGUI()
        {
            if (capture?.attempts == null || capture.attempts.Count == 0 || save == null)
            { EditorGUILayout.HelpBox("Finish a capture first, then reopen tester assessment.", MessageType.Info); return; }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("This is manual evidence. It does not change recorded automatic verdicts or establish automated prerequisite order. Assess only what you actually observed in the selected attempt.", MessageType.Info);
            selectedAttempt = EditorGUILayout.Popup("Capture attempt", selectedAttempt,
                capture.attempts.Select(item => $"Attempt {item.number} · {item.startSeconds:F2}–{item.endSeconds:F2}s").ToArray());
            var attempt = capture.attempts[selectedAttempt];
            var report = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(attempt.evidenceJson);
            var eligible = report.outcomes.Select((item, index) => (item, index)).Where(pair => pair.item.tracking == TrackingMode.Tester &&
                !GameplayProcedureTrace.IsAutomated(pair.item) && !string.IsNullOrWhiteSpace(pair.item.acceptanceCriteria)).ToArray();
            if (eligible.Length == 0)
            {
                EditorGUILayout.HelpBox("No eligible tester-assessment definitions in this attempt. Configure an unsupported behaviour with acceptance criteria and Tracking = Tester, save the profile, then capture it. Automatic verdicts cannot be overwritten.", MessageType.Info);
                EditorGUILayout.EndScrollView(); return;
            }
            selectedOutcome = EditorGUILayout.Popup("Behaviour", Math.Min(selectedOutcome, eligible.Length - 1), eligible.Select(pair => pair.item.description).ToArray());
            var outcome = eligible[selectedOutcome];
            EditorGUILayout.LabelField("Acceptance criteria · " + outcome.item.acceptanceCriteria, EditorStyles.wordWrappedLabel);
            tester = EditorGUILayout.TextField("Tester name (required)", tester);
            verdict = EditorGUILayout.Popup("Tester verdict", verdict, new[]{"Pass", "Partial", "Fail"});
            if (verdict == 1) credit = EditorGUILayout.Slider("Partial credit", credit, .01f, .99f);
            EditorGUILayout.LabelField("Observation notes (required)");
            notes = EditorGUILayout.TextArea(notes, new GUIStyle(EditorStyles.textArea){wordWrap = true}, GUILayout.MinHeight(75));
            evidence = EditorGUILayout.TextField("Evidence reference (optional)", evidence);
            EditorGUILayout.LabelField("Not tested: leave without saving. Previous assessments remain in the audit trail; a failed assessment is retained when scoring this session.", EditorStyles.wordWrappedMiniLabel);
            if (!string.IsNullOrEmpty(error))
            {
                var style = new GUIStyle(EditorStyles.wordWrappedLabel); style.normal.textColor = Color.red;
                EditorGUILayout.LabelField(error, style);
            }
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(tester) || string.IsNullOrWhiteSpace(notes)))
                if (GUILayout.Button("Record tester assessment · manual evidence"))
                    try
                    {
                        save(GameplayProcedureTrace.Assess(capture, attempt.number, outcome.index, tester,
                            new[]{"pass", "partial", "fail"}[verdict], credit, notes, evidence)); Close();
                    }
                    catch (Exception exception) { error = exception.Message; }
        }
    }
}
