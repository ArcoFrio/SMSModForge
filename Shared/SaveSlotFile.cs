using System;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Shared
{
    /// <summary>
    /// ModForge's files in a game save's slot folder - each pack's (<c>SMSModForge_&lt;id&gt;.json</c>) and the
    /// save's record (<see cref="SaveRecord.FileName"/>) - written so that they are never left half-written: the
    /// new file goes beside the old one, flushed to the disk, read back and compared, and only then takes the old
    /// one's place in one step, the old one kept as <c>&lt;name&gt;.bak</c>. A crash, a full disk, an antivirus
    /// holding the file or a power cut leaves the old file or the new one, never a mix or a file of zeros (seen on
    /// the author's PC after a crash, 2026), and a file found broken anyway is read from its backup.
    /// <para/>
    /// The game's save's folder is the game's: nothing here makes one. A new save's slot is numbered after the
    /// highest folder there is, so a folder made by a mod would move every save after it (SAVE_SYSTEM.md).
    /// <para/>
    /// The Gallery's slot file (2.3.0, <c>Catalog/GallerySlotFile</c>) is the model, measured in the game.
    /// </summary>
    public static class SaveSlotFile
    {
        /// <summary>Endings that keep these names from ever reading as a pack's file
        /// (<see cref="SaveLoadChecks.PackIdOfSaveFile"/> wants <c>.json</c> last).</summary>
        public const string BackupSuffix = ".bak", TempSuffix = ".tmp";

        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>
        /// A file that cannot be one of ours: empty, holding NUL characters (what a crash leaves of a file the disk
        /// had not finished writing), or not a JSON object.
        /// </summary>
        public static bool IsBrokenJson(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf('\0') >= 0) return true;
            try { return !(JToken.Parse(text) is JObject); }
            catch (JsonException) { return true; }
        }

        /// <summary>
        /// Writes the file whole or not at all, in a folder that is already there. Tries three times (an antivirus
        /// or a backup tool can hold a file for a moment); false, with the reason, when every try failed - and then
        /// the file on disk is as it was.
        /// </summary>
        public static bool WriteAtomic(string path, string text, out string error)
        {
            error = null;
            string folder = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                error = "the save's folder is not there";
                return false;
            }
            text = text ?? "";
            // Already so: a save writes every pack's file, most as they were, and each write costs the disk and the
            // virus scanner several milliseconds (measured, 2026-12-10). Left alone, it keeps its backup too.
            if (File.Exists(path) && SafeRead(path) == text) return true;
            string temp = path + TempSuffix;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    byte[] bytes = Utf8.GetBytes(text);
                    using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                                                       FileOptions.WriteThrough))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    // Read back before it replaces anything: what is on the disk is what was meant.
                    if (File.ReadAllText(temp, Utf8) != text) throw new IOException("the file read back differs from what was written");
                    if (File.Exists(path))
                    {
                        // A read-only file (copied off a disc, or set by hand) would refuse the replace.
                        Writable(path);
                        string backup = path + BackupSuffix;
                        if (File.Exists(backup)) Writable(backup);
                        // The old file becomes the backup only when it was a good one: a broken file must not push
                        // out a good backup. One that cannot be read is held, not broken (a program can hold a file
                        // unreadable and still let it be deleted): it is tried again, never thrown away.
                        string old = SafeRead(path);
                        if (old == null) throw new IOException("another program holds the file");
                        if (!IsBrokenJson(old)) File.Replace(temp, path, backup, true);
                        else
                        {
                            File.Delete(path);
                            File.Move(temp, path);
                        }
                    }
                    else File.Move(temp, path);
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
                {
                    error = ex.Message;
                    try { if (File.Exists(temp)) File.Delete(temp); }
                    catch (Exception) { }
                    if (attempt < 3) Thread.Sleep(30 * attempt);
                }
            }
            return false;
        }

        /// <summary>
        /// The file's text, or null when the slot has no such file - a pack the save has no data for. A broken file
        /// is read from its backup when that is good (<paramref name="fromBackup"/>); with neither readable, null,
        /// and <paramref name="problem"/> says why. A backup beside no file is not read: a file is only ever taken
        /// out of a slot with its backup (<see cref="Remove"/>), so one left alone is nobody's.
        /// </summary>
        public static string Read(string path, out bool fromBackup, out string problem)
        {
            fromBackup = false;
            problem = null;
            if (!File.Exists(path)) return null;
            string text = ReadWhenFree(path, out bool held);
            if (!held && !IsBrokenJson(text)) return text;
            string backup = path + BackupSuffix;
            string kept = File.Exists(backup) ? SafeRead(backup) : null;
            if (!IsBrokenJson(kept))
            {
                // One save older beats nothing: read as nothing, the pack would start over and its next save keep that.
                fromBackup = true;
                problem = held ? "another program held the file all through the load; its backup, one save older, was read"
                               : "the file was damaged; its backup was read";
                return kept;
            }
            if (held)
                problem = File.Exists(backup) ? "another program held the file, and its backup was damaged"
                                              : "another program held the file, and it has no backup";
            else
                problem = File.Exists(backup) ? "the file and its backup were both damaged" : "the file was damaged and has no backup";
            return null;
        }

        private const int ReadTries = 8;

        /// <summary>
        /// The file's text, waited for while another program holds it (an antivirus scans a file for a few
        /// milliseconds; up to about 0.7 s here): a held file is not a damaged one. <paramref name="held"/> when it
        /// stayed held.
        /// </summary>
        private static string ReadWhenFree(string path, out bool held)
        {
            held = false;
            for (int attempt = 1; ; attempt++)
            {
                try { return File.ReadAllText(path, Utf8); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    if (!File.Exists(path)) return null;
                    if (attempt >= ReadTries)
                    {
                        held = true;
                        return null;
                    }
                    Thread.Sleep(25 * attempt);
                }
            }
        }

        /// <summary>The file out of the slot, with its backup and any half-written copy.</summary>
        public static void Remove(string path)
        {
            foreach (string name in new[] { path, path + BackupSuffix, path + TempSuffix })
            {
                if (!File.Exists(name)) continue;
                Writable(name);
                File.Delete(name);
            }
        }

        private static void Writable(string path)
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }

        private static string SafeRead(string path)
        {
            try { return File.ReadAllText(path, Utf8); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }
    }
}
