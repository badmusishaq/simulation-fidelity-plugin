using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public sealed partial class GameplayProcedureTrace : IDisposable
    {
        public const string ActiveKey = "SimulationFidelity.GameplayProcedure.Active";
        public const string FinishKey = "SimulationFidelity.GameplayProcedure.Finish";
        public const string NewAttemptKey = "SimulationFidelity.GameplayProcedure.NewAttempt";
        public const string ReportKey = "SimulationFidelity.GameplayProcedure.Report/";
        public const string PreviousReportKey = "SimulationFidelity.GameplayProcedure.PreviousReport/";
        private const int MaximumEvents = 500;
        private readonly List<Action> detach = new List<Action>();
        private readonly double started = Time.realtimeSinceStartupAsDouble;
        private readonly List<PendingOutcome> pending = new List<PendingOutcome>();
        private readonly Dictionary<(GameObject actor, GameObject area), ProcedureApproachObserver3D> approachObservers = new();
        private readonly bool observing;
        private readonly OutcomeCheck[] checks;
        private readonly HashSet<OutcomeCheck> triggered = new HashSet<OutcomeCheck>();
        private readonly Dictionary<OutcomeCheck, List<OutcomeResult>> executions = new Dictionary<OutcomeCheck, List<OutcomeResult>>();
        private readonly Dictionary<OutcomeCheck, int> methodConnections = new Dictionary<OutcomeCheck, int>();
        private readonly Dictionary<OutcomeCheck, Stack<(bool eligible, double before)>> methodEntries = new Dictionary<OutcomeCheck, Stack<(bool, double)>>();
        private readonly Scene scene;
        private readonly Dictionary<GameObject, string> authoredIds;
        private readonly HashSet<UnityEventBase> subscribed = new();
        private readonly Dictionary<int, (GameObject target, string member, string runtimeId)> eventBindings = new();
        private readonly Dictionary<string, List<Action>> spawnedListeners = new();
        private readonly Dictionary<GameObject, List<Action>> sceneEventListeners = new();
        private readonly Dictionary<int, OutcomeCheck[]> syntheticChecks = new();
        internal readonly Capture report = new Capture();

        [Serializable]
        public sealed partial class Capture
        {
            public PlayerInputObservation[] testerInteractionObservations;
            public string[] testerInteractionRoutes, missingTesterInteractionRoutes;
            public string interactionApprovalJson;
            public string scene, capturedUtc, sceneDependencyHash, scoringPolicy;
            public string interruption;
            public string replayStatus, replayDetail, editorTarget, procedureDefinition;
            public ScoredCheck procedural, approvedQuality;
            public int proceduralScoringVersion;
            public string configurationRefreshedUtc,configurationSource,revisionOf,revisionReason;
            public int orderViolations, timeouts, runtimeErrors;
            public string[] plannedInteractions;
            public int completedReplaySteps;
            public ReportObservation[] configurationReport, connectivityReport, objectConfigurationReport;
            public List<Connection> connections = new List<Connection>();
            public List<Occurrence> events = new List<Occurrence>();
            public int omitted;
            public List<OutcomeResult> outcomes = new List<OutcomeResult>();
            public List<AttemptRecord> attempts = new List<AttemptRecord>();
        }

        [Serializable]
        public sealed class AttemptRecord
        {
            public int number;
            public string reason, evidenceJson;
            public double startSeconds, endSeconds;
        }

        [Serializable]
        public sealed class Connection
        {
            public string source;
            public string bindingId, bindingMember;
            public string kind;

            internal bool MatchesSource(string label, string binding, string member) =>
                string.IsNullOrEmpty(binding) ? source == label : bindingId == binding && bindingMember == member;
            public string[] receivers;
            public bool observedByProbe;
        }

        [Serializable]
        public sealed class Occurrence
        {
            public string detail;
            public int connection, frame;
            public int attempt;
            public double seconds;
            public int lastFrame, count;
            public double lastSeconds;
        }

        [Serializable]
        public sealed class OutcomeCheck
        {
            public string trigger, targetPath, component, member;
            public string targetBinding, eventGuardBinding, approachActorBinding, approachTriggerBinding;
            public string triggerBinding, triggerMember, resetBinding, resetMember;
            public string stepId, prerequisites, sourceEvidence;
            public int observedDirection;
            public bool expectationReviewed;
            public string contactTag;
            public string methodTrigger, methodGuard;
            public string eventGuardPath, eventGuardComponent, eventGuardMember;
            public bool eventGuardExpected;
            public string animationStates, completionMethod, completionAnimationStates;
            public bool terminalHandoff;
            public int terminalValue;
            public string terminalAnimation, terminalDisabledComponent;
            public bool methodGuardExpected = true;
            public bool animatorParameter, expected, holdForWindow;
            public bool requireTransition;
            public float seconds = 2;
            public string approachActorPath, approachTriggerPath, resetEvent;
            public float approachTimeoutSeconds = 60;
            public Participant[] participants;
            public TrackingMode tracking;
            public string discoveryId, acceptanceCriteria;
            internal string SyntheticMember => !string.IsNullOrEmpty(methodTrigger) ? methodTrigger :
                string.IsNullOrEmpty(contactTag) ? null : "OnTriggerEnter2D:" + contactTag;
            public ProcedureRequirementApproval approvedRequirement;
            public NoCodeState noCodeState;
            public int expectedNumber;
            public bool observeAtCaptureStart = true;
            public RepetitionRule repetition;
        }

        [Serializable]
        public sealed class Participant
        {
            public string path, requiredComponents, expectedTag, binding;
            public int expectedLayer = -1;
            public int allowedLayers;
            public bool requireLayerMask;
            public bool includeChildComponents;
            public string alternativeGroup;
            public ProcedureCollisionRequirement[] collisions=Array.Empty<ProcedureCollisionRequirement>();
            public ProcedureReferenceRequirement[] references=Array.Empty<ProcedureReferenceRequirement>();
        }

        [Serializable]
        public sealed class OutcomeResult
        {
            public string description, status, detail;
            public string trigger, expectedState, observedState, prerequisiteIds;
            public TrackingMode tracking;
            public string acceptanceCriteria;
            public ProcedureRequirementApproval approvedRequirement;
            public string expectationOrigin, requirementVerdict, requirementEvidence;
            public List<TesterAssessment> assessments = new List<TesterAssessment>();
            public OutcomeOccurrence[] occurrences;
            public bool resetWindow;
            public string supportStatus, supportReason;
        }

        [Serializable] public sealed class OutcomeOccurrence
        {
            public int number;
            public string status, detail, observedState;
            public bool resetWindow;
        }

        private sealed class PendingOutcome
        {
            public OutcomeCheck check;
            public OutcomeResult result;
            public Func<bool> read;
            public double deadline;
            public double approachDeadline, enteredAt;
            public int approachEntries;
            public Func<bool> inApproach;
            public bool wasOutside, approachStarted;
            public bool initialState;
            public bool animationSeen, completionSeen;
        }

        public static Connection[] Discover(Scene scene, OutcomeCheck[] checks = null)
        {
            using var trace = new GameplayProcedureTrace(scene, checks, observe: false);
            return trace.report.connections.ToArray();
        }

        internal GameplayProcedureTrace(Scene scene, OutcomeCheck[] checks, bool observe = true)
        {
            this.scene = scene;
            authoredIds = ProcedureSceneBindings.AuthoredIds(scene);
            observing = observe;
            this.checks = checks ?? Array.Empty<OutcomeCheck>();
            foreach (var check in this.checks)
                report.outcomes.Add(new OutcomeResult
                {
                    description = Describe(check), trigger = check.trigger, expectedState = ExpectedState(check),
                    tracking = check.tracking, acceptanceCriteria = check.acceptanceCriteria,
                    prerequisiteIds = check.prerequisites, status = "untested", detail = "Trigger was not observed."
                });
            report.scene = scene.path;
            report.capturedUtc = DateTime.UtcNow.ToString("O");
            var registered = ProcedureSceneBindings.Registered(scene).ToArray();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (component != null && !registered.Any(entry => entry.target == component.gameObject))
                    {
                        if (!sceneEventListeners.TryGetValue(component.gameObject, out var listeners))
                        {
                            listeners = new List<Action>();
                            sceneEventListeners.Add(component.gameObject, listeners);
                        }
                        ObserveEvents(component, null, listeners);
                    }
            foreach (var entry in registered)
                OnRegistrationChanged(scene, entry.id, entry.target, true);
            if (observe)
            {
                ProcedureSceneBindings.RegistrationChanged += OnRegistrationChanged;
                detach.Add(() => ProcedureSceneBindings.RegistrationChanged -= OnRegistrationChanged);
                detach.Add(() =>
                {
                    foreach (var listeners in spawnedListeners.Values)
                        foreach (var remove in listeners) remove();
                    spawnedListeners.Clear();
                    foreach (var listeners in sceneEventListeners.Values)
                        foreach (var remove in listeners) remove();
                    sceneEventListeners.Clear();
                });
            }
            ObserveContacts(this.checks.Where(check => !IsRuntime(check.targetBinding)), detach);
            foreach (var check in this.checks)
                ObserveBoundMethod(check);
            if (observe)
            {
                ProcedureMethodEvents.Observed += ObserveMethod;
                detach.Add(() => ProcedureMethodEvents.Observed -= ObserveMethod);
            }
            foreach (var check in this.checks.Where(check => check.tracking == TrackingMode.NoCode && check.observeAtCaptureStart))
            {
                syntheticChecks[report.connections.Count] = new[] { check };
                report.connections.Add(new Connection { source = check.trigger, kind = "No-code state window from capture start",
                    receivers = new[]{ExpectedState(check)}, observedByProbe = true });
            }
        }

        private static bool IsRuntime(string binding) => binding?.StartsWith(ProcedureSceneBindings.RuntimePrefix, StringComparison.Ordinal) == true;

        private void ObserveContacts(IEnumerable<OutcomeCheck> candidates, List<Action> listeners)
        {
            foreach (var group in candidates.Where(check => check.tracking == TrackingMode.Automatic && !string.IsNullOrEmpty(check.contactTag) && string.IsNullOrEmpty(check.methodTrigger)).GroupBy(check => (check.trigger, check.targetBinding)))
            {
                var check = group.First();
                var state = DirectField(check);
                if (state.owner == null || !state.owner.GetComponents<Collider2D>().Any(collider => collider.enabled))
                    continue;
                int index = report.connections.Count;
                report.connections.Add(new Connection { source = check.trigger, kind = "2D trigger contact",
                    bindingId = check.targetBinding, bindingMember = check.SyntheticMember,
                    receivers = group.Select(ExpectedState).ToArray(), observedByProbe = true });
                syntheticChecks[index] = group.ToArray();
                if (!observing)
                    continue;
                var probe = state.owner.gameObject.AddComponent<ProcedureContactObserver2D>();
                probe.hideFlags = HideFlags.HideAndDontSave;
                probe.entered = other =>
                {
                    if (state.owner is Behaviour behaviour && behaviour.isActiveAndEnabled && other != null && other.tag == check.contactTag)
                        Record(index);
                };
                listeners.Add(() => { if (probe != null) { probe.entered = null; UnityEngine.Object.DestroyImmediate(probe); } });
            }
        }

        private void ObserveBoundMethod(OutcomeCheck check)
        {
            if (check.tracking != TrackingMode.Automatic || string.IsNullOrEmpty(check.methodTrigger) ||
                methodConnections.ContainsKey(check)) return;
            var target = DirectField(check);
            if (target.owner == null) return;
            methodConnections[check] = report.connections.Count;
            syntheticChecks[report.connections.Count] = new[] { check };
            report.connections.Add(new Connection { source = check.trigger, bindingId = check.targetBinding, bindingMember = check.SyntheticMember,
                kind = check.repetition?.enabled == true ? "Repetition / threshold / state transition" : !string.IsNullOrEmpty(check.contactTag) ? "Guarded 2D contact" : check.methodTrigger.EndsWith("#step", StringComparison.Ordinal) ? "Coroutine step / animation hand-off" : "Direct method call",
                receivers = new[] { ExpectedState(check) }, observedByProbe = ProcedureMethodEvents.HasHook(target.owner.GetType(), check.methodTrigger) &&
                    (string.IsNullOrEmpty(check.completionMethod) || ProcedureMethodEvents.HasHook(target.owner.GetType(), check.completionMethod)) &&
                    (check.repetition?.enabled != true || ProcedureMethodEvents.HasHook(target.owner.GetType(), check.repetition.boundaryMethod)) });
        }

        private void ObserveEvents(MonoBehaviour component, string runtimeId, List<Action> listeners)
        {
            for (Type type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!typeof(UnityEventBase).IsAssignableFrom(field.FieldType) ||
                        field.IsNotSerialized || (!field.IsPublic && !field.IsDefined(typeof(SerializeField), false)) ||
                        !(field.GetValue(component) is UnityEventBase signal))
                        continue;
                    var receivers = new List<string>();
                    for (int i = 0; i < signal.GetPersistentEventCount(); i++)
                    {
                        var receiver = signal.GetPersistentTarget(i);
                        if (receiver == null || signal.GetPersistentListenerState(i) == UnityEventCallState.Off)
                            continue;
                        string path = receiver is Component target ? PathOf(target.transform) : receiver.name;
                        receivers.Add($"{path} · {receiver.GetType().Name}.{signal.GetPersistentMethodName(i)}");
                    }
                    if ((receivers.Count == 0 && runtimeId == null) || !subscribed.Add(signal))
                        continue;
                    int index = report.connections.Count;
                    authoredIds.TryGetValue(component.gameObject, out string authoredId);
                    var connection = new Connection
                    {
                        source = $"{PathOf(component.transform)} · {component.GetType().Name}.{field.Name}",
                        bindingId = runtimeId ?? authoredId,
                        bindingMember = type.FullName + "." + field.Name,
                        receivers = receivers.ToArray()
                    };
                    report.connections.Add(connection);
                    eventBindings[index] = (component.gameObject, $"{type.FullName}.{field.Name}", runtimeId);
                    if (observing) listeners.Add(() => subscribed.Remove(signal));
                    if (!(signal is UnityEvent plain))
                        continue;
                    connection.observedByProbe = true;
                    if (!observing)
                        continue;
                    UnityAction callback = () =>
                    {
                        if (runtimeId == null || ProcedureSceneBindings.Resolve(scene, runtimeId, null) == component.gameObject)
                            Record(index);
                    };
                    plain.AddListener(callback);
                    listeners.Add(() => plain.RemoveListener(callback));
                }
        }

        private void OnRegistrationChanged(Scene ownerScene, string id, GameObject instance, bool registered)
        {
            if (ownerScene != scene) return;
            if (spawnedListeners.TryGetValue(id, out var previous))
            {
                foreach (var remove in previous) remove();
                spawnedListeners.Remove(id);
            }
            if (!registered)
            {
                foreach (var check in checks.Where(check => check.targetBinding == id))
                {
                    methodEntries.Remove(check);
                    methodConnections.Remove(check);
                    directStates.Remove(check);
                    repetitions.Remove(check);
                }
                foreach (var window in pending.Where(window => UsesBinding(window.check, id)).ToArray())
                {
                    window.result.status = "untested";
                    window.result.detail = "The registered procedure instance was removed before verification completed.";
                    pending.Remove(window);
                }
                return;
            }
            if (sceneEventListeners.Remove(instance, out var authoredListeners))
                foreach (var remove in authoredListeners) remove();
            var listeners = new List<Action>();
            spawnedListeners.Add(id, listeners);
            foreach (var component in instance.GetComponents<MonoBehaviour>())
                if (component != null) ObserveEvents(component, id, listeners);
            var targets = checks.Where(check => check.targetBinding == id).ToArray();
            ObserveContacts(targets, listeners);
            foreach (var check in targets) ObserveBoundMethod(check);
            if (graph == null) return;
            InitializeDirectStates(targets);
            StartRepetitions(targets);
            RefreshConfiguration();
            foreach (var check in targets.Where(check => check.tracking == TrackingMode.NoCode &&
                check.observeAtCaptureStart && check.expectationReviewed))
                StartNoCodeWindow(check);
        }

        private static bool UsesBinding(OutcomeCheck check, string id) =>
            check.targetBinding == id || check.eventGuardBinding == id || check.triggerBinding == id ||
            check.approachActorBinding == id || check.approachTriggerBinding == id || check.resetBinding == id;

        private bool MatchesTrigger(OutcomeCheck check, int index)
        {
            if (syntheticChecks.TryGetValue(index, out var owners) && owners.Contains(check)) return true;
            return MatchesEvent(index, check.trigger, check.triggerBinding, check.triggerMember);
        }

        internal bool MatchesObservedEvent(int index, string label, string binding, string member) =>
            report.connections[index].observedByProbe && MatchesEvent(index, label, binding, member);

        private bool MatchesEvent(int index, string label, string binding, string member)
        {
            if (string.IsNullOrEmpty(binding))
            {
                if (!string.Equals(report.connections[index].source, label, StringComparison.Ordinal)) return false;
                if (syntheticChecks.TryGetValue(index, out var original) && original.Any(check => IsRuntime(check.targetBinding)))
                    return false;
                return !eventBindings.TryGetValue(index, out var legacy) || legacy.runtimeId == null &&
                    legacy.target != null && VisualOutputCapture.FindUnique(scene, PathOf(legacy.target.transform)) == legacy.target;
            }
            if (syntheticChecks.TryGetValue(index, out var owners))
                return owners.Any(owner => owner.targetBinding == binding && owner.SyntheticMember == member);
            if (!eventBindings.TryGetValue(index, out var source) || source.member != member ||
                source.runtimeId != null && source.runtimeId != binding) return false;
            return source.runtimeId == binding || source.target != null && source.target == ProcedureSceneBindings.Resolve(scene, binding, label);
        }

        private bool? ReadMethodGuard(OutcomeCheck check, Component owner)
        {
            if (string.IsNullOrEmpty(check.methodGuard)) return true;
            var field = owner.GetType().GetField(check.methodGuard, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return field?.FieldType == typeof(bool) ? (bool)field.GetValue(owner) == check.methodGuardExpected : (bool?)null;
        }

        private bool? ReadEventGuard(OutcomeCheck check)
        {
            if (string.IsNullOrEmpty(check.eventGuardMember)) return true;
            var guarded = new OutcomeCheck { targetPath = check.eventGuardPath, targetBinding = check.eventGuardBinding, component = check.eventGuardComponent, member = check.eventGuardMember };
            var reader = ResolveReader(guarded);
            return reader == null ? (bool?)null : reader() == check.eventGuardExpected;
        }

        private void ObserveMethod(object receiver, string method, bool entering)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            ObserveRepetition(receiver, method, entering);
            foreach (var check in checks.Where(check => !string.IsNullOrEmpty(check.completionMethod)))
            {
                if (method != check.completionMethod || !ReferenceEquals(receiver, DirectField(check).owner) || !entering) continue;
                var windows = pending.Where(window => window.check == check && window.animationSeen).ToArray();
                if (windows.Length > 0)
                {
                    foreach (var window in windows) window.completionSeen = true;
                    Record(methodConnections[check], false, "Animation completion callback observed after the expected animation started.");
                }
            }
            foreach (var pair in methodConnections)
            {
                var check = pair.Key;
                if (check.repetition?.enabled == true) continue;
                if (check.methodTrigger != method) continue;
                var target = DirectField(check);
                if (!ReferenceEquals(receiver, target.owner)) continue;
                if (!string.IsNullOrEmpty(check.contactTag) && (!(ProcedureMethodEvents.Argument is Collider2D other) || other.tag != check.contactTag)) continue;
                if (!entering)
                {
                    if (!methodEntries.TryGetValue(check, out var entries) || entries.Count == 0) continue;
                    var entry = entries.Pop();
                    if (!entry.eligible) continue;
                    double after = Convert.ToDouble(target.field.GetValue(target.owner));
                    // Supported direct-mutation adapters promise a synchronous write. A later call must not satisfy this one.
                    if (!method.EndsWith("#step", StringComparison.Ordinal) && string.IsNullOrEmpty(check.animationStates) &&
                        !(check.observedDirection > 0 ? after > entry.before : after < entry.before))
                    {
                        var window = pending.LastOrDefault(item => item.check == check);
                        if (window != null)
                        {
                            window.result.status = "fail"; window.result.observedState = $"{entry.before} → {after}";
                            window.result.detail = "Method returned without its required synchronous field transition.";
                            pending.Remove(window);
                        }
                    }
                    SampleOutcomes();
                    Record(pair.Value, false, $"Method returned normally · {check.member}: {entry.before} → {target.field.GetValue(target.owner)}; expected outcome checked independently.");
                    continue;
                }
                bool? eligible = ReadMethodGuard(check, target.owner);
                if (!methodEntries.TryGetValue(check, out var stack)) methodEntries[check] = stack = new Stack<(bool, double)>();
                stack.Push((eligible == true, Convert.ToDouble(target.field.GetValue(target.owner))));
                if (eligible != true || !triggered.Contains(check))
                    Record(pair.Value, false, eligible == true ? "Method entered; precondition satisfied." :
                    eligible == false ? "Method entered; precondition blocked the outcome (not applicable)." : "Method entered; precondition could not be read.");
                if (eligible == true)
                {
                    directStates[check] = (target.owner, target.field, Convert.ToDouble(target.field.GetValue(target.owner)));
                    BeginOutcome(check);
                    foreach (var configured in checks.Where(item => item.tracking == TrackingMode.NoCode && item.expectationReviewed &&
                        !item.observeAtCaptureStart && item.trigger == check.trigger)) BeginOutcome(configured);
                }
                else if (!triggered.Contains(check))
                    report.outcomes[Array.IndexOf(checks, check)].detail = "Method observed, but its precondition was not satisfied; outcome remains untested.";
            }
        }

        public static ReportObservation[] ValidateConfiguration(Scene scene, OutcomeCheck[] checks)
        {
            using var trace = new GameplayProcedureTrace(scene, checks, observe: false);
            return trace.CheckConfiguration(checks);
        }
        public static Capture InspectConfiguration(Scene scene,OutcomeCheck[] checks,string target)
        {using var trace=new GameplayProcedureTrace(scene,checks,observe:false);trace.StartEvaluation(target);return trace.report;}

        private ReportObservation[] CheckConfiguration(OutcomeCheck[] definitions)
        {
            var results = new List<ReportObservation>();
            foreach (var check in definitions ?? Array.Empty<OutcomeCheck>())
            {
                var issues = new List<string>();
                if (check == null)
                {
                    results.Add(new ReportObservation("Missing outcome definition.", "fail"));
                    continue;
                }
                if(!ConfigurationSupported(check))
                {results.Add(new ReportObservation($"{Describe(check)} · Unsupported candidate; configuration not evaluated and excluded from score.","untested"));continue;}
                if (check.tracking == TrackingMode.Tester)
                {
                    var issuesForReview = (check.participants ?? Array.Empty<Participant>()).SelectMany(ParticipantIssues).ToList();
                    results.Add(new ReportObservation($"{Describe(check)} · " + (issuesForReview.Count > 0 ? string.Join(". ", issuesForReview) :
                        check.tracking == TrackingMode.Tester && !string.IsNullOrWhiteSpace(check.acceptanceCriteria) ? "Tester assessment configured; no automatic execution claim." : "Tracking not configured; discovered candidate remains untested."),
                        issuesForReview.Count > 0 ? "fail" : check.tracking == TrackingMode.Tester && !string.IsNullOrWhiteSpace(check.acceptanceCriteria) ? "pass" : "untested"));
                    continue;
                }

                if (check.repetition?.enabled == true)
                {
                    issues.AddRange(RepetitionIssues(check));
                    results.Add(new ReportObservation($"{Describe(check)} · {(issues.Count == 0 ? "Configuration valid." : string.Join(". ", issues))}", issues.Count == 0 ? "pass" : "fail"));
                    continue;
                }
                bool missingMethodAdapter = !string.IsNullOrEmpty(check.methodTrigger) && report.connections.Where((connection, index) => MatchesTrigger(check, index)).Any(connection => !connection.observedByProbe);
                if ((check.observedDirection == 0 || check.expectationReviewed) && !report.connections.Where((connection, index) => MatchesTrigger(check, index)).Any(connection => connection.observedByProbe) && !missingMethodAdapter)
                    issues.Add("Trigger is missing or unsupported");
                if (check.tracking == TrackingMode.NoCode ? ResolveNoCodeReader(check, true) == null : check.observedDirection == 0 ? ResolveReader(check, configurationOnly: true) == null : DirectField(check).field == null)
                    issues.Add("Outcome target or boolean member could not be resolved");
                if (check.tracking == TrackingMode.NoCode && (!check.expectationReviewed || string.IsNullOrWhiteSpace(check.acceptanceCriteria)))
                    issues.Add("Review the no-code acceptance criteria before capture");
                if (!string.IsNullOrEmpty(check.methodTrigger) && DirectField(check).owner is Component methodOwner && ReadMethodGuard(check, methodOwner) == null)
                    issues.Add("Method precondition field is missing or unsupported");
                if (!string.IsNullOrEmpty(check.eventGuardMember) && ReadEventGuard(check) == null)
                    issues.Add("Event receiver precondition field is missing or unsupported");
                if ((!string.IsNullOrEmpty(check.animationStates) || check.terminalHandoff) && DirectField(check).owner is Component animatedOwner)
                {
                    var animator = animatedOwner.GetComponent<Animator>();
                    if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
                        issues.Add("Animation hand-off requires an enabled Animator with a controller");
                    if (check.terminalHandoff && !animatedOwner.GetComponents<Behaviour>().Any(item => item.GetType().FullName == check.terminalDisabledComponent))
                        issues.Add("Terminal hand-off receiver is missing");
                }
                if ((!string.IsNullOrWhiteSpace(check.approachTriggerPath) || !string.IsNullOrEmpty(check.approachTriggerBinding)) && ResolveApproach(check) == null)
                    issues.Add("Approach requires a unique actor with a collider and a unique area with a trigger collider");
                if ((!string.IsNullOrWhiteSpace(check.resetEvent) || !string.IsNullOrEmpty(check.resetBinding)) &&
                    !report.connections.Where((connection, index) => MatchesEvent(index, check.resetEvent, check.resetBinding, check.resetMember)).Any(connection => connection.observedByProbe))
                    issues.Add("Reset event is missing or unsupported");
                if (!(check.seconds >= 0 && check.seconds <= 120) ||
                    ((!string.IsNullOrWhiteSpace(check.approachTriggerPath) || !string.IsNullOrEmpty(check.approachTriggerBinding)) &&
                        !(check.approachTimeoutSeconds >= 1 && check.approachTimeoutSeconds <= 120)))
                    issues.Add("Timeout is outside the supported range");

                var participants = check.participants ?? Array.Empty<Participant>();
                foreach (var participant in participants.Where(item => string.IsNullOrWhiteSpace(item?.alternativeGroup)))
                    issues.AddRange(ParticipantIssues(participant));
                foreach (var group in participants.Where(item => !string.IsNullOrWhiteSpace(item?.alternativeGroup))
                    .GroupBy(item => item.alternativeGroup, StringComparer.Ordinal))
                    if (!group.Any(item => ParticipantIssues(item).Count == 0))
                        issues.Add($"No configured participant satisfies alternative group {group.Key}");
                bool valid = issues.Count == 0;
                if (missingMethodAdapter)
                {
                    var outcome = report.outcomes[Array.IndexOf(this.checks, check)];
                    outcome.supportStatus = "unsupported";
                    outcome.supportReason = "The runtime assembly lacks required method-observation hooks; no automatic execution claim.";
                }
                results.Add(new ReportObservation($"{Describe(check)} · {(valid ? missingMethodAdapter ? "Method observation unavailable; unsupported, not a configuration failure." : "Configuration valid." : string.Join(". ", issues) + ".")}",
                    valid ? missingMethodAdapter ? "untested" : "pass" : "fail"));
            }
            return results.ToArray();
        }

        private List<string> ParticipantIssues(Participant participant)
        {
            var issues = new List<string>();
                    if (participant == null || string.IsNullOrWhiteSpace(participant.path))
                    {
                        issues.Add("A required participant has no scene path");
                        return issues;
                    }
                    var item = ProcedureSceneBindings.Resolve(scene, participant.binding, participant.path);
                    if (item == null)
                    {
                        issues.Add($"{participant.path} is missing or ambiguous");
                        return issues;
                    }

                    if (!string.IsNullOrWhiteSpace(participant.expectedTag) && item.tag != participant.expectedTag)
                        issues.Add($"{participant.path} has tag {item.tag}; expected {participant.expectedTag}");
                    if ((participant.requireLayerMask || participant.allowedLayers != 0) && (participant.allowedLayers & (1 << item.layer)) == 0)
                        issues.Add($"{participant.path} layer {item.layer} is excluded by required mask {participant.allowedLayers}");
                    if (participant.expectedLayer >= 0 && item.layer != participant.expectedLayer)
                        issues.Add($"{participant.path} has layer {item.layer}; expected {participant.expectedLayer}");
                    foreach (string required in (participant.requiredComponents ?? "").Split(',').Select(name => name.Trim()).Where(name => name.Length > 0))
                        if (!(participant.includeChildComponents?item.GetComponentsInChildren<Component>(true):item.GetComponents<Component>()).Any(component => MatchesComponent(component, required) && ComponentEnabled(component)))
                            issues.Add($"{participant.path} requires an enabled {required} (missing or disabled)");

            issues.AddRange(ProcedureConfigurationRules.Validate(scene,item,participant));

            return issues;
        }

        private static bool ComponentEnabled(Component component) => component switch
        {
            Rigidbody2D body => body.simulated,
            Rigidbody body => body.detectCollisions,
            Collider collider => collider.enabled,
            Collider2D collider => collider.enabled,
            Renderer renderer => renderer.enabled,
            Behaviour behaviour => behaviour.enabled,
            _ => component != null
        };

        private static bool MatchesComponent(Component component, string name)
        {
            for (var type = component == null ? null : component.GetType(); type != null; type = type.BaseType)
                if (type.Name == name || type.FullName == name)
                    return true;
            return false;
        }

        private static string[] Prerequisites(OutcomeCheck step) =>
            (step?.prerequisites ?? "").Split(',').Select(id => id.Trim()).Where(id => id.Length > 0).Distinct().ToArray();

        public static ReportObservation[] ValidatePrerequisites(OutcomeCheck[] steps)
        {
            if (steps == null)
                return Array.Empty<ReportObservation>();
            var ids = steps.Where(step => !string.IsNullOrWhiteSpace(step?.stepId))
                .GroupBy(step => step.stepId.Trim(), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            var results = new ReportObservation[steps.Length];
            for (int i = 0; i < steps.Length; i++)
            {
                var step = steps[i];
                string problem = step == null ? "Step definition is missing." :
                    ValidateChain(step, ids, new HashSet<OutcomeCheck>(), new HashSet<OutcomeCheck>());
                results[i] = new ReportObservation($"Step {i + 1} · {problem ?? "Prerequisites valid."}",
                    problem == null ? "pass" : "fail");
            }
            return results;
        }

        private static string ValidateChain(OutcomeCheck step, Dictionary<string, OutcomeCheck[]> ids,
            HashSet<OutcomeCheck> path, HashSet<OutcomeCheck> verified)
        {
            if (verified.Contains(step))
                return null;
            if (!string.IsNullOrWhiteSpace(step.stepId) && ids[step.stepId.Trim()].Length != 1)
                return $"Duplicate step ID {step.stepId}.";
            if (!path.Add(step))
                return "Prerequisites contain a cycle.";
            foreach (string id in Prerequisites(step))
            {
                if (!ids.TryGetValue(id, out var matches) || matches.Length != 1)
                    return $"Prerequisite {id} is missing or ambiguous.";
                string problem = ValidateChain(matches[0], ids, path, verified);
                if (problem != null)
                    return problem;
            }
            path.Remove(step);
            verified.Add(step);
            return null;
        }

        private ReportObservation[] configuration, graph;
        private readonly Dictionary<OutcomeCheck, (Component owner, FieldInfo field, double previous)> directStates =
            new Dictionary<OutcomeCheck, (Component, FieldInfo, double)>();
        private static bool AnimationMatches(Component owner, string states)
        {
            var animator = owner.GetComponent<Animator>();
            return animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null &&
                states.Split('|').Any(state => animator.GetCurrentAnimatorStateInfo(0).IsName(state));
        }

        private (Component owner, FieldInfo field) DirectField(OutcomeCheck check)
        {
            var target = ProcedureSceneBindings.Resolve(scene, check.targetBinding, check.targetPath);
            if (target == null)
                return default;
            var owners = target.GetComponents<MonoBehaviour>().Where(owner => owner != null &&
                (owner.GetType().Name == check.component || owner.GetType().FullName == check.component)).ToArray();
            if (owners.Length != 1)
                return default;
            var field = owners[0].GetType().GetField(check.member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return field?.FieldType == typeof(int) ? (owners[0], field) : default;
        }

        internal void StartEvaluation(string editorTarget)
        {
            report.editorTarget = editorTarget;
            InitializeDirectStates(checks);
            graph = ValidatePrerequisites(checks);
            report.connectivityReport = graph;
            RefreshConfiguration();
            StartRepetitions(checks);
            Application.logMessageReceived += ObserveRuntimeError;
            detach.Add(() => Application.logMessageReceived -= ObserveRuntimeError);
            foreach (var check in checks.Where(check => check.tracking == TrackingMode.NoCode && check.observeAtCaptureStart &&
                check.expectationReviewed && (!IsRuntime(check.targetBinding) || ProcedureSceneBindings.Resolve(scene, check.targetBinding, null) != null)))
                StartNoCodeWindow(check);
        }

        private void StartNoCodeWindow(OutcomeCheck check)
        {
            int index = report.connections.FindIndex(connection => connection.kind == "No-code state window from capture start" &&
                syntheticChecks[report.connections.IndexOf(connection)].Contains(check));
            Record(index);
        }

        private void InitializeDirectStates(IEnumerable<OutcomeCheck> candidates)
        {
            foreach (var check in candidates.Where(check => check.tracking == TrackingMode.Automatic && check.observedDirection != 0))
            {
                if (check.repetition?.enabled == true) continue;
                var state = DirectField(check);
                if (state.field != null)
                    directStates[check] = (state.owner, state.field, Convert.ToDouble(state.field.GetValue(state.owner)));
            }
        }

        private void RefreshConfiguration()
        {
            configuration = CheckConfiguration(checks);
            report.configurationReport = configuration;
            var objectFindings = new List<ReportObservation>();
            var unique = checks.Where(ConfigurationSupported).SelectMany(check => check.participants ?? Array.Empty<Participant>())
                .GroupBy(item => JsonUtility.ToJson(item), StringComparer.Ordinal);
            foreach (var group in unique)
            {
                var participant = group.First();
                var issues = ParticipantIssues(participant);
                bool valid = issues.Count == 0;
                objectFindings.Add(new ReportObservation(
                    $"{participant?.path ?? "Missing participant"} · {(valid ? "Configuration valid (configured requirements only)" : "Configuration failed - " + string.Join(". ", issues))}",
                    valid ? "pass" : "fail"));
            }
            report.objectConfigurationReport = objectFindings.ToArray();
        }

        private void ObserveRuntimeError(string message, string stack, LogType type)
        {
            if ((pending.Count > 0 || repetitions.Count > 0) && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                report.runtimeErrors++;
        }

        private static bool ConfigurationSupported(OutcomeCheck c)=>c!=null&&c.tracking!=TrackingMode.NeedsReview&&
            !(c.tracking==TrackingMode.Automatic&&c.observedDirection!=0&&!c.expectationReviewed&&string.IsNullOrEmpty(c.methodTrigger)&&string.IsNullOrEmpty(c.contactTag)&&c.repetition?.enabled!=true);
        internal void FinishEvaluation()
        {
            RefreshOutcomeSummaries();
            for (int i = 0; i < checks.Length; i++)
            {
                var check = checks[i];
                var outcome = report.outcomes[i];
                outcome.expectationOrigin = string.IsNullOrEmpty(check.sourceEvidence) ? "Configured expectation" : "Implementation discovery evidence";
                outcome.approvedRequirement = check.approvedRequirement;
                outcome.requirementVerdict = "unapproved";
                if (check.approvedRequirement?.IsApproved != true) continue;
                outcome.requirementVerdict = "untested";
                outcome.requirementEvidence = "Approved design requirement has no independent automated comparison.";
                if (check.approvedRequirement.useConfiguredVerification && check.tracking == TrackingMode.NoCode && check.expectationReviewed)
                {
                    outcome.requirementVerdict = outcome.status;
                    outcome.requirementEvidence = outcome.detail;
                }
                if (repetitions.TryGetValue(check, out var repetition) && repetition.requirementTracker != null)
                {
                    outcome.requirementVerdict = repetition.requirementTracker.Status;
                    outcome.requirementEvidence = repetition.requirementTracker.Summary;
                }
            }
            Score(report, checks.Length);
        }

        private void RefreshOutcomeSummaries()
        {
            foreach (var pair in executions)
            {
                var list = pair.Value;
                var applicable = list.Where(item => !IsResetWindow(item.status, item.resetWindow, item.detail)).ToArray();
                string status = applicable.Any(item => item.status == "fail") ? "fail" : applicable.Any(item => item.status != "pass") ? "untested" : applicable.Length > 0 ? "pass" : "untested";
                var selected = list.Last(item => item.status == status);
                var summary = new OutcomeResult { description = selected.description, trigger = selected.trigger, expectedState = selected.expectedState,
                    observedState = selected.observedState, prerequisiteIds = selected.prerequisiteIds, tracking = selected.tracking,
                    acceptanceCriteria = selected.acceptanceCriteria, status = status,
                    detail = $"{list.Count} occurrence(s): {list.Count(item => item.status == "pass")} passed, {list.Count(item => item.status == "fail")} failed, {list.Count(item => item.status == "untested")} untested. " + selected.detail,
                    occurrences = list.Select((item, index) => new OutcomeOccurrence { number = index + 1, status = item.status, detail = item.detail, observedState = item.observedState, resetWindow = item.resetWindow }).ToArray() };
                RescoreOccurrenceSummary(summary);
                report.outcomes[Array.IndexOf(checks, pair.Key)] = summary;
            }
        }

        internal static void Score(Capture report, int count)
        {
            report.proceduralScoringVersion = CurrentProcedureScoringVersion;
            report.approvedQuality = ScoreApprovedRequirements(report);
            var result = report.procedural = new ScoredCheck("Configured gameplay steps complete in prerequisite order and produce their expected outcomes.");
            if (count == 0)
                return;
            var graph = report.connectivityReport ?? Array.Empty<ReportObservation>();
            var configFindings = (report.configurationReport ?? Array.Empty<ReportObservation>()).Concat(report.objectConfigurationReport ?? Array.Empty<ReportObservation>()).ToArray();
            var evaluatedConfig = configFindings.Where(check => check.status == "pass" || check.status == "fail").ToArray();
            int pendingConfig = configFindings.Length - evaluatedConfig.Length;
            float config = evaluatedConfig.Length == 0 ? 0 : evaluatedConfig.Count(check => check.status == "pass") / (float)evaluatedConfig.Length;
            float connectivity = graph.Count(check => check.status == "pass") / (float)count;
            var coverage = Coverage(report);
            int measured = coverage.automated + coverage.manual;
            float execution = Mathf.Max(0, report.outcomes.Sum(ExecutionCredit) / count -
                .05f * (report.orderViolations + report.timeouts + report.runtimeErrors));
            result.observations = configFindings.Concat(graph).Concat(report.outcomes.Select(outcome =>
                new ReportObservation($"{EvidenceLabel(outcome)} · {outcome.description} · {outcome.detail}", Verdict(outcome)))).ToArray();
            result.observed = $"Configuration {config:P0} ({evaluatedConfig.Count(check => check.status == "pass")}/{evaluatedConfig.Length} evaluated checks; {pendingConfig} untested/review findings excluded) · Connectivity {connectivity:P0} · Execution coverage {measured}/{count}.";
            result.observed += $" Automated {coverage.automated}/{count} · Tester assessed {coverage.manual}/{count} · Untested {coverage.untested}/{count}.";
            var split = CoverageBreakdown(report);
            result.observed += $" Remaining: supported untested {split.Count(ProcedureCoverageKind.SupportedUntested)}, unsupported {split.Count(ProcedureCoverageKind.Unsupported)}, awaiting tester {split.Count(ProcedureCoverageKind.AwaitingTester)}, support unknown {split.Count(ProcedureCoverageKind.Unknown)}.";
            if (coverage.manual > 0) result.observed += " Score includes explicitly labelled tester assessments; manual evidence does not establish automated prerequisite order.";
            var design = ApprovedRequirementCoverage(report);
            if (design.approved > 0)
                result.observed += $" Approved requirements verified {design.verified}/{design.approved}.";
            if (measured == 0 && design.approved == 0)
                return;
            result.Record(config == 1 && connectivity == 1 && execution == 1,
                .40f * config + .20f * connectivity + .40f * execution,
                $"{result.observed} Execution {execution:P0} · Order violations {report.orderViolations} · Timeouts {report.timeouts} · Runtime errors {report.runtimeErrors}.");
        }

        private static bool IsResetWindow(string status, bool reset, string detail) => status == "untested" &&
            (reset || detail == "The reset event occurred before the approach check completed."); // Explicit legacy reset evidence only.

        internal static void RescoreOccurrenceSummary(OutcomeResult result)
        {
            var windows = result.occurrences;
            if (windows == null || windows.Length == 0) return;
            foreach (var window in windows)
                window.resetWindow = IsResetWindow(window.status, window.resetWindow, window.detail);
            var applicable = windows.Where(window => !window.resetWindow).ToArray();
            string status = applicable.Any(window => window.status == "fail") ? "fail" :
                applicable.Any(window => window.status != "pass") ? "untested" : applicable.Length > 0 ? "pass" : "untested";
            var selected = windows.Last(window => window.status == status);
            result.status = status; result.observedState = selected.observedState;
            result.detail = $"{windows.Length} occurrence(s): {windows.Count(window => window.status == "pass")} passed, {windows.Count(window => window.status == "fail")} failed, " +
                $"{windows.Count(window => window.resetWindow)} reset/cancelled, {windows.Count(window => window.status == "untested" && !window.resetWindow)} other untested. " + selected.detail;
        }

        private void Record(int connection, bool evaluateOutcomes = true, string detail = null)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var outcome = pending[i];
                if (outcome.inApproach == null || !MatchesEvent(connection, outcome.check.resetEvent, outcome.check.resetBinding, outcome.check.resetMember))
                    continue;
                outcome.result.detail = "The reset event occurred before the approach check completed.";
                outcome.result.resetWindow = outcome.result.status == "untested";
                triggered.Remove(outcome.check);
                pending.RemoveAt(i);
            }
            foreach (var check in checks.Where(check => evaluateOutcomes))
                if (check.repetition?.enabled == true || check.tracking == TrackingMode.NeedsReview || check.tracking == TrackingMode.Tester ||
                    (check.tracking == TrackingMode.NoCode && !check.expectationReviewed) || check.observedDirection != 0 && !check.expectationReviewed)
                    continue;
                else if (MatchesTrigger(check, connection))
                {
                    if (ReadEventGuard(check) == true) BeginOutcome(check);
                    else report.outcomes[Array.IndexOf(checks, check)].detail = "Event observed, but the discovered receiver precondition was blocked or unreadable. No outcome pass claimed.";
                }
            if (report.events.Count == MaximumEvents)
            {
                report.omitted++;
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble - started;
            var last = report.events.LastOrDefault();
            if (last != null && last.connection == connection && last.detail == detail &&
                Time.frameCount - last.lastFrame <= 1 && now - last.lastSeconds <= .25)
            {
                last.lastFrame = Time.frameCount; last.lastSeconds = now; last.count++;
                return;
            }
            report.events.Add(new Occurrence
            {
                connection = connection, frame = Time.frameCount,
                seconds = now, detail = detail, lastFrame = Time.frameCount, lastSeconds = now, count = 1
            });
        }

        private static string ExpectedState(OutcomeCheck check) =>
            check.repetition?.enabled == true ? $"{check.targetPath} · {check.repetition.Expectation(check.member)}" :
            check.tracking != TrackingMode.Automatic ? $"{check.targetPath} · {check.acceptanceCriteria ?? "Discovered candidate; define acceptance criteria"}" :
            check.observedDirection != 0 ? $"{check.targetPath} · {check.component}.{check.member} must {(check.observedDirection > 0 ? "increase" : "decrease")} after its trigger" +
                (string.IsNullOrEmpty(check.animationStates) ? "" : $"; animation {check.animationStates} → {check.completionMethod} → {check.completionAnimationStates}") +
                (!check.terminalHandoff ? "" : $"; at {check.terminalValue}, animation {check.terminalAnimation} and disabled {check.terminalDisabledComponent}") :
            $"{check.targetPath} · {check.component}.{check.member} = {check.expected}";

        private static string Describe(OutcomeCheck check) =>
            $"{ExpectedState(check)} · Trigger {check.trigger}";

        private void BeginOutcome(OutcomeCheck check)
        {
            RefreshOutcomeSummaries();
            triggered.Add(check);
            int index = Array.IndexOf(checks, check);
            report.outcomes[index] = new OutcomeResult
            {
                description = Describe(check), trigger = check.trigger, expectedState = ExpectedState(check),
                tracking = check.tracking, acceptanceCriteria = check.acceptanceCriteria,
                prerequisiteIds = check.prerequisites, status = "untested", detail = "Outcome window did not finish."
            };
            var result = report.outcomes[index];
            if (!executions.TryGetValue(check, out var history)) executions[check] = history = new List<OutcomeResult>();
            history.Add(result);
            var observation = new PendingOutcome { check = check, result = result };
            if (graph != null && graph[index].status != "pass")
            {
                result.detail = "Prerequisite validation did not pass for this step.";
                return;
            }
            foreach (string required in Prerequisites(check))
            {
                int prerequisite = Array.FindIndex(checks, step => step?.stepId?.Trim() == required);
                if (prerequisite >= 0 && report.outcomes[prerequisite].status == "pass")
                    continue;
                result.status = "fail";
                result.detail = $"Triggered before prerequisite {required} passed.";
                report.orderViolations++;
                return;
            }
            Func<bool> read;
            if (check.tracking == TrackingMode.NoCode)
                read = ResolveNoCodeReader(check);
            else if (check.observedDirection != 0)
            {
                var field = DirectField(check);
                if (field.owner == null || field.field == null)
                    read = null;
                else
                {
                    double before = directStates.TryGetValue(check, out var observed) ? observed.previous : Convert.ToDouble(field.field.GetValue(field.owner));
                    bool transitioned = false;
                    read = () =>
                    {
                        double after = Convert.ToDouble(field.field.GetValue(field.owner));
                        transitioned |= check.observedDirection > 0 ? after > before : after < before;
                        bool animation = string.IsNullOrEmpty(check.animationStates) || AnimationMatches(field.owner, check.animationStates);
                        if (animation && !string.IsNullOrEmpty(check.animationStates)) observation.animationSeen = true;
                        bool completed = string.IsNullOrEmpty(check.completionMethod) || observation.completionSeen;
                        bool finalAnimation = string.IsNullOrEmpty(check.completionAnimationStates) || AnimationMatches(field.owner, check.completionAnimationStates);
                        bool terminal = !check.terminalHandoff || after != check.terminalValue ||
                            (AnimationMatches(field.owner, check.terminalAnimation) && field.owner.GetComponents<Behaviour>().Any(item =>
                                item.GetType().FullName == check.terminalDisabledComponent && !item.enabled));
                        result.observedState = $"{before} → {after}" +
                            (string.IsNullOrEmpty(check.animationStates) ? "" : $" · animation started: {observation.animationSeen} · completion callback: {completed} · completion animation: {finalAnimation}") +
                            (!check.terminalHandoff ? "" : $" · terminal hand-off required: {after == check.terminalValue} · verified: {terminal}");
                        return transitioned && (string.IsNullOrEmpty(check.animationStates) || observation.animationSeen) && completed && finalAnimation && terminal;
                    };
                }
            }
            else
                read = ResolveReader(check);
            if (read == null)
            {
                result.detail = "The target or boolean state could not be resolved uniquely.";
                return;
            }
            Func<bool> inApproach = null;
            if (!string.IsNullOrEmpty(check.approachTriggerPath) || !string.IsNullOrEmpty(check.approachTriggerBinding))
            {
                inApproach = ResolveApproach(check);
                if (inApproach == null)
                {
                    result.detail = "The approach actor or trigger colliders could not be resolved.";
                    return;
                }
                result.detail = "No fresh approach completed during capture.";
            }
            observation.read = read; observation.inApproach = inApproach;
            observation.deadline = Time.realtimeSinceStartupAsDouble + (inApproach == null ? check.seconds : check.approachTimeoutSeconds);
            observation.approachDeadline = observation.deadline;
            pending.Add(observation);
            SampleOutcomes();
        }

        private Func<bool> ResolveApproach(OutcomeCheck check)
        {
            var actor = ProcedureSceneBindings.Resolve(scene, check.approachActorBinding, check.approachActorPath);
            var area = ProcedureSceneBindings.Resolve(scene, check.approachTriggerBinding, check.approachTriggerPath);
            if (actor == null || area == null)
                return null;
            var actors = actor.GetComponentsInChildren<Collider>(true);
            var triggers = Array.FindAll(area.GetComponents<Collider>(), collider => collider.isTrigger);
            if (actors.Length == 0 || triggers.Length == 0)
                return null;
            if (observing)
            {
                var key = (actor, area);
                if (!approachObservers.TryGetValue(key, out var sensor))
                {
                    sensor = area.AddComponent<ProcedureApproachObserver3D>();
                    sensor.hideFlags = HideFlags.HideAndDontSave;
                    sensor.actor = actor.transform;
                    sensor.actorBody = actor.GetComponent<Rigidbody>();
                    sensor.Initialize(actors, triggers);
                    approachObservers.Add(key, sensor);
                    detach.Add(() => { if (sensor != null) UnityEngine.Object.DestroyImmediate(sensor); });
                }
                return () => sensor != null && sensor.Inside && triggers.Any(trigger => trigger != null && trigger.enabled && trigger.gameObject.activeInHierarchy);
            }
            return () =>
            {
                foreach (var trigger in triggers)
                    foreach (var body in actors)
                        if (trigger != null && trigger.enabled && trigger.gameObject.activeInHierarchy &&
                            body != null && body.enabled && !body.isTrigger && body.gameObject.activeInHierarchy &&
                            !Physics.GetIgnoreLayerCollision(trigger.gameObject.layer, body.gameObject.layer) &&
                            !Physics.GetIgnoreCollision(trigger, body) &&
                            Physics.ComputePenetration(trigger, trigger.transform.position, trigger.transform.rotation,
                                body, body.transform.position, body.transform.rotation, out _, out _))
                            return true;
                return false;
            };
        }

        private Func<bool> ResolveReader(OutcomeCheck check, bool configurationOnly = false)
        {
            var target = ProcedureSceneBindings.Resolve(scene, check.targetBinding, check.targetPath);
            if (target == null)
                return null;

            Component match = null;
            foreach (var component in target.GetComponents<Component>())
            {
                if (component == null)
                    continue;
                var type = component.GetType();
                if (type.Name != check.component && type.FullName != check.component)
                    continue;
                if (match != null)
                    return null;
                match = component;
            }
            if (check.animatorParameter)
            {
                if (!(match is Animator animator) || animator.runtimeAnimatorController == null)
                    return null;
                AnimatorControllerParameter[] parameters;
                if (configurationOnly)
                {
#if UNITY_EDITOR
                    var controller = animator.runtimeAnimatorController;
                    while (controller is AnimatorOverrideController overrides)
                        controller = overrides.runtimeAnimatorController;
                    if (controller is UnityEditor.Animations.AnimatorController asset)
                        parameters = asset.parameters;
                    else
                        return null;
#else
                    parameters = animator.parameters;
#endif
                }
                else
                    parameters = animator.parameters;
                foreach (var parameter in parameters)
                    if (parameter.name == check.member && parameter.type == AnimatorControllerParameterType.Bool)
                        return () => animator.GetBool(parameter.nameHash);
                return null;
            }

            for (Type type = match?.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
            {
                var field = type.GetField(check.member, BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field?.FieldType == typeof(bool))
                    return () => (bool)field.GetValue(match);
            }
            return null;
        }

        internal void SampleOutcomes()
        {
            foreach (var entry in directStates.ToArray())
            {
                var check = entry.Key;
                var state = entry.Value;
                if (state.owner == null)
                    continue;
                double value = Convert.ToDouble(state.field.GetValue(state.owner));
                if (!check.expectationReviewed && value != state.previous && !triggered.Contains(check))
                {
                    int index = Array.IndexOf(checks, check);

                    report.outcomes[index].status = "untested";
                    report.outcomes[index].observedState = value.ToString();
                    report.outcomes[index].detail = $"Field transition {state.previous} → {value}. Diagnostic observation. A reviewed expectation and an independently observed trigger are required for execution credit.";
                    triggered.Add(check);
                    int connection = report.connections.Count;
                    report.connections.Add(new Connection { source = check.trigger, kind = "Diagnostic field observation",
                        receivers = new[] { "State changed; procedure execution is not verified" } });
                    if (report.events.Count < MaximumEvents)
                        report.events.Add(new Occurrence { connection = connection, frame = Time.frameCount,
                            seconds = Time.realtimeSinceStartupAsDouble - started, detail = report.outcomes[index].detail });
                    else report.omitted++;
                }
                directStates[check] = (state.owner, state.field, value);
            }
            double now = Time.realtimeSinceStartupAsDouble;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var outcome = pending[i];
                if (outcome.inApproach != null)
                {
                    bool inside = outcome.inApproach();
                    if (!outcome.approachStarted)
                    {
                        if (now >= outcome.deadline)
                        {
                            outcome.result.status = "untested";
                            outcome.result.detail = $"Supported but untested: actor {outcome.check.approachActorPath} did not complete a fresh approach to {outcome.check.approachTriggerPath} before the observation deadline. No gameplay failure is inferred without the required stimulus.";
                            pending.RemoveAt(i);
                            continue;
                        }
                        outcome.wasOutside |= !inside;
                        if (!inside || !outcome.wasOutside)
                            continue;
                        outcome.approachStarted = true;
                        try { outcome.initialState = outcome.read(); }
                        catch (Exception)
                        {
                            outcome.result.detail = "State became unreadable at approach entry; no pass claimed.";
                            pending.RemoveAt(i);
                            continue;
                        }
                        outcome.enteredAt = now;
                        outcome.approachEntries++;
                        outcome.deadline = now + outcome.check.seconds;
                        outcome.result.detail = "Approach observed. The state window did not finish.";
                    }
                    else if (!inside)
                    {
                        outcome.result.detail = $"Approach {outcome.approachEntries} interrupted after {now - outcome.enteredAt:F2}s of {outcome.check.seconds:F2}s. Waiting for a fresh entry; no pass claimed.";
                        outcome.approachStarted = false;
                        outcome.wasOutside = true;
                        outcome.deadline = outcome.approachDeadline;
                        continue;
                    }
                }
                bool matches;
                try
                {
                    bool state = outcome.read();
                    if (outcome.check.observedDirection == 0 && outcome.check.tracking != TrackingMode.NoCode)
                        outcome.result.observedState = state.ToString();
                    matches = outcome.check.tracking == TrackingMode.NoCode ? state : state == (outcome.check.observedDirection != 0 || outcome.check.expected);
                    if (outcome.check.requireTransition && outcome.inApproach != null)
                        matches &= outcome.initialState != outcome.check.expected;
                }
                catch (Exception)
                {
                    outcome.result.detail = "State became unreadable during the outcome window.";
                    pending.RemoveAt(i);
                    continue;
                }
                bool expired = now >= outcome.deadline;
                if (outcome.check.holdForWindow ? matches && !expired : !matches && !expired)
                    continue;
                if (!matches && expired && !outcome.check.holdForWindow)
                    report.timeouts++;
                outcome.result.status = matches ? "pass" : "fail";
                outcome.result.detail = matches ? (outcome.inApproach == null ? "Expected state verified." : $"Expected state verified during approach {outcome.approachEntries}; {now - outcome.enteredAt:F2}s observed, {outcome.check.seconds:F2}s required.") :
                    outcome.check.holdForWindow ? "Observed a different state during the hold window." :
                    "Expected state was not reached before the deadline.";
                pending.RemoveAt(i);
            }
            RefreshOutcomeSummaries();
        }

        internal string ApproachProgress()
        {
            var window = pending.LastOrDefault(item => item.inApproach != null && item.approachStarted) ??
                pending.LastOrDefault(item => item.inApproach != null);
            if (window != null)
                return window.approachStarted ? $"Approach · {window.check.targetPath}.{window.check.member} · stay inside {Math.Min(window.check.seconds, Time.realtimeSinceStartupAsDouble - window.enteredAt):F1}/{window.check.seconds:F1}s" :
                    $"Approach · {window.check.approachTriggerPath} · waiting for a fresh entry · {window.result.detail}";
            int index = Array.FindLastIndex(checks, check => !string.IsNullOrEmpty(check.approachTriggerPath));
            return index < 0 ? null : $"Approach · {report.outcomes[index].status} · {report.outcomes[index].detail}";
        }

        public void Dispose()
        {
            foreach (var remove in detach)
                remove();
            detach.Clear();
        }

        private static string PathOf(Transform transform)
        {
            var names = new Stack<string>();
            for (var node = transform; node != null; node = node.parent)
                names.Push(node.name);
            return string.Join("/", names);
        }
    }
}
