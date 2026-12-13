using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Every window of the editor's own, other than the main one, drawn in the themes asked for (2.0.0's design pass:
/// the light table across the whole app, its windows too). A tool, not a check: it runs only when
/// <c>SMSMODFORGE_WINDOW_SNAPSHOTS</c> names a folder, and takes its themes from <c>SMSMODFORGE_SNAPSHOT_THEMES</c>
/// as <see cref="ThemeSnapshotTests"/> does. Each window is built as it opens, before it is given what it shows, and
/// shown on the run's own desktop (never on anyone's screen), never as a dialog.
/// </summary>
[Trait("Speed", "Slow")]   // builds real windows; see CLAUDE.md
public sealed class WindowSnapshotTests
{
    private static Window Make(Type type, ModPack pack, string root)
    {
        if (type == typeof(TranslatePackWindow)) return new TranslatePackWindow(pack, root);
        if (type == typeof(PackTranslationsWindow)) return new PackTranslationsWindow(pack, root);
        if (type == typeof(UiTextEditWindow))
            return (Window)Activator.CreateInstance(type, BindingFlags.NonPublic | BindingFlags.Instance, null,
                                                    new object[] { new List<UiTextMarks.Found>() }, null)!;
        return (Window)Activator.CreateInstance(type, nonPublic: true)!;
    }

    [Fact]
    public void EveryWindowInEveryTheme()
    {
        string outDir = Environment.GetEnvironmentVariable("SMSMODFORGE_WINDOW_SNAPSHOTS") ?? "";
        if (outDir.Length == 0) return;
        var wanted = (Environment.GetEnvironmentVariable("SMSMODFORGE_SNAPSHOT_THEMES") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var themes = ThemeManager.All.Where(t => wanted.Length == 0 || wanted.Contains(t.Name)).ToList();
        var types = typeof(MainWindow).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Window)) && t != typeof(MainWindow) && !t.IsAbstract
                        && t.Namespace == typeof(SaveConfirmWindow).Namespace)
            .OrderBy(t => t.Name).ToList();
        string root = Path.Combine(Path.GetTempPath(), "smsmodforge-winsnap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var pack = PackRepository.CreateEmpty("snapshots.pack");
        PackRepository.Save(pack, root);

        WindowHarness.Run(main =>
        {
            foreach (var theme in themes)
            {
                ThemeManager.Apply(theme);
                string themeDir = Path.Combine(outDir, theme.Name);
                Directory.CreateDirectory(themeDir);
                foreach (var type in types)
                {
                    Window w;
                    try { w = Make(type, pack, root); }
                    catch (Exception e)
                    {
                        File.WriteAllText(Path.Combine(themeDir, type.Name + ".txt"), e.ToString());
                        continue;
                    }
                    w.ShowActivated = false;
                    w.WindowStartupLocation = WindowStartupLocation.Manual;
                    w.Left = 0; w.Top = 0;
                    if (double.IsNaN(w.Width) && w.SizeToContent == SizeToContent.Manual) w.Width = 640;
                    if (double.IsNaN(w.Height) && w.SizeToContent == SizeToContent.Manual) w.Height = 480;
                    try
                    {
                        w.Show();
                        WindowHarness.Pump();
                        w.UpdateLayout();
                        WindowHarness.Pump();
                        if (w.Content is FrameworkElement content)
                            ThemeSnapshotTests.Save(ThemeSnapshotTests.Render(content, w.Background), Path.Combine(themeDir, type.Name + ".png"));
                    }
                    finally { w.Close(); }
                }
            }
        });
        try { Directory.Delete(root, true); } catch (IOException) { }
    }
}
