using System;
using System.Reflection;
using NUnit.Framework;
using SimulationFidelity;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class MethodObservationVictim : MonoBehaviour
{
    public int value = 3;
    public bool allowed = true;
    public void ApplyChange() { if (allowed) { value--; } }
    public void EarlyReturn() { if (allowed) return; value -= 2; }
    public void ThrowOriginal() { throw new InvalidOperationException("Original failure"); }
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
            methodGuard = method == "ApplyChange" ? "allowed" : null, seconds = 2 };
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
