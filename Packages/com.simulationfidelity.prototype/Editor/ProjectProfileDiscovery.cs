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
                var movers = new List<(Transform transform, string path)>();
                var roots = scene.GetRootGameObjects();
                foreach (var root in roots)
                    Inspect(root.transform, root.name, graphics, canvases, movers);

                string[] bindings = DiscoverBindings();
                var interactionDiscovery = new InteractionDiscovery(roots);
                var generatedChecks = movers.SelectMany(mover => interactionDiscovery.ForTarget(mover.transform, mover.path))
                    .Concat(interactionDiscovery.InputDeliveryChecks()).ToArray();
                Undo.RecordObject(profile, "Generate fidelity profile");
                profile.interactionEffects=interactionDiscovery.DiscoverInteractionEffects();
                profile.gameplayProcedureOutcomes = InteractionDiscovery.MergeOutcomeChecks(profile.gameplayProcedureOutcomes,
                    interactionDiscovery.GenerateDirectOutcomeChecks());
                profile.interactionDiscoveryDiagnostics = interactionDiscovery.InputDiscoveryDiagnostics()
                    .Concat(interactionDiscovery.ProcedureDiscoveryDiagnostics).ToArray();
                ProcedureConfigurationDiscovery.Populate(scene,profile.gameplayProcedureOutcomes);
                ProcedureBindingAuthoring.Persist(scene, profile.gameplayProcedureOutcomes);
                profile.discoveredLighting = LightingEvidence.Collect(scene, includeLoadedLighting: false);
                profile.checklist ??= new ProjectReplayChecklist();
                profile.checklist.Upgrade();
                var known = new HashSet<string>(profile.previouslyGeneratedInteractions ?? Array.Empty<string>(), StringComparer.Ordinal);
                foreach (var jump in generatedChecks.Where(c => c.impulseResponse))
                {
                    var delivery = profile.checklist.interactionChecks.FirstOrDefault(c => c != null && (c.expectation == ReplayExpectation.InputDelivery ||
                        c.expectation == ReplayExpectation.Movement && c.measure == MovementAxis.VerticalUp) &&
                        c.BindingIdentity == jump.BindingIdentity && known.Contains(c.BindingIdentity));
                    if (delivery == null) continue;
                    delivery.expectation = jump.expectation;
                    delivery.measure = jump.measure;
                    delivery.name = jump.name;
                    delivery.impulseResponse = true;
                }
                var existing = new HashSet<string>(profile.checklist.interactionChecks.Where(check => check != null)
                    .Select(check => check.BindingIdentity), StringComparer.Ordinal);
                var additions = generatedChecks.Where(check => known.Add(check.BindingIdentity) && existing.Add(check.BindingIdentity)).ToArray();
                profile.checklist.interactionChecks = profile.checklist.interactionChecks.Concat(additions).ToArray();
                InteractionDiscovery.AttachDiscoveredResponseStates(profile.checklist.interactionChecks,profile.interactionEffects);
                profile.previouslyGeneratedInteractions = known.OrderBy(value => value, StringComparer.Ordinal).ToArray();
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
                profile.discoveredMovementTargets = movers.Select(mover => mover.path).Distinct().ToArray();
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
            List<(string path, bool active)> canvases, List<(Transform transform, string path)> movers)
        {
            var canvas = item.GetComponentInParent<Canvas>(true);
            if (item.TryGetComponent<CanvasRenderer>(out _) && canvas != null)
                graphics.Add((path, item.gameObject.activeInHierarchy && canvas.isActiveAndEnabled));
            if (item.TryGetComponent<Canvas>(out var ownCanvas))
                canvases.Add((path, ownCanvas.isActiveAndEnabled));
            if (InteractionDiscovery.IsMover(item))
                movers.Add((item, path));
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

            foreach (var binding in InteractionDiscovery.ReadLegacyBindings())
                bindings.Add($"Legacy {binding.action}: {binding.input}");
            return bindings.ToArray();
        }
    }
}
