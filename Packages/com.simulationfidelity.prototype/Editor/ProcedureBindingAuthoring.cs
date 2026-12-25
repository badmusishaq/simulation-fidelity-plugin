using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    internal static class ProcedureBindingAuthoring
    {
        internal static string Id(GameObject target)
        {
            if (target == null || string.IsNullOrEmpty(target.scene.path)) return null;
            var id = GlobalObjectId.GetGlobalObjectIdSlow(target);
            return id.targetObjectId != 0 ? id.ToString() : null;
        }

        internal static GameObject Resolve(Scene scene, string id, string path)
        {
            if (string.IsNullOrEmpty(id)) return VisualOutputCapture.FindUnique(scene, path);
            if (GlobalObjectId.TryParse(id, out var globalId) &&
                GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId) is GameObject target && target.scene == scene)
                return target;
            return ProcedureSceneBindings.Resolve(scene, id, path);
        }

        internal static bool Persist(ProjectFidelityProfile profile, GameplayProcedureTrace.OutcomeCheck[] checks, ProjectTimingProbe.ProcedureStep[] steps = null)
        {
            string path = AssetDatabase.GetAssetPath(profile.scene);
            if (string.IsNullOrEmpty(path) || (checks.Length == 0 && (steps == null || steps.Length == 0)) || EditorApplication.isPlayingOrWillChangePlaymode)
                return false;
            var scene = SceneManager.GetSceneByPath(path);
            bool temporary = !scene.IsValid() || !scene.isLoaded;
            if (temporary) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try { return Persist(scene, checks, steps); }
            finally
            {
                if (temporary) EditorSceneManager.CloseScene(scene, true);
            }
        }

        internal static bool Persist(Scene scene, GameplayProcedureTrace.OutcomeCheck[] checks, ProjectTimingProbe.ProcedureStep[] steps = null)
        {
            if (string.IsNullOrEmpty(scene.path) || EditorApplication.isPlayingOrWillChangePlaymode) return false;
            var bindings = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            string Bind(string id, string path)
            {
                var target = Resolve(scene, id, path);
                id = string.IsNullOrEmpty(id) ? Id(target) : id;
                if (!string.IsNullOrEmpty(id) && target != null && !id.StartsWith(ProcedureSceneBindings.RuntimePrefix, StringComparison.Ordinal))
                    bindings[id] = target;
                return id;
            }

            (string id, string member) BindEvent(string id, string member, string label)
            {
                if (!string.IsNullOrEmpty(id)) return (Bind(id, null), member);
                int separator = label?.IndexOf(" · ", StringComparison.Ordinal) ?? -1;
                if (separator < 0) return (id, member);
                var target = VisualOutputCapture.FindUnique(scene, label.Substring(0, separator));
                if (target == null) return (id, member);
                string suffix = label.Substring(separator + 3);
                var matches = new List<string>();
                foreach (var component in target.GetComponents<MonoBehaviour>())
                {
                    if (component == null) continue;
                    for (var type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                            if (suffix == component.GetType().Name + "." + field.Name &&
                                !field.IsNotSerialized && (field.IsPublic || field.IsDefined(typeof(SerializeField), false)) &&
                                typeof(UnityEvent).IsAssignableFrom(field.FieldType))
                                matches.Add(type.FullName + "." + field.Name);
                }
                if (matches.Count == 1) return (Bind(Id(target), null), matches[0]);
                var synthetic = checks.Where(check => check != null && check.trigger == label &&
                    !string.IsNullOrEmpty(check.SyntheticMember) &&
                    (check.targetBinding == Id(target) ||
                     (string.IsNullOrEmpty(check.targetBinding) && check.targetPath == label.Substring(0, separator))))
                    .Select(check => check.SyntheticMember).Distinct().ToArray();
                return matches.Count == 0 && synthetic.Length == 1 ? (Bind(Id(target), null), synthetic[0]) : (id, member);
            }

            foreach (var check in checks.Where(check => check != null))
            {
                check.targetBinding = Bind(check.targetBinding, check.targetPath);
                check.eventGuardBinding = Bind(check.eventGuardBinding, check.eventGuardPath);
                check.approachActorBinding = Bind(check.approachActorBinding, check.approachActorPath);
                check.approachTriggerBinding = Bind(check.approachTriggerBinding, check.approachTriggerPath);
                (check.triggerBinding, check.triggerMember) = BindEvent(check.triggerBinding, check.triggerMember, check.trigger);
                (check.resetBinding, check.resetMember) = BindEvent(check.resetBinding, check.resetMember, check.resetEvent);
                foreach (var participant in check.participants ?? Array.Empty<GameplayProcedureTrace.Participant>())
                {
                    if (participant == null) continue;
                    participant.binding = Bind(participant.binding, participant.path);
                    foreach (var collision in participant.collisions ?? Array.Empty<ProcedureCollisionRequirement>())
                        if (collision != null) collision.otherBinding = Bind(collision.otherBinding, collision.otherPath);
                    foreach (var reference in participant.references ?? Array.Empty<ProcedureReferenceRequirement>())
                        if (reference != null) reference.expectedTargetBinding = Bind(reference.expectedTargetBinding, reference.expectedTargetPath);
                }
            }
            foreach (var step in steps ?? Array.Empty<ProjectTimingProbe.ProcedureStep>())
            {
                if (step == null) continue;
                step.actorBinding = Bind(step.actorBinding, step.actorPath);
                step.destinationBinding = Bind(step.destinationBinding, step.destinationPath);
                step.cameraBinding = Bind(step.cameraBinding, step.cameraPath);
                step.observedObjectBinding = Bind(step.observedObjectBinding, step.observedObjectPath);
                step.attachmentBinding = Bind(step.attachmentBinding, step.attachmentPath);
                (step.eventBinding, step.eventMember) = BindEvent(step.eventBinding, step.eventMember,
                    step.action == ProjectTimingProbe.ProcedureAction.WaitForEvent ? step.input : step.untilEvent);
            }
            if (bindings.Count == 0) return false;

            var table = scene.GetRootGameObjects().Select(root => root.GetComponent<ProcedureSceneBindings>()).FirstOrDefault(item => item != null);
            if (table != null && bindings.All(binding => table.entries.Any(entry => entry.id == binding.Key && entry.target == binding.Value)))
                return scene.isDirty;
            bool wasDirty = scene.isDirty;
            if (table == null)
            {
                var root = new GameObject("Procedure Scene Bindings");
                SceneManager.MoveGameObjectToScene(root, scene);
                table = root.AddComponent<ProcedureSceneBindings>();
                Undo.RegisterCreatedObjectUndo(root, "Add procedure scene bindings");
            }
            Undo.RecordObject(table, "Update procedure scene bindings");
            foreach (var binding in bindings)
            {
                table.entries.RemoveAll(entry => entry.id == binding.Key);
                table.entries.Add(new ProcedureSceneBindings.Entry { id = binding.Key, target = binding.Value });
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if (wasDirty) return true;
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException($"Could not save procedure bindings in {scene.path}.");
            return false;
        }
    }
}
