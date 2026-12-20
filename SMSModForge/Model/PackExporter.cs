using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace SMSModForge.Model;

/// <summary>
/// Bundles a loose pack folder into a single <c>.smspack</c> archive that
/// the runtime plugin reads.
/// <para/>
/// The output is a regular ZIP container with two structural rules:
/// <list type="number">
///   <item><c>modpack.json</c> sits at the archive root (the plugin's
///   <c>PackArchive.TryOpen</c> requires it there).</item>
///   <item>Every other file keeps its position relative to the pack root
///   on disk — <c>Sprites/MyChar/Base.PNG</c> in the folder lands at the
///   same path inside the archive, so the manifest's sprite-path strings
///   stay valid character-for-character.</item>
/// </list>
/// <para/>
/// Files filtered out at export time:
/// <list type="bullet">
///   <item>VCS + editor noise (<c>.git/</c>, <c>.gitignore</c>, <c>.DS_Store</c>, <c>Thumbs.db</c>)</item>
///   <item>Existing <c>.smspack</c> files in the folder (e.g. a previous
///   export sitting alongside the loose files)</item>
///   <item>Ad-hoc scripts the build process drops (the <c>_assemble*.py</c>
///   files left behind by content-rewrite tooling)</item>
///   <item>The author's backups (<see cref="IsBackup"/>), named in the
///   result</item>
/// </list>
/// Authors who need to ship something not covered by the filter can keep
/// it in a subfolder the manifest doesn't reference; the exporter still
/// adds it (no path-reachability check), so the file is along for the ride
/// even if the runtime never loads it.
/// </summary>
public static class PackExporter
{
    /// <summary>Canonical extension for exported pack files. Must match
    /// <c>SMSModForge.PackPlugin.PackArchive.FileExtension</c>.</summary>
    public const string FileExtension = ".smspack";

    /// <summary>Filename the runtime expects at the archive root. Must
    /// match <c>SMSModForge.PackPlugin.PackArchive.ManifestEntryName</c>.</summary>
    public const string ManifestEntryName = "modpack.json";

    /// <summary>Patterns (case-insensitive) that get skipped during export
    /// — matched against the relative path's individual segments.</summary>
    private static readonly string[] SegmentBlocklist =
    {
        ".git",
        ".vs",
        ".idea",
        "bin",
        "obj",
        "node_modules",
        "__pycache__",
    };

    /// <summary>File names (case-insensitive, leaf-only) that get skipped.</summary>
    private static readonly string[] FileBlocklist =
    {
        ".gitignore",
        ".gitattributes",
        ".gitkeep",
        ".DS_Store",
        "Thumbs.db",
        "desktop.ini",
    };

    /// <summary>File-name patterns to skip (case-insensitive prefix match).</summary>
    private static readonly string[] FilePrefixBlocklist =
    {
        "_assemble",   // throwaway content-migration scripts
    };

    /// <summary>
    /// Walk <paramref name="packRoot"/> and write every non-excluded file
    /// into <paramref name="outputSmspackPath"/> as a fresh ZIP archive.
    /// Overwrites the output if it exists. Throws on IO failure; the
    /// caller can surface that to the editor UI.
    /// </summary>
    /// <param name="packRoot">Absolute path to the pack folder on disk
    /// (the same folder containing <c>modpack.json</c>).</param>
    /// <param name="outputSmspackPath">Absolute destination path. The
    /// extension should be <see cref="FileExtension"/> but the writer
    /// doesn't enforce it.</param>
    /// <returns>Stats on the export — total file count + bytes written.
    /// Useful for surfacing in a success toast.</returns>
    public static ExportResult Export(string packRoot, string outputSmspackPath) => Export(packRoot, outputSmspackPath, parts: null);

    /// <param name="parts">How many parts to compress at once (see <see cref="TryWriteInParts"/>); null for the
    /// export's own choice. A test sets it to hold one way to the other.</param>
    internal static ExportResult Export(string packRoot, string outputSmspackPath, int? parts)
    {
        if (string.IsNullOrWhiteSpace(packRoot))
            throw new ArgumentException("packRoot is empty", nameof(packRoot));
        if (!Directory.Exists(packRoot))
            throw new DirectoryNotFoundException("Pack folder does not exist: " + packRoot);

        string manifestSourcePath = Path.Combine(packRoot, ManifestEntryName);
        if (!File.Exists(manifestSourcePath))
            throw new FileNotFoundException(
                "Pack folder is missing " + ManifestEntryName + " — can't export an empty pack.",
                manifestSourcePath);

        // Ensure the output directory exists. If the user passed e.g.
        // "C:\Packs\MyPack.smspack" but C:\Packs doesn't exist, create it.
        string? outputDir = Path.GetDirectoryName(outputSmspackPath);
        if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
            Directory.CreateDirectory(outputDir);

        // Overwrite policy: delete first so we don't end up appending into
        // a stale archive when the OS holds a handle.
        if (File.Exists(outputSmspackPath)) File.Delete(outputSmspackPath);

        int fileCount = 0;
        long sourceBytes = 0;
        var backups = new List<string>();
        long backupBytes = 0;
        var tutorialArt = new List<string>();
        long tutorialArtBytes = 0;

        var files = EnumerateExportable(packRoot, (rel, bytes) => { backups.Add(rel); backupBytes += bytes; },
                                        (rel, bytes) => { tutorialArt.Add(rel); tutorialArtBytes += bytes; }).ToList();
        // Read source size off the source file rather than the entry:
        // ZipArchiveEntry in Create mode throws on .Length / .CompressedLength
        // until the archive is disposed. We get final compressed size from
        // disk once the archive is written.
        var sizes = files.Select(f => new FileInfo(f.FullPath).Length).ToList();
        fileCount = files.Count;
        sourceBytes = sizes.Sum();

        int inParts = parts ?? PartsFor(files.Count, sourceBytes);
        if (inParts <= 1 || !TryWriteInParts(files, sizes, outputSmspackPath, inParts))
            WriteArchive(files, outputSmspackPath);

        // Now that the archive is closed, the OS exposes the file's
        // packed size. Read it for the success toast.
        long compressedBytes = new FileInfo(outputSmspackPath).Length;
        return new ExportResult(fileCount, sourceBytes, compressedBytes, outputSmspackPath, backups, backupBytes)
        {
            TutorialArtLeftOut = tutorialArt, TutorialArtBytes = tutorialArtBytes,
        };
    }

    /// <summary>Into how many parts an export of this many files and bytes is compressed at once (2.0.0). One - the
    /// archive written straight through - for a small pack, where starting the parts costs more than it saves.</summary>
    private static int PartsFor(int files, long bytes)
    {
        if (files < 16 || bytes < 16L * 1024 * 1024) return 1;
        return Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
    }

    /// <summary>
    /// The archive, written straight through: every file in order, Optimal compression (the export's output since
    /// it was written; a pack is written once and played many times).
    /// </summary>
    private static void WriteArchive(IReadOnlyList<(string FullPath, string RelPath)> files, string outputPath)
    {
        using var zip = ZipFile.Open(outputPath, ZipArchiveMode.Create);
        foreach (var (fullPath, relPath) in files) WriteEntry(zip, fullPath, relPath);
    }

    private static void WriteEntry(ZipArchive zip, string fullPath, string relPath)
    {
        // ZIP entries use forward slashes regardless of platform — the runtime
        // archive reader normalises both ways but the wire format is canonical
        // so the same archive opens identically on every OS.
        string entryName = relPath.Replace(Path.DirectorySeparatorChar, '/');
        if (entryName == ManifestEntryName && WithoutRecycleBins(File.ReadAllText(fullPath)) is { } forTheGame)
        {
            // The places' recycle bins are the author's, not the game's (after 1.10.0).
            using var writer = new StreamWriter(zip.CreateEntry(entryName, CompressionLevel.Optimal).Open(), new System.Text.UTF8Encoding(false));
            writer.Write(forTheGame);
        }
        else zip.CreateEntryFromFile(fullPath, entryName, CompressionLevel.Optimal);
    }

    /// <summary>
    /// The same archive, byte for byte, compressed on several cores at once (2.0.0, Arco: "can we speed them up
    /// while obtaining the same results?"). Compressing a large pack's pictures one after another was most of an
    /// export - twelve seconds for one of 380 MB - and the one processor core it used was the whole of the wait.
    /// <para/>
    /// The files are dealt, in order, into a few runs of about equal size, and each run is written as an archive of
    /// its own, at once, by the same writer and the same calls as <see cref="WriteArchive"/>. What a zip stores for a
    /// file - its header and its compressed bytes - does not depend on where in the archive it is; only the list at
    /// the end says where each one starts. So the runs are joined end to end and the list is made again, each
    /// entry's start moved on by what came before it. <c>PackExportPartsTests</c> holds the result to
    /// <see cref="WriteArchive"/>'s byte for byte.
    /// <para/>
    /// False - and nothing left behind - when an archive needs what this join does not do (past 4 GB or 65,535
    /// files, which zip writes another way): the caller then writes it straight through.
    /// </para>
    /// </summary>
    private static bool TryWriteInParts(List<(string FullPath, string RelPath)> files, List<long> sizes, string outputPath, int parts)
    {
        // Runs of about equal bytes, in the files' order.
        var runs = new List<(int From, int Count)>();
        long total = Math.Max(1, sizes.Sum()), target = total / parts, inRun = 0;
        int start = 0;
        for (int i = 0; i < files.Count; i++)
        {
            inRun += sizes[i];
            bool last = i == files.Count - 1;
            if (last || (inRun >= target && runs.Count < parts - 1))
            {
                runs.Add((start, i - start + 1));
                start = i + 1;
                inRun = 0;
            }
        }

        string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath))!,
                                   "~" + Path.GetFileName(outputPath) + "." + Guid.NewGuid().ToString("N").Substring(0, 8));
        var partPaths = runs.Select((_, k) => stem + ".part" + k).ToList();
        try
        {
            try
            {
                System.Threading.Tasks.Parallel.For(0, runs.Count, k =>
                    WriteArchive(files.GetRange(runs[k].From, runs[k].Count), partPaths[k]));
            }
            catch (AggregateException all) when (all.InnerExceptions.Count > 0)
            {
                // The error a file gave, as the export straight through gives it (the editor shows its words).
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(all.InnerExceptions[0]).Throw();
            }
            if (partPaths.Any(p => new FileInfo(p).Length >= int.MaxValue)) return false;
            return Join(partPaths, outputPath);
        }
        finally
        {
            foreach (string part in partPaths)
                try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
        }
    }

    /// <summary>Join archives written one after another into one: the files of each as they are, then the list of
    /// them all, each start moved on, then the end record. False, with the output deleted, if any part is past what
    /// a plain zip's end record holds.</summary>
    private static bool Join(List<string> partPaths, string outputPath)
    {
        var directory = new MemoryStream();
        long written = 0;
        int count = 0;
        bool ok = true;
        using (var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            foreach (string part in partPaths)
            {
                byte[] bytes = File.ReadAllBytes(part);
                if (!TryReadEnd(bytes, out int entries, out uint dirSize, out uint dirStart)) { ok = false; break; }
                // The part's files, as they are.
                output.Write(bytes, 0, (int)dirStart);
                // Its list, each entry's start moved on by what came before.
                int at = (int)dirStart;
                for (int e = 0; e < entries; e++)
                {
                    if (BitConverter.ToUInt32(bytes, at) != 0x02014b50) { ok = false; break; }
                    int nameLength = BitConverter.ToUInt16(bytes, at + 28);
                    int extraLength = BitConverter.ToUInt16(bytes, at + 30);
                    int commentLength = BitConverter.ToUInt16(bytes, at + 32);
                    int length = 46 + nameLength + extraLength + commentLength;
                    uint localStart = BitConverter.ToUInt32(bytes, at + 42);
                    long moved = localStart + written;
                    if (localStart == uint.MaxValue || moved >= uint.MaxValue || HasZip64(bytes, at + 46 + nameLength, extraLength)) { ok = false; break; }
                    var record = new byte[length];
                    Buffer.BlockCopy(bytes, at, record, 0, length);
                    BitConverter.GetBytes((uint)moved).CopyTo(record, 42);
                    directory.Write(record, 0, length);
                    at += length;
                    count++;
                }
                if (!ok) break;
                written += dirStart;
            }
            if (ok && count < ushort.MaxValue && written + directory.Length < uint.MaxValue)
            {
                long dirAt = written;
                directory.Position = 0;
                directory.CopyTo(output);
                // The end record, as ZipArchive writes it: no disks, no comment.
                var end = new BinaryWriter(output);
                end.Write(0x06054b50u);
                end.Write((ushort)0);
                end.Write((ushort)0);
                end.Write((ushort)count);
                end.Write((ushort)count);
                end.Write((uint)directory.Length);
                end.Write((uint)dirAt);
                end.Write((ushort)0);
                end.Flush();
            }
            else ok = false;
        }
        if (!ok) File.Delete(outputPath);
        return ok;
    }

    /// <summary>A plain zip's end record, last in the file: how many entries, and where their list is.</summary>
    private static bool TryReadEnd(byte[] bytes, out int entries, out uint dirSize, out uint dirStart)
    {
        entries = 0; dirSize = dirStart = 0;
        int at = bytes.Length - 22;   // ZipArchive writes no comment
        if (at < 0 || BitConverter.ToUInt32(bytes, at) != 0x06054b50 || BitConverter.ToUInt16(bytes, at + 20) != 0) return false;
        entries = BitConverter.ToUInt16(bytes, at + 10);
        dirSize = BitConverter.ToUInt32(bytes, at + 12);
        dirStart = BitConverter.ToUInt32(bytes, at + 16);
        // A zip64 archive puts its own records before this one; the plain one then says "see there".
        return entries != ushort.MaxValue && dirStart != uint.MaxValue && dirStart + (long)dirSize == at;
    }

    private static bool HasZip64(byte[] bytes, int at, int length)
    {
        for (int end = at + length; at + 4 <= end; at += 4 + BitConverter.ToUInt16(bytes, at + 2))
            if (BitConverter.ToUInt16(bytes, at) == 0x0001) return true;
        return false;
    }

    /// <summary>
    /// The manifest with every place's and game level's recycle bin left out (<see cref="BinnedObjectDef"/>):
    /// what an author deleted is theirs to put back, and nothing the game reads. Null when there is none to leave
    /// out - the file then goes in as it is, byte for byte - or the manifest cannot be read (the export says so
    /// elsewhere).
    /// </summary>
    internal static string? WithoutRecycleBins(string manifest)
    {
        if (!manifest.Contains("\"recycleBin\"", StringComparison.Ordinal)) return null;
        Newtonsoft.Json.Linq.JObject root;
        try { root = Newtonsoft.Json.Linq.JObject.Parse(manifest); }
        catch (Newtonsoft.Json.JsonException) { return null; }
        bool any = false;
        foreach (string section in new[] { "places", "vanillaExtensions" })
            if (root[section] is Newtonsoft.Json.Linq.JArray entries)
                foreach (var entry in entries.OfType<Newtonsoft.Json.Linq.JObject>())
                    any |= entry.Remove("recycleBin");
        return any ? root.ToString(PackRepository.ManifestSettings.Formatting) : null;
    }

    /// <summary>
    /// Enumerate every file under <paramref name="packRoot"/> that should
    /// land in the archive, returned as <c>(absolutePath, relativePath)</c>
    /// pairs. Yields <see cref="ManifestEntryName"/> first so it always
    /// sits at the archive root, then the rest in directory-walk order.
    /// The author's own backups are left out and told to
    /// <paramref name="leftOut"/> with their size.
    /// </summary>
    private static IEnumerable<(string FullPath, string RelPath)> EnumerateExportable(string packRoot, Action<string, long> leftOut,
                                                                                       Action<string, long>? tutorialArt = null)
    {
        // modpack.json first — the runtime requires this entry to exist
        // and putting it at index 0 means it lives at the start of the
        // archive's central directory, which is a tiny optimisation for
        // the plugin's "peek the packId" scan in DiscoverPacks.
        string manifestPath = Path.Combine(packRoot, ManifestEntryName);
        yield return (manifestPath, ManifestEntryName);

        foreach (var fullPath in Directory.EnumerateFiles(packRoot, "*", SearchOption.AllDirectories))
        {
            // Compute the path relative to the pack root. Path.GetRelativePath
            // gives back a forward-slash path on Unix-ish runtimes and
            // backslashes on Windows; the caller normalises before writing.
            string rel = Path.GetRelativePath(packRoot, fullPath);

            // Skip the manifest itself (already emitted above).
            if (string.Equals(rel, ManifestEntryName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (ShouldSkip(rel)) continue;
            if (IsBackup(fullPath, rel))
            {
                leftOut(rel, new FileInfo(fullPath).Length);
                continue;
            }
            if (IsShippedTutorialArt(fullPath, rel))
            {
                tutorialArt?.Invoke(rel, new FileInfo(fullPath).Length);
                continue;
            }

            yield return (fullPath, rel);
        }
    }

    /// <summary>The editor's copy of the tutorials' practice art (Shared/TutorialArt), to tell the pack's unchanged
    /// copies of it. Null: nothing is told apart.</summary>
    public static string? ShippedTutorialArt { get; set; } = Tutorials.TutorialAssets.SourceRoot;

    /// <summary>
    /// A file of the tutorials' practice art, exactly as ModForge ships it (1.10.0): the plugin carries the same
    /// file and reads it from there, so the pack need not (the author: "I've seen cases of modpacks packed with the
    /// tutorial art"). A copy the author changed, or a file of their own in that folder, is theirs and ships.
    /// </summary>
    internal static bool IsShippedTutorialArt(string fullPath, string rel)
    {
        string? shipped = SMSModForge.Shared.TutorialArt.FileIn(ShippedTutorialArt ?? "", rel);
        if (shipped == null) return false;
        try
        {
            if (new FileInfo(fullPath).Length != new FileInfo(shipped).Length) return false;
            return File.ReadAllBytes(fullPath).AsSpan().SequenceEqual(File.ReadAllBytes(shipped));
        }
        catch (IOException) { return false; }
    }

    /// <summary>A backup's name: <c>.bak</c> at the end, perhaps numbered or
    /// labelled (<c>modpack.json.bak</c>, <c>.bak2</c>, <c>.bak-npcs</c>).
    /// Not <c>door.bak.wav</c>: that one is a sound.</summary>
    private static readonly System.Text.RegularExpressions.Regex BackupName =
        new(@"\.bak(\d+|-[^.]*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// A backup the author keeps in the pack folder - a file named as one, or
    /// a copy of the manifest beside it (<c>modpack - Copy.json</c>: a
    /// <c>.json</c> at the root with a <c>packId</c> of its own). Shipped, they
    /// went to every player: one pack's 22 copies were 36 MB of a 96 MB
    /// download (found testing a pack in the game, 2026-11-01). The plugin
    /// reads only <c>modpack.json</c>, so leaving them out changes nothing in
    /// the game.
    /// </summary>
    internal static bool IsBackup(string fullPath, string relPath)
    {
        string leaf = Path.GetFileName(relPath);
        if (BackupName.IsMatch(leaf)) return true;
        bool atRoot = relPath.IndexOfAny(new[] { '/', '\\' }) < 0;
        return atRoot && leaf.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && HasPackId(fullPath);
    }

    /// <summary>Whether a JSON file's top level names a <c>packId</c>, read
    /// as far as needed and no further.</summary>
    private static bool HasPackId(string path)
    {
        try
        {
            using var reader = new Newtonsoft.Json.JsonTextReader(new StreamReader(path));
            if (!reader.Read() || reader.TokenType != Newtonsoft.Json.JsonToken.StartObject) return false;
            while (reader.Read() && reader.TokenType == Newtonsoft.Json.JsonToken.PropertyName)
            {
                if (string.Equals((string?)reader.Value, "packId", StringComparison.Ordinal)) return true;
                reader.Read();
                reader.Skip();
            }
        }
        catch (Newtonsoft.Json.JsonException) { }
        catch (IOException) { }
        return false;
    }

    /// <summary>
    /// Returns true when the relative path should be excluded from the
    /// archive. Path is normalised to a list of segments so all the
    /// segment-level filters can run uniformly.
    /// </summary>
    private static bool ShouldSkip(string relPath)
    {
        if (string.IsNullOrEmpty(relPath)) return true;

        // Existing exports parked alongside the loose files.
        if (relPath.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase))
            return true;

        // The copy kept of a pack's manifest before it was migrated. It is a
        // safety net for the author and nobody else: shipping it would put a
        // second, older manifest inside the archive the plugin reads.
        if (PackMigration.IsBackup(relPath)) return true;

        // The record of the last publish. It is the editor's memory of what
        // players already have, not part of the pack, and it is a second copy
        // of the manifest - shipping it would roughly double what a player
        // downloads for nothing.
        if (PublishRecord.Is(relPath)) return true;

        // The copy of a translation kept when File ▸ Pack translations put
        // its keys back: the author's safety net, and a file the plugin would
        // never read.
        string norm = relPath.Replace('\\', '/');

        // The recordings sounds edited in the editor have replaced, kept so
        // an edit can still be undone: the pack plays the edits, and a player
        // has no use for the takes they were cut from.
        if (Services.Audio.SfxEdits.IsKept(norm)) return true;

        // The pictures an author chose for the pack's icon (2.1.0): the game
        // reads only the icon made from one of them (Shared.PackIcon.File), and
        // a photo kept for framing again has no business in a player's download.
        if (norm.StartsWith(Shared.PackIcon.SourceFolder + "/", StringComparison.OrdinalIgnoreCase)) return true;
        if (norm.StartsWith(Shared.PackTexts.Folder + "/", StringComparison.OrdinalIgnoreCase)
            && norm.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) return true;

        // Split on both Unix and Windows separators so the segment checks
        // catch nested matches regardless of where the relative path came
        // from.
        string[] segments = relPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var seg in segments)
        {
            // Segment-level blocklist for whole subtrees (.git, etc.).
            foreach (var blocked in SegmentBlocklist)
                if (string.Equals(seg, blocked, StringComparison.OrdinalIgnoreCase)) return true;
        }

        string leaf = segments.LastOrDefault() ?? string.Empty;

        foreach (var blocked in FileBlocklist)
            if (string.Equals(leaf, blocked, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var prefix in FilePrefixBlocklist)
            if (leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }

    /// <summary>Lightweight result record returned to the editor UI.</summary>
    public sealed class ExportResult
    {
        public int FileCount { get; }
        /// <summary>Total uncompressed bytes summed across every input file
        /// the exporter wrote into the archive.</summary>
        public long SourceBytes { get; }
        /// <summary>Final on-disk size of the produced .smspack file
        /// (i.e. total compressed bytes including the ZIP central
        /// directory + per-entry overhead).</summary>
        public long CompressedBytes { get; }
        public string OutputPath { get; }
        /// <summary>The author's backups left out (<see cref="IsBackup"/>),
        /// as paths in the pack, and their size.</summary>
        public IReadOnlyList<string> BackupsLeftOut { get; }
        public long BackupBytes { get; }
        /// <summary>The tutorials' practice art left out, unchanged from what the plugin carries, and its size.</summary>
        public IReadOnlyList<string> TutorialArtLeftOut { get; init; } = Array.Empty<string>();
        public long TutorialArtBytes { get; init; }
        public ExportResult(int fileCount, long sourceBytes, long compressedBytes, string outputPath,
                            IReadOnlyList<string>? backupsLeftOut = null, long backupBytes = 0)
        {
            FileCount = fileCount;
            SourceBytes = sourceBytes;
            CompressedBytes = compressedBytes;
            OutputPath = outputPath;
            BackupsLeftOut = backupsLeftOut ?? Array.Empty<string>();
            BackupBytes = backupBytes;
        }
    }
}
