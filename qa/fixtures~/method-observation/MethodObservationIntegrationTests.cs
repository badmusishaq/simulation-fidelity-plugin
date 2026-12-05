using System;
using System.Reflection;
using NUnit.Framework;
using SimulationFidelity;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.Animations;

public sealed class MethodObservationVictim : MonoBehaviour
{
    public int value = 3;
    public bool allowed = true;
    public void ApplyChange() { if (allowed) { value--; } }
    public void EarlyReturn() { if (allowed) return; value -= 2; }
    public void ThrowOriginal() { throw new InvalidOperationException("Original failure"); }
    public void OnTriggerEnter2D(Collider2D other) { if (allowed) { if (other.tag == "Player") { value--; allowed = false; } } }
    public System.Collections.IEnumerator DeferredChange() { yield return new WaitForSeconds(1); value++; }
    public void Complete() { GetComponent<Animator>().Play("Idle"); }
}

public sealed class MethodObservationIntegrationTests
{
    private Scene scene;
    private MethodObservationVictim victim;
    private GameplayProcedureTrace trace;
    [SetUp] public void Setup()
    {
        scene = EditorSceneManager.NewPreviewScene();
        var item = new GameObject("Victim"); SceneManager.MoveGameObjectToScene(item, scene);
        victim = item.AddComponent<MethodObservationVictim>();
    }
    [TearDown] public void Cleanup() { trace?.Dispose(); trace = null; EditorSceneManager.ClosePreviewScene(scene); }
    private void Start(string method = "ApplyChange")
    {
        var check = new GameplayProcedureTrace.OutcomeCheck { trigger = "Victim method", targetPath = "Victim",
            component = nameof(MethodObservationVictim), member = "value", observedDirection = -1,
            expectationReviewed = true, methodTrigger = typeof(MethodObservationVictim).FullName + "::" + method,
            methodGuard = method == "ApplyChange" || method == "OnTriggerEnter2D" ? "allowed" : null,
            contactTag = method == "OnTriggerEnter2D" ? "Player" : null, seconds = 2 };
        trace = (GameplayProcedureTrace)Activator.CreateInstance(typeof(GameplayProcedureTrace), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[]{scene, new[]{check}, true}, null);
        Invoke("StartEvaluation", "StandaloneWindows64");
    }
    private void Invoke(string method, params object[] arguments) => typeof(GameplayProcedureTrace)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(trace, arguments);
    private GameplayProcedureTrace.Capture Report()
    {
        Invoke("FinishEvaluation");
        return (GameplayProcedureTrace.Capture)typeof(GameplayProcedureTrace).GetField("report", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(trace);
    }
    [Test] public void ActualMethodEntryExitVerifiesAnIndependentDelta()
    {
        Assert.That(ProcedureMethodEvents.IsInstrumented(typeof(MethodObservationVictim)), Is.True);
        Start(); victim.ApplyChange(); var report = Report();
        Assert.That(victim.value, Is.EqualTo(2));
        Assert.That(report.events.Count, Is.EqualTo(2));
        Assert.That(report.outcomes[0].status, Is.EqualTo("pass"));
        Assert.That(report.outcomes[0].observedState, Is.EqualTo("3 → 2"));
        Assert.That(report.procedural.score, Is.EqualTo(1));
    }
    [Test] public void GuardBlockedMethodRemainsUntestedRatherThanFailing()
    {
        Start(); victim.allowed = false; victim.ApplyChange(); var report = Report();
        Assert.That(victim.value, Is.EqualTo(3));
        Assert.That(report.events.Count, Is.EqualTo(1));
        Assert.That(report.outcomes[0].status, Is.EqualTo("untested"));
        Assert.That(report.procedural.HasScore, Is.False);
        Assert.That(report.events[0].detail, Does.Contain("precondition blocked"));
    }
    [Test] public void InstrumentationPreservesEarlyReturnAndThrownException()
    {
        Start("EarlyReturn"); victim.EarlyReturn(); Assert.That(victim.value, Is.EqualTo(3));
        victim.allowed = false; victim.EarlyReturn(); Assert.That(victim.value, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => victim.ThrowOriginal());
        Assert.That(Report().events.Count, Is.EqualTo(3));
    }

    [Test] public void GuardedContactReadsTheGuardBeforeGameplayMutatesIt()
    {
        Start("OnTriggerEnter2D");
        var other = new GameObject("Other"); SceneManager.MoveGameObjectToScene(other, scene);
        other.tag = "Player";
        victim.OnTriggerEnter2D(other.AddComponent<BoxCollider2D>());
        Assert.That(victim.allowed, Is.False);
        Assert.That(Report().outcomes[0].status, Is.EqualTo("pass"));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void GuardedContactRejectsBlockedGuardsAndWrongTags(bool allowed, bool matchingTag)
    {
        Start("OnTriggerEnter2D"); victim.allowed = allowed;
        var other = new GameObject("Other"); SceneManager.MoveGameObjectToScene(other, scene);
        if (matchingTag) other.tag = "Player";
        victim.OnTriggerEnter2D(other.AddComponent<BoxCollider2D>());
        Assert.That(victim.value, Is.EqualTo(3));
        Assert.That(Report().outcomes[0].status, Is.EqualTo("untested"));
    }

    [Test] public void CoroutineHookWaitsForTheResumedMutationAndPreservesYield()
    {
        var check = new GameplayProcedureTrace.OutcomeCheck { trigger = "Coroutine step", targetPath = "Victim",
            component = nameof(MethodObservationVictim), member = "value", observedDirection = 1,
            expectationReviewed = true, methodTrigger = typeof(MethodObservationVictim).FullName + "::DeferredChange#step" };
        trace = (GameplayProcedureTrace)Activator.CreateInstance(typeof(GameplayProcedureTrace), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[]{scene, new[]{check}, true}, null);
        Invoke("StartEvaluation", "StandaloneWindows64");
        var iterator = victim.DeferredChange();
        Assert.That(iterator.MoveNext(), Is.True);
        Assert.That(iterator.Current, Is.TypeOf<WaitForSeconds>());
        Assert.That(Report().outcomes[0].status, Is.EqualTo("untested"));
        Assert.That(iterator.MoveNext(), Is.False);
        Assert.That(victim.value, Is.EqualTo(4));
        Assert.That(Report().outcomes[0].status, Is.EqualTo("pass"));
    }

    [TestCase("if (allowed) { if (other.tag == \"Player\") { value--; } }", true)]
    [TestCase("if (value > 0) { if (other.tag == \"Player\") { value--; } }", false)]
    [TestCase("if (allowed) { Mutate(); if (other.tag == \"Player\") { value--; } }", false)]
    public void GuardedDiscoveryAcceptsOnlyAnUnambiguousBooleanAndTagPrefix(string body, bool supported)
    {
        var type = Type.GetType("SimulationFidelity.InteractionDiscovery, SimulationFidelity.Editor", true);
        var scanner = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[]{new[]{victim.gameObject}}, null);
        string source = "void OnTriggerEnter2D(Collider2D other) { " + body + " }";
        var check = new GameplayProcedureTrace.OutcomeCheck { targetPath = "Victim", member = "value", observedDirection = -1 };
        type.GetMethod("ExtendProcedure", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(scanner,
            new object[]{victim, source, source.IndexOf("value--", StringComparison.Ordinal), check});
        Assert.That(check.expectationReviewed, Is.EqualTo(supported));
        if (supported) { Assert.That(check.contactTag, Is.EqualTo("Player")); Assert.That(check.methodGuard, Is.EqualTo("allowed")); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CounterDeltaCannotPassWhenItsAnimationOrTerminalHandoffIsMissing(bool terminal)
    {
        var check = new GameplayProcedureTrace.OutcomeCheck { trigger = "Hand-off", targetPath = "Victim",
            component = nameof(MethodObservationVictim), member = "value", observedDirection = -1, seconds = 0,
            expectationReviewed = true, methodTrigger = typeof(MethodObservationVictim).FullName + "::ApplyChange",
            animationStates = terminal ? null : "Hop", completionMethod = terminal ? null : typeof(MethodObservationVictim).FullName + "::Completion",
            terminalHandoff = terminal, terminalValue = 2, terminalAnimation = "Dead", terminalDisabledComponent = "MissingReceiver" };
        trace = (GameplayProcedureTrace)Activator.CreateInstance(typeof(GameplayProcedureTrace), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[]{scene, new[]{check}, true}, null);
        Invoke("StartEvaluation", "StandaloneWindows64"); victim.ApplyChange();
        Assert.That(victim.value, Is.EqualTo(2));
        Assert.That(Report().outcomes[0].status, Is.EqualTo("fail"));
    }

    [Test] public void AnimationHandoffRequiresStartThenCallbackThenFinalAnimation()
    {
        string assetPath = "Assets/XFAMHandoff-" + Guid.NewGuid().ToString("N") + ".controller";
        try
        {
            var controller = AnimatorController.CreateAnimatorControllerAtPath(assetPath);
            foreach (string name in new[]{"Idle", "Jump"})
            {
                var clip = new AnimationClip { name = name };
                clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, 0));
                AssetDatabase.AddObjectToAsset(clip, controller);
                controller.layers[0].stateMachine.AddState(name).motion = clip;
            }
            var animator = victim.gameObject.AddComponent<Animator>(); animator.runtimeAnimatorController = controller;
            animator.Rebind(); animator.Update(0);
            var check = new GameplayProcedureTrace.OutcomeCheck { trigger = "Hand-off", targetPath = "Victim",
                component = nameof(MethodObservationVictim), member = "value", observedDirection = -1, seconds = 10,
                expectationReviewed = true, methodTrigger = typeof(MethodObservationVictim).FullName + "::ApplyChange",
                animationStates = "Jump", completionMethod = typeof(MethodObservationVictim).FullName + "::Complete", completionAnimationStates = "Idle" };
            trace = (GameplayProcedureTrace)Activator.CreateInstance(typeof(GameplayProcedureTrace), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[]{scene, new[]{check}, true}, null);
            Invoke("StartEvaluation", "StandaloneWindows64");
            victim.Complete(); // An earlier completion must not satisfy a later attempt.
            victim.ApplyChange();
            Assert.That(Report().outcomes[0].status, Is.EqualTo("untested"));
            animator.Play("Jump"); animator.Update(0); Invoke("SampleOutcomes");
            Assert.That(Report().outcomes[0].status, Is.EqualTo("untested"));
            victim.Complete(); animator.Update(0); Invoke("SampleOutcomes");
            Assert.That(Report().outcomes[0].status, Is.EqualTo("pass"));
            Assert.That(Report().outcomes[0].observedState, Does.Contain("completion callback: True"));
        }
        finally { AssetDatabase.DeleteAsset(assetPath); }
    }

    [Test] public void DisabledCaptureObserverSavesEvidenceAndDetachesMethodHooks()
    {
        Start(); victim.ApplyChange();
        var probe = victim.gameObject.AddComponent<ProjectTimingProbe>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var profileId = "xfam-lifecycle-" + Guid.NewGuid();
        typeof(ProjectTimingProbe).GetField("activeGameplayTrace", flags).SetValue(probe, trace);
        typeof(ProjectTimingProbe).GetField("activeGameplayRun", flags).SetValue(probe, new ProjectTimingProbe.ProjectRun { profileId = profileId });
        try
        {
            // Runtime MonoBehaviours do not receive lifecycle messages in an EditMode preview scene.
            typeof(ProjectTimingProbe).GetMethod("OnDisable", flags).Invoke(probe, null);
            UnityEngine.Object.DestroyImmediate(probe);
            var saved = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(UnityEditor.SessionState.GetString(GameplayProcedureTrace.ReportKey + profileId, ""));
            Assert.That(saved.interruption, Is.Not.Empty);
            Assert.That(saved.outcomes[0].status, Is.EqualTo("pass"));
            var original = (GameplayProcedureTrace.Capture)typeof(GameplayProcedureTrace).GetField("report", flags).GetValue(trace);
            int count = original.events.Count;
            Assert.That(saved.events[0].count, Is.EqualTo(2), "Entry and return are consolidated without losing the observation count.");
            victim.ApplyChange();
            var current = (GameplayProcedureTrace.Capture)typeof(GameplayProcedureTrace).GetField("report", flags).GetValue(trace);
            Assert.That(current.events.Count, Is.EqualTo(count));
        }
        finally
        {
            UnityEditor.SessionState.EraseString(GameplayProcedureTrace.ReportKey + profileId);
            UnityEditor.SessionState.EraseString(GameplayProcedureTrace.PreviousReportKey + profileId);
        }
    }
}
