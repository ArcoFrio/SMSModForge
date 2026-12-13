using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SMSModForge.Shared;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The game empties the packs' old folder, <c>BepInEx/plugins/SMSModForge/ModPacks</c>, into Mods and removes it
/// when it starts (after 1.10.1; the author: "The first should just delete the folder, and the latter should move the
/// mods to the Mods folder instead and then delete it ... when there are mod copies shared between both folders ...
/// the more recent one should survive"). Run on real folders, as the plugin runs it.
/// </summary>
public sealed class OldPacksFolderTests : IDisposable
{
    private readonly string _game = Path.Combine(Path.GetTempPath(), "smsmodforge-oldpacks-" + Guid.NewGuid().ToString("N"));
    private string Old => Path.Combine(_game, "BepInEx", "plugins", "SMSModForge", OldPacksFolder.Name);
    private string Mods => Path.Combine(_game, ModsFolder.Name);
    private static readonly DateTime Earlier = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc), Later = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public OldPacksFolderTests() => Directory.CreateDirectory(Path.Combine(_game, "BepInEx", "plugins", "SMSModForge"));

    public void Dispose() { try { Directory.Delete(_game, true); } catch (IOException) { } }

    /// <summary>A pack file: a zip holding a modpack.json with <paramref name="id"/>, and a note telling copies apart.</summary>
    private static string Pack(string folder, string name, string id, string note, DateTime written)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("modpack.json").Open())) w.Write("{\"packId\": \"" + id + "\"}");
            using (var w = new StreamWriter(zip.CreateEntry("note.txt").Open())) w.Write(note);
        }
        File.SetLastWriteTimeUtc(path, written);
        return path;
    }

    private static string NoteOf(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var r = new StreamReader(zip.GetEntry("note.txt")!.Open());
        return r.ReadToEnd();
    }

    /// <summary>The id inside a pack file, as the plugin reads it.</summary>
    private static string? IdOf(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("modpack.json");
        if (entry == null) return null;
        using var r = new StreamReader(entry.Open());
        return (string?)Newtonsoft.Json.Linq.JObject.Parse(r.ReadToEnd())["packId"];
    }

    private string[] InMods() => Directory.GetFileSystemEntries(Mods).Select(Path.GetFileName).OrderBy(n => n).ToArray()!;

    [Fact]
    public void An_empty_old_folder_is_removed_and_Mods_is_left_as_it_was()
    {
        Directory.CreateDirectory(Old);
        Pack(Mods, "mine.smspack", "mine", "in mods", Earlier);
        var outcome = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.True(outcome.WasThere);
        Assert.True(outcome.Removed);
        Assert.False(Directory.Exists(Old));
        Assert.Equal(new[] { "mine.smspack" }, InMods());
        Assert.Equal("in mods", NoteOf(Path.Combine(Mods, "mine.smspack")));
        Assert.Empty(outcome.Moved);
        Assert.Empty(outcome.Failed);
    }

    [Fact]
    public void With_no_old_folder_nothing_happens()
    {
        Pack(Mods, "mine.smspack", "mine", "in mods", Earlier);
        var outcome = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.False(outcome.WasThere);
        Assert.False(outcome.ChangedAnything);
        Assert.False(Directory.Exists(Old));
        Assert.Equal(new[] { "mine.smspack" }, InMods());
    }

    [Fact]
    public void Packs_only_in_the_old_folder_move_into_Mods_which_is_made_for_them()
    {
        Pack(Old, "a.smspack", "a", "pack a", Earlier);
        Pack(Old, "b.smspack", "b", "pack b", Later);
        Assert.False(Directory.Exists(Mods));
        var outcome = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.True(outcome.Removed);
        Assert.Equal(new[] { "a.smspack", "b.smspack" }, InMods());
        Assert.Equal("pack a", NoteOf(Path.Combine(Mods, "a.smspack")));
        Assert.Equal("pack b", NoteOf(Path.Combine(Mods, "b.smspack")));
        // Moved, not copied: its time is its own still, for the next comparison.
        Assert.Equal(Later, File.GetLastWriteTimeUtc(Path.Combine(Mods, "b.smspack")));
        Assert.Equal(new[] { "a.smspack", "b.smspack" }, outcome.Moved.OrderBy(n => n));
    }

    [Fact]
    public void A_pack_in_both_keeps_the_newer_copy_when_that_is_the_old_folders()
    {
        Pack(Mods, "pack.smspack", "pack", "older, in mods", Earlier);
        Pack(Old, "pack.smspack", "pack", "newer, in the old folder", Later);
        var outcome = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.True(outcome.Removed);
        Assert.Equal(new[] { "pack.smspack" }, InMods());
        Assert.Equal("newer, in the old folder", NoteOf(Path.Combine(Mods, "pack.smspack")));
        Assert.Equal(new[] { "pack.smspack" }, outcome.ReplacedInMods);
    }

    [Fact]
    public void A_pack_in_both_keeps_the_newer_copy_when_that_is_Mods()
    {
        Pack(Mods, "pack.smspack", "pack", "newer, in mods", Later);
        Pack(Old, "pack.smspack", "pack", "older, in the old folder", Earlier);
        var outcome = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.True(outcome.Removed);
        Assert.Equal(new[] { "pack.smspack" }, InMods());
        Assert.Equal("newer, in mods", NoteOf(Path.Combine(Mods, "pack.smspack")));
        Assert.Equal(new[] { "pack.smspack" }, outcome.OlderLeftBehind);
    }

    [Fact]
    public void Written_at_the_same_moment_the_copy_in_Mods_stays()
    {
        Pack(Mods, "pack.smspack", "pack", "in mods", Earlier);
        Pack(Old, "pack.smspack", "pack", "in the old folder", Earlier);
        OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.Equal("in mods", NoteOf(Path.Combine(Mods, "pack.smspack")));
    }

    [Fact]
    public void One_pack_under_two_file_names_is_one_pack_and_the_newer_survives()
    {
        Pack(Mods, "MyPack.smspack", "mypack", "older, in mods", Earlier);
        Pack(Old, "mypack-1.2.smspack", "mypack", "newer, renamed, in the old folder", Later);
        OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.Equal(new[] { "mypack-1.2.smspack" }, InMods());
        Assert.Equal("newer, renamed, in the old folder", NoteOf(Path.Combine(Mods, "mypack-1.2.smspack")));
    }

    [Fact]
    public void Two_packs_with_one_file_name_both_survive()
    {
        Pack(Mods, "pack.smspack", "first", "the first pack", Later);
        Pack(Old, "pack.smspack", "second", "another pack, same file name", Earlier);
        var outcome = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.True(outcome.Removed);
        Assert.Equal(new[] { "pack (2).smspack", "pack.smspack" }, InMods());
        Assert.Equal("the first pack", NoteOf(Path.Combine(Mods, "pack.smspack")));
        Assert.Equal("another pack, same file name", NoteOf(Path.Combine(Mods, "pack (2).smspack")));
    }

    [Fact]
    public void Anything_else_in_the_old_folder_moves_too_so_nothing_is_lost()
    {
        Directory.CreateDirectory(Path.Combine(Old, "LoosePack", "Busts"));
        File.WriteAllText(Path.Combine(Old, "LoosePack", "modpack.json"), "{\"packId\": \"loose\"}");
        File.WriteAllText(Path.Combine(Old, "LoosePack", "Busts", "a.png"), "picture");
        File.WriteAllText(Path.Combine(Old, "readme.txt"), "a note somebody kept");
        var outcome = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.True(outcome.Removed);
        Assert.Equal("picture", File.ReadAllText(Path.Combine(Mods, "LoosePack", "Busts", "a.png")));
        Assert.Equal("a note somebody kept", File.ReadAllText(Path.Combine(Mods, "readme.txt")));
    }

    [Fact]
    public void A_file_held_open_stays_with_its_folder_and_moves_at_the_next_start()
    {
        string held = Pack(Old, "held.smspack", "held", "held open", Later);
        Pack(Old, "free.smspack", "free", "free to move", Later);
        OldPacksFolder.Outcome first;
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
            first = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.False(first.Removed);
        Assert.True(Directory.Exists(Old));
        Assert.True(File.Exists(held));
        Assert.Contains(first.Failed, f => f.Contains("held.smspack"));
        Assert.Equal(new[] { "free.smspack" }, InMods());

        var second = OldPacksFolder.Empty(Old, Mods, IdOf);
        Assert.True(second.Removed);
        Assert.Empty(second.Failed);
        Assert.Equal(new[] { "free.smspack", "held.smspack" }, InMods());
    }

    [Fact]
    public void Only_a_games_old_packs_folder_has_a_Mods_folder_in_its_place()
    {
        Assert.Equal(Mods, OldPacksFolder.ModsFor(Old));
        Assert.Equal(Mods, OldPacksFolder.ModsFor(Old + Path.DirectorySeparatorChar));
        Assert.Null(OldPacksFolder.ModsFor(Mods));
        Assert.Null(OldPacksFolder.ModsFor(Path.Combine(_game, "BepInEx", "plugins", "SMSModForge")));
        Assert.Null(OldPacksFolder.ModsFor(Path.Combine(_game, "Elsewhere", "plugins", "SMSModForge", OldPacksFolder.Name)));
        Assert.Null(OldPacksFolder.ModsFor(null!));
    }

    /// <summary>
    /// The editor's one-click export remembered in a game's old packs folder goes to its Mods folder, made for it,
    /// and is remembered there; one remembered anywhere else is left alone (the control).
    /// </summary>
    [Fact]
    public void The_editors_export_into_the_old_folder_goes_to_Mods()
    {
        Directory.CreateDirectory(Old);
        string packRoot = Path.Combine(_game, "work", "MyPack"), elsewhereRoot = Path.Combine(_game, "work", "Other");
        string elsewhere = Path.Combine(_game, "exports", "Other.smspack");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        Services.ExportPathService.Set(packRoot, Path.Combine(Old, "MyPack.smspack"));
        Services.ExportPathService.Set(elsewhereRoot, elsewhere);

        Assert.Equal(Path.Combine(Mods, "MyPack.smspack"), Services.ExportPathService.Get(packRoot));
        Assert.True(Directory.Exists(Mods));
        Assert.Equal(Path.Combine(Mods, "MyPack.smspack"), Services.ExportPathService.Get(packRoot));   // remembered so
        Assert.Equal(elsewhere, Services.ExportPathService.Get(elsewhereRoot));
    }
}
