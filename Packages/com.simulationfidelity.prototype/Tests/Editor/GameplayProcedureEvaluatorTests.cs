using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SimulationFidelity.Tests
{
    public sealed class ProcedureTestSignals : MonoBehaviour
    {
        public UnityEvent first = new UnityEvent();
        public UnityEvent second = new UnityEvent();
        public bool ready;
        public int counter;
        public void ApplyCounterChange() { if (ready) { counter--; } }
        public void Receive() { }
    }

    public sealed class GameplayProcedureEvaluatorTests
    {
        private Scene scene;
        private ProcedureTestSignals signals;
        private GameplayProcedureTrace trace;

        [SetUp]
        public void Setup()
        {
            scene = EditorSceneManager.NewPreviewScene();
            var item = new GameObject("Signals");
            SceneManager.MoveGameObjectToScene(item, scene);
            signals = item.AddComponent<ProcedureTestSignals>();
            UnityEditor.Events.UnityEventTools.AddPersistentListener(signals.first, signals.Receive);
            UnityEditor.Events.UnityEventTools.AddPersistentListener(signals.second, signals.Receive);
        }

        [TearDown]
        public void Cleanup()
        {
            trace?.Dispose();
            trace = null;
            if (scene.IsValid() && scene.isLoaded)
                EditorSceneManager.ClosePreviewScene(scene);
        }

        private GameplayProcedureTrace.OutcomeCheck Check(string signal, string id = null, string prerequisite = null) =>
            new GameplayProcedureTrace.OutcomeCheck
            {
                trigger = $"Signals · ProcedureTestSignals.{signal}", targetPath = "Signals",
                component = nameof(ProcedureTestSignals), member = "ready", expected = true,
                seconds = 0, stepId = id, prerequisites = prerequisite
            };

        private void Start(params GameplayProcedureTrace.OutcomeCheck[] checks)
        {
            trace = (GameplayProcedureTrace)Activator.CreateInstance(typeof(GameplayProcedureTrace),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { scene, checks, true }, null);
            Call("StartEvaluation", "StandaloneWindows64");
        }

        private void Call(string method, params object[] args) =>
            typeof(GameplayProcedureTrace).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(trace, args);

        private GameplayProcedureTrace.Capture Finish()
        {
            Call("FinishEvaluation");
            return (GameplayProcedureTrace.Capture)typeof(GameplayProcedureTrace)
                .GetField("report", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(trace);
        }

        [Test]
        public void OrderedTriggersReceiveFullExecutionCredit()
        {
            Start(Check("first", "first"), Check("second", "second", "first"));
            signals.ready = true;
            signals.first.Invoke();
            signals.second.Invoke();
            var report = Finish();
            Assert.That(report.outcomes.TrueForAll(outcome => outcome.status == "pass"), Is.True);
            Assert.That(report.orderViolations, Is.Zero);
            Assert.That(report.procedural.score, Is.EqualTo(1f));
        }

        [Test]
        public void DependentTriggerBeforePrerequisiteFails()
        {
            Start(Check("first", "first"), Check("second", "second", "first"));
            signals.ready = true;
            signals.second.Invoke();
            var report = Finish();
            Assert.That(report.outcomes[1].status, Is.EqualTo("fail"));
            Assert.That(report.orderViolations, Is.EqualTo(1));
        }

        [Test]
        public void FieldOnlyObservationCannotEarnExecutionCredit()
        {
            var check = Check("unsupported");
            check.member = "counter";
            check.observedDirection = 1;
            Start(check);
            signals.counter++;
            Call("SampleOutcomes");
            var report = Finish();
            Assert.That(report.outcomes[0].status, Is.EqualTo("untested"));
            Assert.That(report.procedural.HasScore, Is.False);
            Assert.That(report.events.Count, Is.EqualTo(1));
            Assert.That(report.connections[report.events[0].connection].kind, Is.EqualTo("Diagnostic field observation"));
        }

        [TestCase(true, "pass")]
        [TestCase(false, "fail")]
        public void ContactRequiresAnIndependentFieldOutcome(bool changeField, string expectedStatus)
        {
            signals.gameObject.AddComponent<BoxCollider2D>();
            var check = Check("contact");
            check.member = "counter";
            check.observedDirection = 1;
            check.expectationReviewed = true;
            check.contactTag = "Untagged";
            Start(check);
            var probe = signals.GetComponent<ProcedureContactObserver2D>();
            var callback = (Action<Collider2D>)typeof(ProcedureContactObserver2D).GetField("entered", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(probe);
            var other = new GameObject("Contact target");
            SceneManager.MoveGameObjectToScene(other, scene);
            if (changeField) signals.counter++;
            callback(other.AddComponent<BoxCollider2D>());
            Call("SampleOutcomes");
            var report = Finish();
            Assert.That(report.outcomes[0].status, Is.EqualTo(expectedStatus));
            Assert.That(report.events.Count, Is.EqualTo(1));
            Assert.That(report.connections[report.events[0].connection].kind, Is.EqualTo("2D trigger contact"));
            trace.Dispose();
            Assert.That(signals.GetComponent<ProcedureContactObserver2D>(), Is.Null);
        }

        [Test]
        public void WrongContactTagCannotVerifyAnOutcome()
        {
            signals.gameObject.AddComponent<BoxCollider2D>();
            var check = Check("contact");
            check.member = "counter"; check.observedDirection = 1;
            check.expectationReviewed = true; check.contactTag = "Player";
            Start(check);
            var probe = signals.GetComponent<ProcedureContactObserver2D>();
            var callback = (Action<Collider2D>)typeof(ProcedureContactObserver2D).GetField("entered", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(probe);
            signals.counter++;
            callback(signals.GetComponent<Collider2D>());
            Call("SampleOutcomes");
            var report = Finish();
            Assert.That(report.outcomes[0].status, Is.EqualTo("untested"));
            Assert.That(report.events, Is.Empty);
        }

        [TestCase("void OnTriggerEnter2D(Collider2D other) { if (other.tag == \"Player\") { counter++; } }", "Player")]
        [TestCase("void OnTriggerEnter2D(Collider2D other) { counter++; }", null)]
        [TestCase("void OnTriggerEnter2D(Collider2D other) { if (other.tag == \"Player\") { if (ready) { counter++; } } }", null)]
        public void DiscoveryOnlySupportsAnUnambiguousTagGuard(string source, string expectedTag)
        {
            var type = Type.GetType("SimulationFidelity.InteractionDiscovery, SimulationFidelity.Editor", true);
            var scanner = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { Array.Empty<GameObject>() }, null);
            var result = ((string tag, string body))type.GetMethod("SimpleTrigger2D", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(scanner, new object[] { signals, source });
            Assert.That(result.tag, Is.EqualTo(expectedTag));
        }

        [TestCase("void ApplyCounterChange() { if (ready) { counter--; } }", "ready", true)]
        [TestCase("void ApplyCounterChange() { counter--; }", null, true)]
        [TestCase("void ApplyCounterChange() { if (counter > 0) { counter--; } }", null, false)]
        [TestCase("void ApplyCounterChange() { Receive(); counter--; }", null, false)]
        public void MethodDiscoveryRequiresAnUnambiguousMutationPrecondition(string source, string guard, bool supported)
        {
            var type = Type.GetType("SimulationFidelity.InteractionDiscovery, SimulationFidelity.Editor", true);
            var result = ((string name, string guard, bool negated))type.GetMethod("DirectMutationMethod", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { typeof(ProcedureTestSignals), source, source.IndexOf("counter--", StringComparison.Ordinal) });
            Assert.That(result.name != null, Is.EqualTo(supported));
            Assert.That(result.guard, Is.EqualTo(guard));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FailedFoldoutStyleRemainsRedAndCanMeasureWrappedText(bool darkSkin)
        {
            var type = Type.GetType("SimulationFidelity.FidelityWindow, SimulationFidelity.Editor", true);
            var style = (GUIStyle)type.GetMethod("CreateFailureStyle", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { UnityEditor.EditorGUIUtility.GetBuiltinSkin(UnityEditor.EditorSkin.Inspector).label, darkSkin });
            foreach (var state in new[] { style.normal, style.hover, style.active, style.focused,
                style.onNormal, style.onHover, style.onActive, style.onFocused })
                Assert.That(state.textColor.r, Is.GreaterThan(state.textColor.g));
            Assert.That(style.richText, Is.False);
            Assert.That(style.fixedHeight, Is.Zero);
            var title = new GUIContent("Render scale recommendation report");
            Assert.That(style.CalcHeight(title, 100), Is.GreaterThan(style.CalcHeight(title, 450)));
        }

        [Test]
        public void TriggeredOutcomeMissingAtDeadlineFails()
        {
            Start(Check("first"));
            signals.first.Invoke();
            var report = Finish();
            Assert.That(report.outcomes[0].status, Is.EqualTo("fail"));
            Assert.That(report.timeouts, Is.EqualTo(1));
        }

        [Test]
        public void UnexercisedBranchRetainsUntestedStatusAndReducesExecutionCoverage()
        {
            Start(Check("first"), Check("second"));
            signals.ready = true;
            signals.first.Invoke();
            var report = Finish();
            Assert.That(report.outcomes[0].status, Is.EqualTo("pass"));
            Assert.That(report.outcomes[1].status, Is.EqualTo("untested"));
            Assert.That(report.procedural.score, Is.EqualTo(.8f).Within(.0001));
            Assert.That(report.procedural.observed, Does.Contain("1/2"));
        }
    }
}
