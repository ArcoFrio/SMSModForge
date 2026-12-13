using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SMSModForge.Localization;

namespace SMSModForge.Model;

/// <summary>
/// Carries a pack written by an older build into the shape this one uses.
/// <para/>
/// Every migration in the tool runs from here, and that is the point rather
/// than tidiness: a pack has to pick up ALL of them in one pass, and the author
/// has to be told about all of them in one message. A migration bolted on
/// somewhere else is one that some packs miss and nobody hears about.
/// <para/>
/// The contract, which every entry here keeps (see CLAUDE.md):
/// <list type="number">
///   <item>A pack written by any previous build still loads.</item>
///   <item>It is converted in memory, on load, so the author sees the new
///   shape at once.</item>
///   <item>Nothing is written until they save. Opening a pack to look at it and
///   closing it changes no file.</item>
///   <item>They are told what changed, and how much of it there was.</item>
///   <item>The untouched original is kept beside the manifest on the first save
///   after a migration — once, and never when nothing was migrated.</item>
/// </list>
/// <para/>
/// The fifth is the one that matters most and is easiest to skip. An author who
/// opens a pack in a new build, saves, and finds the result wrong has no way
/// back unless the old file is still there.
/// </summary>
public static class PackMigration
{
    /// <summary>What one migration did, in the author's terms.</summary>
    public sealed record Change(string What, int Count)
    {
        public override string ToString()
            => Count > 1 ? $"{What} ({Count})" : What;
    }

    /// <summary>Everything a pack picked up on the way in.</summary>
    public sealed class Report
    {
        private readonly List<Change> _changes = new();

        public IReadOnlyList<Change> Changes => _changes;

        /// <summary>Whether the pack on disk is now behind what is in memory.
        /// This is what arms the backup, and what the editor tells the author
        /// about.</summary>
        public bool Migrated => _changes.Count > 0;

        /// <summary>Where the pack was read from, so the backup lands beside
        /// it rather than beside whatever is being saved.</summary>
        public string? SourceManifest { get; set; }

        /// <summary>Whether the original has already been kept. Set once, when
        /// the backup is written, so a second save does not overwrite the
        /// only copy of the pre-migration file with a post-migration one.</summary>
        public bool BackedUp { get; set; }

        public void Note(string what, int count = 1)
        {
            if (count <= 0) return;

            // Folded rather than appended, so a migration that touches many
            // records reads as one line with a number instead of a wall.
            for (int i = 0; i < _changes.Count; i++)
                if (_changes[i].What == what)
                {
                    _changes[i] = _changes[i] with { Count = _changes[i].Count + count };
                    return;
                }
            _changes.Add(new Change(what, count));
        }

        /// <summary>One paragraph for the author, or empty when nothing
        /// happened.</summary>
        public string Describe()
        {
            if (!Migrated) return "";

            var lines = _changes.Select(c => "  • " + c);
            return Loc.F("migration.report", "changes", string.Join("\n", lines));
        }
    }

    /// <summary>The name a kept original is given. Dated, so a pack migrated
    /// twice by two builds keeps both.</summary>
    public static string BackupName(DateTime when)
        => $"modpack.pre-migration-{when:yyyyMMdd-HHmmss}.json";

    /// <summary>
    /// Whether a file is a migration backup, and so must never be exported.
    /// <para/>
    /// Matched on the prefix rather than an exact name because the name
    /// carries a timestamp. Anything here ships to players if it is missed.
    /// </summary>
    public static bool IsBackup(string? fileName)
        => !string.IsNullOrEmpty(fileName)
           && Path.GetFileName(fileName)!.StartsWith("modpack.pre-migration-",
                                                     StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Bring a freshly loaded pack up to date, reporting what changed.
    /// <para/>
    /// In memory only. Every entry must be idempotent — running it on an
    /// already-current pack has to report nothing — because this runs on every
    /// load, including the load right after a save.
    /// </summary>
    /// <param name="packRoot">The pack's folder, for the steps that need to
    /// know what is inside it; null leaves those out.</param>
    public static Report Apply(ModPack? pack, string? packRoot = null)
    {
        var report = new Report();
        if (pack == null) return report;

        // Counted before the cast is merged: that is what puts the player back
        // to the built-in one, colour and all, and it says nothing about it.
        int playerColour = ThePlayersOwnColour(pack);

        // The game's own cast, adopted from whatever an older pack called them.
        // Counted rather than assumed: a pack that never declared a vanilla
        // character reports nothing, which is what keeps this quiet for packs
        // that have nothing to migrate.
        int adopted = CharacterMerge.Apply(pack);
        if (adopted > 0)
            report.Note(Loc.T("migration.actorsFolded"), adopted);

        int recognised = CharacterMerge.LastAdoptedVanilla;
        if (recognised > 0)
            report.Note(Loc.T("migration.vanillaRecognised"), recognised);

        int folded = FoldNegatedBooleans(pack);
        if (folded > 0)
            report.Note(Loc.T("migration.negateFolded"), folded);

        int merged = MergeSupersededActions(pack);
        if (merged > 0)
            report.Note(Loc.T("migration.actionsMerged"), merged);

        int variables = MergeVariableConditions(pack);
        if (variables > 0)
            report.Note(Loc.T("migration.variableChecksMerged"), variables);

        int reset = ResetBorrowedCharactersWrittenBefore(pack);
        if (reset > 0)
            report.Note(Loc.T("migration.borrowedReset"), reset);

        int renamed = NormaliseBorrowedIdentifiers(pack);
        if (renamed > 0)
            report.Note(Loc.T("migration.borrowedRenamed"), renamed);

        int reclaimed = TakeBackWhatIsNotThePacksToSay(pack);
        if (reclaimed > 0)
            report.Note(Loc.T("migration.borrowedReclaimed"), reclaimed);

        int redundant = DropWhatMatchesTheDefault(pack);
        if (redundant > 0)
            report.Note(Loc.T("migration.borrowedRedundant"), redundant);

        // Before the paths are made the pack's own: the second path may be a full one into the pack.
        int onePicture = WallpapersWithOnePicture(pack, packRoot);
        if (onePicture > 0)
            report.Note(Loc.T("migration.wallpaperExternalPath"), onePicture);

        int madeRelative = WallpapersByTheirPathInThePack(pack, packRoot);
        if (madeRelative > 0)
            report.Note(Loc.T("migration.wallpaperPathsRelative"), madeRelative);

        int playerVoice = ForgetThePlayersVoice(pack);
        if (playerVoice > 0)
            report.Note(Loc.T("migration.playerVoice"), playerVoice);

        if (playerColour > 0)
            report.Note(Loc.T("migration.playerColour"), playerColour);

        int restated = DropRestatedFaces(pack);
        if (restated > 0)
            report.Note(Loc.T("migration.restatedFaces"), restated);

        int neutral = GiveEveryCharacterNeutral(pack);
        if (neutral > 0)
            report.Note(Loc.T("migration.neutralGiven"), neutral);

        int recategorised = RenameTheOldGameObjectsCategory(pack);
        if (recategorised > 0)
            report.Note(Loc.T("migration.oldGameObjectsCategory"), recategorised);

        int focus = RenameSetSpriteFocus(pack);
        if (focus > 0)
            report.Note(Loc.T("migration.characterFocus"), focus);

        int music = SwitchMusicIsMusic(pack);
        if (music > 0)
            report.Note(Loc.T("migration.musicAction"), music);

        int animated = FourActionsAreAnimate(pack);
        if (animated > 0)
            report.Note(Loc.T("migration.animate"), animated);

        // After the merges and renames above, so each type is the one it
        // stays.
        int leftOver = DropLeftOverSettings(pack);
        if (leftOver > 0)
            report.Note(Loc.T("migration.leftOverSettings"), leftOver);

        var (louder, paced) = SoundsIntoTheirLines(pack, packRoot);
        if (louder > 0)
            report.Note(Loc.T("migration.cueVolumes"), louder);
        if (paced > 0)
            report.Note(Loc.T("migration.cueTiming"), paced);

        var (places, backLayers, ownMasks) = ObjectMaskKinds(pack, packRoot);
        if (places > 0)
            report.Note(Loc.T("migration.objectMasks"), places);
        if (backLayers > 0)
            report.Note(Loc.T("migration.objectMasksBackLayer"), backLayers);
        if (ownMasks > 0)
            report.Note(Loc.T("migration.objectMasksOwn"), ownMasks);

        if (GiveItAVersion(pack))
            report.Note(Loc.F("migration.versionGiven", "version", pack.Version));

        if (StampTheToolThatWroteIt(pack))
            report.Note(Loc.T("migration.stamped"));

        return report;
    }

    /// <summary>The version whose lines say how each of their sounds plays.</summary>
    private const string FirstVersionWithLineSounds = "1.8.0";

    /// <summary>
    /// A line's sounds, from what an older pack said with its text (1.8.0, the
    /// author: "Font sizes and spacing should stay as they are already set for
    /// the packs, but the migrations should make the appropriate changes to
    /// their SFX entries on the dialogue nodes").
    /// <list type="bullet">
    ///   <item>VOLUME: a pattern written in a bigger or smaller size
    ///   (<c>&lt;size=140%&gt;*THUD*</c>) now plays that much louder or softer.
    ///   The size always meant that to the author, but nothing ever read it -
    ///   so this one CHANGES what plays, as the author asked. The size stays
    ///   in the text.</item>
    ///   <item>TIMING: what a line played before keeps playing as it did. The
    ///   old rule: a pattern's later matches waited 0.22 s per character since
    ///   the one before, and different patterns all started together. A line's
    ///   sounds now follow one another, each after the last ENDS; so each gets
    ///   the delay - negative where they overlapped - that puts it where it
    ///   played. A sound's length is its base file's, which a variant of
    ///   another length can stretch or shorten.</item>
    /// </list>
    /// Only packs written before 1.8.0, and only lines with no sounds set yet,
    /// so nothing is done twice.
    /// </summary>
    private static (int Louder, int Paced) SoundsIntoTheirLines(ModPack pack, string? packRoot)
    {
        if (!WrittenBefore(pack.ForgeVersion ?? "", FirstVersionWithLineSounds)) return (0, 0);
        var patterns = new List<KeyValuePair<string, string>>();
        foreach (var sfx in pack.Sfx ?? new List<SfxDef>())
            foreach (var p in sfx.TextPatterns ?? new List<string>())
                if (!string.IsNullOrEmpty(p)) patterns.Add(new KeyValuePair<string, string>(p, sfx.Key));
        if (patterns.Count == 0) return (0, 0);

        var lengths = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        double LengthOf(string sound)
        {
            if (lengths.TryGetValue(sound, out double known)) return known;
            double seconds = 0;
            var sfx = pack.Sfx!.FirstOrDefault(s => string.Equals(s.Key, sound, StringComparison.OrdinalIgnoreCase));
            if (sfx != null && !string.IsNullOrEmpty(packRoot) && !string.IsNullOrEmpty(sfx.AudioPath))
            {
                try
                {
                    string file = Path.Combine(packRoot, sfx.AudioPath);
                    if (File.Exists(file)) seconds = Services.Audio.AudioData.Load(file).Seconds;
                }
                catch (Exception) { /* unreadable: counted as no length */ }
            }
            return lengths[sound] = seconds;
        }

        int louder = 0, paced = 0;
        foreach (var dialogue in pack.Dialogues ?? new List<DialogueDef>())
            foreach (var node in dialogue.Nodes ?? new List<DialogueNodeDef>())
            {
                if (node.Cues is { Count: > 0 } || string.IsNullOrEmpty(node.Text)) continue;
                var matches = Shared.SoundCues.Find(node.Text, patterns);
                if (matches.Count == 0) continue;

                // Where the old rule started each: a pattern's own matches
                // spaced by the characters between them, the others at 0.
                var old = new double[matches.Count];
                var lastOfPattern = new Dictionary<string, (double Start, int End)>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < matches.Count; i++)
                {
                    var m = matches[i];
                    old[i] = lastOfPattern.TryGetValue(m.Pattern, out var before)
                        ? before.Start + Math.Max(0, m.Index - before.End) * 0.22
                        : 0;
                    lastOfPattern[m.Pattern] = (old[i], m.Index + m.Length);
                }

                var cues = new List<SoundCueDef>();
                bool madeLouder = false, madePaced = false;
                for (int i = 0; i < matches.Count; i++)
                {
                    var m = matches[i];
                    var cue = new SoundCueDef { At = m.Order, Pattern = m.Pattern };
                    double? size = Shared.SoundCues.SizeAt(node.Text, m.Index);
                    if (size is double scale && Math.Abs(scale - 1) > 0.0005)
                    {
                        cue.Volume = (float)Math.Round(scale, 3);
                        madeLouder = true;
                    }
                    double delay = i == 0 ? old[0] : old[i] - (old[i - 1] + LengthOf(matches[i - 1].Sound));
                    if (Math.Abs(delay) > 0.0005)
                    {
                        cue.Delay = (float)Math.Round(delay, 3);
                        madePaced = true;
                    }
                    if (!cue.ToSetting().IsDefault) cues.Add(cue);
                }
                if (cues.Count == 0) continue;
                node.Cues = cues;
                if (madeLouder) louder++;
                if (madePaced) paced++;
            }
        return (louder, paced);
    }

    /// <summary>
    /// The version that first made a pack's word about one of the game's
    /// characters mean anything.
    /// </summary>
    private const string FirstVersionThatMeantIt = "1.3.0";

    /// <summary>
    /// Put every borrowed character back the way the game has them, for packs
    /// written before any of it was wired up.
    /// <para/>
    /// Before 1.3.0 a pack could hold a name, a wardrobe, a colour and a set of
    /// expressions for one of the game's characters, and almost none of it went
    /// anywhere: the runtime skipped a borrowed character's whole wardrobe, and
    /// the editor has since taken the name, the bust source and the default
    /// outfit away as fields a pack may set. What is left on those packs is a
    /// sediment of defaults an older editor wrote unbidden, and it is what
    /// makes half the cast read as changed.
    /// <para/>
    /// So the old ones start again. It is a bigger hammer than the passes below
    /// and it makes them no-ops for anything it touched, which is the point:
    /// one rule that leaves no residue, rather than five that each catch a
    /// shape somebody thought of.
    /// <para/>
    /// TWO THINGS SURVIVE.
    /// <list type="bullet">
    ///   <item>A bust the pack DREW for one of the game's characters — an
    ///   outfit carrying its own art. That is work, it is unambiguous, and
    ///   1.3.0 is the version that finally builds it, so it is kept and marked
    ///   as the pack's.</item>
    ///   <item>The dialogue key. Every line the pack wrote names the character
    ///   by it. Where it differs from the one the editor derives it is put back
    ///   — but as a RENAME, so the lines come too.</item>
    /// </list>
    /// <para/>
    /// Not silent, and not written until the author saves: the report names it
    /// and the untouched original is kept beside the manifest on the first save
    /// after. A colour or a typewriter set on one of these DID reach a pack's
    /// own dialogue before now, so this can change how a character sounds in
    /// it; that is what the report and the backup are for.
    /// </summary>
    private static int ResetBorrowedCharactersWrittenBefore(ModPack pack)
    {
        if (pack.Characters == null) return 0;
        if (!WrittenBefore(pack.ForgeVersion, FirstVersionThatMeantIt)) return 0;

        int reset = 0;
        foreach (var character in pack.Characters)
        {
            if (!character.IsVanillaCharacter) continue;

            var one = VanillaCharacters.Find(character.VanillaCharacter);
            if (one == null) continue;

            // Nothing to do for one that already reads as the game's.
            if (VanillaCastSeed.IsUntouched(character)) continue;

            // The busts the pack drew, which are the one thing here that is
            // unambiguously somebody's work. Marked as the pack's so 1.3.0
            // actually builds them - the flag did not exist when they were
            // written.
            var drawn = character.Outfits
                .Where(o => !string.IsNullOrWhiteSpace(o.BaseSprite))
                .ToList();
            foreach (var o in drawn) o.PackArt = true;

            var fresh = VanillaCastSeed.Make(one);

            character.Name = fresh.Name;
            character.DisplayName = fresh.DisplayName;
            character.BustSource = fresh.BustSource;
            character.DefaultOutfit = fresh.DefaultOutfit;
            character.NameColor = null;
            character.Typewriter = null;
            character.GiftLikes = fresh.GiftLikes;
            character.Expressions = fresh.Expressions;
            character.Outfits = fresh.Outfits.Concat(drawn).ToList();

            // The key last, and as a rename: every line the pack wrote names
            // this character by it.
            if (!string.Equals(character.Key, one.Key, StringComparison.OrdinalIgnoreCase)
                && !pack.Characters.Any(c => c != character
                                          && string.Equals(c.Key, one.Key, StringComparison.OrdinalIgnoreCase)))
            {
                Services.ReferenceRenamer.Rename(pack, Services.RefKind.Character, character.Key, one.Key);
                character.Key = one.Key;
            }

            reset++;
        }
        return reset;
    }

    /// <summary>
    /// Whether a pack was written before a given version.
    /// <para/>
    /// An absent or unreadable stamp counts as before, and has to: the stamp
    /// itself is newer than the oldest packs, so "no stamp" means older than
    /// anything that has one. <see cref="Shared.ForgeVersion.Compare"/> answers
    /// zero for a stamp it cannot read — deliberately, so an unreadable one
    /// never yields a verdict - which would otherwise read here as "not older"
    /// and skip exactly the packs this is for.
    /// </summary>
    private static bool WrittenBefore(string stamp, string version)
    {
        if (Shared.ForgeVersion.Parse(stamp) == null) return true;
        return Shared.ForgeVersion.Compare(stamp, version) < 0;
    }

    /// <summary>
    /// Put a borrowed character's DERIVED identifiers back to what the editor
    /// writes today.
    /// <para/>
    /// Two of them, and nobody typed either: the character's GameObject name
    /// (<c>Adrian</c>, where seeding writes <c>adrian</c>) and each outfit's key
    /// (<c>Adrian_bust</c>, where seeding writes <c>adrianbust</c>). An older
    /// editor derived them differently, and the difference has been sitting in
    /// every pack that adopted one of the game's characters ever since.
    /// <para/>
    /// It became worth fixing when the editor started marking changed
    /// characters: Adrian carried the tag on the strength of two strings an
    /// author never typed, cannot see — one is behind an expander that is
    /// greyed out for him, the other is not shown at all — and has no way to
    /// reset. A tag nobody can act on is worse than no tag.
    /// <para/>
    /// Safe because both are inert for a borrowed character. The runtime builds
    /// no bust for one, so it reads the character's name only to check it is
    /// not empty, and an outfit's key only as a fallback for a missing
    /// <c>gameObjectName</c> — which is why an outfit without one is left
    /// alone here. Neither is a dialogue reference; that is <c>key</c> on the
    /// character, which this does not touch.
    /// <para/>
    /// Only outfits the GAME supplies. A bust the pack drew for one of its
    /// characters keeps its key, which is the author's and is load-bearing.
    /// </summary>
    private static int NormaliseBorrowedIdentifiers(ModPack pack)
    {
        if (pack.Characters == null) return 0;

        int renamed = 0;
        foreach (var character in pack.Characters)
        {
            if (!character.IsVanillaCharacter) continue;

            var one = VanillaCharacters.Find(character.VanillaCharacter);
            if (one == null) continue;

            if (!string.Equals(character.Name, one.Key, StringComparison.Ordinal))
            {
                character.Name = one.Key;
                renamed++;
            }

            var theirs = new HashSet<string>(one.Outfits, StringComparer.Ordinal);
            foreach (var outfit in character.Outfits)
            {
                if (outfit.PackArt) continue;
                if (string.IsNullOrEmpty(outfit.GameObjectName)) continue;
                if (!theirs.Contains(outfit.GameObjectName)) continue;

                string derived = VanillaCharacters.KeyFor(outfit.GameObjectName);
                if (string.Equals(outfit.Key, derived, StringComparison.Ordinal)) continue;

                outfit.Key = derived;
                renamed++;
            }

            if (ReorderToTheGames(character, one)) renamed++;
        }
        return renamed;
    }

    /// <summary>
    /// Put back the fields on one of the game's characters that a pack is no
    /// longer allowed to set.
    /// <para/>
    /// The name, the bust source and the default outfit are all greyed out in
    /// the editor now: who Anna is, where her busts come from and which one she
    /// walks in wearing belong to the game, in every scene it wrote. A pack
    /// written before that could still be carrying its own answers, and because
    /// the fields are greyed there is no way to correct them by hand.
    /// <para/>
    /// This is a real change to what a player sees, unlike the derived names
    /// above — which is exactly why it is reported and why the original is kept
    /// beside the manifest on the next save.
    /// </summary>
    private static int TakeBackWhatIsNotThePacksToSay(ModPack pack)
    {
        if (pack.Characters == null) return 0;

        int taken = 0;
        foreach (var character in pack.Characters)
        {
            if (!character.IsVanillaCharacter) continue;

            var one = VanillaCharacters.Find(character.VanillaCharacter);
            if (one == null) continue;

            if (!string.Equals(character.DisplayName, one.Name, StringComparison.Ordinal))
            {
                character.DisplayName = one.Name;
                taken++;
            }

            if (character.BustSource != BustSource.Vanilla)
            {
                character.BustSource = BustSource.Vanilla;
                taken++;
            }

            if (one.Outfits.Count > 0
                && !string.Equals(character.DefaultOutfit, one.Outfits[0], StringComparison.Ordinal))
            {
                character.DefaultOutfit = one.Outfits[0];
                taken++;
            }
        }
        return taken;
    }

    /// <summary>
    /// A wallpaper's External path, gone in 2.0.0: from when packs borrowed the
    /// old mod's pictures by their full path. The game tried it only where the
    /// Sprite path was not in the pack, so that is when its picture becomes the
    /// Sprite path; anywhere else it did nothing and is only taken out.
    /// </summary>
    private static int WallpapersWithOnePicture(ModPack pack, string? packRoot)
    {
        if (pack.Wallpapers == null) return 0;
        int changed = 0;
        foreach (var w in pack.Wallpapers)
        {
            if (w.ExternalSpritePath == null) continue;
            string external = w.ExternalSpritePath.Trim();
            w.ExternalSpritePath = null;
            changed++;
            if (external.Length == 0) continue;
            bool noSprite = string.IsNullOrWhiteSpace(w.SpritePath);
            if (noSprite || (IsThere(packRoot, external) && !IsThere(packRoot, w.SpritePath!))) w.SpritePath = external;
        }
        return changed;

        static bool IsThere(string? root, string path)
        {
            try { return !string.IsNullOrEmpty(root) && File.Exists(Path.Combine(root, path)); }
            catch (ArgumentException) { return false; }   // not a path at all
        }
    }

    /// <summary>
    /// A wallpaper image named by a full path on the author's machine that is
    /// inside the pack's folder, named by its path in the pack instead:
    /// "Z:\Modding\Elfenlied\Wallpapers\Elf.png" becomes "Wallpapers/Elf.png".
    /// <para/>
    /// The box takes whatever is pasted into it, and a full path is found by
    /// nothing a player has: the plugin read the pack for the path as written,
    /// skipped the wallpaper, and its button never appeared (an author's
    /// report, 2026-09-27). A path outside the pack is left as it is - there is
    /// no path in the pack to give it - and the validator says so.
    /// </summary>
    private static int WallpapersByTheirPathInThePack(ModPack pack, string? packRoot)
    {
        if (string.IsNullOrEmpty(packRoot) || pack.Wallpapers == null) return 0;
        string root;
        try { root = Path.GetFullPath(packRoot).TrimEnd('\\', '/') + Path.DirectorySeparatorChar; }
        catch (Exception) { return 0; }

        int changed = 0;
        foreach (var w in pack.Wallpapers)
        {
            string? path = w.SpritePath;
            if (string.IsNullOrEmpty(path) || !Shared.PackPaths.IsFullPath(path)) continue;
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception) { continue; }
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            w.SpritePath = full.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
            changed++;
        }
        return changed;
    }

    /// <summary>
    /// A name colour a pack set for the player (1.7.0). The player is written in
    /// the game's grey in every pack (<see cref="Shared.PlayerLabel"/>), and the
    /// editor has never let one be chosen - so one in the file was written by
    /// hand or before the player was fixed, and would repaint "You" in every
    /// scene of the game. <see cref="CharacterMerge.EnsurePlayer"/> puts the
    /// player back to the built-in one; this only counts what that takes away,
    /// so the author is told and the original is kept.
    /// </summary>
    private static int ThePlayersOwnColour(ModPack pack)
    {
        int found = 0;
        if (pack.Characters != null)
            found += pack.Characters.Count(c => c.IsPlayer && !string.IsNullOrWhiteSpace(c.NameColor));
        if (pack.Actors != null)
            found += pack.Actors.Count(a => string.Equals(a.Key, CharacterDef.PlayerKey, StringComparison.OrdinalIgnoreCase)
                                            && !string.IsNullOrWhiteSpace(a.NameColor));
        return found;
    }

    /// <summary>
    /// A typing voice a pack set for the player. The player types the same way
    /// in every pack now (<see cref="Shared.VanillaSpeech.Player"/>), the
    /// editor greys the fields, and the plugin no longer asks - so a voice left
    /// in the file would be a setting that does nothing, shown nowhere, and
    /// there to mislead. SMSAndroids' own was exactly the voice now given to
    /// everyone.
    /// </summary>
    private static int ForgetThePlayersVoice(ModPack pack)
    {
        if (pack.Characters == null) return 0;
        int dropped = 0;
        foreach (var character in pack.Characters)
            if (character.IsPlayer && character.Typewriter != null)
            {
                character.Typewriter = null;
                dropped++;
            }
        return dropped;
    }

    /// <summary>
    /// Drop settings that say what the character already said.
    /// <para/>
    /// A name colour identical to the one the game writes them in, or a
    /// typewriter holding exactly the voice they already have. Both are
    /// invisible on screen — the editor shows the same numbers either way — and
    /// both cost the same thing: the pack asserts a value it did not choose, so
    /// the character is written to the manifest and marked as changed for
    /// agreeing with the game.
    /// <para/>
    /// The editor stops NEW ones happening as they are typed. This is for the
    /// ones already written down.
    /// <para/>
    /// A value that differs — Amelia at 45 where the game speaks her at 25 — is
    /// left alone whether or not anybody meant it. It is a real difference, it
    /// is visible in the panel, and one click resets it; guessing at intent
    /// there would throw away work.
    /// </summary>
    private static int DropWhatMatchesTheDefault(ModPack pack)
    {
        if (pack.Characters == null) return 0;

        int dropped = 0;
        foreach (var character in pack.Characters)
        {
            if (!character.IsVanillaCharacter) continue;

            var speaker = Shared.VanillaSpeech.For(VanillaFaces.KeyOf(character));
            if (speaker == null) continue;

            if (character.NameColor != null && SameColor(character.NameColor, speaker.NameColor))
            {
                character.NameColor = null;
                dropped++;
            }

            var voice = character.Typewriter;
            if (voice != null
                && voice.Enabled == speaker.UseTypewriter
                && voice.Frequency == speaker.Frequency
                && voice.PitchMin == speaker.PitchMin
                && voice.PitchMax == speaker.PitchMax)
            {
                character.Typewriter = null;
                dropped++;
            }
        }
        return dropped;
    }

    /// <summary>Whether two hex colours name the same colour, however they are
    /// spelled. <c>#99c5ff</c> off a colour wheel is the same answer as the
    /// <c>#99C5FF</c> the game has.</summary>
    private static bool SameColor(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;

        try
        {
            return System.Windows.Media.ColorConverter.ConvertFromString(a!.Trim())
                is System.Windows.Media.Color x
                && System.Windows.Media.ColorConverter.ConvertFromString(b!.Trim())
                is System.Windows.Media.Color y
                && x == y;
        }
        catch { return false; }   // a malformed hex is not the same as anything
    }

    /// <summary>
    /// Put a borrowed character's wardrobe back into the order the game keeps
    /// it in, with anything the pack added after it.
    /// <para/>
    /// Nobody chose the order either. A pack that adopted Amelia through her
    /// Beach bust got that one first and the other seven appended behind it on
    /// the next load, so her list reads Beach, default, Barista where the game
    /// has default, Barista, Beach. It is not visible anywhere an author could
    /// act on, and it was enough to keep her marked as changed after every
    /// difference they COULD act on had been put back.
    /// <para/>
    /// Only when the character names a default outfit outright. Where the field
    /// is blank, "first" IS the default — both here and in the runtime — and
    /// reordering would quietly change which bust the character walks in
    /// wearing.
    /// </summary>
    private static bool ReorderToTheGames(CharacterDef character,
                                          VanillaCharacters.VanillaCharacter one)
    {
        if (string.IsNullOrEmpty(character.DefaultOutfit)) return false;
        if (character.Outfits.Count < 2) return false;

        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < one.Outfits.Count; i++) order[one.Outfits[i]] = i;

        // Theirs in their order, then the pack's own, each keeping the place it
        // had relative to the rest of the pack's.
        var sorted = character.Outfits
            .Select((o, at) => (Outfit: o, At: at))
            .OrderBy(x => !x.Outfit.PackArt && x.Outfit.GameObjectName != null
                       && order.ContainsKey(x.Outfit.GameObjectName)
                          ? order[x.Outfit.GameObjectName]
                          : int.MaxValue)
            .ThenBy(x => x.At)
            .Select(x => x.Outfit)
            .ToList();

        if (sorted.SequenceEqual(character.Outfits)) return false;

        character.Outfits = sorted;
        return true;
    }

    /// <summary>
    /// Drop a borrowed character's expression entries that say nothing.
    /// <para/>
    /// Declaring a vanilla character used to mean writing the whole thing down,
    /// and the editor filled the wardrobe and the five standard expressions in
    /// for you: <c>neutral</c> mapped to nothing, and Happy, Angry, Sad and
    /// Flirty each mapped to a child of their own name. Every one of those is
    /// exactly what the runtime does with no entry at all.
    /// <para/>
    /// They were invisible until the editor started listing the faces the game
    /// gives a character. Now they sit under those, spelling the same four a
    /// second time, and an author cannot tell which row is theirs.
    /// <para/>
    /// Only the ones that RESTATE something. A face pointed at a different
    /// child is an author aiming one of the game's names at their own art,
    /// which is the whole reason the mapping exists — see
    /// <see cref="VanillaFaces.OnlyRestatesTheGame"/>. And only on the game's
    /// characters: on a pack's own, that list is the only list there is.
    /// </summary>
    private static int DropRestatedFaces(ModPack pack)
    {
        if (pack.Characters == null) return 0;

        int dropped = 0;
        foreach (var character in pack.Characters)
        {
            if (!character.IsVanillaCharacter || character.Expressions.Count == 0) continue;

            var faces = VanillaFaces.Of(character);
            dropped += character.Expressions.RemoveAll(
                e => VanillaFaces.OnlyRestatesTheGame(e, faces));
        }
        return dropped;
    }

    /// <summary>
    /// Give every character of the pack's own the neutral expression, first in
    /// its list, where it has none.
    /// <para/>
    /// A character now starts with it and cannot lose it: <c>neutral</c> naming
    /// no child is no face showing, which every character can be asked for. A
    /// pack written before that has whatever its author happened to add, so
    /// one that never added it gains it here. One that already has it keeps
    /// the row exactly as it is, wherever it sits in the list, and it is fixed
    /// from now on like the new ones.
    /// <para/>
    /// Not the game's characters: the game gives those theirs, and a pack's own
    /// row restating it is dropped just above.
    /// </summary>
    private static int GiveEveryCharacterNeutral(ModPack pack)
    {
        if (pack.Characters == null) return 0;

        int given = 0;
        foreach (var character in pack.Characters)
        {
            if (!character.CarriesNeutral || character.Expressions.Any(CharacterDef.IsNeutral)) continue;
            character.Expressions.Insert(0, CharacterDef.NewNeutral());
            given++;
        }
        return given;
    }

    /// <summary>
    /// Objects' masks (after 1.10.0, the author: "a way to add masks to other GOs in the place"; asked, "no mask"
    /// is still). A place or extension saved before says no rules (<see cref="PlaceDef.ObjectMasks"/> 0): there an
    /// object without a mask of its own took the back layer's (the game clones a place's objects from its back
    /// layer), and one with a mask moved only if the back layer had a mask too. Each object with a picture of its
    /// own is given the kind that keeps it doing what it did - the back layer's, where the back layer has a mask
    /// (counted) - and one with its own mask keeps it, moving now whatever the back layer has (counted where that
    /// starts it moving: the back layer had none, or it is a game level's). The place then says the rules.
    /// </summary>
    private static (int Places, int BackLayers, int OwnMasks) ObjectMaskKinds(ModPack pack, string? packRoot)
    {
        int places = 0, backLayers = 0, ownMasks = 0;
        bool Exists(string rel) => !string.IsNullOrWhiteSpace(rel)
            && (packRoot == null || File.Exists(Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar))));
        void Give(IEnumerable<GameObjectDef> nodes, bool backMasked)
        {
            foreach (var o in nodes)
            {
                if (o.AppliesOwnVisuals && !string.IsNullOrWhiteSpace(o.Sprite) && string.IsNullOrEmpty(o.MaskKind))
                {
                    if (string.IsNullOrEmpty(o.Mask))
                    {
                        if (backMasked) { o.MaskKind = GameObjectDef.MaskBackLayer; backLayers++; }
                    }
                    // Its own mask on a still material moved nothing, so it stays still; the mask is kept for when the
                    // author chooses it. It used to be set moving and reported (the author, after loading SMSAndroids:
                    // "I'm noticing GOs with movement that wasn't there before at all" - its Solid on a game level).
                    else if (!backMasked) { o.MaskKind = GameObjectDef.MaskNone; ownMasks++; }
                }
                Give(o.Children, backMasked);
            }
        }
        foreach (var place in pack.Places)
        {
            if (place.ObjectMasks != 0) continue;
            Give(place.GameObjects, Exists(place.SecondaryMaskSprite));
            place.ObjectMasks = PlaceDef.CurrentObjectMasks;
            places++;
        }
        // A game level's objects are cloned from its own second picture, which keeps the game's plain material.
        foreach (var ext in pack.VanillaExtensions)
        {
            if (ext.ObjectMasks != 0) continue;
            Give(ext.GameObjects, false);
            ext.ObjectMasks = VanillaPlaceExtensionDef.CurrentObjectMasks;
            places++;
        }
        return (places, backLayers, ownMasks);
    }

    /// <summary>
    /// Number a pack that predates versioning.
    /// <para/>
    /// 0.1.0 rather than 0.0.0, and deliberately: a pack being migrated has
    /// content in it - often a great deal of it - and calling that "nothing
    /// yet" would be wrong the moment its author looked at the field. A pack
    /// created fresh starts at 0.0.0, which it has earned.
    /// </summary>
    private static bool GiveItAVersion(ModPack pack)
    {
        if (Model.PackVersion.Parse(pack.Version) != null) return false;

        pack.PackVersion = Model.PackVersion.Existing;
        return true;
    }

    /// <summary>
    /// Record which ModForge a pack belongs to.
    /// <para/>
    /// The runtime uses it to warn about a pack built by a newer ModForge than
    /// itself, which may use things it has never heard of. Without the stamp it
    /// cannot tell, and says nothing.
    /// <para/>
    /// The value is the CURRENT ModForge rather than a guess at the one that
    /// originally wrote the pack, because there is no way to know that and a
    /// guess would be a confident wrong answer. It is honest by the time it
    /// reaches disk: this build is the one about to save the file.
    /// <para/>
    /// Only the ABSENT case is a migration. Keeping the stamp up to date on
    /// later saves is <see cref="PackRepository.Save"/>'s job - reporting a
    /// migration every time somebody updates ModForge would tell an author
    /// their pack had changed when the only thing that changed was the tool,
    /// and would take a full backup of the manifest to say it.
    /// </summary>
    private static bool StampTheToolThatWroteIt(ModPack pack)
    {
        if (!string.IsNullOrEmpty(pack.ForgeVersion)) return false;

        pack.ForgeVersion = Shared.ForgeVersion.Current;
        return true;
    }

    /// <summary>
    /// Fold the ten superseded variable conditions into <c>VariableCompare</c>.
    /// <para/>
    /// The operator and the store were both encoded in the TYPE, which is why
    /// there were ten of them; both are fields now. See
    /// <see cref="VariableMerge"/> for the mapping, which the view model and the
    /// vanilla translator share so the three cannot drift.
    /// </summary>
    private static int MergeVariableConditions(ModPack pack)
    {
        int changed = 0;
        foreach (var condition in EveryCondition(pack))
            if (VariableMerge.Rewrite(condition)) changed++;
        return changed;
    }

    /// <summary>
    /// Rewrite actions that have been folded into another.
    /// <para/>
    /// Two of them, and both keep exactly what they did:
    /// <list type="bullet">
    ///   <item><c>EmitSignalDelayed</c> is <c>EmitSignal</c> with a delay. One
    ///   action with a delay that defaults to none says the same thing, and the
    ///   pair of them made an author choose before knowing they had a
    ///   choice.</item>
    ///   <item><c>ActivateScene</c> is <c>SetGameObjectActive</c> aimed at a
    ///   scene. That merge was made in the runtime and never finished in the
    ///   editor, so the tool has been offering an action it already treated as
    ///   an alias.</item>
    /// </list>
    /// <para/>
    /// The runtime still answers to both old names, so a pack works whether or
    /// not its author has re-saved. This is about what the EDITOR shows.
    /// </summary>
    private static int MergeSupersededActions(ModPack pack)
    {
        int changed = 0;
        foreach (var action in EveryAction(pack))
        {
            if (action.Type == NodeActionTypes.EmitSignalDelayed)
            {
                action.Type = NodeActionTypes.EmitSignal;

                // Its delay was required and defaulted to 1; the merged action
                // defaults to none. Anything already written stays as it is,
                // and anything missing means the old default rather than 0.
                if (action.Params != null
                    && (!action.Params.TryGetValue("seconds", out string? had)
                        || string.IsNullOrWhiteSpace(had)))
                    action.Params["seconds"] = "1";

                changed++;
                continue;
            }

            if (action.Type == NodeActionTypes.ActivateScene)
            {
                action.Type = NodeActionTypes.SetGameObjectActive;
                if (action.Params != null)
                {
                    // It only ever switched a scene ON, and it named the scene
                    // in its own param.
                    action.Params.TryGetValue("scene", out string? scene);
                    if (string.IsNullOrEmpty(scene))
                        action.Params.TryGetValue("target", out scene);

                    action.Params["kind"] = "Scene";
                    action.Params["target"] = scene ?? "";
                    action.Params["active"] = "true";
                    action.Params.Remove("scene");
                }
                changed++;
            }
        }
        return changed;
    }

    /// <summary>
    /// What the GameObjects category was called before July 2026.
    /// </summary>
    private const string OldGameObjectsCategory = "Extra GameObjects";   // English on purpose: a value packs stored.

    /// <summary>
    /// Give targets stored under the GameObjects category's old name,
    /// "Extra GameObjects", the name it has had since (the author, 1.6.3).
    /// <para/>
    /// The rename taught neither the editor nor the game the old name. The
    /// editor showed such a row with its Category empty and no Level field;
    /// the game, not knowing the category, looked the name up anywhere rather
    /// than inside the row's level - so it worked while the name was unique,
    /// and found the wrong object when it was not.
    /// <para/>
    /// Every action and condition the pack holds, wherever it lives: a category
    /// row is in dialogues, rules, quests, screens and objects' own conditions
    /// alike, and a walk that knew only some of them would leave the rest
    /// showing the empty box.
    /// </summary>
    private static int RenameTheOldGameObjectsCategory(ModPack pack)
    {
        int renamed = 0;
        foreach (var p in EveryParams(pack))
            foreach (string key in new[] { "kind", "targetKind" })
                if (p.TryGetValue(key, out string? kind) && kind == OldGameObjectsCategory)
                {
                    p[key] = "GameObjects";
                    renamed++;
                }
        return renamed;
    }

    /// <summary>
    /// Give SetSpriteFocus actions the name the action has had since 1.7.0,
    /// CharacterFocus (the author: it is about the characters, not about
    /// sprites). Nothing else about the action changed - the same one param,
    /// meaning the same thing - and the runtime still answers to the old name,
    /// so this is about what the editor lists.
    /// </summary>
    private static int RenameSetSpriteFocus(ModPack pack)
    {
        int renamed = 0;
        foreach (var action in SavedObjects.All<NodeActionDef>(pack))
            if (action.Type == NodeActionTypes.SetSpriteFocus)
            {
                action.Type = NodeActionTypes.CharacterFocus;
                renamed++;
            }
        return renamed;
    }

    /// <summary>
    /// Switch music is the Music action's since 2.0.0, which does it and the rest there is to do to a track. One with no
    /// track in it turned the music off, which is "Stop" there. The runtime still answers to the old name.
    /// </summary>
    private static int SwitchMusicIsMusic(ModPack pack)
    {
        int changed = 0;
        foreach (var action in SavedObjects.All<NodeActionDef>(pack))
        {
            if (action.Type != NodeActionTypes.SwitchMusic) continue;
            action.Type = NodeActionTypes.Music;
            action.Params ??= new();
            bool stops = !action.Params.TryGetValue(Shared.MusicDo.TrackParam, out string? track) || string.IsNullOrWhiteSpace(track);
            if (stops) action.Params.Remove(Shared.MusicDo.TrackParam);
            action.Params[Shared.MusicDo.DoParam] = stops ? Shared.MusicDo.Stop : Shared.MusicDo.Switch;
            changed++;
        }
        return changed;
    }

    /// <summary>
    /// FadeSprite, MoveGameObject, SpinGameObject and TransformGameObject are Animate's since 2.0.0. Each is written out to
    /// what the game did with it - a setting left empty included, which the two did not always start with the same - so it
    /// plays as it played: kept where it went, without its own point changed, and a fade without what is in the object. The
    /// runtime still answers to the old names.
    /// </summary>
    private static int FourActionsAreAnimate(ModPack pack)
    {
        int changed = 0;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var action in SavedObjects.All<NodeActionDef>(pack))
        {
            if (action.Type is not (NodeActionTypes.FadeSprite or NodeActionTypes.MoveGameObject or NodeActionTypes.SpinGameObject or NodeActionTypes.TransformGameObject)) continue;
            var p = action.Params ??= new();
            string Had(string key, string without) => !p.TryGetValue(key, out string? v) || v == null ? without : v.Trim().Length == 0 ? "0" : v;
            bool Ticked(string key, bool without) => !p.TryGetValue(key, out string? v) || v == null ? without : bool.TryParse(v, out bool on) && on;
            string animation;
            switch (action.Type)
            {
                case NodeActionTypes.FadeSprite:
                    animation = Shared.ObjectMoves.Fade;
                    p[Shared.ObjectMoves.ToParam] = Had("to", "0");
                    p[Shared.ObjectMoves.SecondsParam] = Had("seconds", "1");
                    p[Shared.ObjectMoves.ChildrenParam] = "false";
                    break;

                case NodeActionTypes.TransformGameObject:
                    animation = Shared.ObjectMoves.Place;
                    if (p.Remove("x", out string? x)) p[Shared.ObjectMoves.PlaceXParam] = x;
                    if (p.Remove("y", out string? y)) p[Shared.ObjectMoves.PlaceYParam] = y;
                    p[Shared.ObjectMoves.SecondsParam] = Had("seconds", "0");
                    break;

                case NodeActionTypes.SpinGameObject:
                    double.TryParse(Had("speed", "1"), System.Globalization.NumberStyles.Float, inv, out double speed);
                    bool turns = Ticked("enable", true) && speed != 0;
                    foreach (string own in new[] { "speed", "enable" }) p.Remove(own);
                    animation = turns ? Shared.ObjectMoves.Turn : Shared.ObjectMoves.Clear;
                    if (!turns)
                    {
                        // It stopped where it was.
                        p[Shared.ObjectMoves.ClearParam] = Shared.ObjectMoves.Turn;
                        p[Shared.ObjectMoves.BackParam] = "false";
                        p[Shared.ObjectMoves.SecondsParam] = "0";
                        break;
                    }
                    p[Shared.ObjectMoves.RoundParam] = (360 / Math.Abs(speed)).ToString("0.######", inv);
                    p[Shared.ObjectMoves.WayParam] = speed > 0 ? Shared.CameraMoves.Counterclockwise : Shared.CameraMoves.Clockwise;
                    p[Shared.ObjectMoves.AroundParam] = Shared.ObjectMoves.Own;
                    break;

                default:
                    animation = Ticked("home", false) ? Shared.ObjectMoves.Clear : Shared.ObjectMoves.Move;
                    p[Shared.ObjectMoves.SecondsParam] = Had("seconds", "1");
                    p.Remove("home");
                    if (animation == Shared.ObjectMoves.Clear)
                    {
                        // Back to where it was, whatever else it says.
                        foreach (string own in new[] { "x", "y", "relative" }) p.Remove(own);
                        p[Shared.ObjectMoves.ClearParam] = Shared.ObjectMoves.Move;
                    }
                    break;
            }
            action.Type = NodeActionTypes.Animate;
            p[Shared.ObjectMoves.MoveParam] = animation;
            if (animation != Shared.ObjectMoves.Clear) p[Shared.ObjectMoves.OnceParam] = "false";
            changed++;
        }
        return changed;
    }

    /// <summary>
    /// Take off the settings an action or condition kept from a type it used
    /// to be (found testing a pack, 2026-11-01; the author chose this over
    /// leaving them): a CharacterFocus holding a Set-active's <c>kind</c> and
    /// <c>target</c>, an IncrementVariable a SetVariable's <c>value</c>. None did
    /// anything, but each read like a real setting, and a later version that
    /// gave its name a meaning for that type would have acted on it. Only what
    /// <see cref="ParamsRead"/> knows belongs to another type and not to this
    /// one; a key nobody knows stays. Counted per action or condition.
    /// </summary>
    private static int DropLeftOverSettings(ModPack pack)
    {
        int cleaned = 0;
        foreach (var a in SavedObjects.All<NodeActionDef>(pack))
        {
            var gone = ParamsRead.LeftOverOnAction(a.Type, a.Params);
            foreach (var key in gone) a.Params.Remove(key);
            if (gone.Count > 0) cleaned++;
        }
        foreach (var c in SavedObjects.All<NodeConditionDef>(pack))
        {
            var gone = ParamsRead.LeftOverOnCondition(c.Type, c.Params);
            foreach (var key in gone) c.Params.Remove(key);
            if (gone.Count > 0) cleaned++;
        }
        return cleaned;
    }

    /// <summary>
    /// The params of every action and condition in the pack, found by walking
    /// everything the pack saves rather than a list of places to look: a list
    /// goes stale the day something new learns to hold an action.
    /// </summary>
    private static IEnumerable<Dictionary<string, string>> EveryParams(ModPack pack)
        => SavedObjects.All<object>(pack, o => o is NodeActionDef or NodeConditionDef)
            .Select(o => o is NodeActionDef a ? a.Params : ((NodeConditionDef)o).Params)
            .Where(p => p != null)
            .ToList();

    /// <summary>Every action a pack holds, wherever it lives.</summary>
    private static IEnumerable<NodeActionDef> EveryAction(ModPack pack)
    {
        IEnumerable<NodeActionDef> Walk(IEnumerable<NodeActionDef>? list)
        {
            foreach (var one in list ?? Enumerable.Empty<NodeActionDef>())
            {
                if (one == null) continue;
                yield return one;

                // An action can carry branches, each with actions of its own.
                foreach (var branch in one.Branches ?? new List<DiceBranchDef>())
                    foreach (var inner in Walk(branch.Action == null
                                               ? Enumerable.Empty<NodeActionDef>()
                                               : new[] { branch.Action }))
                        yield return inner;
            }
        }

        foreach (var d in pack.Dialogues ?? new List<DialogueDef>())
            foreach (var node in d.Nodes)
            {
                foreach (var a in Walk(node.ActionsOnStart)) yield return a;
                foreach (var a in Walk(node.ActionsOnFinish)) yield return a;
            }

        foreach (var r in pack.IntegrationRules ?? new List<UpdateRuleDef>())
        {
            foreach (var a in Walk(r.Actions)) yield return a;
            foreach (var b in r.Branches ?? new List<LevelHookDef>())
                foreach (var a in Walk(b.Actions)) yield return a;
        }

        foreach (var set in pack.ActionSets ?? new List<ActionSetDef>())
            foreach (var a in Walk(set.Actions)) yield return a;

        foreach (var place in pack.Places ?? new List<PlaceDef>())
            foreach (var hook in place.OnEnter.Concat(place.OnExit))
                foreach (var a in Walk(hook.Actions)) yield return a;
    }

    /// <summary>
    /// Turn "not (x is true)" into "x is false".
    /// <para/>
    /// A boolean check now offers True and False rather than a single tick, so
    /// Negate beside it is a second way to say the same thing — and the two
    /// together read as a double negative nobody should have to unpick. The
    /// checkbox is gone from boolean checks, so a pack still carrying the flag
    /// would have it applied invisibly and could not clear it.
    /// <para/>
    /// The rewrite is exact rather than approximate: negating an equality
    /// against a boolean is equality against the other boolean. Nothing else is
    /// touched — Negate on "= 5" still means "is not 5", still shows, and still
    /// works.
    /// </summary>
    private static int FoldNegatedBooleans(ModPack pack)
    {
        var booleans = new HashSet<string>(
            (pack.Variables ?? new List<PackVariableDef>())
                .Where(v => v.Type == PackVariableType.Bool)
                .Select(v => v.Name),
            StringComparer.OrdinalIgnoreCase);

        int folded = 0;
        foreach (var condition in EveryCondition(pack))
        {
            if (!condition.Negate) continue;
            if (condition.Type != NodeConditionTypes.VariableEquals) continue;
            if (condition.Params == null
                || !condition.Params.TryGetValue("value", out string? value)) continue;

            string trimmed = (value ?? "").Trim();
            bool literal = trimmed.Equals("true", StringComparison.OrdinalIgnoreCase)
                        || trimmed.Equals("false", StringComparison.OrdinalIgnoreCase);

            // A bool variable whose value is not spelled as one still reads as
            // false everywhere else in the tool, so it folds the same way.
            condition.Params.TryGetValue("name", out string? name);
            if (!literal && !booleans.Contains((name ?? "").Trim())) continue;

            bool wasTrue = trimmed.Equals("true", StringComparison.OrdinalIgnoreCase);
            condition.Params["value"] = wasTrue ? "false" : "true";
            condition.Negate = false;
            folded++;
        }
        return folded;
    }

    /// <summary>
    /// Every condition a pack holds, wherever it lives.
    /// <para/>
    /// Groups are walked into, because a condition nested two groups deep is
    /// exactly as invisible to an author as one at the top — and a migration
    /// that missed it would leave the flag applied where nobody could see it.
    /// </summary>
    private static IEnumerable<NodeConditionDef> EveryCondition(ModPack pack)
    {
        IEnumerable<NodeConditionDef> Walk(IEnumerable<NodeConditionDef>? list)
        {
            foreach (var one in list ?? Enumerable.Empty<NodeConditionDef>())
            {
                if (one == null) continue;
                yield return one;
                foreach (var inner in Walk(one.Conditions)) yield return inner;
            }
        }

        foreach (var d in pack.Dialogues ?? new List<DialogueDef>())
        {
            foreach (var c in Walk(d.StartConditions)) yield return c;
            foreach (var node in d.Nodes)
                foreach (var c in Walk(node.Conditions)) yield return c;
        }

        foreach (var r in pack.IntegrationRules ?? new List<UpdateRuleDef>())
        {
            foreach (var c in Walk(r.Conditions)) yield return c;
            foreach (var b in r.Branches ?? new List<LevelHookDef>())
                foreach (var c in Walk(b.Conditions)) yield return c;
        }

        foreach (var place in pack.Places ?? new List<PlaceDef>())
        {
            foreach (var hook in place.OnEnter.Concat(place.OnExit))
                foreach (var c in Walk(hook.Conditions)) yield return c;
            foreach (var b in place.NavigatorButtons)
                foreach (var c in Walk(b.Conditions)) yield return c;
        }

        foreach (var v in pack.VanillaExtensions ?? new List<VanillaPlaceExtensionDef>())
            foreach (var b in v.NavigatorButtons)
                foreach (var c in Walk(b.Conditions)) yield return c;

        foreach (var b in pack.MapButtons ?? new List<MapButtonDef>())
            foreach (var c in Walk(b.Conditions)) yield return c;

        foreach (var b in pack.GameMapButtons ?? new List<GameMapButtonDef>())
            foreach (var c in Walk(b.Conditions)) yield return c;

        foreach (var w in pack.Wallpapers ?? new List<WallpaperDef>())
        {
            foreach (var c in Walk(w.UnlockConditions)) yield return c;
            foreach (var p in w.Pictures)
                foreach (var c in Walk(p.Conditions)) yield return c;
        }
    }

    /// <summary>
    /// Keep the pre-migration manifest, once, before a save overwrites it.
    /// <para/>
    /// Does nothing when the pack was not migrated, when the original is gone,
    /// or when a copy has already been kept — so an author who saves ten times
    /// gets one backup of the file as it was, not ten of increasingly migrated
    /// ones.
    /// <para/>
    /// Returns the path written, or null.
    /// </summary>
    public static string? KeepOriginal(Report? report, string packRoot)
    {
        if (report == null || !report.Migrated || report.BackedUp) return null;
        if (string.IsNullOrWhiteSpace(packRoot)) return null;

        string? source = report.SourceManifest;
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) return null;

        try
        {
            string backup = Path.Combine(packRoot, BackupName(DateTime.Now));
            File.Copy(source, backup, overwrite: false);
            report.BackedUp = true;
            return backup;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
