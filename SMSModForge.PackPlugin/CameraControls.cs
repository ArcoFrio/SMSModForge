using System.Collections.Generic;
using System.Globalization;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The Camera controls action (2.0.0): shakes, zooms, turns... the whole picture. What each of them is and where they
    /// take the picture is <see cref="CameraMoves"/>; this draws the picture there.
    /// <para/>
    /// The game's camera has a Pixel Perfect Camera on it that sets the camera's size, and its place to the nearest pixel,
    /// right before every frame is drawn (URP's own code, read 2026-12-11). So the camera itself is left alone: right after
    /// that, what the camera sees is drawn somewhere else on the screen - its projection, with the picture's own place put on
    /// top. It stays on between frames, so that a click lands on what the player sees under the mouse, and is gone with the
    /// last thing playing.
    /// <para/>
    /// What the game draws over the picture - the dialogue box, its menus, the phone - has no camera and stays still.
    /// Its map and its minigames are drawn through this camera but are screens with buttons: while one is open the picture is
    /// as the game has it, or a zoom would take the buttons off the screen.
    /// </summary>
    internal static class CameraControls
    {
        private const string Tag = "[SMSModForge.PackPlugin] Camera controls: ";

        private static readonly MoveState _state = new MoveState(CameraMoves.Kinds);
        private static readonly List<GraphicRaycaster> _screens = new List<GraphicRaycaster>();
        private static Camera _camera;
        private static bool _listening, _changed;
        private static GameObject _bars;
        private static RectTransform _barAbove, _barBelow;

        /// <summary>What is going on, for the bridge.</summary>
        internal static string Describe()
        {
            var cam = Camera.main;
            if (cam == null) return "no camera";
            var p = CameraMoves.Picture(_state, cam.aspect);
            var ci = CultureInfo.InvariantCulture;
            return string.Format(ci, "going [{0}]; screen {1}; picture {2:0.#####},{3:0.#####},{4:0.#####} {5:0.#####},{6:0.#####},{7:0.#####}; bars {8:0.####}; aspect {9:0.#####}; size {10:0.#####}; projection {11}; middle {12}",
                                 string.Join(", ", _state.Going), ScreenOpen() != null ? ScreenOpen().name : "none",
                                 p.XX, p.XY, p.X0, p.YX, p.YY, p.Y0, p.Bars, cam.aspect, cam.orthographicSize, _changed ? "changed" : "the game's",
                                 Point(cam.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, 0f))));
        }

        private static string Point(Vector3 v) => v.x.ToString("0.####", CultureInfo.InvariantCulture) + "," + v.y.ToString("0.####", CultureInfo.InvariantCulture);

        public static void MoveCamera(JObject p, PackContext ctx)
        {
            var bad = new List<string>();
            var order = CameraMoves.Read(new MoveFields(key => ActionRuntime.Deref((string)p[key] ?? "", ctx), bad), out string clears);
            foreach (string key in bad)
                ctx.Log?.LogWarning(Tag + "'" + key + "' is '" + ActionRuntime.Deref((string)p[key] ?? "", ctx) + "', which is no number: the one it starts with is used.");
            if (order.Move == CameraMoves.Clear) _state.Clear(clears, order.Seconds);
            else if (System.Array.IndexOf(CameraMoves.Moves, order.Move) >= 0) _state.Start(order);
            else ctx.Log?.LogWarning(Tag + "there is no '" + order.Move + "'.");
        }

        /// <summary>A new scene: nothing plays in it.</summary>
        public static void Reset()
        {
            _state.Clear(null, 0);
            _screens.Clear();
            Stop();
            _camera = null;
            if (_bars != null) Object.Destroy(_bars);
            _bars = null;
        }

        public static void Tick()
        {
            if (_state.IsNone)
            {
                if (_listening) Stop();
                if (_bars != null && _bars.activeSelf) _bars.SetActive(false);
                return;
            }
            _state.Advance(Time.deltaTime);
            // Anew every frame: the Pixel Perfect Camera's own comes last again whenever it is switched on, and this has to
            // come after it.
            RenderPipelineManager.beginCameraRendering -= Draw;
            RenderPipelineManager.beginCameraRendering += Draw;
            _listening = true;
            ShowBars();
        }

        private static void Stop()
        {
            RenderPipelineManager.beginCameraRendering -= Draw;
            _listening = false;
            PutBack();
        }

        private static void PutBack()
        {
            if (_changed && _camera != null) _camera.ResetProjectionMatrix();
            _changed = false;
        }

        private static void Draw(ScriptableRenderContext context, Camera camera)
        {
            if (camera != Camera.main) return;
            if (_camera != camera) { PutBack(); _camera = camera; }
            if (ScreenOpen() != null) { PutBack(); return; }

            camera.ResetProjectionMatrix();
            var p = CameraMoves.Picture(_state, camera.aspect);
            var place = Matrix4x4.identity;
            place.m00 = (float)p.XX; place.m01 = (float)p.XY; place.m03 = (float)p.X0;
            place.m10 = (float)p.YX; place.m11 = (float)p.YY; place.m13 = (float)p.Y0;
            camera.projectionMatrix = place * camera.projectionMatrix;
            _changed = true;
        }

        /// <summary>The game's screen with buttons that is drawn through the camera and open now, or null.</summary>
        private static GraphicRaycaster ScreenOpen()
        {
            if (_screens.Count == 0)
            {
                foreach (var caster in Resources.FindObjectsOfTypeAll<GraphicRaycaster>())
                {
                    var canvas = caster != null && caster.gameObject.scene.IsValid() ? caster.GetComponent<Canvas>() : null;
                    if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceCamera) continue;
                    // A place's own (what is in front of a car's window) is part of the picture, and so are the effects.
                    string root = caster.transform.root.name;
                    if (root == "5_Levels" || root == "6_Effects" || caster.transform.parent == null) continue;
                    _screens.Add(caster);
                }
                if (_screens.Count == 0) _screens.Add(null);
            }
            foreach (var screen in _screens)
                if (screen != null && screen.isActiveAndEnabled) return screen;
            return null;
        }

        // ── The bars ─────────────────────────────────────────────────────

        private static void ShowBars()
        {
            var cam = Camera.main;
            double bars = cam == null || ScreenOpen() != null ? 0 : CameraMoves.Picture(_state, cam.aspect).Bars;
            if (bars <= 0)
            {
                if (_bars != null && _bars.activeSelf) _bars.SetActive(false);
                return;
            }
            if (_bars == null)
            {
                // Over the picture and under every screen of the game's: the dialogue box stays over them.
                _bars = new GameObject("SMSModForge Camera Bars", typeof(RectTransform), typeof(Canvas));
                Object.DontDestroyOnLoad(_bars);
                var canvas = _bars.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = -30000;
                _barAbove = Bar("Above");
                _barBelow = Bar("Below");
            }
            if (!_bars.activeSelf) _bars.SetActive(true);
            // Where the camera draws: on a screen of another shape the game leaves the rest of it black.
            var rect = cam.rect;
            float high = rect.height * (float)bars;
            _barAbove.anchorMin = new Vector2(rect.xMin, rect.yMax - high);
            _barAbove.anchorMax = new Vector2(rect.xMax, rect.yMax);
            _barBelow.anchorMin = new Vector2(rect.xMin, rect.yMin);
            _barBelow.anchorMax = new Vector2(rect.xMax, rect.yMin + high);
        }

        private static RectTransform Bar(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(_bars.transform, false);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>();
            image.color = Color.black;
            image.raycastTarget = false;
            return rect;
        }
    }
}
