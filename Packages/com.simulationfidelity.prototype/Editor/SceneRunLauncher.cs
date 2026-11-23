using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    internal static class SceneRunLauncher
    {
        private const string ObserverKey = "SimulationFidelity.SceneObserver";
        private const string StartSceneKey = "SimulationFidelity.SceneObserver.PreviousScene";

        public static void Start(SceneAsset scene, string target, Type observer, Action configure)
        {
            bool useOpenScene = SceneManager.sceneCount == 1 &&
                SceneManager.GetActiveScene().path == AssetDatabase.GetAssetPath(scene);
            if (!useOpenScene && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            if (!Application.isBatchMode)
                EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();

            configure();
            SessionState.SetString(ObserverKey, observer.AssemblyQualifiedName);
            SessionState.SetString(ScenePlayModeSession.TargetKey, target);
            SessionState.SetString(StartSceneKey, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
            EditorSceneManager.playModeStartScene = useOpenScene ? null : scene;
            EditorApplication.EnterPlaymode();
        }

        public static bool HandlePlayMode(PlayModeStateChange state, out Type completedObserver)
        {
            completedObserver = null;
            string observerName = SessionState.GetString(ObserverKey, "");
            if (string.IsNullOrEmpty(observerName))
                return false;

            var observer = Type.GetType(observerName);
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                if (observer != null)
                    new GameObject("Simulation Fidelity observer").AddComponent(observer);
                else
                    Debug.LogError("Simulation Fidelity could not load the requested scene observer.");
            }
            if (state != PlayModeStateChange.EnteredEditMode)
                return true;

            EditorSceneManager.playModeStartScene =
                AssetDatabase.LoadAssetAtPath<SceneAsset>(SessionState.GetString(StartSceneKey, ""));
            SessionState.EraseString(StartSceneKey);
            SessionState.EraseString(ObserverKey);
            SessionState.EraseString(ScenePlayModeSession.TargetKey);
            completedObserver = observer;
            return true;
        }
    }
}
