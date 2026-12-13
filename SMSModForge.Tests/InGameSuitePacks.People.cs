using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;

namespace SMSModForge.Tests;

internal static partial class InGameSuitePacks
{
    public static partial class Looks
    {
        /// <summary>The room whose people the pack changes (S43), the group they stand in, and which of them: one given
        /// another picture over its file, one a picture of another shape, one only a mask, one only a blink, one a
        /// picture that is not in the pack, and one left alone.</summary>
        public const string PeopleLevel = "25_Mall", PeopleGroup = "NPCs/Group_2",
                            Dressed = "NPC (8)", DressedReflection = "NPC (13)", Wide = "NPC (7)", WideReflection = "NPC (14)",
                            Moved = "NPC (10)", Blinks = "NPC (5)", Missing = "NPC (9)", LeftAlone = "NPC (1)";
        public const string MissingPicture = "People/nowhere.png";
        /// <summary>The wide picture, and the rows of the blink's band, as shares of its height from the top.</summary>
        public const int WideW = 120, WideH = 60;
        public const double LidTop = 0.10, LidBottom = 0.20, LidLeft = 0.40, LidRight = 0.60;

        private static VanillaLevelCatalog.RendererInfo Person(string name)
            => GamePeople.All.Single(p => p.Id == PeopleLevel + "/" + PeopleGroup + "/" + name).Node.SpriteRenderer!;

        private static void People(ModPack pack, string folder)
        {
            // The shape of the person, from the editor's small copy of its picture, all one colour, where it lies in its file.
            var dressed = Person(Dressed);
            var (aw, ah, art) = Alpha(GamePeople.All.Single(p => p.Id == PeopleLevel + "/" + PeopleGroup + "/" + Dressed).Art);
            var (file, size) = (dressed.File!, dressed.PixelSize!);
            string over = PngOf(folder, "People/over.png", file[0], file[1], (x, y) =>
            {
                int px = x - file[2], py = file[1] - 1 - y - file[3];   // from the bottom, as the file's place is given
                if (px < 0 || py < 0 || px >= size[0] || py >= size[1]) return Color.FromArgb(0, 0, 0, 0);
                int ax = px * aw / size[0], ay = (size[1] - 1 - py) * ah / size[1];
                return Color.FromArgb((byte)(art[ay * aw + ax] > 127 ? 255 : 0), 255, 0, 255);
            });
            string wide = PngOf(folder, "People/wide.png", WideW, WideH, (_, _) => Color.FromRgb(0x10, 0x20, 0xFF));
            // White on the left half, where it moves; black on the right, where it must not.
            var moved = Person(Moved).PixelSize!;
            string mask = PngOf(folder, "People/mask.png", moved[0], moved[1], (x, _) => x < moved[0] / 2 ? Colors.White : Colors.Black);
            var eyes = Person(Blinks).PixelSize!;
            string lids = PngOf(folder, "People/lids.png", eyes[0], eyes[1], (x, y) =>
                y >= LidTop * eyes[1] && y < LidBottom * eyes[1] && x >= LidLeft * eyes[0] && x < LidRight * eyes[0] ? Color.FromRgb(0, 255, 0) : Color.FromArgb(0, 0, 0, 0));

            // Made as the editor makes it: the room filled with everything the game has in it, then these five changed. Put
            // together by hand, one that says nothing of where it stands says "in the middle of the room".
            var room = new VanillaPlaceExtensionDef { Source = "vanilla:" + PeopleLevel };
            new ViewModel.VanillaPlaceExtensionViewModel(room).SeedFromCatalog();
            GameObjectDef One(string name)
            {
                var at = room.GameObjects;
                foreach (var step in PeopleGroup.Split('/')) at = at.Single(o => o.Name == step).Children;
                return at.Single(o => o.Name == name);
            }
            One(Dressed).Sprite = over;
            One(Wide).Sprite = wide;
            var still = One(Moved);
            (still.Mask, still.MaskKind, still.Jiggle) = (mask, GameObjectDef.MaskJiggle, NpcDef.NewNpcJiggle());
            One(Blinks).Blink = new NpcBlinkDef { Sprite = lids, MinWait = 1.5f, MaxWait = 1.5f, Hold = 1.5f };
            One(Missing).Sprite = MissingPicture;
            pack.VanillaExtensions.Add(room);
        }

        private static (int W, int H, byte[] A) Alpha(string path)
        {
            var read = new BitmapImage();
            read.BeginInit();
            read.CacheOption = BitmapCacheOption.OnLoad;
            read.UriSource = new Uri(path);
            read.EndInit();
            var bgra = new FormatConvertedBitmap(read, PixelFormats.Bgra32, null, 0);
            var all = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(all, bgra.PixelWidth * 4, 0);
            return (bgra.PixelWidth, bgra.PixelHeight, Enumerable.Range(0, all.Length / 4).Select(i => all[i * 4 + 3]).ToArray());
        }
    }
}
