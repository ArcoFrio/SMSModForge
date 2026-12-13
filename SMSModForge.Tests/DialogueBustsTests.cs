using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The people speaking in a dialogue, head and shoulders, behind its row in the Dialogues list (2.0.0, Arco:
/// "semi-transparent bust up previews of characters involved in dialogues ... Starting from the right hand side of
/// the button"). Measured on the rows as drawn, by the colour each speaker is painted in: who speaks first is at the
/// row's right edge and the next to their left, in the outfit of their first line; nothing behind the words; a
/// dialogue with only the player and a voice has nothing at all (the control); a speaker changed shows after the step.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class DialogueBustsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-busts-" + Guid.NewGuid().ToString("N"));

    public DialogueBustsTests() => Directory.CreateDirectory(Path.Combine(_dir, "Art"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Png(string name, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap(400, 400, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(_dir, "Art", name));
        encoder.Save(file);
    }

    /// <summary>A figure painted all in one colour: a head over shoulders, the eyes in its blink.</summary>
    private OutfitDef Figure(string key, string bust, Color colour)
    {
        var paint = new SolidColorBrush(colour);
        Png(key + ".png", dc =>
        {
            dc.DrawEllipse(paint, null, new Point(200, 120), 60, 70);
            dc.DrawRectangle(paint, null, new Rect(0, 175, 400, 225));   // shoulders as wide as the picture, as a bust's are
        });
        Png(key + "_blink.png", dc => dc.DrawRectangle(Brushes.Black, null, new Rect(175, 112, 50, 10)));
        return new OutfitDef { Key = key, GameObjectName = bust, BaseSprite = "Art/" + key + ".png", BlinkSprite = "Art/" + key + "_blink.png", PackArt = true };
    }

    private static DialogueDef Dialogue(string key, params (string Actor, string Outfit)[] lines)
    {
        var d = new DialogueDef { Key = key, DisplayName = key };
        for (int i = 0; i < lines.Length; i++)
        {
            var node = new DialogueNodeDef { Id = i + 1, Actor = lines[i].Actor, Outfit = lines[i].Outfit, Text = "Line " + (i + 1) };
            if (i + 1 < lines.Length) node.Children.Add(i + 2);
            d.Nodes.Add(node);
        }
        if (lines.Length > 0) d.RootNodeIds.Add(1);
        return d;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    /// <summary>The dialogue's strip as drawn: its pixels (blue, green, red, alpha), its size, and the columns its
    /// number is printed in (each row's own, in the theme's colour: not a speaker's).</summary>
    private static (byte[] Px, int W, int H, int NumberFrom, int NumberTo) Strip(MainWindow window, string key)
    {
        window.UpdateLayout();
        var tree = (TreeView)window.FindName("DialogueTreeView");
        var row = Descendants<TreeViewItem>(tree).Single(i => i.DataContext is UnitLeafNode { Item: DialogueViewModel d } && d.Key == key);
        var strip = (FrameworkElement)row.Template.FindName("Bd", row);
        int w = (int)Math.Ceiling(strip.ActualWidth), h = (int)Math.Ceiling(strip.ActualHeight);
        Assert.True(w > 120 && h > 10, $"the strip of '{key}' is {w}x{h}");
        var shot = new DrawingVisual();
        using (var dc = shot.RenderOpen())
            dc.DrawRectangle(new VisualBrush(strip), null, new Rect(0, 0, w, h));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(shot);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        int from = 0, to = 0;
        if (row.Template.FindName("number", row) is FrameworkElement { IsVisible: true } number)
        {
            double x = number.TranslatePoint(new Point(0, 0), strip).X;
            from = (int)Math.Floor(x); to = (int)Math.Ceiling(x + number.ActualWidth);
        }
        return (pixels, w, h, from, to);
    }

    /// <summary>
    /// Which speaker's colour each column of <paramref name="row"/> leans to against the same column of
    /// <paramref name="bare"/> (a strip with nothing behind it): 'r', 'g', 'b', or '.' for none. Whatever the theme's
    /// ground, a picture over it moves it furthest along the channel the picture is painted in.
    /// </summary>
    private static string Hues((byte[] Px, int W, int H, int NumberFrom, int NumberTo) row,
                               (byte[] Px, int W, int H, int NumberFrom, int NumberTo) bare)
    {
        Assert.Equal(bare.W, row.W);
        var hues = new char[row.W];
        for (int x = 0; x < row.W; x++)
        {
            hues[x] = '.';
            if (x >= Math.Min(row.NumberFrom, bare.NumberFrom) && x < Math.Max(row.NumberTo, bare.NumberTo)) continue;
            double[] moved = new double[3];
            int n = 0;
            for (int y = 2; y < Math.Min(row.H, bare.H) - 2; y++)
            {
                int i = (y * row.W + x) * 4;
                if (row.Px[i + 3] < 250 || bare.Px[i + 3] < 250) continue;
                for (int c = 0; c < 3; c++) moved[c] += row.Px[i + 2 - c] - bare.Px[i + 2 - c];   // r, g, b
                n++;
            }
            if (n == 0) continue;
            for (int c = 0; c < 3; c++) moved[c] /= n;
            int top = Enumerable.Range(0, 3).OrderByDescending(c => moved[c]).First();
            double next = Enumerable.Range(0, 3).Where(c => c != top).Max(c => moved[c]);
            if (moved[top] - next > 8) hues[x] = "rgb"[top];
        }
        return new string(hues);
    }

    [Fact]
    public void ADialoguesSpeakersStandFromItsRowsRightEdge_AndFollowAnEdit()
    {
        var pack = PackRepository.CreateEmpty("busts.pack");
        var rosa = new CharacterDef { Key = "rosa", DisplayName = "Rosa", DefaultOutfit = "rosaplain", Pronouns = Pronouns.Female };
        rosa.Outfits.Add(Figure("rosaplain", "RosaPlain", Color.FromRgb(220, 30, 30)));
        rosa.Outfits.Add(Figure("rosabeach", "RosaBeach", Color.FromRgb(30, 200, 30)));
        var bleu = new CharacterDef { Key = "bleu", DisplayName = "Bleu", DefaultOutfit = "bleuplain", Pronouns = Pronouns.Male };
        bleu.Outfits.Add(Figure("bleuplain", "BleuPlain", Color.FromRgb(30, 30, 220)));
        pack.Characters.Add(rosa);
        pack.Characters.Add(bleu);
        pack.Dialogues.Add(Dialogue("solo", ("rosa", "")));
        // Rosa first, in her beach outfit (green); Bleu after her; Rosa's later change of clothes is not her first line.
        pack.Dialogues.Add(Dialogue("duo", ("rosa", "rosabeach"), ("bleu", ""), ("rosa", "rosaplain")));
        // The control: only a voice nobody plays and the player speak.
        pack.Dialogues.Add(Dialogue("quiet", ("", ""), (CharacterDef.PlayerKey, "")));
        pack.Dialogues.Add(Dialogue("picked", ("", "")));
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Dialogues;
            vm.SelectedDialogue = vm.Dialogues.Single(d => d.Key == "picked");
            WindowHarness.Pump();
            WindowHarness.Idle();

            var bare = Strip(window, "quiet");
            // Nothing behind the quiet one: measured against a strip of the same list with nothing behind it either.
            var picked = Strip(window, "picked");
            Assert.True(picked.W == bare.W, "the rows differ in width");

            var solo = Strip(window, "solo");
            string soloHues = Hues(solo, bare);
            string duoHues = Hues(Strip(window, "duo"), bare);
            int w = solo.W;

            // Rosa, alone, in her own clothes: red at the right edge, nothing else anywhere. Every bust is cut at the
            // game's scale (2.0.0), so her picture has air beside her head, only her shoulders reaching its side: her
            // colour ends within a quarter of her picture's width of the edge, and nothing is drawn past it.
            string soloDrawn = soloHues.TrimEnd('.');
            double bustWide = solo.H * (double)CharacterFace.BustWidth / CharacterFace.BustHeight;
            Assert.True(soloDrawn.Length >= 6 && soloDrawn[^6..].All(h => h == 'r') && w - soloDrawn.Length <= bustWide / 4,
                $"Rosa is not at the right edge of her row: {soloHues}");
            Assert.DoesNotContain('g', soloHues);
            Assert.DoesNotContain('b', soloHues);
            // Behind the words, nothing: the busts fade out before the strip's first quarter.
            Assert.True(soloHues[..(w / 4)].All(h => h == '.'), $"the busts reach the row's words: {soloHues}");
            Assert.True(duoHues[..(w / 4)].All(h => h == '.'), $"the busts reach the row's words: {duoHues}");

            // Rosa first (green, the outfit of her first line), then Bleu to her left: reading from the right edge,
            // green comes before any blue, and there is blue.
            string fromRight = new string(duoHues.Reverse().Where(h => h != '.').ToArray());
            Assert.True(fromRight.Length > 0 && fromRight[0] == 'g', $"Rosa in her beach outfit is not at the right edge: {duoHues}");
            Assert.Contains('b', fromRight);
            Assert.True(duoHues.IndexOf('b') < duoHues.IndexOf('g'), $"Bleu does not stand to Rosa's left: {duoHues}");
            Assert.DoesNotContain('r', duoHues);

            // Semi-transparent: the reddest pixel of Rosa's row has moved part of the way to her colour, not all.
            double most = 0;
            for (int i = 0; i < solo.Px.Length; i += 4)
            {
                double towards = (solo.Px[i + 2] - bare.Px[i + 2]) - (solo.Px[i + 1] - bare.Px[i + 1]);
                most = Math.Max(most, towards);
            }
            double share = most / (220 - 30);
            Assert.True(share > 0.25 && share < 0.8, $"Rosa shows {share:P0} of herself, not semi-transparent");

            // Rosa's line given to Bleu: the row follows once the step is taken.
            vm.Dialogues.Single(d => d.Key == "solo").Model.Nodes[0].Actor = "bleu";
            vm.Undo.Checkpoint();
            WindowHarness.Idle();
            string after = Hues(Strip(window, "solo"), bare);
            string afterDrawn = after.TrimEnd('.');
            Assert.True(afterDrawn.Length >= 6 && afterDrawn[^6..].All(h => h == 'b') && !after.Contains('r'),
                $"the row still shows who spoke before: {after}");
        });
    }
}
