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
        }

        internal GameplayProcedureTrace(Scene scene, OutcomeCheck[] checks)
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
                            UnityAction callback = () => Record(index);
                            plain.AddListener(callback);
                            detach.Add(() => plain.RemoveListener(callback));
                            connection.observedByProbe = true;
                        }
                }
        }

        private void Record(int connection)
        {
            foreach (var check in checks)
                if (string.Equals(check.trigger, report.connections[connection].source, StringComparison.Ordinal))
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
            pending.Add(new PendingOutcome
            {
                check = check, read = read, result = result,
                deadline = Time.realtimeSinceStartupAsDouble + Mathf.Clamp(check.seconds, 0, 120)
            });
            SampleOutcomes();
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
                outcome.result.detail = matches ? "Expected state verified." :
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
