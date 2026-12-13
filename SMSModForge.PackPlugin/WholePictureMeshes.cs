using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Every picture the game moves by a mask is drawn over its whole picture (after 1.10.1, the author: "if there's
    /// too much movement on the shader, some times the image gets clipped out. This is an issue that we've had for a
    /// long time, and I wanted ModForge to fix this for the whole game").
    /// <para/>
    /// Unity draws a sprite only inside its mesh, and the mesh Unity makes of a picture (Tight) hugs the art about two
    /// texels out. The jiggle moves the picture inside the mesh, not the mesh, so whatever it carried out past that
    /// outline was cut off by one of its straight edges - a box held up went flat-topped as it bounced up, and whole
    /// again on the way down. In 1.9.1 a pack's busts and NPCs got meshes over their whole pictures
    /// (<see cref="FittedSprite.MovingMesh"/>); the game's own busts, a place's objects with masks, and anything of a
    /// pack's whose picture could not be read kept the outline.
    /// <para/>
    /// The mesh is not changed for good: URP makes a bust's 2D shadow from its sprite's mesh whenever its sprite
    /// changes (ShadowShape2DProvider_SpriteRenderer), so a mesh over the whole picture would have thrown a square
    /// shadow. Instead, while each frame is drawn - from the render pipeline's start of a frame to its end - every
    /// sprite on a renderer whose material moves by a mask (it has <c>_MaskTex</c> and <c>_JiggleStrength</c>: the
    /// characters' jiggle and the levels' own) takes a mesh over its whole picture, and then its own back. Nothing
    /// that runs outside drawing sees anything but the sprite as it was - its mesh, its shadow, the renderer's sprite,
    /// which is never swapped - and what is drawn is the game's own shader moving the game's own picture, only no
    /// longer cut. A picture carried past the edge of the picture itself is still cut there: the picture ends.
    /// <para/>
    /// Renderers are looked for with the scene (switched off or not), and twice a second among those switched on, for
    /// what a pack builds and for materials changed as the game runs.
    /// </summary>
    internal static class WholePictureMeshes
    {
        /// <summary>Off only for the in-game checks' control (the bridge's <c>whole-mesh off</c>).</summary>
        internal static bool Enabled = true;

        /// <summary>How many sprites took a mesh over their whole picture in the last frame drawn, and how many
        /// renderers are watched: for the bridge.</summary>
        internal static int LastFrameWhole { get; private set; }
        internal static int Watched => _watched.Count;

        private sealed class Geometry
        {
            public Vector2[] Own;
            public ushort[] OwnTriangles;
            public Vector2[] Whole;
        }

        private static readonly ushort[] WholeTriangles = { 0, 1, 2, 0, 2, 3 };
        private static readonly List<SpriteRenderer> _watched = new List<SpriteRenderer>();
        private static readonly HashSet<int> _watchedIds = new HashSet<int>();
        /// <summary>Whether a material moves its picture by a mask, by its instance.</summary>
        private static readonly Dictionary<int, bool> _moves = new Dictionary<int, bool>();
        /// <summary>A sprite's own mesh and the whole picture's, by its instance; null when its mesh is the whole
        /// picture already or cannot be changed.</summary>
        private static readonly Dictionary<int, Geometry> _meshes = new Dictionary<int, Geometry>();
        private static readonly List<Sprite> _wholeNow = new List<Sprite>();
        private static readonly HashSet<int> _wholeIds = new HashSet<int>();
        private static int _depth;
        private static float _nextLook;
        private static bool _lookEverywhere = true, _installed, _failedOnce;
        private static BepInEx.Logging.ManualLogSource _log;

        internal static void Install(BepInEx.Logging.ManualLogSource log)
        {
            if (_installed) return;
            _installed = true;
            _log = log;
            RenderPipelineManager.beginContextRendering += Begin;
            RenderPipelineManager.endContextRendering += End;
            SceneManager.sceneLoaded += (scene, mode) => _lookEverywhere = true;
        }

        private static void Begin(ScriptableRenderContext context, List<Camera> cameras)
        {
            // A frame drawn inside another (a camera rendered by hand) finds the meshes already whole.
            if (_depth++ > 0) return;
            if (!Enabled) { PastTheEdge.HideAll(); return; }
            try
            {
                Look();
                PastTheEdge.BeginFrame();
                for (int i = 0; i < _watched.Count; i++)
                {
                    var sr = _watched[i];
                    if (sr == null || !sr.enabled || !sr.gameObject.activeInHierarchy) continue;
                    var material = sr.sharedMaterial;
                    if (!Moves(material)) continue;
                    var sprite = sr.sprite;
                    if (sprite == null) continue;
                    Whole(sprite);
                    // And past the picture's own edge (PastTheEdge).
                    PastTheEdge.Show(sr, sprite, material);
                }
                PastTheEdge.EndFrame();
            }
            catch (Exception e)
            {
                if (!_failedOnce) { _failedOnce = true; _log?.LogWarning("[SMSModForge.PackPlugin] Drawing moving pictures whole failed: " + e.Message); }
            }
        }

        private static void End(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (_depth > 0) _depth--;
            if (_depth > 0) return;
            LastFrameWhole = _wholeNow.Count;
            foreach (var sprite in _wholeNow)
            {
                if (sprite == null || !_meshes.TryGetValue(sprite.GetInstanceID(), out var g) || g == null) continue;
                try { sprite.OverrideGeometry(g.Own, g.OwnTriangles); }
                catch (Exception e)
                {
                    if (!_failedOnce) { _failedOnce = true; _log?.LogWarning("[SMSModForge.PackPlugin] Putting back a moving picture's mesh failed: " + e.Message); }
                }
            }
            _wholeNow.Clear();
            _wholeIds.Clear();
            try { PastTheEdge.ReadMet(); }
            catch (Exception e)
            {
                if (!_failedOnce) { _failedOnce = true; _log?.LogWarning("[SMSModForge.PackPlugin] Reading a moving picture's edges failed: " + e.Message); }
            }
        }

        /// <summary>The scene's sprite renderers whose material moves by a mask: every one with the scene, then those
        /// switched on twice a second.</summary>
        private static void Look()
        {
            float now = Time.unscaledTime;
            if (!_lookEverywhere && now < _nextLook) return;
            _nextLook = now + 0.5f;
            var found = UnityEngine.Object.FindObjectsByType<SpriteRenderer>(
                _lookEverywhere ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            _lookEverywhere = false;
            for (int i = _watched.Count - 1; i >= 0; i--)
                if (_watched[i] == null)
                {
                    int gone = _watched[i].GetInstanceID();
                    _watchedIds.Remove(gone);
                    PastTheEdge.Forget(gone);
                    _watched.RemoveAt(i);
                }
            foreach (var sr in found)
                if (sr != null && Moves(sr.sharedMaterial) && _watchedIds.Add(sr.GetInstanceID())) _watched.Add(sr);
        }

        private static bool Moves(Material m)
        {
            if (m == null) return false;
            int id = m.GetInstanceID();
            if (!_moves.TryGetValue(id, out bool moves))
                _moves[id] = moves = m.HasProperty("_MaskTex") && m.HasProperty("_JiggleStrength");
            return moves;
        }

        /// <summary>The sprite drawn over its whole picture until the frame is drawn.</summary>
        private static void Whole(Sprite sprite)
        {
            int id = sprite.GetInstanceID();
            if (_wholeIds.Contains(id)) return;
            if (!_meshes.TryGetValue(id, out var g)) _meshes[id] = g = MeshesOf(sprite);
            if (g == null) return;
            try { sprite.OverrideGeometry(g.Whole, WholeTriangles); }
            catch (Exception e)
            {
                // A sprite Unity will not give another mesh (one packed in an atlas): drawn as it was.
                _meshes[id] = null;
                _log?.LogInfo("[SMSModForge.PackPlugin] '" + sprite.name + "' is drawn inside its own mesh: " + e.Message);
                return;
            }
            _wholeIds.Add(id);
            _wholeNow.Add(sprite);
        }

        /// <summary>The sprite's own mesh in its picture's pixels (what OverrideGeometry takes), and the whole
        /// picture's; null when its own is the whole picture already.</summary>
        private static Geometry MeshesOf(Sprite sprite)
        {
            var vertices = sprite.vertices;
            var triangles = sprite.triangles;
            if (vertices == null || vertices.Length < 3 || triangles == null || triangles.Length < 3) return null;
            var rect = sprite.rect;
            float w = rect.width, h = rect.height, ppu = sprite.pixelsPerUnit;
            var pivot = sprite.pivot;
            var own = new Vector2[vertices.Length];
            int corners = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                var p = new Vector2(Mathf.Clamp(vertices[i].x * ppu + pivot.x, 0f, w), Mathf.Clamp(vertices[i].y * ppu + pivot.y, 0f, h));
                own[i] = p;
                bool atX = Mathf.Abs(p.x) < 0.01f || Mathf.Abs(p.x - w) < 0.01f, atY = Mathf.Abs(p.y) < 0.01f || Mathf.Abs(p.y - h) < 0.01f;
                if (atX && atY) corners++;
            }
            if (vertices.Length == 4 && corners == 4) return null;
            return new Geometry
            {
                Own = own,
                OwnTriangles = triangles,
                Whole = new[] { new Vector2(0f, 0f), new Vector2(w, 0f), new Vector2(w, h), new Vector2(0f, h) },
            };
        }

        /// <summary>The mesh a sprite has now, for the bridge: its points.</summary>
        internal static int PointsOf(Sprite sprite) => sprite != null ? sprite.vertices.Length : 0;
    }
}
