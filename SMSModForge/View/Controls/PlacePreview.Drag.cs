using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// A row of the hierarchy moved under another (after 1.10.1, the author: "can we support clicking and dragging in the
/// hierarchy to change the hierarchy level of a GO?"; DESIGN-HIERARCHY-DRAG.md). The object itself moves, with
/// everything under it (<see cref="PlaceObjects.Move"/>), and stays where it is in the picture: "We can go with your
/// pick" - Unity's way, its numbers made again for its new parent. Rows of dialogues that named it keep finding it
/// (<see cref="ILevelObjectMoves"/>), and its picked, hidden and folded states go with it.
/// </summary>
public sealed partial class PlacePreview
{
    /// <summary>
    /// <paramref name="row"/> moved inside <paramref name="to"/> (an object, a character, or null for the top) at
    /// <paramref name="gap"/>, the place in that list as it is now (see <see cref="PlaceObjects.Move"/>), kept where
    /// it is in the picture, and picked. One undo step. The row made for it, or null when it cannot go there.
    /// </summary>
    internal object? MoveRow(object row, object? to, int gap)
    {
        if (Objects is not { } objects || objects.CanMove(row, to) != MoveRefusal.None) return null;
        FlushRebuild();

        // What is drawn now, by the model each row shows - the rows themselves are made again by the move.
        var before = BuildScene();
        var was = new Dictionary<object, SceneEntry>(ReferenceEqualityComparer.Instance);
        foreach (var e in before) if (ModelOf(e) is { } m) was[m] = e;
        object moving = row is GameObjectViewModel g ? g.Model : ((NpcPlacementViewModel)row).Model;
        string oldPath = was.TryGetValue(moving, out var old) ? old.Path : "";
        string name = row switch
        {
            GameObjectViewModel o => o.Model.Name ?? "",
            NpcPlacementViewModel c when !string.IsNullOrWhiteSpace(c.Model.Name) => c.Model.Name,
            NpcPlacementViewModel c => c.Model.Npc ?? "",
            _ => "",
        };

        object? made = null;
        void Move() => made = objects.Move(row, to, gap);
        if (Window.GetWindow(this)?.DataContext is ILevelObjectMoves follower) follower.Moved(moving, name, Move);
        else Move();
        if (made == null) return null;

        KeepPut(moving, was);

        // Its states, and those of everything under it, follow it to its new path; its new parent is unfolded.
        var after = BuildScene();
        string newPath = after.FirstOrDefault(e => ReferenceEquals(ModelOf(e), moving))?.Path ?? "";
        if (oldPath.Length > 0 && newPath.Length > 0)
        {
            Rekey(_hidden, oldPath, newPath);
            Rekey(_collapsed, oldPath, newPath);
            for (int cut = newPath.LastIndexOf('/'); cut > 0; cut = newPath.LastIndexOf('/', cut - 1))
                _collapsed.Remove(newPath[..cut]);
        }
        RebuildOverlayGos();
        PickRow(made);
        RaiseEvent(new RoutedEventArgs(EditCommittedEvent, this));
        return made;
    }

    private static object? ModelOf(SceneEntry e) => (object?)e.Node?.Model ?? e.Npc?.Model;

    private static void Rekey(HashSet<string> paths, string from, string to)
    {
        foreach (var p in paths.ToList())
        {
            if (p == from) { paths.Remove(p); paths.Add(to); }
            else if (p.StartsWith(from + "/", StringComparison.Ordinal)) { paths.Remove(p); paths.Add(to + p[from.Length..]); }
        }
    }

    /// <summary>
    /// The moved row given numbers that draw it where it was (<paramref name="was"/>, the scene before the move), and
    /// so is each row under it whose placing changed: a pack's object outside the NPCs part stands in the world, one
    /// inside it composes on its parent (WalkScene). Top-down, the scene walked again after each, so a row's parent
    /// is already where it was when its own numbers are worked out. A row whose parent's frame is the same as
    /// before - a reorder among its siblings - keeps its numbers exactly.
    /// </summary>
    private void KeepPut(object moving, Dictionary<object, SceneEntry> was)
    {
        var done = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while (true)
        {
            var scene = BuildScene();
            int at = scene.FindIndex(e => ReferenceEquals(ModelOf(e), moving));
            if (at < 0) return;
            SceneEntry? next = null;
            for (int i = at; i < scene.Count && (i == at || scene[i].Depth > scene[at].Depth); i++)
            {
                var e = scene[i];
                if (ModelOf(e) is not { } m || done.Contains(m) || !was.TryGetValue(m, out var then)) continue;
                bool changed = i == at || (e.Node != null && e.InNpcSubtree != then.InNpcSubtree);
                if (!changed) { done.Add(m); continue; }
                next = e;
                break;
            }
            if (next == null) return;
            var model = ModelOf(next)!;
            done.Add(model);
            Place(next, was[model]);
        }
    }

    /// <summary>One row given numbers that draw it as <paramref name="then"/> drew it, in the frame it is in now.</summary>
    private static void Place(SceneEntry now, SceneEntry then)
    {
        if (now.Node is { } node)
        {
            bool sameFrame = now.InNpcSubtree == then.InNpcSubtree && (!now.InNpcSubtree || Near(now.ParentWorld, then.ParentWorld));
            if (sameFrame) return;
            Aff local;
            if (now.InNpcSubtree) local = Inverted(now.ParentWorld).Then(then.World);
            else
            {
                // In the world: its place through the level's frame, its turn and size as drawn.
                var inv = Inverted(now.ParentWorld);
                local = new Aff(then.World.A, then.World.B, then.World.C, then.World.D,
                                inv.A * then.World.Tx + inv.C * then.World.Ty + inv.Tx,
                                inv.B * then.World.Tx + inv.D * then.World.Ty + inv.Ty);
            }
            var (x, y, rot, sx, sy) = Untrs(local);
            node.X = (float)x;
            node.Y = (float)y;
            node.RotationZ = (float)rot;
            node.ScaleX = (float)sx;
            node.ScaleY = (float)sy;
        }
        else if (now.Npc is { } placed)
        {
            // A character's body is in its host's frame (the entry's World is the host's).
            if (Near(now.World, then.World)) return;
            var body = placed.Body;
            var local = Inverted(now.World).Then(then.World.Then(LeafAff(body)));
            var (x, y, rot, sxe, sye) = Untrs(local);
            double cy = Math.Abs(Math.Cos(body.RotY * Math.PI / 180.0)), cx = Math.Abs(Math.Cos(body.RotX * Math.PI / 180.0));
            body.X = (float)x;
            body.Y = (float)y;
            body.RotZ = (float)rot;
            if (cy > 1e-6) body.ScaleX = (float)(sxe / cy);
            if (cx > 1e-6) body.ScaleY = (float)(sye / cx);
        }
    }

    /// <summary>Position, turn (degrees, -180..180) and sizes of a transform made as <see cref="Aff.Trs"/> makes
    /// one. A mirror is put on X, where a person flips a thing to face the other way - not read as a half turn and a
    /// flip on Y, which draws the same (the reviewer: a prop moved under a flipped character's host read as turned
    /// 180). A skew the numbers cannot hold is dropped, as Unity drops it.</summary>
    private static (double X, double Y, double Rot, double ScaleX, double ScaleY) Untrs(in Aff a)
    {
        double sx = Math.Sqrt(a.A * a.A + a.B * a.B);
        if (sx < 1e-12) return (a.Tx, a.Ty, 0, 0, 0);
        double rot = Math.Atan2(a.B, a.A);
        if (a.A * a.D - a.B * a.C < 0) { sx = -sx; rot = Math.Atan2(-a.B, -a.A); }
        double sy = (a.A * a.D - a.B * a.C) / sx;
        return (a.Tx, a.Ty, rot * 180.0 / Math.PI, sx, sy);
    }

    private static Aff Inverted(in Aff a)
    {
        double det = a.A * a.D - a.B * a.C;
        if (Math.Abs(det) < 1e-12) return Aff.Identity;
        double ia = a.D / det, ib = -a.B / det, ic = -a.C / det, id = a.A / det;
        return new Aff(ia, ib, ic, id, -(ia * a.Tx + ic * a.Ty), -(ib * a.Tx + id * a.Ty));
    }

    private static bool Near(in Aff p, in Aff q)
        => Math.Abs(p.A - q.A) < 1e-9 && Math.Abs(p.B - q.B) < 1e-9 && Math.Abs(p.C - q.C) < 1e-9
           && Math.Abs(p.D - q.D) < 1e-9 && Math.Abs(p.Tx - q.Tx) < 1e-9 && Math.Abs(p.Ty - q.Ty) < 1e-9;
}
