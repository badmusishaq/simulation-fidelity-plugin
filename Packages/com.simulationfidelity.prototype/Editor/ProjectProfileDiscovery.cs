using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    internal static class ProjectProfileDiscovery
    {
        internal static void Generate(ProjectFidelityProfile profile)
        {
            string path = AssetDatabase.GetAssetPath(profile.scene);
            var scene = SceneManager.GetSceneByPath(path);
            bool temporary = !scene.IsValid() || !scene.isLoaded;
            if (temporary)
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var graphics = new List<(string path, bool active)>();
                var canvases = new List<(string path, bool active)>();
                var movers = new List<string>();
                foreach (var root in scene.GetRootGameObjects())
                    Inspect(root.transform, root.name, graphics, canvases, movers);

                string[] bindings = DiscoverBindings();
                Undo.RecordObject(profile, "Generate fidelity profile");
                profile.checklist ??= new ProjectReplayChecklist();
                profile.checklist.Upgrade();
                if (!profile.generated)
                {
                    if (profile.checklist.graphicPaths.Length == 0)
                        profile.checklist.graphicPaths = graphics.Where(item => item.active).Select(item => item.path).Distinct().ToArray();
                    if (profile.checklist.milestones == null || profile.checklist.milestones.Length == 0)
                        profile.checklist.milestones = canvases.Where(item => item.active).Select(item => item.path).Distinct().ToArray();
                }
                profile.generated = true;
                profile.discoveredInputs = bindings;
                profile.discoveredGraphics = graphics.Select(item => item.path).Distinct().ToArray();
                profile.discoveredCanvases = canvases.Select(item => item.path).Distinct().ToArray();
                profile.discoveredMovementTargets = movers.Distinct().ToArray();
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
            }
            finally
            {
                if (temporary)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void Inspect(Transform item, string path, List<(string path, bool active)> graphics,
            List<(string path, bool active)> canvases, List<string> movers)
        {
            var canvas = item.GetComponentInParent<Canvas>(true);
            if (item.TryGetComponent<CanvasRenderer>(out _) && canvas != null)
                graphics.Add((path, item.gameObject.activeInHierarchy && canvas.isActiveAndEnabled));
            if (item.TryGetComponent<Canvas>(out var ownCanvas))
                canvases.Add((path, ownCanvas.isActiveAndEnabled));
            if (item.TryGetComponent<CharacterController>(out _) || item.TryGetComponent<Rigidbody>(out _) ||
                item.TryGetComponent<Rigidbody2D>(out _))
                movers.Add(path);
            foreach (Transform child in item)
                Inspect(child, path + "/" + child.name, graphics, canvases, movers);
        }

        private static string[] DiscoverBindings()
        {
            var bindings = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:InputActionAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
                if (asset == null) continue;
                foreach (var map in asset.actionMaps)
                    foreach (var binding in map.bindings)
                        if (!binding.isComposite && !string.IsNullOrWhiteSpace(binding.effectivePath))
                            bindings.Add($"{map.name}/{binding.action}: {binding.effectivePath}");
            }

            var manager = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset").FirstOrDefault();
            if (manager != null)
            {
                using var input = new SerializedObject(manager);
                var axes = input.FindProperty("m_Axes");
                if (axes != null)
                    for (int i = 0; i < axes.arraySize; i++)
                    {
                        var axis = axes.GetArrayElementAtIndex(i);
                        foreach (string property in new[] { "negativeButton", "positiveButton", "altNegativeButton", "altPositiveButton" })
                        {
                            string key = axis.FindPropertyRelative(property)?.stringValue;
                            if (!string.IsNullOrWhiteSpace(key))
                                bindings.Add($"Legacy {axis.FindPropertyRelative("m_Name")?.stringValue}: {key}");
                        }
                    }
            }
            return bindings.ToArray();
        }
    }
}
