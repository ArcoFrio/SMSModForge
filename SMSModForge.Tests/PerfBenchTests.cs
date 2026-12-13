using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Controls;
using SMSModForge.Model;
using SMSModForge.View;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// How long the editor takes over a real pack, and what it produces from it -
/// for a performance pass (1.9.0): measured before and after, the fingerprints
/// must not move. Not a check: runs only when SMSMODFORGE_PERF_PACK names a
/// pack folder, which it COPIES first (the folder named is only read), and
/// writes timings.tsv and fingerprints.txt to SMSMODFORGE_PERF_OUT.
/// <para/>
/// Fingerprints: every file the save writes (SHA-256 of its bytes), every
/// validation issue in order (code, where, words), and every file inside the
/// export (by its bytes, not the zip's dates).
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PerfBenchTests
{
    private readonly ITestOutputHelper _out;
    public PerfBenchTests(ITestOutputHelper o) => _out = o;

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).Substring(0, 16);

    private static void Copy(string from, string to)
    {
        foreach (string dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), true);
    }

    [Fact]
    public void TimeAndFingerprintARealPack()
    {
        string? source = Environment.GetEnvironmentVariable("SMSMODFORGE_PERF_PACK");
        string? outDir = Environment.GetEnvironmentVariable("SMSMODFORGE_PERF_OUT");
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(outDir))
        {
            _out.WriteLine("SMSMODFORGE_PERF_PACK / SMSMODFORGE_PERF_OUT not set; nothing measured.");
            return;
        }
        Directory.CreateDirectory(outDir);
        string work = Path.Combine(Path.GetTempPath(), "smsmodforge-perf-" + Guid.NewGuid().ToString("N"));
        Copy(source, work);
        var times = new List<(string What, double Ms)>();
        var prints = new List<string>();
        try
        {
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                var clock = new Stopwatch();
                double Time(string what, Action act)
                {
                    clock.Restart();
                    act();
                    WindowHarness.Pump();
                    window.UpdateLayout();
                    clock.Stop();
                    times.Add((what, clock.Elapsed.TotalMilliseconds));
                    return clock.Elapsed.TotalMilliseconds;
                }

                Time("open pack", () => vm.OpenPackFromPath(work));
                Time("validate", () => vm.ValidateCommand.Execute(null));
                foreach (var issue in vm.Issues)
                    prints.Add("issue\t" + issue.Code + "\t" + issue.Where + "\t" + issue.Message);

                // Every tab, twice: the first visit builds it.
                var tabs = (TabControl)window.FindName("MainTabs");
                for (int pass = 1; pass <= 2; pass++)
                    for (int i = 0; i < tabs.Items.Count; i++)
                    {
                        string name = (tabs.Items[i] as TabItem)?.Header as string ?? i.ToString();
                        Time($"tab {pass} {name}", () => tabs.SelectedIndex = i);
                    }

                // Dialogues: every dialogue, then every node of the largest.
                for (int i = 0; i < tabs.Items.Count; i++)
                    if ((tabs.Items[i] as TabItem)?.Header as string == "Dialogues") { tabs.SelectedIndex = i; break; }
                WindowHarness.Pump();
                var perDialogue = new List<double>();
                foreach (var d in vm.Dialogues.ToList())
                    perDialogue.Add(Time("dialogue", () => { vm.SelectedDialogue = d; if (d.Nodes.Count > 0) vm.SelectedNode = d.Nodes[0]; }));
                times.RemoveAll(t => t.What == "dialogue");
                if (perDialogue.Count > 0)
                {
                    times.Add(("dialogue select avg", perDialogue.Average()));
                    times.Add(("dialogue select max", perDialogue.Max()));
                    times.Add(("dialogue select total", perDialogue.Sum()));
                }
                var biggest = vm.Dialogues.OrderByDescending(d => d.Nodes.Count).FirstOrDefault();
                if (biggest != null)
                {
                    vm.SelectedDialogue = biggest;
                    WindowHarness.Pump();
                    var perNode = new List<double>();
                    foreach (var n in biggest.Nodes.Take(150).ToList())
                        perNode.Add(Time("node", () => vm.SelectedNode = n));
                    times.RemoveAll(t => t.What == "node");
                    times.Add(($"node select avg ({perNode.Count} of '{biggest.Model.Key}')", perNode.Average()));
                    times.Add(("node select max", perNode.Max()));
                }

                // Save and export: what they write is fingerprinted.
                Time("save", () => vm.SavePack());
                foreach (string file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories)
                                                 .OrderBy(f => f, StringComparer.Ordinal))
                    if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        prints.Add("saved\t" + Path.GetRelativePath(work, file) + "\t" + Sha(File.ReadAllBytes(file)));
                string export = Path.Combine(work + "-export", "pack.smspack");
                Directory.CreateDirectory(Path.GetDirectoryName(export)!);
                Time("export", () => PackExporter.Export(work, export));
                using (var zip = ZipFile.OpenRead(export))
                    foreach (var e in zip.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal))
                    {
                        using var s = e.Open();
                        using var m = new MemoryStream();
                        s.CopyTo(m);
                        prints.Add("exported\t" + e.FullName + "\t" + Sha(m.ToArray()));
                    }

                // The big dropdowns, opened once each (changes the pack after the save).
                var node = vm.SelectedNode!;
                long Open(Func<ComboBox, bool> which, object row)
                {
                    window.UpdateLayout();
                    WindowHarness.Pump();
                    var box = Descendants(window).First(c => c.IsVisible && ReferenceEquals(c.DataContext, row) && which(c));
                    var c2 = Stopwatch.StartNew();
                    box.IsDropDownOpen = true;
                    WindowHarness.Pump();
                    box.UpdateLayout();
                    c2.Stop();
                    box.IsDropDownOpen = false;
                    WindowHarness.Pump();
                    return c2.ElapsedMilliseconds;
                }
                var packVar = node.AddCondition();
                packVar.DisplayType = NodeConditionViewModel.VariableFamilyType;
                packVar.VarSource = "Pack";
                WindowHarness.Pump();
                times.Add(("open pack variables list", Open(c => OptionNotes.GetKind(c) == OptionNotes.PackVariable, packVar)));
                var gameVar = node.AddCondition();
                gameVar.DisplayType = NodeConditionViewModel.VariableFamilyType;
                gameVar.VarSource = "Vanilla";
                WindowHarness.Pump();
                times.Add(("open game variables list", Open(c => OptionNotes.GetKind(c) == OptionNotes.GameVariable, gameVar)));
                var show = node.AddActionOnFinish();
                show.DisplayType = NodeActionTypes.SetGameObjectActive;
                show.Category = NodeActionViewModel.CatScene;
                WindowHarness.Pump();
                times.Add(("open scene targets list", Open(c => c.IsEditable && c.Items.Count > 1000, show)));
            });
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
            try { Directory.Delete(work + "-export", true); } catch (IOException) { }
        }

        var sb = new StringBuilder();
        foreach (var (what, ms) in times) sb.Append(what).Append('\t').Append(ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "timings.tsv"), sb.ToString());
        File.WriteAllText(Path.Combine(outDir, "fingerprints.txt"), string.Join("\n", prints) + "\n");
        foreach (var (what, ms) in times.Where(t => !t.What.StartsWith("tab 2"))) _out.WriteLine($"{ms,9:0.0} ms  {what}");
        _out.WriteLine($"{prints.Count} fingerprints");

        // A tracer attached to this process stops cleanly only while it lives.
        if (int.TryParse(Environment.GetEnvironmentVariable("SMSMODFORGE_PERF_HOLD"), out int hold) && hold > 0)
            System.Threading.Thread.Sleep(TimeSpan.FromSeconds(hold));
    }

    /// <summary>
    /// Save, export and publish over a real pack, timed and fingerprinted byte for byte (2.0.0, Arco: "can we speed
    /// them up while obtaining the same results?"). Off unless SMSMODFORGE_PERF_PACK and SMSMODFORGE_PERF_OUT are
    /// set; the pack is copied first. Writes save-timings.tsv and save-fingerprints.txt: every file in the pack after
    /// the saves (path and bytes), every validation issue with its severity, and every entry of the export and of the
    /// publish archive (and of the pack inside it) in archive order - name, size, packed size, CRC and bytes. Dates are
    /// left out: modpack.json's is the moment of the export.
    /// </summary>
    [Fact]
    public void TimeAndFingerprintSaveExportPublish()
    {
        string? source = Environment.GetEnvironmentVariable("SMSMODFORGE_PERF_PACK");
        string? outDir = Environment.GetEnvironmentVariable("SMSMODFORGE_PERF_OUT");
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(outDir))
        {
            _out.WriteLine("SMSMODFORGE_PERF_PACK / SMSMODFORGE_PERF_OUT not set; nothing measured.");
            return;
        }
        Directory.CreateDirectory(outDir);
        string work = Path.Combine(Path.GetTempPath(), "smsmodforge-perfsave-" + Guid.NewGuid().ToString("N"));
        Copy(source, work);
        var times = new List<(string What, double Ms)>();
        var prints = new List<string>();
        void Entries(string label, ZipArchive zip)
        {
            foreach (var e in zip.Entries)
            {
                using var s = e.Open();
                using var m = new MemoryStream();
                s.CopyTo(m);
                prints.Add($"{label}\t{e.FullName}\t{e.Length}\t{e.CompressedLength}\t{e.Crc32:X8}\t{Sha(m.ToArray())}");
            }
        }
        try
        {
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                var clock = new Stopwatch();
                void Time(string what, Action act)
                {
                    clock.Restart();
                    act();
                    WindowHarness.Pump();
                    clock.Stop();
                    times.Add((what, clock.Elapsed.TotalMilliseconds));
                }

                vm.OpenPackFromPath(work);
                WindowHarness.Pump();
                // The parts, alone, so a save's time can be put down to them.
                for (int i = 0; i < 3; i++) Time("serialize as saved", () => PackRepository.SerializeAsSaved(vm.Pack));
                for (int i = 0; i < 2; i++) Time("validate", () => vm.ValidateCommand.Execute(null));

                Time("save 1 (first: any migration backup)", () => Assert.True(vm.SavePack()));
                for (int i = 2; i <= 4; i++) Time($"save {i} (nothing changed)", () => Assert.True(vm.SavePack()));
                // SMSMODFORGE_PERF_TRACE: write this process's id and wait for a file named "go", so a profiler can
                // be attached to what follows.
                if (Environment.GetEnvironmentVariable("SMSMODFORGE_PERF_TRACE") == "1")
                {
                    File.WriteAllText(Path.Combine(outDir, "pid.txt"), Environment.ProcessId.ToString());
                    var waited = Stopwatch.StartNew();
                    while (!File.Exists(Path.Combine(outDir, "go")) && waited.Elapsed < TimeSpan.FromMinutes(3))
                        System.Threading.Thread.Sleep(200);
                }
                var first = vm.Dialogues.FirstOrDefault();
                if (first != null)
                {
                    first.DisplayName = (first.DisplayName ?? "") + " (bench)";
                    Time("save after an edit", () => Assert.True(vm.SavePack()));
                }
                foreach (var issue in vm.Issues)
                    prints.Add($"issue\t{issue.Severity}\t{issue.Code}\t{issue.Where}\t{issue.Message}");
                foreach (string file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories)
                                                 .OrderBy(f => f, StringComparer.Ordinal))
                    prints.Add("saved\t" + Path.GetRelativePath(work, file) + "\t" + Sha(File.ReadAllBytes(file)));

                string export = Path.Combine(work + "-out", "pack.smspack");
                Directory.CreateDirectory(Path.GetDirectoryName(export)!);
                Time("export (exporter alone)", () => PackExporter.Export(work, export));
                using (var zip = ZipFile.OpenRead(export)) Entries("exported", zip);

                // The whole file, against the archive written straight through: every byte that differs is listed.
                // Only the date of an entry written at export time (the manifest without its recycle bins) may.
                string straight = Path.Combine(work + "-out", "straight.smspack");
                Time("export written straight through (the old way)", () => PackExporter.Export(work, straight, parts: 1));
                byte[] a = File.ReadAllBytes(straight), b = File.ReadAllBytes(export);
                prints.Add($"whole export\tlengths {a.Length} {b.Length}");
                for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
                    if (a[i] != b[i]) prints.Add($"whole export\tbyte {i} differs: {a[i]:X2} {b[i]:X2}");

                string release = Path.Combine(work + "-out", "release.zip");
                Time("publish (save + archive)", () => Assert.NotNull(vm.RunPublish(release, vm.VersionForPublish().Version)));
                using (var outer = ZipFile.OpenRead(release))
                {
                    Entries("published", outer);
                    foreach (var e in outer.Entries.Where(e => e.FullName.EndsWith(".smspack", StringComparison.OrdinalIgnoreCase)))
                    {
                        using var inner = new ZipArchive(e.Open());
                        Entries("published inner", inner);
                    }
                }
            });
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
            try { Directory.Delete(work + "-out", true); } catch (IOException) { }
        }

        var sb = new StringBuilder();
        foreach (var (what, ms) in times) sb.Append(what).Append('\t').Append(ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "save-timings.tsv"), sb.ToString());
        File.WriteAllText(Path.Combine(outDir, "save-fingerprints.txt"), string.Join("\n", prints) + "\n");
        foreach (var (what, ms) in times) _out.WriteLine($"{ms,9:0.0} ms  {what}");
        _out.WriteLine($"{prints.Count} fingerprints");
    }

    private static IEnumerable<ComboBox> Descendants(System.Windows.DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ComboBox c) yield return c;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
