using System;

namespace SMSModForge.Shared
{
    /// <summary>How the game cut one of its sprites out of a picture file (2.0.0), in the file's pixels from its
    /// bottom-left: the file's size, the part drawn, the pivot, and the pixels a unit.</summary>
    public struct PictureCut
    {
        public float FileW, FileH, X, Y, W, H, PivotX, PivotY, Ppu;

        public bool Drawn { get { return W > 0f && H > 0f && FileW > 0f && FileH > 0f && Ppu > 0f; } }

        /// <summary>From the pivot, in units: the middle of what is drawn, its bottom, and how tall it is.</summary>
        public float Middle { get { return (X + W / 2f - PivotX) / Ppu; } }
        public float Bottom { get { return (Y - PivotY) / Ppu; } }
        public float Height { get { return H / Ppu; } }
    }

    /// <summary>
    /// Where a picture of the pack's goes in place of one of the game's (2.0.0): one of the game's people given another
    /// picture, its blink, its reflection. The editor's preview draws what this says and the plugin makes the sprite it
    /// says, so both stand in the same place at the same size.
    /// <para/>
    /// A picture of the shape of the game's own file is laid over that file, margins and all: it is most often that file,
    /// drawn over. Any other is made as tall as what the game draws, with its middle and its feet where the game's are - the
    /// game's people are pivoted on their whole file's centre, often far outside themselves, so keeping the pivot alone
    /// would put a wider picture somewhere else.
    /// </summary>
    public struct PictureFit
    {
        /// <summary>Pixels a unit, and the pivot as a share of the new picture, (0,0) its bottom-left.</summary>
        public float Ppu, PivotX, PivotY;

        /// <param name="games">The game's picture it takes the place of.</param>
        /// <param name="newW">The pack's picture.</param>
        public static PictureFit Of(PictureCut games, int newW, int newH)
        {
            var fit = new PictureFit { Ppu = games.Ppu, PivotX = 0.5f, PivotY = 0.5f };
            if (newW <= 0 || newH <= 0 || !games.Drawn) return fit;
            // The size of what is drawn, to the pixel, is that and not the file, whatever its shape.
            bool drawn = newW == (int)Math.Round(games.W) && newH == (int)Math.Round(games.H);
            if (!drawn && HasShape(newW, newH, games.FileW, games.FileH))
            {
                fit.Ppu = games.Ppu * newH / games.FileH;
                fit.PivotX = games.PivotX / games.FileW;
                fit.PivotY = games.PivotY / games.FileH;
                return fit;
            }
            fit.Ppu = games.Ppu * newH / games.H;
            // The middle's distance from the pivot, in units, stays; so does the share of the height below it.
            fit.PivotX = 0.5f - games.Middle * fit.Ppu / newW;
            fit.PivotY = -games.Bottom / games.Height;
            return fit;
        }

        /// <summary>
        /// The same picture on the person's reflection: what stands on the person stands on what the reflection shows of it.
        /// Six of the Mall's people were given new pictures, cut out of wide files, while their reflections kept the old ones:
        /// fitted to the reflection's own picture, one drawn over the person's file went in there margins and all, small and
        /// to one side.
        /// </summary>
        /// <param name="person">The game's picture of the person.</param>
        /// <param name="reflection">The game's picture its reflection shows.</param>
        public static PictureFit Reflected(PictureCut person, PictureCut reflection, int newW, int newH)
        {
            var fit = Of(person, newW, newH);
            if (newW <= 0 || newH <= 0 || !person.Drawn || !reflection.Drawn) return fit;
            float size = reflection.Height / person.Height;
            float ppu = fit.Ppu / size;
            fit.PivotX += (person.Middle * fit.Ppu - reflection.Middle * ppu) / newW;
            fit.PivotY += (person.Bottom * fit.Ppu - reflection.Bottom * ppu) / newH;
            fit.Ppu = ppu;
            return fit;
        }

        /// <summary>As wide for its height as another, to the pixel a resize rounds off.</summary>
        public static bool HasShape(int newW, int newH, float w, float h)
            => Math.Abs(newW - newH * w / h) <= 1f || Math.Abs(newH - newW * h / w) <= 1f;
    }
}
