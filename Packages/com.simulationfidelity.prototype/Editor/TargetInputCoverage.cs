using System;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    internal static class TargetInputCoverage
    {
        private static readonly Regex TouchCode = new Regex(
            @"\b(?:Input\s*\.\s*(?:touchCount|touches|GetTouch\s*\()|Touchscreen\s*\.\s*current|Touch\s*\.\s*activeTouches|TouchSimulation\s*\.\s*Enable\s*\()",
            RegexOptions.CultureInvariant);

        internal static bool HasTouchCandidate(SceneAsset asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            Scene scene = SceneManager.GetSceneByPath(path);
            bool temporary = !scene.IsValid() || !scene.isLoaded;
            if (temporary)
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var scripts = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true))
                    .Where(script => script != null && script.enabled).ToArray();
                return scripts.Any(script =>
                {
                    if (script is UnityEngine.InputSystem.OnScreen.OnScreenControl)
                        return true;
                    string componentNamespace = script.GetType().Namespace;
                    if (componentNamespace == "UnityEngine.EventSystems" || componentNamespace == "UnityEngine.InputSystem.UI")
                        return false;
                    if (script is PlayerInput input && input.actions != null && !string.IsNullOrEmpty(input.defaultActionMap))
                    {
                        var map = input.actions.FindActionMap(input.defaultActionMap);
                        if (map != null && map.bindings.Any(binding =>
                            binding.effectivePath?.StartsWith("<Touchscreen>", StringComparison.OrdinalIgnoreCase) == true))
                            return true;
                    }
                    var source = MonoScript.FromMonoBehaviour(script);
                    return source != null && TouchCode.IsMatch(source.text);
                });
            }
            finally
            {
                if (temporary)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
