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

        [Test]
        public void SceneBindingSurvivesRenameAndDuplicateNames()
        {
            var table = signals.gameObject.AddComponent<ProcedureSceneBindings>();
            table.entries.Add(new ProcedureSceneBindings.Entry { id = "authored", target = signals.gameObject });
            var check = Check("first");
            check.targetBinding = check.triggerBinding = "authored";
            check.triggerMember = typeof(ProcedureTestSignals).FullName + ".first";
            signals.gameObject.name = "Renamed";
            var duplicate = new GameObject("Renamed");
            SceneManager.MoveGameObjectToScene(duplicate, scene);
            var other = duplicate.AddComponent<ProcedureTestSignals>();
            UnityEditor.Events.UnityEventTools.AddPersistentListener(other.first, other.Receive);
            Start(check);

            signals.ready = true;
            other.first.Invoke();
            Assert.That(trace.report.outcomes[0].status, Is.EqualTo("untested"));
            signals.first.Invoke();
            Assert.That(Finish().outcomes[0].status, Is.EqualTo("pass"));
        }

        [Test]
        public void SavingLegacyProfilePersistsSceneReferencesAcrossReload()
        {
            string path = "Assets/ProcedureBindingTest-" + Guid.NewGuid().ToString("N") + ".unity";
            Scene authored = default;
            try
            {
                Assert.That(UnityEditor.AssetDatabase.CopyAsset(
                    "Packages/com.simulationfidelity.prototype/Sample/BenchAssembly.unity", path), Is.True);
                authored = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var door = new GameObject("Procedure Binding Test Door");
                SceneManager.MoveGameObjectToScene(door, authored);
                Assert.That(EditorSceneManager.SaveScene(authored, path), Is.True);
                var check = new GameplayProcedureTrace.OutcomeCheck { targetPath = door.name };
                Assert.That(ProcedureBindingAuthoring.Persist(authored, new[] { check }), Is.False);
                Assert.That(check.targetBinding, Is.Not.Empty);
                Assert.That(check.targetPath, Is.EqualTo("Procedure Binding Test Door"));
                door.name = "Renamed";
                EditorSceneManager.MarkSceneDirty(authored);
                Assert.That(EditorSceneManager.SaveScene(authored), Is.True);
                EditorSceneManager.CloseScene(authored, true);

                authored = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var table = Array.Find(authored.GetRootGameObjects(), root => root.GetComponent<ProcedureSceneBindings>() != null)
                    .GetComponent<ProcedureSceneBindings>();
                Assert.That(table.entries.Find(entry => entry.id == check.targetBinding).target.name, Is.EqualTo("Renamed"));
            }
            finally
            {
                if (authored.IsValid() && authored.isLoaded) EditorSceneManager.CloseScene(authored, true);
                UnityEditor.AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void SpawnedBindingAttachesAndDetachesDuringCapture()
        {
            var check = Check("first");
            check.targetBinding = check.triggerBinding = "runtime:door";
            check.triggerMember = typeof(ProcedureTestSignals).FullName + ".first";
            Start(check);
            var instance = new GameObject("Door(Clone)");
            SceneManager.MoveGameObjectToScene(instance, scene);
            var spawned = instance.AddComponent<ProcedureTestSignals>();
            spawned.ready = true;

            using (ProcedureSceneBindings.RegisterSpawned("door", instance))
            {
                Assert.Throws<InvalidOperationException>(() => ProcedureSceneBindings.RegisterSpawned("door", signals.gameObject));
                spawned.first.Invoke();
                Assert.That(trace.report.outcomes[0].status, Is.EqualTo("pass"));
            }
            int events = trace.report.events.Count;
            spawned.first.Invoke();
            Assert.That(trace.report.events.Count, Is.EqualTo(events));
            using (ProcedureSceneBindings.RegisterSpawned("door", instance))
                spawned.first.Invoke();
            Assert.That(trace.report.events.Count, Is.EqualTo(events + 1));
        }

        [Test] public void UnsupportedCandidateIsNotAConfigurationFailureButRemainsUncovered()
        {
            var unknown = Check("Unknown"); unknown.tracking = TrackingMode.NeedsReview;
            Start(Check("first"), unknown); signals.ready = true; signals.first.Invoke();
            var report = Finish();
            Assert.That(report.procedural.observed, Does.Contain("Configuration 100"));
            Assert.That(report.procedural.observed, Does.Contain("1 untested/review findings excluded"));
            Assert.That(report.outcomes[1].status, Is.EqualTo("untested"));
            Assert.That(report.procedural.score, Is.EqualTo(.8f).Within(.0001));
        }

        [TestCase("pass", "pass")]
        [TestCase("fail", "fail")]
        [TestCase("untested", "untested")]
        public void ResetWindowsDoNotOverrideApplicableEvidence(string evidence, string expected)
        {
            var outcome = new GameplayProcedureTrace.OutcomeResult { status = "untested", occurrences = new[] {
                new GameplayProcedureTrace.OutcomeOccurrence { number=1,status="untested",resetWindow=true,detail="cancelled" },
                new GameplayProcedureTrace.OutcomeOccurrence { number=2,status=evidence,detail="actual evidence" } } };
            // Recalculate through public persisted-report path.
            var capture = new GameplayProcedureTrace.Capture(); capture.outcomes.Add(outcome);
            var rescored = GameplayCaptureHistory.Recalculate(capture);
            Assert.That(rescored.outcomes[0].status, Is.EqualTo(expected));
            Assert.That(rescored.outcomes[0].detail, Does.Contain("1 reset/cancelled"));
            Assert.That(capture.outcomes[0].status, Is.EqualTo("untested"));
        }

        [Test] public void LegacyResetEvidenceCanBeRescoredWithoutHidingRealFailure()
        {
            var capture = new GameplayProcedureTrace.Capture();
            capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult { occurrences = new[] {
                new GameplayProcedureTrace.OutcomeOccurrence { status="untested",detail="The reset event occurred before the approach check completed." },
                new GameplayProcedureTrace.OutcomeOccurrence { status="pass",detail="Verified 2s" },
                new GameplayProcedureTrace.OutcomeOccurrence { status="fail",detail="Observed open while locked" } } });
            var result = GameplayCaptureHistory.Recalculate(capture);
            Assert.That(result.outcomes[0].status, Is.EqualTo("fail"));
            Assert.That(result.outcomes[0].occurrences.Length, Is.EqualTo(3));
        }

        [Test] public void OnlyResetWindowsNeverEstablishCoverage()
        {
            var capture = new GameplayProcedureTrace.Capture(); capture.outcomes.Add(new GameplayProcedureTrace.OutcomeResult {
                occurrences = new[] { new GameplayProcedureTrace.OutcomeOccurrence { status="untested",resetWindow=true } } });
            var result = GameplayCaptureHistory.Recalculate(capture);
            Assert.That(result.outcomes[0].status, Is.EqualTo("untested"));
            Assert.That(result.procedural.status, Is.EqualTo("untested"));
        }

        private object ApproachWindow(bool initiallyInside, out Action<bool> membership)
        {
            signals.gameObject.AddComponent<BoxCollider>();
            var zone = new GameObject("Zone"); SceneManager.MoveGameObjectToScene(zone, scene);
            zone.transform.position = Vector3.right * 20;
            zone.AddComponent<BoxCollider>().isTrigger = true;
            var check = Check("first"); check.approachActorPath = "Signals"; check.approachTriggerPath = "Zone";
            check.holdForWindow = true; check.seconds = 2;
            Start(check); signals.ready = true; signals.first.Invoke();
            var windows = (System.Collections.IList)typeof(GameplayProcedureTrace).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(trace);
            var window = windows[0]; bool inside = initiallyInside;
            window.GetType().GetField("inApproach").SetValue(window, (Func<bool>)(() => inside));
            // Discard the initial real scene sample so the test controls the full membership sequence.
            window.GetType().GetField("wasOutside").SetValue(window, false);
            membership = value => inside = value;
            return window;
        }

        [Test] public void UnexercisedActorApproachIsUntestedNotGameplayFailure()
        {
            var window = ApproachWindow(false, out var inside);
            window.GetType().GetField("deadline").SetValue(window, Time.realtimeSinceStartupAsDouble - 1);
            Call("SampleOutcomes"); var result = Finish();
            Assert.That(result.outcomes[0].status, Is.EqualTo("untested"));
            Assert.That(result.timeouts, Is.Zero);
            StringAssert.Contains("Supported but untested: actor Signals", result.outcomes[0].detail);
        }

        [Test] public void InterruptedApproachCanCompleteOnLaterFreshEntry()
        {
            var window = ApproachWindow(false, out var inside);
            Call("SampleOutcomes"); inside(true); Call("SampleOutcomes");
            inside(false); Call("SampleOutcomes");
            inside(true); Call("SampleOutcomes");
            window.GetType().GetField("deadline").SetValue(window, Time.realtimeSinceStartupAsDouble - 1);
            Call("SampleOutcomes"); var result = Finish();
            Assert.That(result.outcomes[0].status, Is.EqualTo("pass"));
            StringAssert.Contains("approach 2", result.outcomes[0].detail);
        }

        [Test] public void ShortEntryDoesNotPassAndAlreadyInsideIsNotAFreshApproach()
        {
            var window = ApproachWindow(true, out var inside);
            Call("SampleOutcomes");
            Assert.That((bool)window.GetType().GetField("approachStarted").GetValue(window), Is.False);
            inside(false); Call("SampleOutcomes"); inside(true); Call("SampleOutcomes");
            inside(false); Call("SampleOutcomes");
            Assert.That(Finish().outcomes[0].status, Is.EqualTo("untested"));
        }

        [Test] public void WrongStateDuringApproachFailsImmediately()
        {
            ApproachWindow(false, out var inside);
            Call("SampleOutcomes"); signals.ready = false; inside(true); Call("SampleOutcomes");
            Assert.That(Finish().outcomes[0].status, Is.EqualTo("fail"));
        }

        [Test] public void ApproachTransitionCannotPassFromAnAlreadyMatchingState()
        {
            var window = ApproachWindow(false, out var inside);
            var check = (GameplayProcedureTrace.OutcomeCheck)window.GetType().GetField("check").GetValue(window);
            check.holdForWindow = false; check.requireTransition = true;
            Call("SampleOutcomes"); inside(true); Call("SampleOutcomes");
            Assert.That(Finish().outcomes[0].status, Is.EqualTo("untested"));
        }

        [Test] public void EventPreconditionBlocksOutcomeWithoutFalsePass()
        {
            var check = Check("first"); check.eventGuardPath = "Signals";
            check.eventGuardComponent = nameof(ProcedureTestSignals); check.eventGuardMember = "ready"; check.eventGuardExpected = false;
            Start(check); signals.ready = true; signals.first.Invoke();
            Assert.That(Finish().outcomes[0].status, Is.EqualTo("untested"));
        }

        [Test] public void PhysicsMembershipUsesActorContactsAndExcludesCarriedRigidbodies()
        {
            var ownBody = signals.gameObject.AddComponent<Rigidbody>();
            var ownCollider = signals.gameObject.AddComponent<BoxCollider>();
            var carried = new GameObject("Carried"); carried.transform.SetParent(signals.transform);
            carried.AddComponent<Rigidbody>(); var carriedCollider = carried.AddComponent<BoxCollider>();
            var zone = new GameObject("Zone"); SceneManager.MoveGameObjectToScene(zone, scene);
            var sensor = zone.AddComponent<ProcedureApproachObserver3D>();
            var type = typeof(ProcedureApproachObserver3D);
            type.GetField("actor", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(sensor, signals.transform);
            type.GetField("actorBody", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(sensor, ownBody);
            var inside = type.GetProperty("Inside", BindingFlags.Instance | BindingFlags.NonPublic);
            type.GetMethod("OnTriggerEnter", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(sensor, new object[] { carriedCollider });
            Assert.That(inside.GetValue(sensor), Is.False);
            type.GetMethod("OnTriggerStay", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(sensor, new object[] { ownCollider });
            Assert.That(inside.GetValue(sensor), Is.True);
            type.GetMethod("OnTriggerExit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(sensor, new object[] { ownCollider });
            Assert.That(inside.GetValue(sensor), Is.False);
        }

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

        private static GameplayProcedureTrace.AttemptRecord Attempt(GameplayProcedureTrace.Capture report, int number) =>
            new GameplayProcedureTrace.AttemptRecord { number = number, reason = "Test respawn", startSeconds = (number - 1) * 10,
                endSeconds = number * 10, evidenceJson = JsonUtility.ToJson(report) };

        [Test]
        public void IndependentCoverageAccumulatesAcrossSeparateAttempts()
        {
            Start(Check("first"), Check("second")); signals.ready = true; signals.first.Invoke();
            var first = Finish(); trace.Dispose();
            Start(Check("first"), Check("second")); signals.second.Invoke(); var second = Finish();
            var session = GameplayCaptureHistory.Combine(new[] { Attempt(first, 1), Attempt(second, 2) });
            Assert.That(first.outcomes[1].status, Is.EqualTo("untested"));
            Assert.That(second.outcomes[0].status, Is.EqualTo("untested"));
            Assert.That(session.outcomes.TrueForAll(outcome => outcome.status == "pass"), Is.True);
            Assert.That(session.procedural.score, Is.EqualTo(1f));
            Assert.That(session.attempts.Count, Is.EqualTo(2));
        }

        [Test]
        public void PrerequisitesCannotBeBorrowedFromAnEarlierAttempt()
        {
            Start(Check("first", "first"), Check("second", "second", "first"));
            signals.ready = true; signals.first.Invoke(); var first = Finish(); trace.Dispose();
            Start(Check("first", "first"), Check("second", "second", "first"));
            signals.second.Invoke(); var second = Finish();
            var session = GameplayCaptureHistory.Combine(new[] { Attempt(first, 1), Attempt(second, 2) });
            Assert.That(second.outcomes[1].status, Is.EqualTo("fail"));
            Assert.That(session.outcomes[1].status, Is.EqualTo("fail"));
            Assert.That(session.orderViolations, Is.EqualTo(1));
            Assert.That(session.procedural.score, Is.LessThan(1f));
        }

        [Test]
        public void LaterPassDoesNotHideAnEarlierFailedAttempt()
        {
            Start(Check("first")); signals.first.Invoke(); var first = Finish(); trace.Dispose();
            Start(Check("first")); signals.ready = true; signals.first.Invoke(); var second = Finish();
            var session = GameplayCaptureHistory.Combine(new[] { Attempt(first, 1), Attempt(second, 2) });
            Assert.That(session.outcomes[0].status, Is.EqualTo("fail"));
            Assert.That(session.outcomes[0].detail, Does.Contain("Attempt 2: pass"));
            Assert.That(session.timeouts, Is.EqualTo(1));
        }

        [Test]
        public void TimelineCombinesMethodPairsButPreservesStateChangesAndAttemptBoundaries()
        {
            var rows = GameplayCaptureHistory.ConsolidateTimeline(new[] {
                new GameplayProcedureTrace.Occurrence { attempt = 1, connection = 0, frame = 10, seconds = 1, detail = "Method entered; precondition satisfied." },
                new GameplayProcedureTrace.Occurrence { attempt = 1, connection = 0, frame = 10, seconds = 1.01, detail = "Method returned normally · 3 → 2" },
                new GameplayProcedureTrace.Occurrence { attempt = 1, connection = 0, frame = 11, seconds = 1.02, detail = "blocked" },
                new GameplayProcedureTrace.Occurrence { attempt = 1, connection = 0, frame = 12, seconds = 1.03, detail = "blocked" },
                new GameplayProcedureTrace.Occurrence { attempt = 2, connection = 0, frame = 13, seconds = 1.04, detail = "blocked" },
                new GameplayProcedureTrace.Occurrence { attempt = 2, connection = 0, frame = 14, seconds = 1.05, detail = "Method returned normally · 2 → 1" }
            });
            Assert.That(rows.Count, Is.EqualTo(4));
            Assert.That(rows[0].count, Is.EqualTo(2));
            Assert.That(rows[1].count, Is.EqualTo(2));
            Assert.That(rows[2].attempt, Is.EqualTo(2));
            Assert.That(rows[3].detail, Does.Contain("2 → 1"));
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
        [TestCase(true,false)] [TestCase(false,true)] public void RepeatedOutcomeRetainsAnyFailure(bool first,bool second)
        {
            Start(Check("first")); signals.ready=first; signals.first.Invoke();
            signals.ready=second; signals.first.Invoke(); var report=Finish();
            Assert.That(report.outcomes[0].status,Is.EqualTo("fail"));
            Assert.That(report.outcomes[0].occurrences.Length,Is.EqualTo(2));
            Assert.That(report.procedural.score,Is.LessThan(1));
        }
        [Test] public void LaterUnfinishedWindowCannotBorrowAnEarlierPass()
        {
            var check=Check("first"); Start(check); signals.ready=true; signals.first.Invoke();
            check.seconds=100; signals.ready=false; signals.first.Invoke(); var report=Finish();
            Assert.That(report.outcomes[0].status,Is.EqualTo("untested"));
            Assert.That(report.outcomes[0].occurrences[0].status,Is.EqualTo("pass"));
            Assert.That(report.outcomes[0].occurrences[1].status,Is.EqualTo("untested"));
        }
        [Test] public void LaterDirectCallCannotSatisfyAnEarlierNoOpCall()
        {
            var check=Check("method"); check.member="counter"; check.observedDirection=1; check.expectationReviewed=true;
            check.methodTrigger="ProcedureTestSignals::ApplyCounterChange"; check.seconds=10; Start(check);
            for(int i=0;i<3;i++)
            {
                Call("ObserveMethod", signals, check.methodTrigger, true);
                if(i!=1)signals.counter++;
                Call("ObserveMethod",signals,check.methodTrigger,false);
            }
            var outcome=Finish().outcomes[0];
            Assert.That(outcome.status,Is.EqualTo("fail"));
            Assert.That(outcome.occurrences.Length,Is.EqualTo(3));
            Assert.That(outcome.occurrences[1].detail,Does.Contain("synchronous"));
        }
        [TestCase(0,true,"fail")] [TestCase(0,false,"pass")] [TestCase(1,true,"pass")] [TestCase(2,true,"fail")]
        public void ExplicitLayerMaskNothingRejectsEveryObject(int mask,bool required,string status)
        {
            var check=Check("first"); check.participants=new[]{new GameplayProcedureTrace.Participant { path="Signals",requireLayerMask=required,allowedLayers=mask }};
            Start(check); var report=Finish();
            Assert.That(report.objectConfigurationReport[0].status,Is.EqualTo(status));
        }
        [Test] public void InProjectSafeguardVerificationDoesNotMutateObjectsOrPersistentEvents()
        {
            int components=signals.GetComponents<Component>().Length;
            int listeners=signals.first.GetPersistentEventCount();
            var rows=GameplayProcedureTrace.VerifyScoringSafeguards(scene);
            Assert.That(Array.TrueForAll(rows,row=>row.status=="pass"),Is.True);
            Assert.That(signals.enabled,Is.True);
            Assert.That(signals.GetComponents<Component>().Length,Is.EqualTo(components));
            Assert.That(signals.first.GetPersistentEventCount(),Is.EqualTo(listeners));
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

        [TestCase(NoCodeState.BooleanField, true)]
        [TestCase(NoCodeState.IntegerEquals, true)]
        [TestCase(NoCodeState.IntegerAtLeast, true)]
        [TestCase(NoCodeState.IntegerAtMost, false)]
        [TestCase(NoCodeState.ComponentEnabled, true)]
        [TestCase(NoCodeState.ObjectActive, true)]
        public void NoCodeReadersProduceAutomatedEvidence(NoCodeState state, bool passes)
        {
            signals.ready = true; signals.counter = 3;
            var check = Check("No-code capture start");
            check.tracking = TrackingMode.NoCode; check.noCodeState = state;
            check.acceptanceCriteria = "Selected state satisfies the configured condition"; check.expectationReviewed = true;
            check.expectedNumber = state == NoCodeState.IntegerAtMost ? 2 : 3;
            if (state == NoCodeState.IntegerEquals || state == NoCodeState.IntegerAtLeast || state == NoCodeState.IntegerAtMost) check.member = "counter";
            Start(check); Call("SampleOutcomes"); var result = Finish();
            Assert.That(result.outcomes[0].status, Is.EqualTo(passes ? "pass" : "fail"));
            Assert.That(GameplayProcedureTrace.Coverage(result).automated, Is.EqualTo(1));
            Assert.That(GameplayProcedureTrace.Coverage(result).manual, Is.Zero);
            if (state == NoCodeState.ComponentEnabled) Assert.That(result.outcomes[0].observedState, Does.Contain(".enabled: True"));
        }

        private GameplayProcedureTrace.Capture TesterCapture()
        {
            var check = Check("Discovered candidate"); check.tracking = TrackingMode.Tester;
            check.acceptanceCriteria = "The tester observes the specified hand-off";
            Start(check); var evidence = Finish();
            return GameplayCaptureHistory.Combine(new[]{new GameplayProcedureTrace.AttemptRecord { number = 1,
                reason = "Tester finished", evidenceJson = JsonUtility.ToJson(evidence) }});
        }

        [TestCase("pass", 1f)]
        [TestCase("partial", .5f)]
        [TestCase("fail", 0f)]
        public void TesterAssessmentsAreSeparateFromAutomaticVerdictsAndAffectScore(string verdict, float credit)
        {
            var capture = TesterCapture();
            var result = GameplayProcedureTrace.Assess(capture, 1, 0, "Regression tester", verdict, credit, "Observed the acceptance criterion", "Test evidence");
            Assert.That(result.outcomes[0].status, Is.EqualTo("untested"), "Automatic data must remain unchanged");
            Assert.That(GameplayProcedureTrace.Verdict(result.outcomes[0]), Is.EqualTo(verdict));
            Assert.That(GameplayProcedureTrace.Coverage(result), Is.EqualTo((0, 1, 0)));
            Assert.That(result.procedural.score, Is.EqualTo(.6f + .4f * credit).Within(.0001f));
            Assert.That(result.outcomes[0].assessments[0].attempt, Is.EqualTo(1));
            Assert.That(capture.outcomes[0].assessments, Is.Empty, "Original evidence is immutable");
            Assert.That(result.procedural.observed, Does.Contain("includes explicitly labelled tester"));
        }

        [Test] public void MissingNotesCannotCreateManualCoverage()
        {
            var capture = TesterCapture();
            Assert.Throws<ArgumentException>(() => GameplayProcedureTrace.Assess(capture, 1, 0, "Tester", "pass", 1, "", null));
            Assert.That(GameplayProcedureTrace.Coverage(capture), Is.EqualTo((0, 0, 1)));
        }

        [Test] public void ManualAssessmentCannotOverwriteAnAutomatedFailure()
        {
            var capture = TesterCapture();
            var evidence = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(capture.attempts[0].evidenceJson);
            evidence.outcomes[0].status = "fail";
            capture.attempts[0].evidenceJson = JsonUtility.ToJson(evidence);
            Assert.Throws<ArgumentException>(() => GameplayProcedureTrace.Assess(capture, 1, 0, "Tester", "pass", 1, "Looks fine", null));
        }

        [Test] public void UnsupportedCandidateRemainsVisibleAndUntested()
        {
            var check = Check("Unsupported callback"); check.tracking = TrackingMode.NeedsReview;
            Start(check); signals.first.Invoke(); var capture = Finish();
            Assert.That(GameplayProcedureTrace.Coverage(capture), Is.EqualTo((0, 0, 1)));
            Assert.That(capture.procedural.HasScore, Is.False);
        }

        [Test] public void MixedCoverageIsExclusiveAndSurvivesReportSerialization()
        {
            var automatic = Check("No-code"); automatic.tracking = TrackingMode.NoCode;
            automatic.noCodeState = NoCodeState.ObjectActive; automatic.expectationReviewed = true; automatic.acceptanceCriteria = "Object active";
            var manual = Check("Tester"); manual.tracking = TrackingMode.Tester; manual.acceptanceCriteria = "Observe the hand-off";
            var unknown = Check("Unknown"); unknown.tracking = TrackingMode.NeedsReview;
            Start(automatic, manual, unknown); Call("SampleOutcomes"); var evidence = Finish();
            var capture = GameplayCaptureHistory.Combine(new[]{new GameplayProcedureTrace.AttemptRecord { number = 1, evidenceJson = JsonUtility.ToJson(evidence) }});
            Assert.That(GameplayProcedureTrace.Coverage(capture), Is.EqualTo((1, 0, 2)));
            var assessed = GameplayProcedureTrace.Assess(capture, 1, 1, "Tester", "partial", .5f, "Only part of the hand-off completed", "Session observation");
            var restored = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(JsonUtility.ToJson(assessed));
            Assert.That(GameplayProcedureTrace.Coverage(restored), Is.EqualTo((1, 1, 1)));
            Assert.That(restored.outcomes[0].status, Is.EqualTo("pass"));
            Assert.That(restored.procedural.score, Is.GreaterThan(capture.procedural.score));
            Assert.That(restored.procedural.score, Is.LessThan(1));
        }

        [Test] public void TesterPassDoesNotSatisfyAnAutomatedPrerequisite()
        {
            var manual = Check("Manual", "manual"); manual.tracking = TrackingMode.Tester; manual.acceptanceCriteria = "Tester observed";
            Start(manual, Check("second", "dependent", "manual"));
            var current = Finish();
            current.outcomes[0].assessments.Add(new TesterAssessment { id = "test", tester = "Tester", notes = "Observed", verdict = "pass", credit = 1,
                attempt = 1, recordedUtc = DateTime.UtcNow.ToString("O"), captureSession = current.capturedUtc });
            signals.ready = true; signals.second.Invoke();
            Assert.That(Finish().outcomes[1].status, Is.EqualTo("fail"));
            Assert.That(Finish().orderViolations, Is.EqualTo(1));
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
