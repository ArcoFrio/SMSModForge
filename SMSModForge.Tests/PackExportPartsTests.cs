using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SMSModForge.Model;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// An export compressed on several cores at once (2.0.0) is the archive written straight through, byte for byte -
/// Arco asked for save, export and publish to be faster "while obtaining the same results".
/// </summary>
public sealed class PackExportPartsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "smsmodforge-parts-" + Guid.NewGuid().ToString("N"));
    private string Pack => Path.Combine(_root, "pack");
    private string Out(string name) => Path.Combine(_root, "out", name);

    public PackExportPartsTests()
    {
        Directory.CreateDirectory(Pack);
        Directory.CreateDirectory(Path.Combine(_root, "out"));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    /// <summary>A pack with what an export meets: the manifest, pictures that do not compress, words that do, an
    /// empty file, folders in folders, a name outside ASCII, and what the export leaves out.</summary>
    private void Seed(bool recycleBin = false)
    {
        var made = PackRepository.CreateEmpty("parts.pack");
        if (recycleBin)
        {
            var place = new PlaceDef { Key = "cave" };
            place.RecycleBin.Add(new BinnedObjectDef { Object = new GameObjectDef { Name = "Old lamp" } });
            made.Places.Add(place);
        }
        PackRepository.Save(made, Pack);
        var random = new Random(20261209);
        for (int i = 0; i < 40; i++)
        {
            string dir = Path.Combine(Pack, "Sprites", "Set" + (i % 5), i % 2 == 0 ? "Deep" : "");
            Directory.CreateDirectory(dir);
            var bytes = new byte[random.Next(1, 400_000)];
            random.NextBytes(bytes);
            File.WriteAllBytes(Path.Combine(dir, $"art{i}.png"), bytes);
        }
        File.WriteAllText(Path.Combine(Pack, "notes.txt"), string.Concat(Enumerable.Repeat("The same words again. ", 20_000)));
        File.WriteAllBytes(Path.Combine(Pack, "empty.dat"), Array.Empty<byte>());
        Directory.CreateDirectory(Path.Combine(Pack, "Música"));
        File.WriteAllText(Path.Combine(Pack, "Música", "canção.txt"), "lá lá lá", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(Pack, "old export.smspack"), new byte[] { 1, 2, 3 });   // left out
        // Dates fixed, so nothing between two exports differs but how they were written.
        foreach (string f in Directory.EnumerateFiles(Pack, "*", SearchOption.AllDirectories))
            File.SetLastWriteTime(f, new DateTime(2026, 12, 9, 6, 30, 0));
    }

    [Fact]
    public void InPartsIsTheSameArchiveByteForByte()
    {
        Seed();
        var straight = PackExporter.Export(Pack, Out("straight.smspack"), parts: 1);
        foreach (int parts in new[] { 2, 3, 7 })
        {
            var inParts = PackExporter.Export(Pack, Out($"parts{parts}.smspack"), parts);
            Assert.Equal(File.ReadAllBytes(Out("straight.smspack")), File.ReadAllBytes(Out($"parts{parts}.smspack")));
            Assert.Equal((straight.FileCount, straight.SourceBytes, straight.CompressedBytes),
                         (inParts.FileCount, inParts.SourceBytes, inParts.CompressedBytes));
        }
        // Nothing of the parts is left beside the export.
        Assert.Equal(4, Directory.GetFiles(Path.Combine(_root, "out")).Length);

        // And it is an archive: every file there, in order, with its bytes.
        using var zip = ZipFile.OpenRead(Out("parts3.smspack"));
        Assert.Equal("modpack.json", zip.Entries[0].FullName);
        Assert.Equal(straight.FileCount, zip.Entries.Count);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith(".smspack", StringComparison.Ordinal));
        using (var r = new StreamReader(zip.GetEntry("Música/canção.txt")!.Open())) Assert.Equal("lá lá lá", r.ReadToEnd());
        Assert.Equal(0, zip.GetEntry("empty.dat")!.Length);

        // Control: the comparison sees a difference when there is one.
        File.AppendAllText(Path.Combine(Pack, "notes.txt"), "!");
        File.SetLastWriteTime(Path.Combine(Pack, "notes.txt"), new DateTime(2026, 12, 9, 6, 30, 0));
        PackExporter.Export(Pack, Out("changed.smspack"), parts: 3);
        Assert.NotEqual(File.ReadAllBytes(Out("straight.smspack")), File.ReadAllBytes(Out("changed.smspack")));
    }

    [Fact]
    public void AManifestWithoutItsRecycleBinsIsTheSameInParts()
    {
        // The manifest written without its recycle bins is a new entry, dated when it is written: the same in
        // both, but for that date.
        Seed(recycleBin: true);
        PackExporter.Export(Pack, Out("straight.smspack"), parts: 1);
        PackExporter.Export(Pack, Out("parts.smspack"), parts: 4);
        using var a = ZipFile.OpenRead(Out("straight.smspack"));
        using var b = ZipFile.OpenRead(Out("parts.smspack"));
        Assert.Equal(a.Entries.Select(e => (e.FullName, e.Length, e.CompressedLength, e.Crc32)),
                     b.Entries.Select(e => (e.FullName, e.Length, e.CompressedLength, e.Crc32)));
        using var manifest = new StreamReader(b.GetEntry("modpack.json")!.Open());
        Assert.DoesNotContain("recycleBin", manifest.ReadToEnd());
    }

    [Fact]
    public void TheExportsOwnChoiceGivesTheSameArchive()
    {
        // However many parts the export chooses by itself, the archive is the one written straight through.
        Seed();
        var result = PackExporter.Export(Pack, Out("auto.smspack"));
        PackExporter.Export(Pack, Out("straight.smspack"), parts: 1);
        Assert.Equal(File.ReadAllBytes(Out("straight.smspack")), File.ReadAllBytes(Out("auto.smspack")));
        Assert.True(result.SourceBytes > 0);
    }
}
