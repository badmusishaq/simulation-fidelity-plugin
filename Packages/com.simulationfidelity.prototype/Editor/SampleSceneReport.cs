using System;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    public sealed partial class FidelityWindow
    {
        private static string WeightKey => "SimulationFidelity.Weights/" + Application.dataPath;
        private static string PresetKey => WeightKey + "/preset";
        [SerializeField] private bool showWeightDetails;
        private Texture2D scenePreview;
        private Vector2 sceneScroll;
        [SerializeField] private int sceneVariant;
        private static readonly string[] SceneVariants = { "Baseline", "Hide health HUD", "Repeated frame spikes" };

        private void DrawSceneProfile(string target)
        {
            var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SampleSceneProbe.ScenePath);
            EditorGUILayout.HelpBox("SampleScene · Starting HUD, forward movement, Game Over, and frame pacing. Ready to test in Editor Play Mode.", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                sceneVariant = GUILayout.Toolbar(sceneVariant, SceneVariants);
            float[] weights = ReadSampleWeights();
            bool validWeights = XfamWeightPresets.IsValid(weights[0], weights[1], weights[2], weights[3]);
            using (new EditorGUI.DisabledScope(scene == null || !validWeights || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("Measure SampleScene"))
                    StartSampleSceneRun(scene, target, SceneVariants[sceneVariant]);
            if (scene == null)
                EditorGUILayout.HelpBox("This profile expects Assets/Scenes/SampleScene.unity and the project's player, health, and HUD scripts.", MessageType.Info);
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);

            sceneScroll = EditorGUILayout.BeginScrollView(sceneScroll);
            try
            {
                float[] normalized = DrawWeights();
                string json = SessionState.GetString(SampleSceneProbe.ResultKey, "");
                if (!string.IsNullOrEmpty(json))
                {
                    var result = JsonUtility.FromJson<SampleSceneProbe.Result>(json);
                    DrawSceneResult(result, normalized, "SampleScene results", index =>
                    {
                        if (index == 0) DrawSceneVisual(result);
                    }, result.variant);
                }
            }
            finally { EditorGUILayout.EndScrollView(); }
        }

        private float[] DrawWeights()
        {
            var presets = XfamWeightPresets.Names;
            var presetWeights = XfamWeightPresets.Values;
            EditorGUILayout.Space();
            int preset = Mathf.Clamp(EditorPrefs.GetInt(PresetKey, 0), 0, presets.Length - 1);
            int selected = EditorGUILayout.Popup("XFAM weight preset", preset, presets);
            if (selected != preset)
                EditorPrefs.SetInt(PresetKey, selected);
            showWeightDetails = EditorGUILayout.Foldout(showWeightDetails, "View or edit weights", true);
            var weights = ReadSampleWeights(selected);
            bool edited = false;
            for (int i = 0; i < weights.Length; i++)
            {
                float value = weights[i];
                float next = showWeightDetails ? EditorGUILayout.DelayedFloatField(Dimensions[i], value) : value;
                weights[i] = float.IsNaN(next) || float.IsInfinity(next) ? value : Mathf.Clamp(next, 0, 100);
                edited |= next != value;
            }
            if (edited)
            {
                EditorPrefs.SetInt(PresetKey, presetWeights.Length);
                for (int i = 0; i < weights.Length; i++)
                    EditorPrefs.SetFloat(WeightKey + i, weights[i]);
            }
            if (showWeightDetails)
                EditorGUILayout.LabelField("Presets are provisional. Edit any value to set custom weights.", EditorStyles.wordWrappedLabel);
            if (!XfamWeightPresets.IsValid(weights[0], weights[1], weights[2], weights[3]))
            {
                XfamWeightPresets.DrawTotalWarning(new Vector4(weights[0], weights[1], weights[2], weights[3]));
                return null;
            }
            for (int i = 0; i < weights.Length; i++)
                weights[i] /= 100;
            return weights;
        }

        private static float[] ReadSampleWeights(int preset = -1)
        {
            var values = XfamWeightPresets.Values;
            if (preset < 0)
                preset = Mathf.Clamp(EditorPrefs.GetInt(PresetKey, 0), 0, values.Length);
            var weights = (float[])values[preset == values.Length ? 0 : preset].Clone();
            if (preset == values.Length)
                for (int i = 0; i < weights.Length; i++)
                    weights[i] = EditorPrefs.GetFloat(WeightKey + i, weights[i]);
            return weights;
        }

        private void DrawSceneVisual(SampleSceneProbe.Result result)
        {
            if (scenePreview == null)
            {
                string encoded = SessionState.GetString(SampleSceneProbe.ImageKey, "");
                if (string.IsNullOrEmpty(encoded))
                    return;
                scenePreview = new Texture2D(2, 2);
                scenePreview.LoadImage(Convert.FromBase64String(encoded));
            }
            float width = Mathf.Clamp(position.width - 36, 100, 640);
            GUILayout.Label(scenePreview, GUILayout.Width(width), GUILayout.Height(width * scenePreview.height / scenePreview.width));
            int health = EditorGUILayout.Popup("Health readable", result.healthReadability, VisualVerdicts);
            int gameOver = EditorGUILayout.Popup("Game Over hidden", result.gameOverVisibility, VisualVerdicts);
            if (GUILayout.Button("Both visual checks pass"))
                health = gameOver = 1;
            if (result.variant == "Hide health HUD" && GUILayout.Button("Health is missing; Game Over is hidden"))
            {
                health = 2;
                gameOver = 1;
            }
            if (health == result.healthReadability && gameOver == result.gameOverVisibility)
                return;
            result.healthReadability = health;
            result.gameOverVisibility = gameOver;
            result.visual.observations = new[]
            {
                new ReportObservation($"Health readability · {VisualVerdicts[health]}", VerdictStatus(health)),
                new ReportObservation($"Game Over hidden · {VisualVerdicts[gameOver]}", VerdictStatus(gameOver))
            };
            if (health == 0 || gameOver == 0)
            {
                result.visual.status = "untested";
                result.visual.observed = "Complete both screenshot reviews to score visual fidelity.";
            }
            else
            {
                int passed = (health == 1 ? 1 : 0) + (gameOver == 1 ? 1 : 0);
                result.visual.Record(passed == 2, passed / 2f, $"{passed}/2 requirements met.");
            }
            SessionState.SetString(SampleSceneProbe.ResultKey, JsonUtility.ToJson(result));
        }

        private static string VerdictStatus(int verdict) => verdict == 1 ? "pass" : verdict == 2 ? "fail" : "untested";

        private void StartSampleSceneRun(SceneAsset scene, string target, string variant)
        {
            WithErrorHandling(() => SceneRunLauncher.Start(scene, target, typeof(SampleSceneProbe), () =>
            {
                if (scenePreview != null)
                    DestroyImmediate(scenePreview);
                SessionState.EraseString(SampleSceneProbe.ResultKey);
                SessionState.EraseString(SampleSceneProbe.ImageKey);
                SessionState.SetString(SampleSceneProbe.VariantKey, variant);
            }));
        }

        private void CompleteSampleSceneRun()
        {
            SessionState.EraseString(SampleSceneProbe.VariantKey);
            sceneScroll = Vector2.zero;
            message = string.IsNullOrEmpty(SessionState.GetString(SampleSceneProbe.ResultKey, ""))
                ? "The measurement ended before the scene report was ready." : null;
        }
    }
}
