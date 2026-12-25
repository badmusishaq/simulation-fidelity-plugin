using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: InternalsVisibleTo("SimulationFidelity.Editor")]

namespace SimulationFidelity
{
    // The scene owns these references because project profile assets cannot serialize scene references.
    [AddComponentMenu("")]
    public sealed class ProcedureSceneBindings : MonoBehaviour
    {
        [Serializable]
        internal sealed class Entry
        {
            public string id;
            public GameObject target;
        }

        [SerializeField] internal List<Entry> entries = new();

        private static readonly Dictionary<(int scene, string id), GameObject> spawned = new();
        internal static event Action<Scene, string, GameObject, bool> RegistrationChanged;
        internal const string RuntimePrefix = "runtime:";

        /// <summary>Registers one spawned object for a profile binding named runtime:&lt;key&gt;.
        /// Dispose the registration before pooling or replacing the object. Register before emitting procedure events.</summary>
        public static IDisposable RegisterSpawned(string key, GameObject instance)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Trim() != key || key.StartsWith(RuntimePrefix, StringComparison.Ordinal))
                throw new ArgumentException("Supply the key without the runtime: prefix or surrounding whitespace.", nameof(key));
            if (instance == null || !instance.scene.IsValid() || !instance.scene.isLoaded)
                throw new ArgumentException("The instance must belong to a loaded scene.", nameof(instance));
            var scene = instance.scene;
            var slot = (scene.handle, RuntimePrefix + key);
            if (spawned.TryGetValue(slot, out var existing) && existing != null)
                throw new InvalidOperationException($"A procedure instance is already registered for {key} in this scene.");
            var registration = new Registration(scene, slot, instance);
            spawned[slot] = instance;
            try { RegistrationChanged?.Invoke(scene, slot.Item2, instance, true); }
            catch { registration.Dispose(); throw; }
            return registration;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistrations()
        {
            spawned.Clear();
            RegistrationChanged = null;
            SceneManager.sceneUnloaded -= ForgetScene;
            SceneManager.sceneUnloaded += ForgetScene;
        }

        private static void ForgetScene(Scene scene)
        {
            var slots = new List<(int scene, string id)>(spawned.Keys);
            foreach (var slot in slots)
                if (slot.scene == scene.handle) spawned.Remove(slot);
        }

        private sealed class Registration : IDisposable
        {
            private readonly Scene scene;
            private readonly (int scene, string id) slot;
            private readonly GameObject instance;
            private bool disposed;

            internal Registration(Scene scene, (int, string) slot, GameObject instance)
            {
                this.scene = scene;
                this.slot = slot;
                this.instance = instance;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (!spawned.TryGetValue(slot, out var current) || !ReferenceEquals(current, instance)) return;
                spawned.Remove(slot);
                RegistrationChanged?.Invoke(scene, slot.id, instance, false);
            }
        }

        internal static GameObject Resolve(Scene scene, string id, string path)
        {
            if (string.IsNullOrEmpty(id)) return VisualOutputCapture.FindUnique(scene, path);
            if (id.StartsWith(RuntimePrefix, StringComparison.Ordinal))
                return spawned.TryGetValue((scene.handle, id), out var target) && target != null && target.scene == scene ? target : null;

            GameObject match = null;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var table in root.GetComponents<ProcedureSceneBindings>())
                    foreach (var entry in table.entries)
                    {
                        if (entry.id != id || entry.target == null || entry.target.scene != scene) continue;
                        if (match != null && match != entry.target) return null;
                        match = entry.target;
                    }
#if UNITY_EDITOR
            if (match == null && !Application.isPlaying && UnityEditor.GlobalObjectId.TryParse(id, out var globalId) &&
                UnityEditor.GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId) is GameObject authored && authored.scene == scene)
                return authored;
#endif
            return match;
        }

        internal static Dictionary<GameObject, string> AuthoredIds(Scene scene)
        {
            var result = new Dictionary<GameObject, string>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var table in root.GetComponents<ProcedureSceneBindings>())
                    foreach (var entry in table.entries)
                        if (entry.target != null && entry.target.scene == scene && !string.IsNullOrEmpty(entry.id))
                            result[entry.target] = entry.id;
            return result;
        }

        internal static IEnumerable<(string id, GameObject target)> Registered(Scene scene)
        {
            foreach (var entry in spawned)
                if (entry.Key.scene == scene.handle && entry.Value != null && entry.Value.scene == scene)
                    yield return (entry.Key.id, entry.Value);
        }
    }
}
