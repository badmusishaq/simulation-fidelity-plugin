using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    internal sealed class ProcedureTrackingWindow : EditorWindow
    {
        private GameplayProcedureTrace.OutcomeCheck[] checks;
        private Action<GameplayProcedureTrace.OutcomeCheck[]> save;
        private string scenePath;
        private int selected;
        private Vector2 scroll;
        private int draftSelection = -1;
        private string approver, requirement;
        private bool verifyThreshold, useConfiguredVerification;
        private int approvedThreshold;
        internal static void Open(GameplayProcedureTrace.OutcomeCheck[] source, string scene, Action<GameplayProcedureTrace.OutcomeCheck[]> save)
        {
            var window = CreateInstance<ProcedureTrackingWindow>();
            window.titleContent = new GUIContent("Procedure tracking"); window.minSize = new Vector2(480, 420);
            window.checks = source.Select(item => JsonUtility.FromJson<GameplayProcedureTrace.OutcomeCheck>(JsonUtility.ToJson(item))).ToArray();
            window.selected = Math.Max(0, Array.FindIndex(source, item => item.tracking != TrackingMode.Automatic || !item.expectationReviewed));
            window.scenePath = scene; window.save = save; window.Show();
        }
        private void DrawDesignApproval(GameplayProcedureTrace.OutcomeCheck check)
        {
            var approval = check.approvedRequirement;
            if (draftSelection != selected)
            {
                draftSelection = selected;
                approver = approval?.approvedBy ?? "";
                requirement = approval?.criteria ?? "";
                verifyThreshold = approval?.verifyRepetitionThreshold ?? false;
                useConfiguredVerification = approval?.useConfiguredVerification ?? false;
                approvedThreshold = approval?.repetitionThreshold ?? 0;
            }
            EditorGUILayout.LabelField("Design requirement", EditorStyles.boldLabel);
            if (approval?.IsApproved == true)
                EditorGUILayout.LabelField($"Approved by {approval.approvedBy} · {approval.approvedUtc}", EditorStyles.wordWrappedLabel);
            approver = EditorGUILayout.TextField("Approver name", approver);
            requirement = EditorGUILayout.TextField("Design criteria", requirement);
            bool repetition = check.repetition?.enabled == true;
            if (repetition)
            {
                verifyThreshold = EditorGUILayout.Toggle("Verify design threshold", verifyThreshold);
                if (verifyThreshold) approvedThreshold = EditorGUILayout.IntField("Approved threshold", approvedThreshold);
            }
            bool configured = check.tracking == TrackingMode.NoCode || check.tracking == TrackingMode.Tester;
            if (configured)
                useConfiguredVerification = EditorGUILayout.Toggle("Use configured verification", useConfiguredVerification);
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(approver) || string.IsNullOrWhiteSpace(requirement)))
                if (GUILayout.Button("Approve design requirement"))
                    check.approvedRequirement = new ProcedureRequirementApproval
                    {
                        approvedBy = approver.Trim(), criteria = requirement.Trim(), approvedUtc = DateTime.UtcNow.ToString("O"),
                        verifyRepetitionThreshold = repetition && verifyThreshold, repetitionThreshold = approvedThreshold,
                        useConfiguredVerification = configured && useConfiguredVerification
                    };
            if (approval != null && GUILayout.Button("Remove design approval")) check.approvedRequirement = null;
        }

        private void OnGUI()
        {
            if (checks == null || checks.Length == 0 || save == null) { EditorGUILayout.HelpBox("Refresh discovery in XFAM, then reopen this window.", MessageType.Info); return; }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            selected = EditorGUILayout.Popup("Discovered behaviour", selected, checks.Select(item => item.discoveryId ?? $"{item.targetPath} · {item.component}.{item.member}").ToArray());
            var check = checks[selected];
            EditorGUILayout.LabelField(check.sourceEvidence ?? "User-defined check", EditorStyles.wordWrappedLabel);
            check.tracking = (TrackingMode)EditorGUILayout.EnumPopup("Tracking", check.tracking);
            EditorGUILayout.HelpBox("No-code tracking verifies the state you specify. It does not automatically prove the entire discovered callback. Tester assessment stays labelled as manual evidence and cannot replace an automatic verdict.", MessageType.Info);
            EditorGUILayout.LabelField("Acceptance criteria (required)");
            check.acceptanceCriteria = EditorGUILayout.TextArea(check.acceptanceCriteria ?? "", new GUIStyle(EditorStyles.textArea){wordWrap = true}, GUILayout.MinHeight(55));
            if (check.tracking == TrackingMode.NoCode)
            {
                var scene = SceneManager.GetSceneByPath(scenePath);
                var current = scene.IsValid() && scene.isLoaded ? ProcedureBindingAuthoring.Resolve(scene, check.targetBinding, check.targetPath) : null;
                var target = (GameObject)EditorGUILayout.ObjectField("Scene object", current, typeof(GameObject), true);
                if (target != null && target.scene.path == scenePath)
                {
                    if (target != current) check.targetBinding = ProcedureBindingAuthoring.Id(target);
                    check.targetPath = AnimationUtility.CalculateTransformPath(target.transform, null);
                }
                else if (target != null) EditorGUILayout.HelpBox("Choose an object in the profile's scene.", MessageType.Warning);
                check.targetBinding = EditorGUILayout.TextField("Target binding ID", check.targetBinding);
                check.noCodeState = (NoCodeState)EditorGUILayout.EnumPopup("State to verify", check.noCodeState);
                if (target != null && target.scene.path == scenePath)
                {
                    var components = target.GetComponents<Component>().Where(item => item != null).ToArray();
                    var names = components.Select(item => item.GetType().FullName).ToArray();
                    int index = Math.Max(0, Array.FindIndex(names, name => name == check.component || name.EndsWith("." + check.component, StringComparison.Ordinal)));
                    index = EditorGUILayout.Popup("Component", index, names); check.component = names[index];
                    if (check.noCodeState == NoCodeState.BooleanField || check.noCodeState == NoCodeState.IntegerEquals ||
                        check.noCodeState == NoCodeState.IntegerAtLeast || check.noCodeState == NoCodeState.IntegerAtMost)
                    {
                        Type type = check.noCodeState == NoCodeState.BooleanField ? typeof(bool) : typeof(int);
                        var fields = components[index].GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            .Where(item => item.FieldType == type).Select(item => item.Name).ToArray();
                        if (fields.Length == 0) EditorGUILayout.HelpBox("This component has no supported fields of that type.", MessageType.Warning);
                        else check.member = fields[EditorGUILayout.Popup("Field", Math.Max(0, Array.IndexOf(fields, check.member)), fields)];
                    }
                }
                if (check.noCodeState == NoCodeState.AnimatorState) check.member = EditorGUILayout.TextField("Animator state name", check.member);
                else if (check.noCodeState == NoCodeState.BooleanField || check.noCodeState == NoCodeState.ObjectActive || check.noCodeState == NoCodeState.ComponentEnabled)
                    check.expected = EditorGUILayout.Toggle("Expected state", check.expected);
                else check.expectedNumber = EditorGUILayout.IntField("Expected number", check.expectedNumber);
                check.observeAtCaptureStart = EditorGUILayout.Toggle("Start window at capture start", check.observeAtCaptureStart);
                if (!check.observeAtCaptureStart)
                {
                    check.triggerBinding = EditorGUILayout.TextField("Trigger binding ID", check.triggerBinding);
                    if (!string.IsNullOrEmpty(check.triggerBinding))
                        check.triggerMember = EditorGUILayout.TextField("Trigger member", check.triggerMember);
                    var events = checks.Where(item => item.tracking == TrackingMode.Automatic && item.expectationReviewed).Select(item => item.trigger).Distinct().ToArray();
                    if (events.Length == 0) EditorGUILayout.HelpBox("No supported trigger event is available. Use capture start or keep this untested.", MessageType.Warning);
                    else if (string.IsNullOrEmpty(check.triggerBinding))
                    {
                        string trigger = events[EditorGUILayout.Popup("Observed trigger", Math.Max(0, Array.IndexOf(events, check.trigger)), events)];
                        if (check.trigger != trigger)
                        {
                            check.triggerBinding = null;
                            check.triggerMember = null;
                            check.trigger = trigger;
                        }
                    }
                }
                check.seconds = EditorGUILayout.Slider("Window (seconds)", check.seconds, 0, 120);
                check.holdForWindow = EditorGUILayout.Toggle("Hold throughout window", check.holdForWindow);
                check.expectationReviewed = EditorGUILayout.Toggle("Enable reviewed state check", check.expectationReviewed);
                check.observedDirection = 0;
                check.repetition = null;
                check.contactTag = null; check.methodTrigger = null; check.methodGuard = null;
                check.animationStates = null; check.completionMethod = null; check.completionAnimationStates = null; check.terminalHandoff = false;
                check.participants = new[]{new GameplayProcedureTrace.Participant { path = check.targetPath, binding = check.targetBinding,
                    requiredComponents = check.noCodeState == NoCodeState.ObjectActive ? "" : check.component }};
            }
            DrawDesignApproval(check);
            if (check.tracking == TrackingMode.NeedsReview) EditorGUILayout.HelpBox("This candidate stays in untested coverage until tracking or a tester assessment is configured.", MessageType.Info);
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(check.tracking == TrackingMode.NoCode && (!check.expectationReviewed || string.IsNullOrWhiteSpace(check.acceptanceCriteria)) ||
                check.tracking == TrackingMode.Tester && string.IsNullOrWhiteSpace(check.acceptanceCriteria)))
                if (GUILayout.Button("Save tracking to profile")) { save(checks); Close(); }
        }
    }
}
