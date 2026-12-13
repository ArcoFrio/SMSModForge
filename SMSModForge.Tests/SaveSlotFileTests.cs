using System;
using System.IO;
using System.Linq;
using SMSModForge.Shared;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// ModForge's files in a game save's slot (each pack's, the save's record) are written whole or not at all, and a
/// broken one is read from the copy kept beside it (2.0.0, the save rework: SAVE_SYSTEM.md section 4). Before, a
/// plain overwrite left a crash, a full disk or a power cut with a cut-off or zeroed file - the save's pack progress
/// gone.
/// </summary>
public sealed class SaveSlotFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-slotfile-" + Guid.NewGuid().ToString("N"));
    private string PackFile => Path.Combine(_dir, "SMSModForge_pack.json");

    public SaveSlotFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.GetFiles(_dir)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_dir, true);
        }
        catch (IOException) { }
    }

    private static string Json(string value) => "{\n  \"kept\": \"" + value + "\"\n}";

    private void Write(string value)
    {
        Assert.True(SaveSlotFile.WriteAtomic(PackFile, Json(value), out string? error), error);
    }

    [Fact]
    public void A_write_replaces_the_file_and_keeps_the_old_one_as_its_backup()
    {
        Write("A");
        Assert.False(File.Exists(PackFile + SaveSlotFile.BackupSuffix));   // control: nothing to keep yet
        Write("B");
        Assert.Equal(Json("B"), File.ReadAllText(PackFile));
        Assert.Equal(Json("A"), File.ReadAllText(PackFile + SaveSlotFile.BackupSuffix));
        Assert.False(File.Exists(PackFile + SaveSlotFile.TempSuffix));
    }

    [Fact]
    public void A_file_a_crash_left_zeroed_is_read_from_its_backup()
    {
        Write("A");
        Write("B");
        Assert.Equal(Json("B"), SaveSlotFile.Read(PackFile, out bool fromBackup, out _));   // control: a good file is read
        Assert.False(fromBackup);

        File.WriteAllBytes(PackFile, new byte[64]);                       // what a crash leaves on the author's PC
        string? read = SaveSlotFile.Read(PackFile, out fromBackup, out string? problem);
        Assert.Equal(Json("A"), read);
        Assert.True(fromBackup);
        Assert.NotNull(problem);
    }

    [Fact]
    public void A_broken_file_never_pushes_out_a_good_backup()
    {
        Write("A");
        Write("B");
        File.WriteAllText(PackFile, "{ \"kept\": ");                     // cut off
        Write("C");
        Assert.Equal(Json("C"), File.ReadAllText(PackFile));
        // Control: written over a good file, the old one would be the backup.
        Assert.Equal(Json("A"), File.ReadAllText(PackFile + SaveSlotFile.BackupSuffix));
    }

    [Fact]
    public void A_slot_folder_the_game_has_not_made_is_never_made_here()
    {
        // The game numbers a new save after the highest folder there is: one made by a mod moves every new save.
        string missing = Path.Combine(_dir, "NANOSAVE_0042", "SMSModForge_pack.json");
        Assert.False(SaveSlotFile.WriteAtomic(missing, Json("A"), out string? error));
        Assert.NotNull(error);
        Assert.False(Directory.Exists(Path.GetDirectoryName(missing)));
        // Control: once the game has made it, the file goes in.
        Directory.CreateDirectory(Path.GetDirectoryName(missing)!);
        Assert.True(SaveSlotFile.WriteAtomic(missing, Json("A"), out error), error);
    }

    [Fact]
    public void A_missing_file_is_no_data_even_with_a_backup_beside_it()
    {
        File.WriteAllText(PackFile + SaveSlotFile.BackupSuffix, Json("old"));
        Assert.Null(SaveSlotFile.Read(PackFile, out _, out _));
        // Control: beside a broken file, the same backup is read.
        File.WriteAllText(PackFile, "");
        Assert.Equal(Json("old"), SaveSlotFile.Read(PackFile, out bool fromBackup, out _));
        Assert.True(fromBackup);
    }

    [Fact]
    public void A_file_taken_out_of_a_slot_takes_its_backup_with_it()
    {
        Write("A");
        Write("B");
        File.WriteAllText(PackFile + SaveSlotFile.TempSuffix, "left by a crash");
        Assert.True(File.Exists(PackFile + SaveSlotFile.BackupSuffix));    // control: there is one to take
        SaveSlotFile.Remove(PackFile);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void A_read_only_file_is_still_replaced()
    {
        Write("A");
        File.SetAttributes(PackFile, FileAttributes.ReadOnly);
        // Control: the plain way refuses it.
        Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(PackFile, Json("X")));
        Write("B");
        Assert.Equal(Json("B"), File.ReadAllText(PackFile));
    }

    [Fact]
    public void A_file_another_program_holds_fails_whole_and_stays_as_it_was()
    {
        Write("A");
        using (new FileStream(PackFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(SaveSlotFile.WriteAtomic(PackFile, Json("B"), out string? error));
            Assert.NotNull(error);
        }
        Assert.Equal(Json("A"), File.ReadAllText(PackFile));
        Assert.False(File.Exists(PackFile + SaveSlotFile.TempSuffix));
        // Control: let go, it is written.
        Write("B");
        Assert.Equal(Json("B"), File.ReadAllText(PackFile));
    }

    [Fact]
    public void A_good_file_held_so_it_cannot_be_read_is_never_taken_for_a_broken_one()
    {
        // A program can hold a file so that it cannot be read and still let it be deleted (FileShare.Delete). A file
        // that cannot be read is not a broken one: thrown away as broken, the save's good file went with no backup.
        Write("A");
        Write("B");
        bool written;
        using (new FileStream(PackFile, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            Assert.Throws<IOException>(() => File.ReadAllText(PackFile));                   // control: unreadable
            written = SaveSlotFile.WriteAtomic(PackFile, Json("C"), out _);
        }
        Assert.False(written);
        Assert.True(File.Exists(PackFile), "The held file was deleted.");
        Assert.Equal(Json("B"), File.ReadAllText(PackFile));
        Assert.False(File.Exists(PackFile + SaveSlotFile.TempSuffix));
        // Control: let go, it is written, and the good file it replaces is its backup.
        Write("C");
        Assert.Equal(Json("B"), File.ReadAllText(PackFile + SaveSlotFile.BackupSuffix));
    }

    [Fact]
    public void A_file_held_for_a_moment_as_a_save_loads_is_read_once_it_is_let_go()
    {
        // An antivirus scans a file for a few milliseconds. Taken for damaged, the save's packs were read from the
        // save before it.
        Write("A");
        Write("B");
        var held = new FileStream(PackFile, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Throws<IOException>(() => File.ReadAllText(PackFile));                       // control: held
        var letGo = System.Threading.Tasks.Task.Run(() => { System.Threading.Thread.Sleep(150); held.Dispose(); });
        string? read = SaveSlotFile.Read(PackFile, out bool fromBackup, out string? problem);
        letGo.Wait();
        Assert.Equal(Json("B"), read);
        Assert.False(fromBackup);
        Assert.Null(problem);
    }

    [Fact]
    public void A_file_held_all_through_a_load_is_read_from_its_backup_and_said_so()
    {
        Write("A");
        Write("B");
        string? read, problem;
        bool fromBackup;
        using (new FileStream(PackFile, FileMode.Open, FileAccess.Read, FileShare.None))
            read = SaveSlotFile.Read(PackFile, out fromBackup, out problem);
        // The one before beats nothing: read as nothing, the pack would start over and its next save write that.
        Assert.Equal(Json("A"), read);
        Assert.True(fromBackup);
        Assert.NotNull(problem);
        Assert.DoesNotContain("damaged", problem);                                          // held, not broken
        Assert.Contains("held", problem);
    }

    [Fact]
    public void The_backup_and_the_half_written_copy_are_never_taken_for_a_packs_own_file()
    {
        string[] names =
        {
            "SMSModForge_pack.json", "SMSModForge_pack.json" + SaveSlotFile.BackupSuffix,
            "SMSModForge_pack.json" + SaveSlotFile.TempSuffix, SaveRecord.FileName + SaveSlotFile.BackupSuffix,
        };
        Assert.Equal(new[] { "pack" }, names.Select(SaveLoadChecks.PackIdOfSaveFile).Where(id => id != null));
        // So a pack whose data a save does not keep is taken out once, by its own file's name.
        Assert.Equal(new[] { "SMSModForge_pack.json" }, SaveRecord.Stale(names, new string[0], new string[0]));
        Assert.Empty(SaveRecord.Carried(names, new[] { "pack" }));    // control: running, it is not carried
    }

    [Fact]
    public void A_file_that_already_holds_the_text_is_left_as_it_is()
    {
        // A save writes every pack's file, most of them as they were (measured in the test copy: ~8 ms a file on
        // the author's PC, the virus scanner's share): one unchanged is not written again, and keeps its backup.
        Write("A");
        Write("B");
        var before = DateTime.UtcNow.AddMinutes(-5);
        File.SetLastWriteTimeUtc(PackFile, before);
        Write("B");
        Assert.Equal(before, File.GetLastWriteTimeUtc(PackFile));
        Assert.Equal(Json("A"), File.ReadAllText(PackFile + SaveSlotFile.BackupSuffix));
        // Control: a change is written.
        Write("C");
        Assert.NotEqual(before, File.GetLastWriteTimeUtc(PackFile));
        Assert.Equal(Json("B"), File.ReadAllText(PackFile + SaveSlotFile.BackupSuffix));
    }

    [Fact]
    public void What_is_broken()
    {
        Assert.True(SaveSlotFile.IsBrokenJson(null));
        Assert.True(SaveSlotFile.IsBrokenJson(""));
        Assert.True(SaveSlotFile.IsBrokenJson("\0\0\0"));
        Assert.True(SaveSlotFile.IsBrokenJson("{ \"a\": "));
        Assert.True(SaveSlotFile.IsBrokenJson("[1, 2]"));
        Assert.False(SaveSlotFile.IsBrokenJson("{}"));                  // control
        Assert.False(SaveSlotFile.IsBrokenJson(Json("A")));
    }
}
