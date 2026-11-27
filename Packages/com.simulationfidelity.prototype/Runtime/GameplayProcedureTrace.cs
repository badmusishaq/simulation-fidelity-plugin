#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public sealed class GameplayProcedureTrace : IDisposable
    {
        public const string ActiveKey = "SimulationFidelity.GameplayProcedure.Active";
        public const string FinishKey = "SimulationFidelity.GameplayProcedure.Finish";
        public const string ReportKey = "SimulationFidelity.GameplayProcedure.Report/";
        private const int MaximumEvents = 500;
        private readonly List<Action> detach = new List<Action>();
        private readonly double started = Time.realtimeSinceStartupAsDouble;
        private readonly List<PendingOutcome> pending = new List<PendingOutcome>();
        private readonly OutcomeCheck[] checks;
        private readonly HashSet<OutcomeCheck> triggered = new HashSet<OutcomeCheck>();
        private readonly Scene scene;
        internal readonly Capture report = new Capture();

        [Serializable]
        public sealed class Capture
        {
            public string scene, capturedUtc;
            public string replayStatus, replayDetail;
            public List<Connection> connections = new List<Connection>();
            public List<Occurrence> events = new List<Occurrence>();
            public int omitted;
            public List<OutcomeResult> outcomes = new List<OutcomeResult>();
        }

        [Serializable]
        public sealed class Connection
        {
            public string source;
            public string[] receivers;
            public bool observedByProbe;
        }

        [Serializable]
        public sealed class Occurrence
        {
            public int connection, frame;
            public double seconds;
        }

        [Serializable]
        public sealed class OutcomeCheck
        {
            public string trigger, targetPath, component, member;
            public bool animatorParameter, expected, holdForWindow;
            public float seconds = 2;
            public string approachActorPath, approachTriggerPath, resetEvent;
            public float approachTimeoutSeconds = 60;
        }

        [Serializable]
        public sealed class OutcomeResult
        {
            public string description, status, detail;
        }

        private sealed class PendingOutcome
        {
            public OutcomeCheck check;
            public OutcomeResult result;
            public Func<bool> read;
            public double deadline;
            public Func<bool> inApproach;
            public bool wasOutside, approachStarted;
        }

        public static Connection[] Discover(Scene scene)
        {
            using var trace = new GameplayProcedureTrace(scene, null, observe: false);
            return trace.report.connections.ToArray();
        }

        internal GameplayProcedureTrace(Scene scene, OutcomeCheck[] checks, bool observe = true)
        {
            this.scene = scene;
            this.checks = checks ?? Array.Empty<OutcomeCheck>();
            foreach (var check in this.checks)
                report.outcomes.Add(new OutcomeResult
                {
                    description = Describe(check), status = "untested", detail = "Trigger was not observed."
                });
            report.scene = scene.path;
            report.capturedUtc = DateTime.UtcNow.ToString("O");
            var subscribed = new HashSet<UnityEventBase>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null)
                        continue;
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
                            if (receivers.Count == 0 || !subscribed.Add(signal))
                                continue;
                            int index = report.connections.Count;
                            var connection = new Connection
                            {
                                source = $"{PathOf(component.transform)} · {component.GetType().Name}.{field.Name}",
                                receivers = receivers.ToArray()
                            };
                            report.connections.Add(connection);
                            if (!(signal is UnityEvent plain))
                                continue;
                            connection.observedByProbe = true;
                            if (!observe)
                                continue;
                            UnityAction callback = () => Record(index);
                            plain.AddListener(callback);
                            detach.Add(() => plain.RemoveListener(callback));
                        }
                }
        }

        private void Record(int connection)
        {
            string source = report.connections[connection].source;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var outcome = pending[i];
                if (outcome.inApproach == null || outcome.check.resetEvent != source)
                    continue;
                outcome.result.detail = "The reset event occurred before the approach check completed.";
                triggered.Remove(outcome.check);
                pending.RemoveAt(i);
            }
            foreach (var check in checks)
                if (string.Equals(check.trigger, source, StringComparison.Ordinal))
                    BeginOutcome(check);
            if (report.events.Count == MaximumEvents)
            {
                report.omitted++;
                return;
            }
            report.events.Add(new Occurrence
            {
                connection = connection, frame = Time.frameCount,
                seconds = Time.realtimeSinceStartupAsDouble - started
            });
        }

        private static string Describe(OutcomeCheck check) =>
            $"{check.targetPath} · {check.component}.{check.member} = {check.expected} after {check.trigger}";

        private void BeginOutcome(OutcomeCheck check)
        {
            if (!triggered.Add(check))
                return;
            int index = Array.IndexOf(checks, check);
            report.outcomes[index] = new OutcomeResult
            {
                description = Describe(check), status = "untested", detail = "Outcome window did not finish."
            };
            var result = report.outcomes[index];
            var read = ResolveReader(check);
            if (read == null)
            {
                result.detail = "The target or boolean state could not be resolved uniquely.";
                return;
            }
            Func<bool> inApproach = null;
            if (!string.IsNullOrEmpty(check.approachTriggerPath))
            {
                inApproach = ResolveApproach(check);
                if (inApproach == null)
                {
                    result.detail = "The approach actor or trigger colliders could not be resolved.";
                    return;
                }
                result.detail = "No fresh approach completed during capture.";
            }
            pending.Add(new PendingOutcome
            {
                check = check, read = read, result = result, inApproach = inApproach,
                deadline = Time.realtimeSinceStartupAsDouble + (inApproach == null ? check.seconds : check.approachTimeoutSeconds)
            });
            SampleOutcomes();
        }

        private Func<bool> ResolveApproach(OutcomeCheck check)
        {
            var actor = VisualOutputCapture.FindUnique(scene, check.approachActorPath);
            var area = VisualOutputCapture.FindUnique(scene, check.approachTriggerPath);
            if (actor == null || area == null)
                return null;
            var actors = actor.GetComponentsInChildren<Collider>(true);
            var triggers = Array.FindAll(area.GetComponents<Collider>(), collider => collider.isTrigger);
            if (actors.Length == 0 || triggers.Length == 0)
                return null;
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

        private Func<bool> ResolveReader(OutcomeCheck check)
        {
            var target = VisualOutputCapture.FindUnique(scene, check.targetPath);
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
                foreach (var parameter in animator.parameters)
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
                            outcome.result.detail = "No fresh approach was observed before the deadline.";
                            pending.RemoveAt(i);
                            continue;
                        }
                        outcome.wasOutside |= !inside;
                        if (!inside || !outcome.wasOutside)
                            continue;
                        outcome.approachStarted = true;
                        outcome.deadline = now + outcome.check.seconds;
                        outcome.result.detail = "Approach observed. The state window did not finish.";
                    }
                    else if (!inside)
                    {
                        outcome.result.detail = "The actor left the approach trigger before the state window completed.";
                        pending.RemoveAt(i);
                        continue;
                    }
                }
                bool matches;
                try { matches = outcome.read() == outcome.check.expected; }
                catch (Exception)
                {
                    outcome.result.detail = "State became unreadable during the outcome window.";
                    pending.RemoveAt(i);
                    continue;
                }
                bool expired = now >= outcome.deadline;
                if (outcome.check.holdForWindow ? matches && !expired : !matches && !expired)
                    continue;
                outcome.result.status = matches ? "pass" : "fail";
                outcome.result.detail = matches ? (outcome.inApproach == null ? "Expected state verified." : "Expected state verified during the approach.") :
                    outcome.check.holdForWindow ? "Observed a different state during the hold window." :
                    "Expected state was not reached before the deadline.";
                pending.RemoveAt(i);
            }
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
#endif
