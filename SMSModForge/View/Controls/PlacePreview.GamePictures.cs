using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Shared;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// A picture of the pack's on one of the game's own objects (2.0.0: the game's people in its rooms), as the plugin puts
/// it there (GamePictures): where the game's own stood, and on the person's reflections as well.
/// </summary>
public sealed partial class PlacePreview
{
    private static bool Draws(GameObjectViewModel o) => o.Model.Bind && o.Model.Baseline?.SpriteRenderer is { } r && !string.IsNullOrEmpty(r.Sprite);

    /// <summary>The people given a picture, by the reflections that show it too. The plugin's rule
    /// (GamePictures.Reflections), read off what the game has: what hangs upside down under one, and what stands beside
    /// it in the game's reflection material with the same picture as it or as what hangs under it.</summary>
    private static Dictionary<GameObjectViewModel, GameObjectViewModel> ReflectionsOfNewPictures(IEnumerable? roots)
    {
        var of = new Dictionary<GameObjectViewModel, GameObjectViewModel>();
        if (roots != null) Walk(roots.OfType<GameObjectViewModel>().ToList());
        return of;

        void Walk(IReadOnlyList<GameObjectViewModel> siblings)
        {
            foreach (var o in siblings)
            {
                if (o.Model.GivesPicture && Draws(o))
                {
                    var pictures = new HashSet<string>(StringComparer.Ordinal) { o.Model.Baseline!.SpriteRenderer!.Sprite };
                    foreach (var under in Mirrored(o))
                    {
                        Reflects(under, o);
                        pictures.Add(under.Model.Baseline!.SpriteRenderer!.Sprite);
                    }
                    foreach (var beside in siblings)
                    {
                        if (ReferenceEquals(beside, o) || !Draws(beside)) continue;
                        var r = beside.Model.Baseline!.SpriteRenderer!;
                        if (!r.IsReflection || !pictures.Contains(r.Sprite)) continue;
                        Reflects(beside, o);
                        foreach (var under in Mirrored(beside)) Reflects(under, o);
                    }
                }
                Walk(o.Children);
            }
        }

        // One given a picture of its own keeps it.
        void Reflects(GameObjectViewModel reflection, GameObjectViewModel person)
        {
            if (!reflection.Model.GivesPicture) of[reflection] = person;
        }
    }

    private static IEnumerable<GameObjectViewModel> Mirrored(GameObjectViewModel of)
    {
        foreach (var child in of.Children)
            if (Draws(child) && child.Model.Baseline!.ScaleY < 0f) yield return child;
    }

    /// <summary>How an object's picture is laid out: its own pixels a unit and pivot or, for a picture of the pack's on
    /// one of the game's, what fits it to the game's. <paramref name="reflects"/>: the person it shows that picture of.</summary>
    private static PictureFit FitOf(GameObjectViewModel o, GameObjectViewModel? reflects, int w, int h)
        => reflects != null
            ? PictureFit.Reflected(reflects.Model.Baseline!.SpriteRenderer!.Cut, o.Model.Baseline!.SpriteRenderer!.Cut, w, h)
         : o.Model.GivesPicture && Draws(o)
            ? o.Model.Baseline!.SpriteRenderer!.Fit(w, h)
            : new PictureFit { Ppu = o.SpritePpu, PivotX = o.Model.SpritePivotX, PivotY = o.Model.SpritePivotY };
}
