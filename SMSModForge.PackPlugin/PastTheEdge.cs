using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using SMSModForge.Shared;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// A picture the jiggle carries past the edge of its own picture is drawn there too (after 1.10.1, the author:
    /// "if I have an image that actually fits within its limits perfectly with no clipping, but add a very heavy red
    /// layer mask to its jiggle shader ... that's exactly what I wanted you to fix").
    /// <para/>
    /// A sprite is drawn over its picture and nowhere else (<see cref="WholePictureMeshes"/> gives it the whole of
    /// it), so whatever the jiggle carried past the picture's edge was cut there. Each such sprite gets a strip of its
    /// own beyond each edge, as wide as the jiggle can carry anything (its strength and its noise's, in its picture's
    /// own fractions): a mesh drawn with the sprite's own material, at the sprite's place, sorting and colour, whose
    /// texture coordinates carry on past the picture's (below 0, above 1). The shader then does there exactly what it
    /// does inside - the same sums from the same coordinates - so the strip is the picture carried on, with no seam:
    /// where the jiggle brings art out over the edge, the strip draws it; where it does not, the shader reads past the
    /// picture and finds the edge's own pixels, which along these edges are nothing.
    /// <para/>
    /// Only along stretches of an edge where the picture is empty: past art the picture's edge cuts (a torso at the
    /// bottom of a bust), the shader would draw that edge's own row of pixels over again, all the way out, standing
    /// still, so there the picture ends as it always did. A stretch stops short of art on the edge by as far as the
    /// jiggle can move sideways, for the same reason. The edges are read once per picture (the game's own pictures
    /// from the graphics card, as Unity does not keep them), and a picture is given no strips until they are known.
    /// <para/>
    /// The characters' jiggle only: the levels' own clamps its coordinates inside the picture, so nothing it moves
    /// can leave it. Not for a sprite cut from an atlas (past its rect is another picture), one whose picture repeats
    /// (past each edge is the opposite one), one in a sorting group or under a sprite mask (a strip outside either
    /// would sort or clip differently from the sprite).
    /// </summary>
    internal static class PastTheEdge
    {
        /// <summary>Off only for the in-game checks' control (the bridge's <c>past-edge off</c>).</summary>
        internal static bool Enabled = true;

        internal static int LastFrameStrips { get; private set; }

        private const string RootName = "SMSModForge PastTheEdge";
        /// <summary>An edge pixel at or under this alpha counts as nothing.</summary>
        private const byte Clear = PastTheEdgeRule.Clear;

        /// <summary>What a picture's four edges hold: true where the picture is empty, bottom row and top row left
        /// to right, left column and right column bottom to top.</summary>
        private sealed class Edges
        {
            public bool[] Bottom, Top, Left, Right;
        }

        private sealed class Strip
        {
            public GameObject Go;
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public int SpriteId;
            public int Mx = -1, My = -1;
            public bool FlipX, FlipY;
            public Color Colour;
            public bool Used, Empty;
        }

        private static readonly Dictionary<int, Edges> _edges = new Dictionary<int, Edges>();
        private static readonly HashSet<int> _reading = new HashSet<int>();
        /// <summary>Pictures whose edges are to be read once the frame is drawn.</summary>
        private static readonly List<Sprite> _toRead = new List<Sprite>();
        /// <summary>Whether a renderer is inside a sorting group, by its instance.</summary>
        private static readonly Dictionary<int, bool> _grouped = new Dictionary<int, bool>();
        private static readonly Dictionary<int, Strip> _strips = new Dictionary<int, Strip>();
        private static readonly List<int> _gone = new List<int>();
        private static Transform _root;
        private static MaterialPropertyBlock _block;
        private static int _shown;

        /// <summary>Before the watched sprites are gone through, each frame.</summary>
        internal static void BeginFrame()
        {
            _shown = 0;
            foreach (var s in _strips.Values) s.Used = false;
        }

        /// <summary>The strips of a sprite drawn this frame: made, moved, coloured and switched on.</summary>
        internal static void Show(SpriteRenderer sr, Sprite sprite, Material material)
        {
            if (!Enabled || material == null || !material.HasProperty("_NoiseStrength") || sprite.packed
                || sr.maskInteraction != SpriteMaskInteraction.None || sr.drawMode != SpriteDrawMode.Simple)
                return;
            int id = sr.GetInstanceID();
            if (!_grouped.TryGetValue(id, out bool grouped)) _grouped[id] = grouped = sr.GetComponentInParent<SortingGroup>() != null;
            if (grouped) return;
            var tex = sprite.texture;
            // A picture that repeats reads the opposite edge past each one: carried on, it would draw that.
            if (tex == null || tex.wrapModeU != TextureWrapMode.Clamp || tex.wrapModeV != TextureWrapMode.Clamp) return;
            int spriteId = sprite.GetInstanceID();
            if (!_edges.TryGetValue(spriteId, out var edges))
            {
                if (_reading.Add(spriteId)) _toRead.Add(sprite);
                return;
            }
            if (edges == null) return;

            // As far as the jiggle can carry anything (Shared/PastTheEdgeRule, as the editor's previews reckon it).
            float strength = material.GetFloat("_JiggleStrength"), noise = material.GetFloat("_NoiseStrength");
            var rect = sprite.rect;
            int mx = PastTheEdgeRule.ReachAcross(strength, noise, (int)rect.width);
            int my = PastTheEdgeRule.ReachUp(strength, noise, (int)rect.height);

            if (!_strips.TryGetValue(id, out var strip) || strip.Go == null)
            {
                strip = Make(sr);
                _strips[id] = strip;
            }
            strip.Used = true;
            if (strip.SpriteId != spriteId || strip.Mx != mx || strip.My != my || strip.FlipX != sr.flipX || strip.FlipY != sr.flipY)
            {
                strip.SpriteId = spriteId; strip.Mx = mx; strip.My = my; strip.FlipX = sr.flipX; strip.FlipY = sr.flipY;
                strip.Empty = !Build(strip.Mesh, sprite, edges, mx, my, sr.flipX, sr.flipY);
                strip.Colour = new Color(-1f, 0f, 0f, 0f);
            }
            if (strip.Empty) { if (strip.Go.activeSelf) strip.Go.SetActive(false); return; }

            var colour = sr.color;
            if (colour != strip.Colour)
            {
                strip.Colour = colour;
                var colours = new Color[strip.Mesh.vertexCount];
                for (int i = 0; i < colours.Length; i++) colours[i] = colour;
                strip.Mesh.colors = colours;
            }
            var t = strip.Go.transform;
            var from = sr.transform;
            t.SetPositionAndRotation(from.position, from.rotation);
            t.localScale = from.lossyScale;
            strip.Go.layer = sr.gameObject.layer;
            var r = strip.Renderer;
            if (r.sharedMaterial != material) r.sharedMaterial = material;
            r.sortingLayerID = sr.sortingLayerID;
            r.sortingOrder = sr.sortingOrder;
            if (_block == null) _block = new MaterialPropertyBlock();
            _block.Clear();
            _block.SetTexture("_MainTex", tex);
            r.SetPropertyBlock(_block);
            if (!strip.Go.activeSelf) strip.Go.SetActive(true);
            _shown++;
        }

        /// <summary>After: the strips of sprites not drawn this frame switched off, those of renderers gone
        /// destroyed.</summary>
        internal static void EndFrame()
        {
            _gone.Clear();
            foreach (var kv in _strips)
            {
                var s = kv.Value;
                if (s.Go == null) { _gone.Add(kv.Key); continue; }
                if (!s.Used && s.Go.activeSelf) s.Go.SetActive(false);
            }
            foreach (int id in _gone)
            {
                if (_strips[id].Mesh != null) UnityEngine.Object.Destroy(_strips[id].Mesh);
                _strips.Remove(id);
            }
            LastFrameStrips = _shown;
        }

        /// <summary>Every strip switched off (the bridge's control).</summary>
        internal static void HideAll()
        {
            foreach (var s in _strips.Values) if (s.Go != null && s.Go.activeSelf) s.Go.SetActive(false);
            LastFrameStrips = 0;
        }

        /// <summary>Strips whose renderer was destroyed: put away with the renderer's id.</summary>
        internal static void Forget(int rendererId)
        {
            if (!_strips.TryGetValue(rendererId, out var s)) return;
            if (s.Go != null) UnityEngine.Object.Destroy(s.Go);
            if (s.Mesh != null) UnityEngine.Object.Destroy(s.Mesh);
            _strips.Remove(rendererId);
        }

        private static Strip Make(SpriteRenderer sr)
        {
            if (_root == null)
            {
                var root = new GameObject(RootName);
                UnityEngine.Object.DontDestroyOnLoad(root);
                _root = root.transform;
            }
            var go = new GameObject(sr.name + " past its edge");
            go.transform.SetParent(_root, false);
            var mesh = new Mesh { name = go.name };
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            go.SetActive(false);
            return new Strip { Go = go, Renderer = r, Mesh = mesh, SpriteId = -1 };
        }

        /// <summary>The strips' mesh: a quad for each strip of the shared rule (Shared/PastTheEdgeRule), in the
        /// sprite's own units about its pivot, its texture coordinates carried on past the picture's. False when no
        /// edge has room for one.</summary>
        private static bool Build(Mesh mesh, Sprite sprite, Edges edges, int mx, int my, bool flipX, bool flipY)
        {
            var rect = sprite.rect;
            int w = (int)rect.width, h = (int)rect.height;
            var rects = PastTheEdgeRule.Strips(edges.Bottom, edges.Top, edges.Left, edges.Right, w, h, mx, my).Rects;
            int quads = rects.Length / 4;
            mesh.Clear();
            if (quads == 0) return false;
            float ppu = sprite.pixelsPerUnit;
            var pivot = sprite.pivot;
            var tex = sprite.texture;
            float tw = tex.width, th = tex.height;
            var vertices = new Vector3[quads * 4];
            var uvs = new Vector2[quads * 4];
            var triangles = new int[quads * 6];
            for (int q = 0; q < quads; q++)
            {
                float x0 = rects[q * 4], y0 = rects[q * 4 + 1], x1 = rects[q * 4 + 2], y1 = rects[q * 4 + 3];
                var corners = new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };
                for (int c = 0; c < 4; c++)
                {
                    var p = corners[c];
                    float lx = (p.x - pivot.x) / ppu, ly = (p.y - pivot.y) / ppu;
                    vertices[q * 4 + c] = new Vector3(flipX ? -lx : lx, flipY ? -ly : ly, 0f);
                    uvs[q * 4 + c] = new Vector2((rect.x + p.x) / tw, (rect.y + p.y) / th);
                }
                triangles[q * 6] = q * 4; triangles[q * 6 + 1] = q * 4 + 1; triangles[q * 6 + 2] = q * 4 + 2;
                triangles[q * 6 + 3] = q * 4; triangles[q * 6 + 4] = q * 4 + 2; triangles[q * 6 + 5] = q * 4 + 3;
            }
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return true;
        }

        /// <summary>After a frame is drawn: the edges of the pictures met in it, read.</summary>
        internal static void ReadMet()
        {
            if (_toRead.Count == 0) return;
            foreach (var sprite in _toRead)
            {
                if (sprite == null) continue;
                int id = sprite.GetInstanceID();
                try { Read(sprite, id); }
                catch (Exception) { _reading.Remove(id); _edges[id] = null; }
            }
            _toRead.Clear();
        }

        /// <summary>A picture's edges: from its pixels when Unity kept them, otherwise from the graphics card, once,
        /// the answer coming a frame or two later.</summary>
        private static void Read(Sprite sprite, int spriteId)
        {
            var tex = sprite.texture;
            var rect = sprite.rect;
            int x0 = (int)rect.x, y0 = (int)rect.y, w = (int)rect.width, h = (int)rect.height;
            if (w < 2 || h < 2) { _edges[spriteId] = null; return; }
            if (tex.isReadable)
            {
                try
                {
                    var px = tex.GetPixels32();
                    _edges[spriteId] = EdgesOf(i => px[i].a, tex.width, x0, y0, w, h);
                }
                catch (Exception) { _edges[spriteId] = null; }
                return;
            }
            if (!SystemInfo.supportsAsyncGPUReadback) { _edges[spriteId] = null; return; }
            _reading.Add(spriteId);
            var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(tex, rt);
            int tw = tex.width;
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                _reading.Remove(spriteId);
                if (request.hasError) _edges[spriteId] = null;
                else
                {
                    NativeArray<Color32> px = request.GetData<Color32>();
                    _edges[spriteId] = EdgesOf(i => px[i].a, tw, x0, y0, w, h);
                }
                RenderTexture.ReleaseTemporary(rt);
            });
        }

        private static Edges EdgesOf(Func<int, byte> alpha, int stride, int x0, int y0, int w, int h)
        {
            var e = new Edges { Bottom = new bool[w], Top = new bool[w], Left = new bool[h], Right = new bool[h] };
            for (int x = 0; x < w; x++)
            {
                e.Bottom[x] = alpha(y0 * stride + x0 + x) <= Clear;
                e.Top[x] = alpha((y0 + h - 1) * stride + x0 + x) <= Clear;
            }
            for (int y = 0; y < h; y++)
            {
                e.Left[y] = alpha((y0 + y) * stride + x0) <= Clear;
                e.Right[y] = alpha((y0 + y) * stride + x0 + w - 1) <= Clear;
            }
            return e;
        }
    }
}
