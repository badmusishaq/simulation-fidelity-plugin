#if UNITY_EDITOR
using System;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class ProjectReplayChecklist
    {
        [Tooltip("Root-to-object hierarchy path of a Canvas graphic.")]
        public string graphicPath;
        [Tooltip("Root-to-object hierarchy paths that must become active in order.")]
        public string[] milestones = Array.Empty<string>();
        [Min(0.1f)] public float milestoneTimeoutSeconds = 30;
        [Tooltip("Root-to-object hierarchy path of the object expected to move.")]
        public string movementPath;
        [Tooltip("Keyboard letter A through Z to replay in Game view.")]
        public string replayKey = "W";
        [Min(0.05f)] public float holdSeconds = 0.75f;
        [Min(0.001f)] public float minimumDistance = 0.25f;
        [Min(1)] public float maximumResponseMilliseconds = 250;

        internal static GameObject Find(string path)
        {
            string[] parts = path.Split('/');
            GameObject match = null;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name != parts[0]) continue;
                if (match != null) return null;
                match = root;
            }
            for (int i = 1; i < parts.Length && match != null; i++)
            {
                GameObject child = null;
                foreach (Transform transform in match.transform)
                {
                    if (transform.name != parts[i]) continue;
                    if (child != null) return null;
                    child = transform.gameObject;
                }
                match = child;
            }
            return match;
        }

        internal IEnumerator MeasureProcedure(ScoredCheck result)
        {
            var observedAt = new double[milestones.Length];
            Array.Fill(observedAt, double.PositiveInfinity);
            double start = Time.realtimeSinceStartupAsDouble;
            int passed = 0;
            while (Time.realtimeSinceStartupAsDouble - start < milestoneTimeoutSeconds)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                for (int i = 0; i < milestones.Length; i++)
                {
                    if (double.IsPositiveInfinity(observedAt[i]) && Find(milestones[i]) is GameObject item && item.activeInHierarchy)
                        observedAt[i] = now;
                }
                while (passed < milestones.Length && !double.IsPositiveInfinity(observedAt[passed]) &&
                    (passed == 0 || observedAt[passed] >= observedAt[passed - 1]))
                    passed++;
                if (passed == milestones.Length || (passed > 0 && observedAt[passed] < observedAt[passed - 1]))
                    break;
                yield return null;
            }
            string next = passed == milestones.Length ? "" : $" Next expected milestone: {milestones[passed]}.";
            result.Record(passed == milestones.Length, (float)passed / milestones.Length,
                $"{passed}/{milestones.Length} milestones became active in order.{next}");
        }

        internal bool GraphicVisible(out string observation)
        {
            var item = Find(graphicPath);
            var renderer = item != null ? item.GetComponent<CanvasRenderer>() : null;
            var rect = item != null ? item.GetComponent<RectTransform>() : null;
            var canvas = item != null ? item.GetComponentInParent<Canvas>() : null;
            bool visible = false;
            if (renderer != null && rect != null && canvas != null && canvas.isActiveAndEnabled &&
                !renderer.cull && renderer.GetInheritedAlpha() * renderer.GetAlpha() > 0)
            {
                var corners = new Vector3[4];
                rect.GetWorldCorners(corners);
                var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? Camera.main;
                var bounds = new Bounds(RectTransformUtility.WorldToScreenPoint(camera, corners[0]), Vector3.zero);
                for (int i = 1; i < corners.Length; i++)
                    bounds.Encapsulate(RectTransformUtility.WorldToScreenPoint(camera, corners[i]));
                visible = item.activeInHierarchy && bounds.size.x > 0 && bounds.size.y > 0 &&
                    bounds.max.x > 0 && bounds.max.y > 0 && bounds.min.x < Screen.width && bounds.min.y < Screen.height;
            }
            observation = $"Canvas graphic {graphicPath}: {(visible ? "active and intersects the viewport" : "not visible by the Canvas check")}.";
            return visible;
        }
    }

    internal sealed class ProjectReplayKeyboard
    {
#if UNITY_EDITOR_WIN
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
#endif
        private byte pressed;

        internal bool IsGameFocused()
        {
#if UNITY_EDITOR_WIN
            GetWindowThreadProcessId(GetForegroundWindow(), out uint process);
            return process == GetCurrentProcessId() &&
                UnityEditor.EditorWindow.focusedWindow?.GetType().FullName == "UnityEditor.GameView";
#else
            return false;
#endif
        }

        internal bool Press(char key)
        {
#if UNITY_EDITOR_WIN
            if (!IsGameFocused()) return false;
            pressed = (byte)key;
            keybd_event(pressed, 0, 0, UIntPtr.Zero);
            return true;
#else
            return false;
#endif
        }

        internal void Release()
        {
#if UNITY_EDITOR_WIN
            if (pressed != 0)
                keybd_event(pressed, 0, 2, UIntPtr.Zero);
#endif
            pressed = 0;
        }
    }
}
#endif
