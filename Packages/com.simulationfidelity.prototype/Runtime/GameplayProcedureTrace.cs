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
        internal readonly Capture report = new Capture();

        [Serializable]
        public sealed class Capture
        {
            public string scene, capturedUtc;
            public List<Connection> connections = new List<Connection>();
            public List<Occurrence> events = new List<Occurrence>();
            public int omitted;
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

        internal GameplayProcedureTrace(Scene scene)
        {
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
