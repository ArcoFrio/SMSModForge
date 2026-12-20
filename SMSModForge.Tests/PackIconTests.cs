using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// A pack's icon (2.1.0): the square the game shows before its name, made from
/// the picture the author chose and how they framed it. Measured on the pixels
/// made, and through the real save and the real export.
/// </summary>
public sealed class PackIconTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-packicon-" + Guid.NewGuid().ToString("N"));
    private const int Size = 128;

    public PackIconTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A picture twice as wide as tall: its left half red, its right half blue.</summary>
    private static PackIconRender.Picture RedBlue(int w = 64, int h = 32)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                bool red = x < w / 2;
                px[i] = (byte)(red ? 0 : 255); px[i + 1] = 0; px[i + 2] = (byte)(red ? 255 : 0); px[i + 3] = 255;
            }
        return new PackIconRender.Picture { Width = w, Height = h, Pixels = px };
    }

    private static (int B, int G, int R, int A) At(byte[] icon, int x, int y)
    {
        int i = (y * Size + x) * 4;
        return (icon[i], icon[i + 1], icon[i + 2], icon[i + 3]);
    }

    private static bool Red(byte[] icon, int x, int y) { var p = At(icon, x, y); return p.A == 255 && p.R > 240 && p.B < 15; }
    private static bool Blue(byte[] icon, int x, int y) { var p = At(icon, x, y); return p.A == 255 && p.B > 240 && p.R < 15; }
    private static bool Clear(byte[] icon, int x, int y) => At(icon, x, y).A == 0;

    [Fact]
    public void AtZoomOneThePictureFillsTheFrame_AndTheCornersAreRounded()
    {
        var icon = PackIconRender.Render(RedBlue(), new PackIconDef { Picture = "p.png" });
        // The middle of a picture twice as wide: red on the left, blue on the right, nothing clear.
        Assert.True(Red(icon, 20, 64));
        Assert.True(Blue(icon, 108, 64));
        Assert.True(Red(icon, 2, 64) && Blue(icon, 125, 64), "the picture does not reach the frame's sides");
        // The corners are cut round, and soft: clear at the very corner, a part
        // covered on the curve, and whole a little way in.
        Assert.True(Clear(icon, 0, 0) && Clear(icon, 127, 127));
        int edge = At(icon, 6, 6).A;
        _out.WriteLine("alpha on the corner's curve: " + edge);
        Assert.InRange(edge, 1, 254);
        Assert.Equal(255, At(icon, 30, 30).A);
    }

    [Fact]
    public void AQuarterTurnClockwisePutsTheLeftOnTop()
    {
        var icon = PackIconRender.Render(RedBlue(), new PackIconDef { Picture = "p.png", Rotation = 90 });
        Assert.True(Red(icon, 64, 20), "the left half did not turn to the top");
        Assert.True(Blue(icon, 64, 108));
        // Control: unturned, the top is the picture's top row, half red half blue.
        var upright = PackIconRender.Render(RedBlue(), new PackIconDef { Picture = "p.png" });
        Assert.True(Red(upright, 20, 20) && Blue(upright, 108, 20));
    }

    [Fact]
    public void TheWholePictureShowsWithRoomAround_AndMovingItMovesIt()
    {
        var picture = RedBlue();
        double whole = PackIconRender.WholeZoom(picture);
        Assert.Equal(0.5, whole, 6);
        var icon = PackIconRender.Render(picture, new PackIconDef { Picture = "p.png", Zoom = whole });
        // Twice as wide as tall, shown whole: a band across the middle, clear above and below.
        Assert.True(Clear(icon, 64, 12) && Clear(icon, 64, 116));
        Assert.True(Red(icon, 16, 64) && Blue(icon, 112, 64));

        // Moved a quarter of the frame to the right: its left quarter is clear now.
        var moved = PackIconRender.Render(picture, new PackIconDef { Picture = "p.png", Zoom = whole, X = 0.25 });
        Assert.True(Clear(moved, 16, 64));
        Assert.True(Red(moved, 48, 64));
    }

    [Fact]
    public void ABigPictureIsKeptSmaller_AndOnlyOnce()
    {
        string file = Path.Combine(_dir, "big.png");
        var bitmap = BitmapSource.Create(3000, 1500, 96, 96, PixelFormats.Pbgra32, null, new byte[3000 * 1500 * 4], 3000 * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var s = File.Create(file)) encoder.Save(s);

        string? kept = PackIconRender.Keep(file, _dir);
        Assert.NotNull(kept);
        Assert.StartsWith(Shared.PackIcon.SourceFolder + "/", kept);
        var back = PackIconRender.Load(Path.Combine(_dir, kept!.Replace('/', Path.DirectorySeparatorChar)))!;
        Assert.Equal((1024, 512), (back.Width, back.Height));
        Assert.Equal(kept, PackIconRender.Keep(file, _dir));
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, Shared.PackIcon.SourceFolder)));

        // Control: something that is not a picture is not kept.
        string text = Path.Combine(_dir, "notes.png");
        File.WriteAllText(text, "not a picture");
        Assert.Null(PackIconRender.Keep(text, _dir));
    }

    [Fact]
    public void TheSaveWritesTheGamesIcon_TheExportShipsItWithoutThePicture_AndRemovingItTakesItAway()
    {
        string pack = Path.Combine(_dir, "pack");
        string source = Path.Combine(_dir, "chosen.png");
        var rb = RedBlue();
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(rb.Width, rb.Height, 96, 96, PixelFormats.Pbgra32, null, rb.Pixels, rb.Width * 4)));
        using (var s = File.Create(source)) png.Save(s);

        var model = PackRepository.CreateEmpty("icon.pack");
        PackRepository.Save(model, pack);
        Assert.False(File.Exists(Path.Combine(pack, Shared.PackIcon.File)), "a pack with no icon got one");
        Assert.DoesNotContain("\"" + Shared.PackIcon.Field + "\"", File.ReadAllText(Path.Combine(pack, "modpack.json")));

        string kept = PackIconRender.Keep(source, pack)!;
        model.Icon = new PackIconDef { Picture = kept, Rotation = 90, Zoom = 1.5, X = 0.1 };
        PackRepository.Save(model, pack);

        string iconFile = Path.Combine(pack, Shared.PackIcon.File);
        Assert.True(File.Exists(iconFile));
        var made = PackIconRender.Load(iconFile)!;
        Assert.Equal((128, 128), (made.Width, made.Height));
        // What the game gets is what the editor shows: the same pixels, but for
        // a step of rounding where an edge is part clear (a PNG keeps colour
        // apart from how clear it is, and reading it back rounds).
        var shown = PackIconRender.Make(model, pack)!;
        Assert.Equal(shown.Length, made.Pixels.Length);
        int worst = shown.Zip(made.Pixels, (a, b) => Math.Abs(a - b)).Max();
        _out.WriteLine("largest difference: " + worst);
        Assert.InRange(worst, 0, 1);

        // Read back, the framing is as it was set.
        var json = JObject.Parse(File.ReadAllText(Path.Combine(pack, "modpack.json")));
        Assert.Equal(kept, (string?)json[Shared.PackIcon.Field]!["picture"]);
        var loaded = PackRepository.Load(pack);
        Assert.Equal(90, loaded.Icon!.Rotation);
        Assert.Equal(1.5, loaded.Icon.Zoom);

        string archive = Path.Combine(_dir, "icon.smspack");
        PackExporter.Export(pack, archive);
        using (var zip = ZipFile.OpenRead(archive))
        {
            var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            foreach (var n in names) _out.WriteLine(n);
            Assert.Contains(Shared.PackIcon.File, names);
            Assert.DoesNotContain(names, n => n.StartsWith(Shared.PackIcon.SourceFolder + "/", StringComparison.OrdinalIgnoreCase));
        }

        model.Icon = null;
        PackRepository.Save(model, pack);
        Assert.False(File.Exists(iconFile), "the icon stayed after the pack's was removed");
    }

    [Fact]
    public void EveryPacksRowsKeepTheIconsRoom_SoEveryNameStartsAtTheSamePlace()
    {
        // The room TextMeshPro makes is the room the menu measures the box and the icon by.
        var tag = System.Text.RegularExpressions.Regex.Match(Shared.PackIcon.SlotTag, @"^<space=(\d+)>$");
        Assert.True(tag.Success, Shared.PackIcon.SlotTag);
        Assert.Equal(Shared.PackIcon.MenuSlot, float.Parse(tag.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));

        // A pack whose line wraps: its name and what is said under it both moved along by the room.
        var report = new Shared.PackStatus.Report();
        report.Tags.Add(new string('x', 40));
        report.Tags.Add(new string('y', 40));
        var rows = Shared.PackStatus.Rows("some.pack  v1.0.0", report, 80);
        Assert.True(rows.Count >= 2);
        var slotted = rows.Select(Shared.PackIcon.WithSlot).ToList();
        foreach (var r in slotted) _out.WriteLine(r);
        Assert.Equal(Shared.PackStatus.Bullet + Shared.PackIcon.SlotTag + "some.pack", slotted[0].Substring(0, Shared.PackStatus.Bullet.Length + Shared.PackIcon.SlotTag.Length + 9));
        for (int i = 1; i < slotted.Count; i++)
            Assert.StartsWith(Shared.PackStatus.Indent + Shared.PackIcon.SlotTag, slotted[i]);

        // The control: a line that is not a pack's is left as it is.
        Assert.Equal("  No packs found.", Shared.PackIcon.WithSlot("  No packs found."));
    }
}
