using System;
using System.Collections.Generic;
using System.IO;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The packs' old folder, <c>BepInEx/plugins/SMSModForge/ModPacks</c>, emptied into the <see cref="ModsFolder"/>
    /// and taken away when the game starts (after 1.10.1; the author: "there should be a small check on game start
    /// before anything else ... The first should just delete the folder, and the latter should move the mods to the
    /// Mods folder instead and then delete it ... when there are mod copies shared between both folders ... the more
    /// recent one should survive").
    /// <para/>
    /// Both folders were read since packs moved to Mods (1.4.0), and a pack in both was a duplicate the main menu
    /// had to explain. Now there is one folder: whatever is in the old one moves across - packs and anything else
    /// beside them, so nothing a person kept there is lost - and the folder goes.
    /// <para/>
    /// Two copies of one pack (the same pack id inside, else the same file name when an id cannot be read): the one
    /// written last survives, wherever it was; the other is deleted. Equal times keep the copy in Mods. A file of
    /// another pack with the same name in Mods keeps its name; the one moving across takes a free one beside it.
    /// Anything that cannot be moved (a file another program holds) stays where it is, and so does the folder: the
    /// next start tries again.
    /// <para/>
    /// Compiled into both projects: the runtime runs it, the editor's tests run it on real folders.
    /// </summary>
    public static class OldPacksFolder
    {
        /// <summary>The old folder's name, beside the plugin's other files.</summary>
        public const string Name = "ModPacks";

        /// <summary>A pack file's extension (the plugin's and the editor's own constants live in their assemblies).</summary>
        private const string PackExtension = ".smspack";

        /// <summary>What a start found and did.</summary>
        public sealed class Outcome
        {
            /// <summary>Whether the old folder was there at all.</summary>
            public bool WasThere;

            /// <summary>Whether it is gone now.</summary>
            public bool Removed;

            /// <summary>What moved into Mods (its name there).</summary>
            public List<string> Moved = new List<string>();

            /// <summary>Copies in Mods older than the one that came across, deleted.</summary>
            public List<string> ReplacedInMods = new List<string>();

            /// <summary>Copies in the old folder older than (or as old as) the one in Mods, deleted.</summary>
            public List<string> OlderLeftBehind = new List<string>();

            /// <summary>What could not be moved or deleted, with why.</summary>
            public List<string> Failed = new List<string>();

            /// <summary>Whether anything changed on disk.</summary>
            public bool ChangedAnything
            {
                get { return Removed || Moved.Count > 0 || ReplacedInMods.Count > 0 || OlderLeftBehind.Count > 0; }
            }
        }

        /// <summary>
        /// The game's Mods folder for an old packs folder at <c>&lt;game&gt;/BepInEx/plugins/SMSModForge/ModPacks</c>,
        /// or null for any other folder. For the editor, which may remember an export there.
        /// </summary>
        public static string ModsFor(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            try
            {
                var at = new DirectoryInfo(folder.TrimEnd('\\', '/'));
                var owner = at.Parent;
                var plugins = owner != null ? owner.Parent : null;
                var loader = plugins != null ? plugins.Parent : null;
                var game = loader != null ? loader.Parent : null;
                if (game == null
                    || !Same(at.Name, Name) || !Same(owner.Name, "SMSModForge")
                    || !Same(plugins.Name, "plugins") || !Same(loader.Name, "BepInEx"))
                    return null;
                return Path.Combine(game.FullName, ModsFolder.Name);
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (System.Security.SecurityException) { return null; }
            catch (PathTooLongException) { return null; }
        }

        /// <summary>
        /// Empty <paramref name="oldRoot"/> into <paramref name="modsRoot"/> and remove it. <paramref name="packIdOf"/>
        /// reads the pack id inside a pack file (null or empty when it cannot).
        /// </summary>
        public static Outcome Empty(string oldRoot, string modsRoot, Func<string, string> packIdOf)
        {
            var outcome = new Outcome();
            if (string.IsNullOrEmpty(oldRoot) || !Directory.Exists(oldRoot)) return outcome;
            outcome.WasThere = true;

            try
            {
                if (!Directory.Exists(modsRoot)) Directory.CreateDirectory(modsRoot);
            }
            catch (Exception ex)
            {
                outcome.Failed.Add(modsRoot + ": " + ex.Message);
                return outcome;
            }

            // The packs already in Mods, by the id inside them.
            var inMods = new List<KeyValuePair<string, string>>();
            foreach (string file in FilesIn(modsRoot, "*" + PackExtension, outcome))
                inMods.Add(new KeyValuePair<string, string>(file, IdOf(file, packIdOf)));

            foreach (string file in FilesIn(oldRoot, "*", outcome))
            {
                if (IsPack(file)) MovePack(file, modsRoot, IdOf(file, packIdOf), inMods, outcome);
                else MoveFile(file, Path.Combine(modsRoot, Path.GetFileName(file)), outcome);
            }
            foreach (string folder in FoldersIn(oldRoot, outcome))
                MoveFolder(folder, Path.Combine(modsRoot, Path.GetFileName(folder)), outcome);

            try
            {
                if (IsEmpty(oldRoot))
                {
                    Directory.Delete(oldRoot, false);
                    outcome.Removed = true;
                }
            }
            catch (Exception ex) { outcome.Failed.Add(oldRoot + ": " + ex.Message); }
            return outcome;
        }

        /// <summary>A pack from the old folder: the newer of it and its copies in Mods survives.</summary>
        private static void MovePack(string file, string modsRoot, string id, List<KeyValuePair<string, string>> inMods, Outcome outcome)
        {
            string name = Path.GetFileName(file);
            DateTime written = File.GetLastWriteTimeUtc(file);
            var copies = new List<KeyValuePair<string, string>>();
            foreach (var other in inMods)
                if (SamePack(file, id, other.Key, other.Value)) copies.Add(other);

            foreach (var copy in copies)
                if (File.GetLastWriteTimeUtc(copy.Key) >= written)
                {
                    // Mods has this pack as new or newer: the old folder's copy goes.
                    if (Delete(file, outcome)) outcome.OlderLeftBehind.Add(name);
                    return;
                }

            foreach (var copy in copies)
                if (Delete(copy.Key, outcome))
                {
                    outcome.ReplacedInMods.Add(Path.GetFileName(copy.Key));
                    inMods.Remove(copy);
                }
                else return;   // the older copy cannot go: both stay as they were, the next start tries again

            string target = Free(Path.Combine(modsRoot, name));
            try
            {
                File.Move(file, target);
                outcome.Moved.Add(Path.GetFileName(target));
                inMods.Add(new KeyValuePair<string, string>(target, id));
            }
            catch (Exception ex) { outcome.Failed.Add(file + ": " + ex.Message); }
        }

        /// <summary>Anything else: moved across, the newer of two with one name surviving.</summary>
        private static void MoveFile(string file, string target, Outcome outcome)
        {
            try
            {
                if (File.Exists(target))
                {
                    if (File.GetLastWriteTimeUtc(target) >= File.GetLastWriteTimeUtc(file))
                    {
                        if (Delete(file, outcome)) outcome.OlderLeftBehind.Add(Path.GetFileName(file));
                        return;
                    }
                    if (!Delete(target, outcome)) return;
                    outcome.ReplacedInMods.Add(Path.GetFileName(target));
                }
                else if (Directory.Exists(target)) target = Free(target);
                File.Move(file, target);
                outcome.Moved.Add(Path.GetFileName(target));
            }
            catch (Exception ex) { outcome.Failed.Add(file + ": " + ex.Message); }
        }

        /// <summary>A folder: moved across whole, or into one of its name there file by file.</summary>
        private static void MoveFolder(string folder, string target, Outcome outcome)
        {
            try
            {
                if (File.Exists(target)) target = Free(target);
                if (!Directory.Exists(target))
                {
                    Directory.Move(folder, target);
                    outcome.Moved.Add(Path.GetFileName(target));
                    return;
                }
                foreach (string file in FilesIn(folder, "*", outcome))
                    MoveFile(file, Path.Combine(target, Path.GetFileName(file)), outcome);
                foreach (string inner in FoldersIn(folder, outcome))
                    MoveFolder(inner, Path.Combine(target, Path.GetFileName(inner)), outcome);
                if (IsEmpty(folder)) Directory.Delete(folder, false);
            }
            catch (Exception ex) { outcome.Failed.Add(folder + ": " + ex.Message); }
        }

        /// <summary>Two files are one pack when both ids are known and equal, else when their names are.</summary>
        private static bool SamePack(string a, string idA, string b, string idB)
        {
            if (!string.IsNullOrEmpty(idA) && !string.IsNullOrEmpty(idB)) return Same(idA, idB);
            return Same(Path.GetFileName(a), Path.GetFileName(b));
        }

        private static string IdOf(string file, Func<string, string> packIdOf)
        {
            if (packIdOf == null) return null;
            try { return packIdOf(file); }
            catch (Exception) { return null; }
        }

        private static bool IsPack(string file)
            => string.Equals(Path.GetExtension(file), PackExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary><paramref name="path"/>, or the first "name (2).ext", "name (3).ext" ... nothing is at.</summary>
        private static string Free(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string folder = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            for (int n = 2; ; n++)
            {
                string next = Path.Combine(folder, stem + " (" + n + ")" + ext);
                if (!File.Exists(next) && !Directory.Exists(next)) return next;
            }
        }

        private static bool Delete(string file, Outcome outcome)
        {
            try
            {
                File.Delete(file);
                return true;
            }
            catch (Exception ex)
            {
                outcome.Failed.Add(file + ": " + ex.Message);
                return false;
            }
        }

        private static bool IsEmpty(string folder)
        {
            using (var any = Directory.EnumerateFileSystemEntries(folder).GetEnumerator())
                return !any.MoveNext();
        }

        private static string[] FilesIn(string folder, string pattern, Outcome outcome)
        {
            try { return Directory.GetFiles(folder, pattern); }
            catch (Exception ex)
            {
                outcome.Failed.Add(folder + ": " + ex.Message);
                return new string[0];
            }
        }

        private static string[] FoldersIn(string folder, Outcome outcome)
        {
            try { return Directory.GetDirectories(folder); }
            catch (Exception ex)
            {
                outcome.Failed.Add(folder + ": " + ex.Message);
                return new string[0];
            }
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
