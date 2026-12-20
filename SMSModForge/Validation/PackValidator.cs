using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.IO;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.Validation;

public enum Severity { Info, Warning, Error }

/// <summary>
/// One problem found in a pack.
/// <para/>
/// <paramref name="Code"/> is a stable identifier for the KIND of problem, and
/// exists so an author can silence one. Suppressing by message text would come
/// undone the moment a message is reworded, and silently: the issue would
/// simply reappear with no way to tell it from a new one. Codes are dotted and
/// terminal — <c>art.bustSize</c>, not a sentence.
/// <para/>
/// It is empty on checks that predate this, which costs nothing: such an issue
/// can still be dismissed individually through <see cref="Key"/>, it just
/// cannot be dismissed by type until it is given a code.
/// </summary>
public sealed record ValidationIssue(Severity Severity, string Where, string Message,
                                     string Code = "")
{
    /// <summary>
    /// Identifies this one issue for suppression. The code plus the place it
    /// was found, so silencing "this bust is 512x512" does not also silence a
    /// different bust with the same problem.
    /// <para/>
    /// Falls back to the message for issues with no code yet — less durable,
    /// but it is the only stable thing such an issue has.
    /// </summary>
    public string Key => Code.Length > 0 ? $"{Code}@{Placeless}" : $"{Placeless}|{Message}";

    /// <summary>
    /// <see cref="Where"/> with list POSITIONS dropped.
    /// <para/>
    /// Where now says which action or condition in a list an issue is about,
    /// so that double-clicking it can jump to that one. An ignore entry must
    /// not be that specific: it is written into the pack, and keying it on a
    /// position would come undone the moment an action is inserted above the
    /// one that was silenced. Dropping the digits also keeps the entries
    /// already saved in packs working.
    /// </summary>
    private string Placeless => IndexRx.Replace(Where ?? "", "");

    private static readonly Regex IndexRx =
        new(@"\[\d+\]", RegexOptions.Compiled);

    /// <summary>
    /// Set only on the issues returned by a listing that asked for silenced
    /// ones as well. A list that mixes live and silenced issues without
    /// distinguishing them is worse than either on its own — the author cannot
    /// tell which ones are already dealt with, and the un-silence action has no
    /// visible target.
    /// </summary>
    public bool Ignored { get; init; }

    /// <summary>Where it is, in words an author recognises (see
    /// <see cref="IssuePlace"/>). Filled in by whoever lists the issues, from
    /// the pack as it is then; empty until it is.</summary>
    public string Place { get; init; } = "";

    /// <summary>The translation the problem is in, by its code - so going to
    /// the issue shows that language rather than the pack's own words. Empty
    /// for a problem in the pack's own words.</summary>
    public string Language { get; init; } = "";

    /// <summary>A change the editor can make for the author, when they ask for it
    /// from the issue (1.9.0); null for an issue that only says what is wrong.</summary>
    public TextFix? Fix { get; init; }

    /// <summary>Texts typed in another language, which the editor can move into
    /// that language's translation for the author (2.1.0); null on every other
    /// issue.</summary>
    public LanguageMove? Move { get; init; }

    /// <summary>The language a pack that says the wrong one is written in, for the
    /// editor to change Written in to (2.1.0); null on every other issue.</summary>
    public string? WrittenIn { get; init; }
}

/// <summary>
/// Verifies that a pack on disk is internally consistent and ready to ship to
/// the mod. The mod is forgiving (will run with missing PNGs, just with bad
/// sprites), so most file-missing problems are warnings, not errors.
/// </summary>
public static class PackValidator
{
    /// <summary>
    /// The line played just before <paramref name="n"/> - the one above it at
    /// its own level, or else its parent - and whether <paramref name="n"/>'s
    /// outfit and face are only that line's again (no face counting as the
    /// same as any): a line that changes nothing anybody could see.
    /// </summary>
    private static bool RepeatsLineBefore(DialogueDef d, DialogueNodeDef n)
    {
        var parent = d.Nodes.FirstOrDefault(p => p.Children.Contains(n.Id));
        var level = d.RootNodeIds.Contains(n.Id) ? d.RootNodeIds : parent?.Children;
        int at = level?.IndexOf(n.Id) ?? -1;
        var before = at > 0 ? d.Nodes.FirstOrDefault(x => x.Id == level![at - 1]) : parent;
        if (before == null) return false;
        bool sameOutfit = string.IsNullOrWhiteSpace(n.Outfit)
                          || string.Equals(n.Outfit.Trim(), (before.Outfit ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        bool sameFace = VanillaFaces.IsNoFace(n.Expression)
                        || string.Equals(n.Expression.Trim(), (before.Expression ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        return sameOutfit && sameFace;
    }

    /// <summary>
    /// Every problem in the pack, minus whatever the author has chosen not to
    /// hear about. Pass <paramref name="includeIgnored"/> to get the lot, which
    /// is how the editor offers to un-ignore something.
    /// </summary>
    /// <param name="saved">The pack as written for saving, when the caller has just made it (a save): the checks that
    /// read the pack as saved use it rather than writing the pack out again. It must be what
    /// <see cref="PackRepository.SerializeAsSaved"/> gives for the pack now.</param>
    public static List<ValidationIssue> Validate(ModPack pack, string packRoot,
                                                 bool includeIgnored = false, string? saved = null)
    {
        var all = Collect(pack, packRoot, saved);
        if (pack.IgnoredIssues.Count == 0) return all;

        var ignored = new HashSet<string>(pack.IgnoredIssues, System.StringComparer.Ordinal);
        // Entries saved before every node was named by its id and every
        // dialogue in brackets (1.8.0): "dialogues.X.nodes.text" then is
        // "dialogues[X].nodes[id=5].text" now. Compared in one form so they
        // go on silencing what they silenced; an entry that names an id is
        // new, and only ever matches exactly.
        var legacy = new HashSet<string>(pack.IgnoredIssues.Where(e => !e.Contains("[id=")).Select(Canonical),
                                         System.StringComparer.Ordinal);
        bool IsSilenced(ValidationIssue i) =>
            ignored.Contains(i.Key) || (i.Code.Length > 0 && ignored.Contains(i.Code))
            || (legacy.Count > 0 && legacy.Contains(Canonical(i.Key)));

        if (!includeIgnored) return all.FindAll(i => !IsSilenced(i));

        // Stamped rather than filtered, so the caller can show which of the
        // rows it is listing are the silenced ones.
        return all.ConvertAll(i => IsSilenced(i) ? i with { Ignored = true } : i);
    }

    private static string Canonical(string key)
        => Regex.Replace(Regex.Replace(key, @"\[id=-?\d+\]", ""), @"\[([^\]]*)\]", ".$1");

    /// <summary>Whether this issue is currently silenced, and by which entry —
    /// the whole code, or just this one occurrence.</summary>
    /// <summary>
    /// Dialogue text that spells out a family word the player chose for
    /// themselves.
    /// <para/>
    /// The game lets a player decide what they call their mother, father and
    /// brother, and gives dialogue <c>{M}</c>, <c>{D}</c> and <c>{B}</c> to say
    /// it back to them. A line that writes "Mom" instead says Mom to everybody
    /// — including the player who picked something else, who has no way to tell
    /// a pack's line from the game getting their choice wrong.
    /// <para/>
    /// Only whole words count. "Mom" is caught; "moment" and "Brotherhood" are
    /// not, and neither is a word inside a token that is already correct.
    /// <para/>
    /// A warning, never an error. A character genuinely called Mom by somebody
    /// who is not their child is a legitimate line, which is exactly why this
    /// is a note the author can dismiss rather than a rule.
    /// </summary>
    /// <summary>
    /// The lines of a conversation that are the author's to answer for.
    /// <para/>
    /// All of them for a dialogue the pack wrote. For one that EXTENDS a
    /// vanilla conversation, only the lines the author added or changed: the
    /// rest are the game's, they shipped in it, and telling somebody their
    /// pack has a problem because Game Creator wrote a Choice with no options
    /// in 2019 is noise they cannot act on. Worse, it buries the one warning
    /// in a hundred that is actually theirs.
    /// <para/>
    /// "Changed" is decided by the same comparison that draws the change
    /// markers beside the lines, so what is validated and what is shown as
    /// edited can never drift apart.
    /// <para/>
    /// This is about REPORTING only. Every check that builds a set to
    /// cross-reference against — which ids exist, which tags are taken, which
    /// nodes a Choice offers — still walks the whole conversation, because a
    /// new line's parent and a new jump's target are usually vanilla ones.
    /// </summary>
    private static Func<DialogueNodeDef, bool> AuthorsOwn(DialogueDef dialogue)
    {
        if (dialogue == null || !dialogue.IsVanillaBased) return _ => true;

        var vanilla = VanillaDialogueCatalog.Open(dialogue.Source);
        if (vanilla == null) return _ => true;   // never heard of it: check it all

        var decided = new Dictionary<int, bool>();
        return node =>
        {
            if (node == null) return false;
            if (decided.TryGetValue(node.Id, out bool owned)) return owned;

            var baseline = vanilla.Node(node.Id);

            // A line the game does not have is one the author added.
            owned = baseline == null
                 || VanillaDialogueDelta.ChangedFields(node, baseline).Count > 0;

            decided[node.Id] = owned;
            return owned;
        };
    }

    private static void CheckKinWordsInText(List<ValidationIssue> issues, ModPack pack)
    {
        // The word, and the token that should almost always replace it.
        var kin = new (string Word, string Token)[]
        {
            ("mom", "{M}"), ("mum", "{M}"), ("mother", "{M}"),
            ("dad", "{D}"), ("father", "{D}"),
            ("brother", "{B}"),
        };

        foreach (var d in pack.Dialogues)
        {
            var mine = AuthorsOwn(d);
            foreach (var n in d.Nodes)
            {
                if (!mine(n)) continue;
                string text = n.Text;
                if (string.IsNullOrWhiteSpace(text)) continue;

                foreach (var (word, token) in kin)
                {
                    if (!ContainsWord(text, word)) continue;
                    issues.Add(new(Severity.Warning,
                        $"dialogues[{d.Key}].nodes[id={n.Id}].text",
                        Loc.F("validation.dialogue.kinWord", "word", word, "token", token),
                        "dialogue.kinWord"));
                    break;   // one note per line is enough to make the point
                }
            }
        }
    }

    /// <summary>
    /// Everyone the game's own version of a conversation has a part for.
    /// <para/>
    /// Its declared roles plus anybody a line is actually given to — the two
    /// are usually the same, and where they differ it is a line spoken by
    /// somebody the conversation never declared, who is still plainly in it.
    /// <para/>
    /// Empty for a dialogue of the pack's own, and for one whose conversation
    /// this build has never heard of, so neither stops being checked.
    /// </summary>
    private static HashSet<string> VanillaActors(DialogueDef dialogue)
    {
        var found = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        if (dialogue == null || !dialogue.IsVanillaBased) return found;

        var vanilla = VanillaDialogueCatalog.Open(dialogue.Source);
        if (vanilla == null) return found;

        foreach (string role in vanilla.Roles)
            if (!string.IsNullOrEmpty(role)) found.Add(role);
        foreach (var node in vanilla.Nodes.Values)
            if (!string.IsNullOrEmpty(node.Actor)) found.Add(node.Actor!);

        return found;
    }

    /// <summary>Whole-word, case-insensitive. Matching anywhere would flag
    /// "moment" and "Brotherhood", and an author who is told about those stops
    /// reading the warnings.</summary>
    private static bool ContainsWord(string text, string word)
    {
        int i = 0;
        while ((i = text.IndexOf(word, i, System.StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool startsClean = i == 0 || !char.IsLetter(text[i - 1]);
            int after = i + word.Length;
            bool endsClean = after >= text.Length || !char.IsLetter(text[after]);
            if (startsClean && endsClean) return true;
            i = after;
        }
        return false;
    }

    /// <summary>
    /// On-start actions on a Choice's options, which the editor no longer
    /// offers and older packs may still carry.
    /// <para/>
    /// They run - the plugin runs an option's actions the moment the player
    /// picks it, on start then on finish, since the game never plays a chosen
    /// option as a line (measured in the game, 1.8.0) - but the editor does not
    /// show them on an option, so an author cannot see or change them. A
    /// warning, so they are found; moving them to on finish changes nothing in
    /// play and puts them back in view.
    /// </summary>
    private static void CheckChoiceOptionActions(List<ValidationIssue> issues, ModPack pack)
    {
        foreach (var d in pack.Dialogues)
        {
            // A node is an option when a Choice lists it as a child.
            var optionIds = new HashSet<int>();
            foreach (var n in d.Nodes)
                if (n.Kind == DialogueNodeKind.Choice)
                    foreach (var childId in n.Children)
                        optionIds.Add(childId);

            var mine = AuthorsOwn(d);
            foreach (var n in d.Nodes)
            {
                if (!mine(n)) continue;
                if (!optionIds.Contains(n.Id)) continue;
                if (n.ActionsOnStart == null || n.ActionsOnStart.Count == 0) continue;

                issues.Add(new(Severity.Warning,
                    $"dialogues[{d.Key}].nodes[id={n.Id}].actionsOnStart",
                    Loc.P("validation.dialogue.choiceOptionOnStart", n.ActionsOnStart.Count),
                    "dialogue.choiceOptionOnStart"));
            }
        }
    }

    /// <summary>
    /// A Choice node with no children — a menu with nothing to pick.
    /// <para/>
    /// Worth checking because the editor used to produce these by itself: a
    /// node added with + Child or + Sibling inherited the kind of the node it
    /// was added from, so every option under a Choice became a Choice too, and
    /// so did everything under those. New nodes no longer inherit the kind, but
    /// packs authored before that carry the damage in the manifest, where it is
    /// invisible until the conversation is played.
    /// <para/>
    /// A warning rather than an error: the fix is one dropdown, and the author
    /// is the one who knows whether a menu was intended here.
    /// </summary>
    private static void CheckChoicesWithoutOptions(List<ValidationIssue> issues, ModPack pack)
    {
        foreach (var d in pack.Dialogues)
        {
            var mine = AuthorsOwn(d);
            foreach (var n in d.Nodes)
            {
                if (!mine(n)) continue;
                if (n.Kind != DialogueNodeKind.Choice) continue;
                if (n.Children != null && n.Children.Count > 0) continue;

                issues.Add(new(Severity.Warning,
                    $"dialogues[{d.Key}].nodes[id={n.Id}].kind",
                    Loc.T("validation.dialogue.choiceWithoutOptions"),
                    "dialogue.choiceWithoutOptions"));
            }
        }
    }

    /// <summary>
    /// <c>[PV:name]</c> tokens that will not do what they look like.
    /// <para/>
    /// Two failures, both silent, which is the whole reason to check them:
    /// <list type="bullet">
    ///   <item>A name no variable in this pack declares. The runtime asks the
    ///   store for it and the store answers with an empty string, so the token
    ///   does not stay on screen looking wrong — it VANISHES, and the line just
    ///   reads oddly with a word missing.</item>
    ///   <item>A token that never closes: <c>[PV:gold</c>, or a bracket that
    ///   turned into a brace. The pattern needs a closing <c>]</c>, so a
    ///   mistyped one matches nothing and is printed to the player exactly as
    ///   it was typed.</item>
    /// </list>
    /// Warnings, not errors: a name can legitimately be filled in later, and a
    /// stray bracket in ordinary prose is the author's business.
    /// </summary>
    private static void CheckTextTokens(List<ValidationIssue> issues, ModPack pack)
    {
        var declared = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var v in pack.Variables) declared.Add(v.Name);

        void Sweep(string text, string where)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("[PV:", System.StringComparison.Ordinal) < 0)
                return;

            foreach (Match m in TokenRx.Matches(text))
            {
                string name = m.Groups[1].Value.Trim();
                // A templated name ({item} inside a repeating rule) is resolved
                // before the runtime ever sees it, so it cannot be checked here.
                if (name.Length == 0 || IsTemplated(name) || declared.Contains(name)) continue;
                issues.Add(new(Severity.Warning, where,
                    Loc.F("validation.text.unknownPackVar", "name", name),
                    "text.unknownPackVar"));
            }

            // Every "[PV:" that TokenRx did not consume never closed.
            int opens = CountOccurrences(text, "[PV:");
            int closed = TokenRx.Matches(text).Count;
            if (opens > closed)
                issues.Add(new(Severity.Warning, where,
                    Loc.T("validation.text.malformedToken"),
                    "text.malformedToken"));
        }

        foreach (var d in pack.Dialogues)
        {
            var mine = AuthorsOwn(d);
            foreach (var n in d.Nodes)
                if (mine(n)) Sweep(n.Text, $"dialogues[{d.Key}].nodes[id={n.Id}].text");
        }

        // Button labels resolve the same syntax, live, every tick.
        foreach (var b in pack.MapButtons)
            Sweep(b.Label, $"mapButtons[{b.Target}].label");
        foreach (var b in pack.GameMapButtons)
            Sweep(b.Label, $"gameMapButtons[{b.Source}].label");

        foreach (var pl in pack.Places)
            for (int i = 0; i < pl.NavigatorButtons.Count; i++)
                Sweep(pl.NavigatorButtons[i].Label,
                      $"places[{pl.Key}].navigatorButtons[{i}].label");

        foreach (var e in pack.VanillaExtensions)
            for (int i = 0; i < e.NavigatorButtons.Count; i++)
                Sweep(e.NavigatorButtons[i].Label,
                      $"vanillaExtensions[{e.Source}].navigatorButtons[{i}].label");
    }

    /// <summary>Same pattern the runtime substitutes with — see
    /// TextPlaceholders in the plugin. Kept identical on purpose: a checker
    /// that accepted more than the runtime does would pass tokens that then
    /// fail in game.</summary>
    private static readonly Regex TokenRx = new(@"\[PV:([^\]]+)\]", RegexOptions.Compiled);

    private static int CountOccurrences(string haystack, string needle)
    {
        int n = 0, i = 0;
        while ((i = haystack.IndexOf(needle, i, System.StringComparison.Ordinal)) >= 0)
        { n++; i += needle.Length; }
        return n;
    }
    /// <summary>
    /// References that name one of the pack's own units — a track, an effect,
    /// a scene — and no longer find it.
    /// <para/>
    /// These were checked for being PRESENT and never for pointing at
    /// anything. That was survivable while an author typed keys by hand and
    /// rarely changed them; it is not now that a runtime name follows the
    /// display name, because renaming a track silently orphans every
    /// reference to it. Place references were already covered — a navigator
    /// target reports as unreachable — which is why renaming a place was loud
    /// and renaming a track was not.
    /// <para/>
    /// Warnings, not errors. A rule can carry a templated value that resolves
    /// to a real key at runtime, and the music fields also accept the names of
    /// the game's own tracks, which this pack knows nothing about.
    /// </summary>
    /// <summary>The actions whose targeting row offers the Scene category.</summary>
    private static readonly HashSet<string> TargetsScenes = new(System.StringComparer.Ordinal)
    {
        NodeActionTypes.SetGameObjectActive, NodeActionTypes.ActivateScene,
        NodeActionTypes.SetSprite, NodeActionTypes.SetComponentProperty, NodeActionTypes.Animate,
    };

    /// <summary>
    /// The pack's effects (the FX tab, 1.10.0): what would play nothing, or never play. An action naming an effect
    /// the pack has not got is checked with the other names an action uses (CheckUnitReferences).
    /// </summary>
    private static void CheckEffects(List<ValidationIssue> issues, ModPack pack, string packRoot)
    {
        if (pack.Effects.Count == 0) return;
        var played = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var (a, _) in Services.PackWalk.Actions(pack))
            if (a.Type == NodeActionTypes.PlayEffect && a.Params.TryGetValue(Shared.Effects.EffectParam, out var k) && !string.IsNullOrWhiteSpace(k))
                played.Add(k.Trim());
        // A scene plays the one it shows with, and whatever plays an effect plays those it plays together with.
        foreach (var scene in pack.Scenes) if (!string.IsNullOrWhiteSpace(scene.Effect)) played.Add(scene.Effect!.Trim());
        var together = pack.Effects.Where(e => !string.IsNullOrEmpty(e.Together) && !e.ChangesGame && (e.PlayWhen != Shared.Effects.OnAction || played.Contains(e.Key)))
                                   .Select(e => e.Together!).ToHashSet(System.StringComparer.Ordinal);
        var packVars = new HashSet<string>(pack.Variables.Select(v => v.Name), System.StringComparer.Ordinal);
        var changed = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var e in pack.Effects)
        {
            string where = $"effects[{e.Key}]";
            string name = string.IsNullOrWhiteSpace(e.DisplayName) ? e.Key : e.DisplayName;
            var template = Shared.Effects.Find(e.Template);
            if (template == null)
            {
                issues.Add(new(Severity.Error, where + ".template", Loc.F("validation.effect.unknownTemplate", "name", name, "template", e.Template), "effect.unknownTemplate"));
                continue;
            }
            if (!string.IsNullOrWhiteSpace(e.Texture)) CheckFile(packRoot, e.Texture!, where + ".texture", issues);
            if (e.ChangesGame && template.CanChangeGames)   // the game plays it
            {
                // One of the game's effects the game has not got (a path typed by hand, or from another version of the game):
                // nothing changes. Not said when the editor has no list of them to look in.
                if (template.IsGames && VanillaEffects.All.Count > 0 && VanillaEffects.Find(template.GamePath) == null)
                    issues.Add(new(Severity.Warning, where, Loc.F("validation.effect.noGameEffect", "name", name, "path", template.GamePath), "effect.noGameEffect"));
                // Two that change the same one: each sets what it sets over the other's, in the pack's order.
                if (!changed.TryAdd(e.Template, name))
                    issues.Add(new(Severity.Warning, where, Loc.F("validation.effect.changedTwice", "name", name, "other", changed[e.Template]), "effect.changedTwice"));
                continue;
            }
            // One of the game's that is no template can only be changed where it is: nothing copies it.
            if (template.IsGames)
            {
                issues.Add(new(Severity.Error, where, Loc.F("validation.effect.unknownTemplate", "name", name, "template", e.Template), "effect.unknownTemplate"));
                continue;
            }
            switch (e.PlayWhen)
            {
                case Shared.Effects.WhenUnderTurnsOn when string.IsNullOrWhiteSpace(e.Under):
                    issues.Add(new(Severity.Warning, where + ".under", Loc.F("validation.effect.noObject", "name", name), "effect.noObject"));
                    break;
                case Shared.Effects.WhenTrue or Shared.Effects.WhileTrue when e.Conditions.Count == 0:
                    issues.Add(new(Severity.Warning, where + ".conditions", Loc.F("validation.effect.noConditions", "name", name), "effect.noConditions"));
                    break;
                case Shared.Effects.OnAction when !played.Contains(e.Key) && !(e.Together != null && together.Contains(e.Together)):
                    issues.Add(new(Severity.Info, where, Loc.F("validation.effect.neverPlayed", "name", name), "effect.neverPlayed"));
                    break;
            }
            for (int i = 0; i < e.Conditions.Count; i++)
                ValidateNodeCondition(e.Conditions[i], $"{where}.conditions[{i}]", packVars, issues);
        }
    }

    /// <summary>
    /// The pack's sets of actions (2.0.0): two of one name, one that would run itself - which the game leaves out, as
    /// it would never end - one with nothing in it, and one nothing runs.
    /// </summary>
    private static void CheckActionSets(List<ValidationIssue> issues, ModPack pack)
    {
        if (pack.ActionSets.Count == 0) return;
        static IEnumerable<string> RunBy(NodeActionDef? a)
        {
            if (a == null) yield break;
            if (a.Type == NodeActionTypes.RunActionSet && a.Params.TryGetValue(Shared.ActionSets.SetParam, out var k) && !string.IsNullOrWhiteSpace(k))
                yield return k.Trim();
            foreach (var b in a.Branches ?? new List<DiceBranchDef>())
                foreach (var inner in RunBy(b.Action)) yield return inner;
        }

        var run = Services.PackWalk.Actions(pack).SelectMany(h => RunBy(h.Action)).ToHashSet(System.StringComparer.Ordinal);
        var calls = new Dictionary<string, List<string>>(System.StringComparer.Ordinal);
        foreach (var set in pack.ActionSets)
            if (!calls.TryAdd(set.Key, set.Actions.SelectMany(RunBy).ToList()))
                issues.Add(new(Severity.Error, $"actionSets[{set.Key}]", Loc.F("validation.actionSet.duplicateKey", "key", set.Key), "actionSet.duplicateKey"));

        // Whether running one comes back to it.
        bool Reaches(string from, string to, HashSet<string> seen)
            => calls.TryGetValue(from, out var next) && next.Any(n => n == to || (seen.Add(n) && Reaches(n, to, seen)));

        foreach (var set in pack.ActionSets)
        {
            string where = $"actionSets[{set.Key}]";
            string name = string.IsNullOrWhiteSpace(set.DisplayName) ? set.Key : set.DisplayName;
            if (Reaches(set.Key, set.Key, new HashSet<string>(System.StringComparer.Ordinal)))
                issues.Add(new(Severity.Error, where, Loc.F("validation.actionSet.runsItself", "name", name), "actionSet.runsItself"));
            if (set.Actions.Count == 0)
                issues.Add(new(Severity.Warning, where, Loc.F("validation.actionSet.empty", "name", name), "actionSet.empty"));
            if (!run.Contains(set.Key))
                issues.Add(new(Severity.Info, where, Loc.F("validation.actionSet.neverRun", "name", name), "actionSet.neverRun"));
        }
    }

    private static void CheckUnitReferences(List<ValidationIssue> issues, ModPack pack)
    {
        var effects = new HashSet<string>(pack.Effects.Select(e => e.Key), System.StringComparer.Ordinal);
        // The ones that change the game's: the game plays those, an action does nothing with them.
        var gamesChanged = new HashSet<string>(pack.Effects.Where(e => e.ChangesGame && Shared.Effects.Find(e.Template) is { CanChangeGames: true })
            .Select(e => e.Key), System.StringComparer.Ordinal);

        var sets = new HashSet<string>(pack.ActionSets.Select(s => s.Key), System.StringComparer.Ordinal);
        var wallpapers = new HashSet<string>(pack.Wallpapers.Select(w => w.Key).Concat(GameWallpapers.All.Select(g => g.Source)), System.StringComparer.Ordinal);

        var sfx = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var f in pack.Sfx) if (f.Changes == null) sfx.Add(f.Key);
        var scenes = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var sc in pack.Scenes) scenes.Add(sc.Key);

        // A value the runtime resolves for itself cannot be checked here.
        static bool Deferred(string v) =>
            string.IsNullOrWhiteSpace(v) || v.StartsWith("$") || IsTemplated(v);

        void Ref(string value, HashSet<string> known, string message, string code, string where)
        {
            if (Deferred(value) || known.Contains(value.Trim())) return;
            issues.Add(new(Severity.Warning, where, Loc.F(message, "name", value), code));
        }

        // A Scene target is one of the pack's scenes by its key, or (1.9.0) one
        // of the game's own by where it sits - the editor offers both. One the
        // game never shows is not in the catalogue, and is warned about too.
        void SceneRef(string value, string code, string where)
        {
            if (Deferred(value)) return;
            string v = value.Trim();
            if (scenes.Contains(v) || VanillaScenes.Find(v) != null) return;
            issues.Add(new(Severity.Warning, where, Loc.F("validation.action.unknownScene", "name", value), code));
        }

        // Select PC wallpaper and "PC wallpaper is" name one the same way (2.0.0).
        void WallpaperRef(Dictionary<string, string> ps, string kind, string where)
        {
            if (ps.TryGetValue(Shared.PcWallpaper.SelectParam, out var which) && which == Shared.PcWallpaper.Players) return;
            ps.TryGetValue(Shared.PcWallpaper.WallpaperParam, out var wallpaper);
            if (string.IsNullOrWhiteSpace(wallpaper))
                issues.Add(new(Severity.Warning, where, Loc.T("validation.noWallpaper"), kind + ".noWallpaper"));
            else
                Ref(wallpaper, wallpapers, "validation.unknownWallpaper", kind + ".unknownWallpaper", where);
        }

        void Action(NodeActionDef a, string where)
        {
            if (a == null) return;
            string aw = $"{where}.{a.Type}";

            if (a.Type == NodeActionTypes.SelectPcWallpaper) WallpaperRef(a.Params, "action", aw);

            // No check on which track the Music action names. It resolves ANY child of
            // 12_AudioPlayer by name, and the game's own tracks live there
            // beside the pack's, so a name this pack does not declare is
            // ordinary authoring rather than a mistake. Warning on it flagged
            // correct work, which is worse than not checking: the editor has
            // no catalog of the game's audio objects to check against.

            if (a.Type == NodeActionTypes.PlaySFX &&
                a.Params.TryGetValue("clip", out var clip))
                Ref(clip, sfx, "validation.action.unknownSfx", "action.unknownSfx", aw);

            if ((a.Type == NodeActionTypes.PlayEffect || a.Type == NodeActionTypes.StopEffect) &&
                a.Params.TryGetValue(Shared.Effects.EffectParam, out var effect))
            {
                if (string.IsNullOrWhiteSpace(effect))
                    issues.Add(new(Severity.Warning, aw, Loc.T("validation.action.noEffect"), "action.noEffect"));
                else if (gamesChanged.Contains(effect.Trim()))
                    issues.Add(new(Severity.Warning, aw, Loc.F("validation.action.effectIsGames", "name", effect), "action.effectIsGames"));
                else
                    Ref(effect, effects, "validation.action.unknownEffect", "action.unknownEffect", aw);
            }

            if (a.Type == NodeActionTypes.RunActionSet)
            {
                a.Params.TryGetValue(Shared.ActionSets.SetParam, out var set);
                if (string.IsNullOrWhiteSpace(set))
                    issues.Add(new(Severity.Warning, aw, Loc.T("validation.action.noActionSet"), "action.noActionSet"));
                else
                    Ref(set, sets, "validation.action.unknownActionSet", "action.unknownActionSet", aw);
            }

            // Scene is a category on the targeting row rather than a type of
            // its own, so the kind decides whether target names a scene - on
            // the actions that HAVE that row. Changing an action's type keeps
            // the old type's values (so a slip on the Type box loses nothing),
            // and a CharacterFocus that used to be a Set-Active was warned
            // about a scene it never reads and the editor never shows (the
            // author, 2026-10-21: "'Hmph!' is not a scene").
            if (TargetsScenes.Contains(a.Type) &&
                a.Params.TryGetValue("kind", out var kind) &&
                string.Equals(kind, "Scene", System.StringComparison.OrdinalIgnoreCase) &&
                a.Params.TryGetValue("target", out var scene))
                SceneRef(scene, "action.unknownScene", aw);

            // Animation is a Scenes-category feature, and saying so here is
            // the whole point: the runtime refuses it elsewhere, and an author
            // who only finds out by reading a log has already shipped.
            //
            // A bust or a level layer is drawn on a rig with its own materials,
            // masks and overlays, and animating one would break it in ways
            // nothing here could explain. "Not yet" is a much better answer
            // than a scene that silently does not move.
            if (a.Type == NodeActionTypes.SetSprite &&
                a.Params.TryGetValue("sprite", out var art) &&
                SMSModForge.Shared.MediaKinds.IsAnimated(art ?? ""))
            {
                a.Params.TryGetValue("kind", out var target);
                if (!string.Equals(target, "Scene", System.StringComparison.OrdinalIgnoreCase))
                    issues.Add(new(Severity.Error, $"{aw}.sprite",
                        target == null
                            ? Loc.F("validation.action.animatedSpriteNoTarget", "art", art)
                            : Loc.F("validation.action.animatedSpriteCategory", "art", art, "target", target),
                        "action.animatedSpriteCategory"));
            }

            if (a.Branches != null)
                for (int i = 0; i < a.Branches.Count; i++)
                    Action(a.Branches[i].Action, $"{aw}.branch[{i}]");
        }

        // "Another pack is installed": which is for nobody to know here, but none named, the pack itself, or an oldest
        // version that is no version is wrong in any game.
        void OtherPack(Dictionary<string, string> ps, string where)
        {
            ps.TryGetValue(Shared.InstalledPack.PackParam, out var id);
            ps.TryGetValue(Shared.InstalledPack.VersionParam, out var oldest);
            if (string.IsNullOrWhiteSpace(id))
                issues.Add(new(Severity.Error, where, Loc.T("validation.condition.noPack"), "condition.noPack"));
            else if (string.Equals(id.Trim(), pack.PackId, System.StringComparison.OrdinalIgnoreCase))
                issues.Add(new(Severity.Warning, where, Loc.T("validation.condition.packIsThis"), "condition.packIsThis"));
            if (!Deferred(oldest ?? "") && Shared.ForgeVersion.Parse(oldest!) == null)
                issues.Add(new(Severity.Error, where, Loc.F("validation.condition.packVersion", "version", oldest!), "condition.packVersion"));
        }

        foreach (var d in pack.Dialogues)
        {
            var mine = AuthorsOwn(d);
            foreach (var n in d.Nodes)
            {
                if (!mine(n)) continue;
                string nw = $"dialogues[{d.Key}].nodes[id={n.Id}]";
                for (int i = 0; i < n.ActionsOnStart.Count; i++)
                    Action(n.ActionsOnStart[i], $"{nw}.actionsOnStart[{i}]");
                for (int i = 0; i < n.ActionsOnFinish.Count; i++)
                    Action(n.ActionsOnFinish[i], $"{nw}.actionsOnFinish[{i}]");
            }
        }

        // A condition asking whether a scene is showing names it the same way
        // (1.9.0; before, nothing checked the scene a condition named at all).
        foreach (var (c, at) in Services.PackWalk.ConditionsAt(pack))
            if (c.Type == NodeConditionTypes.PcWallpaperIs)
                WallpaperRef(c.Params, "condition", $"{at.Path}.{c.Type}");
            else if (c.Type == NodeConditionTypes.PackInstalled)
                OtherPack(c.Params, $"{at.Path}.{c.Type}");
            else if (c.Type == NodeConditionTypes.GameObjectActive &&
                c.Params.TryGetValue("kind", out var ckind) &&
                string.Equals(ckind, "Scene", System.StringComparison.OrdinalIgnoreCase) &&
                c.Params.TryGetValue("target", out var cscene))
                SceneRef(cscene, "condition.unknownScene",
                         string.IsNullOrEmpty(at.Path) ? NodeConditionTypes.GameObjectActive : $"{at.Path}.{c.Type}");

        foreach (var r in pack.IntegrationRules)
        {
            string rw = $"integrationRules[{r.Key}]";
            for (int i = 0; i < r.Actions.Count; i++) Action(r.Actions[i], $"{rw}.actions[{i}]");
            for (int b = 0; b < r.Branches.Count; b++)
                for (int i = 0; i < r.Branches[b].Actions.Count; i++)
                    Action(r.Branches[b].Actions[i], $"{rw}.branches[{b}].actions[{i}]");
        }

        foreach (var set in pack.ActionSets)
            for (int i = 0; i < set.Actions.Count; i++) Action(set.Actions[i], $"actionSets[{set.Key}].actions[{i}]");

        // Level hooks run the same action vocabulary on a place's edges.
        foreach (var pl in pack.Places)
        {
            for (int h = 0; h < pl.OnEnter.Count; h++)
                for (int i = 0; i < pl.OnEnter[h].Actions.Count; i++)
                    Action(pl.OnEnter[h].Actions[i], $"places[{pl.Key}].onEnter[{h}].actions[{i}]");
            for (int h = 0; h < pl.OnExit.Count; h++)
                for (int i = 0; i < pl.OnExit[h].Actions.Count; i++)
                    Action(pl.OnExit[h].Actions[i], $"places[{pl.Key}].onExit[{h}].actions[{i}]");
        }

        // The buttons' Music boxes are not checked either, for the same
        // reason: they name a child of 12_AudioPlayer, which may be one of
        // the game's.
    }
    public static bool IsIgnored(ModPack pack, ValidationIssue issue)
        => pack.IgnoredIssues.Contains(issue.Key) ||
           (issue.Code.Length > 0 && pack.IgnoredIssues.Contains(issue.Code));

    private static List<ValidationIssue> Collect(ModPack pack, string packRoot, string? saved = null)
    {
        var issues = new List<ValidationIssue>();

        // Art sizes. Kept in their own file: it is the only check that opens
        // files rather than reading the manifest, and the only one whose cost
        // grows with the size of the pack.
        try { ArtDimensions.CheckAll(issues, pack, packRoot); }
        catch (System.Exception) { /* never let a bad file stop the rest */ }

        CheckChoiceOptionActions(issues, pack);
        CheckChoicesWithoutOptions(issues, pack);
        CheckKinWordsInText(issues, pack);
        CheckTextTokens(issues, pack);
        CheckUnitReferences(issues, pack);
        CheckEffects(issues, pack, packRoot);
        // One writing-out of the pack, and one reading of each translation, for
        // the checks below: each made its own, three of each per Validate (1.9.0).
        var savedPack = new SavedPack(pack, saved);
        try { TranslationValidation.Check(issues, pack, packRoot, savedPack); }
        catch (System.Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a file that will not open is not a problem in the pack */ }
        // The game's characters named in the pack's own words (1.9.0).
        NameMentions.Check(issues, pack, savedPack);
        // Changes to the game's own scenes (1.9.0).
        GameSceneChecks.Check(issues, pack);
        // The places' lights (1.10.0).
        CheckLights(pack, packRoot, issues);

        if (string.IsNullOrWhiteSpace(pack.PackId))
            issues.Add(new(Severity.Error, "$.packId", Loc.T("validation.pack.idMissing"), "pack.idMissing"));

        var seenKeys = new HashSet<string>();
        foreach (var character in pack.Characters)
        {
            var where = $"characters[{character.Name}]";
            if (string.IsNullOrWhiteSpace(character.Name))
                issues.Add(new(Severity.Error, where, Loc.T("validation.character.nameMissing"), "character.nameMissing"));

            foreach (var outfit in character.Outfits)
            {
                var oWhere = $"{where}.outfits[{outfit.Key}]";

                if (string.IsNullOrWhiteSpace(outfit.Key))
                    issues.Add(new(Severity.Error, oWhere, Loc.T("validation.outfit.keyMissing"), "outfit.keyMissing"));
                else if (!seenKeys.Add(outfit.Key))
                    issues.Add(new(Severity.Error, oWhere, Loc.F("validation.outfit.duplicateKey", "key", outfit.Key), "outfit.duplicateKey"));

                if (string.IsNullOrWhiteSpace(outfit.GameObjectName))
                    issues.Add(new(Severity.Error, oWhere, Loc.T("validation.outfit.gameObjectNameMissing"), "outfit.gameObjectNameMissing"));

                // A borrowed character's own outfits are the game's bust names
                // and carry no art on purpose, so there is nothing to check for
                // on disk — and demanding sprites for them would bury the real
                // issues under a warning for every file such an outfit will
                // never have. What CAN be checked is the part the pack does
                // supply: the textures it replaces on that bust.
                //
                // A bust the pack ADDED to one of the game's characters is not
                // one of these. It is the pack's own art in every respect, and
                // falls through to the same checks a pack character's outfit
                // gets.
                if (character.BustSource != BustSource.Pack && !outfit.PackArt)
                {
                    if (VanillaBusts.FindByGoName(outfit.GameObjectName) == null)
                        issues.Add(new(Severity.Warning, oWhere,
                            Loc.F("validation.outfit.unknownVanillaBust", "name", outfit.GameObjectName), "outfit.unknownVanillaBust"));

                    var slotsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var replaced in outfit.SpriteOverrides)
                    {
                        string label = SpriteSlotLabels.Of(replaced.Slot);
                        string rWhere = $"{oWhere}.spriteOverrides[{replaced.Slot}]";

                        if (string.IsNullOrWhiteSpace(replaced.Slot))
                        {
                            issues.Add(new(Severity.Error, rWhere,
                                Loc.T("validation.outfit.overrideNoSlot"), "outfit.overrideNoSlot"));
                            continue;
                        }
                        if (!slotsSeen.Add(replaced.Slot))
                            issues.Add(new(Severity.Error, rWhere,
                                Loc.F("validation.outfit.overrideDuplicate", "texture", label), "outfit.overrideDuplicate"));

                        // Ticked and nothing chosen. Kept rather than dropped
                        // on save, because it is an author part-way through
                        // something rather than a mistake in the data — but the
                        // game keeps its own texture until art appears, and
                        // nothing else would say so.
                        if (string.IsNullOrWhiteSpace(replaced.Sprite))
                            issues.Add(new(Severity.Warning, rWhere,
                                Loc.F("validation.outfit.overrideNoArt", "texture", label), "outfit.overrideNoArt"));
                        else
                            CheckFile(packRoot, replaced.Sprite, rWhere, issues);
                    }
                    continue;
                }

                // The collision the runtime cannot resolve: a bust the pack
                // draws, named after one the game already has. Both would be
                // called the same thing under 2_Bust_Manager, and every
                // reference to that name — the game's own included — would
                // reach whichever won.
                if (outfit.PackArt && VanillaBusts.FindByGoName(outfit.GameObjectName) != null)
                    issues.Add(new(Severity.Error, oWhere,
                        Loc.F("validation.outfit.collidesWithVanillaBust", "name", outfit.GameObjectName), "outfit.collidesWithVanillaBust"));

                CheckFile(packRoot, outfit.BaseSprite,  $"{oWhere}.baseSprite",  issues);
                if (Shared.GameArt.IsBorrowed(outfit.MaskSprite))
                    CheckBorrowed(outfit.MaskSprite, $"{oWhere}.maskSprite", issues);
                else
                    CheckOptionalFile(packRoot, outfit.MaskSprite, $"{oWhere}.maskSprite", issues);
                if (outfit.BlinkEnabled && Shared.GameArt.IsBorrowed(outfit.BlinkSprite))
                    CheckBorrowed(outfit.BlinkSprite, $"{oWhere}.blinkSprite", issues);
                else if (outfit.BlinkEnabled)
                    CheckFile(packRoot, outfit.BlinkSprite, $"{oWhere}.blinkSprite", issues);

                if (outfit.Mouth.Enabled && Shared.GameArt.IsBorrowed(outfit.Mouth.Prefix))
                    CheckBorrowed(outfit.Mouth.Prefix, $"{oWhere}.mouth", issues);
                else if (outfit.Mouth.Enabled)
                {
                    for (int i = 1; i <= 4; i++)
                        CheckFile(packRoot, outfit.Mouth.Prefix + i + ".PNG",
                                  $"{oWhere}.mouth[{i}]", issues);
                }
                if (outfit.Expression.Enabled && Shared.GameArt.IsBorrowed(outfit.Expression.Prefix))
                    CheckBorrowed(outfit.Expression.Prefix, $"{oWhere}.expression", issues);
                else if (outfit.Expression.Enabled)
                {
                    // The faces this CHARACTER has, not a fixed four. A face
                    // the author added is loaded from the same prefix as the
                    // rest - {prefix}Smirk.PNG - and before this it was the one
                    // kind of missing art nothing mentioned: the expression
                    // simply did nothing in the game.
                    foreach (var name in FacesOf(character))
                        CheckFile(packRoot, outfit.Expression.Prefix + name + ".PNG",
                                  $"{oWhere}.expression[{name}]", issues);
                }

                // Jiggle sanity bounds. Values outside these still load — we just warn.
                var j = outfit.Jiggle;
                if (j.Strength < -0.5f || j.Strength > 0.5f)
                    issues.Add(new(Severity.Warning, $"{oWhere}.jiggle.strength",
                        Loc.F("validation.outfit.jiggleStrengthRange", "value", j.Strength), "outfit.jiggleStrengthRange"));
                if (j.NoiseStrength < 0f || j.NoiseStrength > 0.5f)
                    issues.Add(new(Severity.Warning, $"{oWhere}.jiggle.noiseStrength",
                        Loc.F("validation.outfit.jiggleNoiseRange", "value", j.NoiseStrength), "outfit.jiggleNoiseRange"));
            }
        }

        // ── Places ───────────────────────────────────────────────
        var seenPlaceKeys = new HashSet<string>();
        var placeKeysInPack = new HashSet<string>();
        foreach (var p in pack.Places) placeKeysInPack.Add(p.Key);

        // NPC keys placements reference.
        var npcKeysInPack = new HashSet<string>();
        foreach (var n in pack.Npcs)
            if (!string.IsNullOrWhiteSpace(n.Key)) npcKeysInPack.Add(n.Key);

        foreach (var place in pack.Places)
        {
            var pWhere = $"places[{place.Key}]";
            if (string.IsNullOrWhiteSpace(place.Key))
                issues.Add(new(Severity.Error, pWhere, Loc.T("validation.place.keyMissing"), "place.keyMissing"));
            else if (!seenPlaceKeys.Add(place.Key))
                issues.Add(new(Severity.Error, pWhere, Loc.F("validation.place.duplicateKey", "key", place.Key), "place.duplicateKey"));

            if (string.IsNullOrWhiteSpace(place.InternalName))
                issues.Add(new(Severity.Warning, $"{pWhere}.internalName",
                    Loc.T("validation.place.internalNameEmpty"), "place.internalNameEmpty"));

            CheckFile(packRoot, place.BaseSprite,      $"{pWhere}.baseSprite",      issues);
            CheckFile(packRoot, place.SecondarySprite, $"{pWhere}.secondarySprite", issues);
            CheckOptionalFile(packRoot, place.MaskSprite, $"{pWhere}.maskSprite",     issues);

            // 1.5 is a real vanilla value (a backdrop that overshoots the room in
            // front of it), so the old 0..1 ceiling flagged legitimate settings.
            CheckParallax(place.ParallaxStrength, $"{pWhere}.parallaxStrength", issues);
            if (place.ParallaxSecondaryStrength.HasValue)
                CheckParallax(place.ParallaxSecondaryStrength.Value, $"{pWhere}.parallaxSecondaryStrength", issues);

            foreach (var btn in place.NavigatorButtons)
                ValidateNavigatorButton(btn, pWhere, placeKeysInPack, issues);

            // NPC placements: reference an existing NPC, and each GameObject
            // name must be unique within this level (two same-named NPCs would
            // collide in the hierarchy and SetGameObjectActive couldn't tell
            // them apart). Placements live anywhere in the place's GameObject
            // tree, so collect them across the whole hierarchy.
            var placements = new List<(NpcPlacementDef Placement, string Path)>();
            CollectPlacements(place.GameObjects, "", placements);
            var seenPlacementNames = new HashSet<string>();
            for (int pi = 0; pi < placements.Count; pi++)
            {
                var pl = placements[pi].Placement;
                var plWhere = $"{pWhere}.{placements[pi].Path}.npcs[{pi}]";
                if (string.IsNullOrWhiteSpace(pl.Npc))
                    issues.Add(new(Severity.Error, plWhere, Loc.T("validation.place.npcPlacementNoKey"), "place.npcPlacementNoKey"));
                else if (!npcKeysInPack.Contains(pl.Npc))
                    issues.Add(new(Severity.Error, plWhere,
                        Loc.F("validation.place.npcPlacementUnknown", "npc", pl.Npc), "place.npcPlacementUnknown"));

                string effName = string.IsNullOrWhiteSpace(pl.Name) ? pl.Npc : pl.Name;
                if (!string.IsNullOrWhiteSpace(effName) && !seenPlacementNames.Add(effName))
                    issues.Add(new(Severity.Warning, plWhere,
                        Loc.F("validation.place.npcPlacementNameClash", "name", effName), "place.npcPlacementNameClash"));
            }
        }

        // ── Vanilla extensions ───────────────────────────────────
        var seenExtensionSources = new HashSet<string>();
        // (see CollectPlacements below for the tree walk placements use)
        for (int i = 0; i < pack.VanillaExtensions.Count; i++)
        {
            var ext = pack.VanillaExtensions[i];
            var eWhere = $"vanillaExtensions[{i}:{ext.Source}]";

            if (!PlaceTargetRef.TryParse(ext.Source, out var sourceRef) ||
                sourceRef.Kind != PlaceTargetKind.Vanilla)
            {
                issues.Add(new(Severity.Error, $"{eWhere}.source",
                    Loc.F("validation.ext.sourceMalformed", "source", ext.Source), "ext.sourceMalformed"));
            }
            else
            {
                if (VanillaPlaces.FindByGoName(sourceRef.Key) == null)
                    issues.Add(new(Severity.Warning, $"{eWhere}.source",
                        Loc.F("validation.unknownVanillaLevel", "level", sourceRef.Key), "ext.unknownVanillaLevel"));
                if (!seenExtensionSources.Add(ext.Source))
                    issues.Add(new(Severity.Warning, $"{eWhere}.source",
                        Loc.F("validation.ext.duplicateSource", "source", ext.Source), "ext.duplicateSource"));
            }

            foreach (var btn in ext.NavigatorButtons)
                ValidateNavigatorButton(btn, eWhere, placeKeysInPack, issues);
        }

        // ── NPCs ──────────────────────────────────────────────────
        var seenNpcKeys = new HashSet<string>();
        for (int i = 0; i < pack.Npcs.Count; i++)
        {
            var npc = pack.Npcs[i];
            var nWhere = $"npcs[{i}:{npc.Key}]";
            if (string.IsNullOrWhiteSpace(npc.Key))
                issues.Add(new(Severity.Error, nWhere, Loc.T("validation.npc.keyMissing"), "npc.keyMissing"));
            else if (!seenNpcKeys.Add(npc.Key))
                issues.Add(new(Severity.Error, nWhere, Loc.F("validation.npc.duplicateKey", "key", npc.Key), "npc.duplicateKey"));

            if (string.IsNullOrWhiteSpace(npc.Sprite))
                issues.Add(new(Severity.Error, $"{nWhere}.sprite", Loc.T("validation.npc.spriteMissing"), "npc.spriteMissing"));
            else
                CheckFile(packRoot, npc.Sprite, $"{nWhere}.sprite", issues);

            if (!string.IsNullOrWhiteSpace(npc.Mask))
                CheckFile(packRoot, npc.Mask, $"{nWhere}.mask", issues);
            if (!string.IsNullOrWhiteSpace(npc.Blink.Sprite))
                CheckFile(packRoot, npc.Blink.Sprite, $"{nWhere}.blink.sprite", issues);

            if (npc.Blink.MaxWait < npc.Blink.MinWait)
                issues.Add(new(Severity.Warning, $"{nWhere}.blink",
                    Loc.F("validation.npc.blinkWaitRange", "max", npc.Blink.MaxWait, "min", npc.Blink.MinWait), "npc.blinkWaitRange"));
        }

        // ── Map buttons (World Map radial entries) ────────────────
        for (int i = 0; i < pack.MapButtons.Count; i++)
        {
            var mb = pack.MapButtons[i];
            var mWhere = $"mapButtons[{i}:{mb.District}→{mb.Target}]";

            if (!PlaceTargetRef.TryParse(mb.Target, out var tref))
            {
                issues.Add(new(Severity.Error, $"{mWhere}.target",
                    Loc.F("validation.map.targetMalformed", "target", mb.Target), "map.targetMalformed"));
            }
            else
            {
                switch (tref.Kind)
                {
                    case PlaceTargetKind.Vanilla:
                        if (VanillaPlaces.FindByGoName(tref.Key) == null)
                            issues.Add(new(Severity.Warning, $"{mWhere}.target",
                                Loc.F("validation.unknownVanillaLevel", "level", tref.Key), "map.unknownVanillaLevel"));
                        break;
                    case PlaceTargetKind.Self:
                        if (!placeKeysInPack.Contains(tref.Key))
                            issues.Add(new(Severity.Error, $"{mWhere}.target",
                                Loc.F("validation.map.selfTargetMissing", "key", tref.Key), "map.selfTargetMissing"));
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(mb.District))
                issues.Add(new(Severity.Error, $"{mWhere}.district",
                    Loc.T("validation.map.districtMissing"), "map.districtMissing"));
            else if (WorldMapDistricts.FindByGoName(mb.District) == null)
                issues.Add(new(Severity.Warning, $"{mWhere}.district",
                    Loc.F("validation.map.unknownDistrict", "district", mb.District), "map.unknownDistrict"));
            if (!string.IsNullOrWhiteSpace(mb.Picture)) CheckFile(packRoot, mb.Picture, $"{mWhere}.picture", issues);
        }

        // ── The game's own map buttons, changed ───────────────────
        var changedButtons = new HashSet<string>();
        foreach (var gb in pack.GameMapButtons)
        {
            var gWhere = $"gameMapButtons[{gb.Source}]";
            if (Rendering.GameMapButtons.All.Count > 0 && Rendering.GameMapButtons.Find(gb.Source) == null)
                issues.Add(new(Severity.Warning, gWhere,
                    Loc.F("validation.map.unknownGameButton", "source", gb.Source), "map.unknownGameButton"));
            if (!changedButtons.Add(gb.Source))
                issues.Add(new(Severity.Warning, gWhere,
                    Loc.F("validation.map.gameButtonTwice", "name", Rendering.GameMapButtons.Find(gb.Source)?.Words ?? gb.Source), "map.gameButtonTwice"));
            if (!string.IsNullOrWhiteSpace(gb.Picture)) CheckFile(packRoot, gb.Picture, $"{gWhere}.picture", issues);
            if (string.IsNullOrWhiteSpace(gb.Target)) continue;   // the game's
            if (!PlaceTargetRef.TryParse(gb.Target, out var gref))
                issues.Add(new(Severity.Error, $"{gWhere}.target",
                    Loc.F("validation.map.targetMalformed", "target", gb.Target), "map.targetMalformed"));
            else if (gref.Kind == PlaceTargetKind.Vanilla && VanillaPlaces.FindByGoName(gref.Key) == null)
                issues.Add(new(Severity.Warning, $"{gWhere}.target",
                    Loc.F("validation.unknownVanillaLevel", "level", gref.Key), "map.unknownVanillaLevel"));
            else if (gref.Kind == PlaceTargetKind.Self && !placeKeysInPack.Contains(gref.Key))
                issues.Add(new(Severity.Error, $"{gWhere}.target",
                    Loc.F("validation.map.selfTargetMissing", "key", gref.Key), "map.selfTargetMissing"));
        }

        // ── The map's own pictures ────────────────────────────────
        if (!string.IsNullOrWhiteSpace(pack.MapLook?.Picture)) CheckFile(packRoot, pack.MapLook!.Picture!, "mapLook.picture", issues);
        foreach (var (part, picture) in pack.MapLook?.PartPictures ?? new Dictionary<string, string>())
            if (!string.IsNullOrWhiteSpace(picture)) CheckFile(packRoot, picture, $"mapLook.partPictures[{part}]", issues);

        // ── Variables ─────────────────────────────────────────────
        var seenVarNames = new HashSet<string>();
        var packVarNames = new HashSet<string>();
        foreach (var v in pack.Variables) packVarNames.Add(v.Name);
        foreach (var v in pack.Variables)
        {
            var vWhere = $"variables[{v.Name}]";
            if (string.IsNullOrWhiteSpace(v.Name))
                issues.Add(new(Severity.Error, vWhere, Loc.T("validation.variable.nameMissing"), "variable.nameMissing"));
            else if (!seenVarNames.Add(v.Name))
                issues.Add(new(Severity.Error, vWhere, Loc.F("validation.variable.duplicateName", "name", v.Name), "variable.duplicateName"));

            // Verify defaultValue parses for the chosen type.
            switch (v.Type)
            {
                case PackVariableType.Bool:
                    if (!bool.TryParse(v.DefaultValue, out _))
                        issues.Add(new(Severity.Warning, $"{vWhere}.defaultValue",
                            Loc.F("validation.variable.boolDefault", "value", v.DefaultValue), "variable.boolDefault"));
                    break;
                case PackVariableType.Int:
                    if (!int.TryParse(v.DefaultValue, System.Globalization.NumberStyles.Integer,
                                      System.Globalization.CultureInfo.InvariantCulture, out _))
                        issues.Add(new(Severity.Warning, $"{vWhere}.defaultValue",
                            Loc.F("validation.variable.intDefault", "value", v.DefaultValue), "variable.intDefault"));
                    break;
                case PackVariableType.Float:
                    if (!float.TryParse(v.DefaultValue, System.Globalization.NumberStyles.Float,
                                        System.Globalization.CultureInfo.InvariantCulture, out _))
                        issues.Add(new(Severity.Warning, $"{vWhere}.defaultValue",
                            Loc.F("validation.variable.floatDefault", "value", v.DefaultValue), "variable.floatDefault"));
                    break;
                case PackVariableType.String:
                    // Anything is a valid string.
                    break;
                case PackVariableType.List:
                    // A List starts empty when its default is not a list, and
                    // said nothing until after 1.8.0 - when an editor bug was
                    // found writing "true" over other variables' defaults, a
                    // List's starting values with them.
                    if (!string.IsNullOrWhiteSpace(v.DefaultValue) && !IsList(v.DefaultValue))
                        issues.Add(new(Severity.Warning, $"{vWhere}.defaultValue",
                            Loc.F("validation.variable.listDefault", "value", v.DefaultValue), "variable.listDefault"));
                    break;
            }
        }

        // ── Actors ────────────────────────────────────────────────
        var seenActorKeys = new HashSet<string>();
        var actorKeysInPack = new HashSet<string>();
        var bustNamesInPack = new HashSet<string>();
        foreach (var c in pack.Characters) actorKeysInPack.Add(c.Key);
        foreach (var ch in pack.Characters)
            foreach (var o in ch.Outfits)
                bustNamesInPack.Add(o.GameObjectName);

        foreach (var a in pack.Characters)
        {
            var aWhere = $"characters[{a.Key}]";
            if (string.IsNullOrWhiteSpace(a.Key))
                issues.Add(new(Severity.Error, aWhere, Loc.T("validation.character.keyMissing"), "character.keyMissing"));
            else if (!seenActorKeys.Add(a.Key))
                issues.Add(new(Severity.Error, aWhere, Loc.F("validation.character.duplicateKey", "key", a.Key), "character.duplicateKey"));

            // Having no bust is a declared choice now rather than an omission,
            // so it is only worth reporting when a character claims a source it
            // has not actually filled in.
            string defaultBust = string.IsNullOrWhiteSpace(a.DefaultOutfit)
                ? a.Outfits.FirstOrDefault()?.GameObjectName ?? ""
                : a.DefaultOutfit;

            if (a.BustSource != BustSource.None && a.Outfits.Count == 0)
            {
                issues.Add(new(Severity.Warning, $"{aWhere}.outfits",
                    a.BustSource == BustSource.Vanilla
                        ? Loc.T("validation.character.noVanillaBustChosen")
                        : Loc.T("validation.character.noPackOutfits"), "character.noVanillaBustChosen"));
            }
            else if (!string.IsNullOrWhiteSpace(defaultBust) &&
                     !bustNamesInPack.Contains(defaultBust) &&
                     VanillaBusts.FindByGoName(defaultBust) == null)
            {
                issues.Add(new(Severity.Warning, $"{aWhere}.defaultBust",
                    Loc.F("validation.character.unknownDefaultBust", "bust", defaultBust), "character.unknownDefaultBust"));
            }

            // Chosen by nobody yet: a character of the pack's own. The player's
            // and the game's characters' are the game's. An error rather than a
            // warning, because the author asked for it to be one (2026-09-27):
            // left unset, every translation guesses, and guesses male.
            if (!a.IsPlayer && !a.IsVanillaCharacter && a.Pronouns == Pronouns.Unset)
                issues.Add(new(Severity.Error, $"{aWhere}.pronouns",
                    Loc.F("validation.character.pronounsMissing",
                          "name", string.IsNullOrWhiteSpace(a.DisplayName) ? a.Key : a.DisplayName),
                    "character.pronounsMissing"));

            var seenExprKeys = new HashSet<string>();
            foreach (var e in a.Expressions)
            {
                if (string.IsNullOrWhiteSpace(e.Key))
                    issues.Add(new(Severity.Error, $"{aWhere}.expressions[empty]",
                        Loc.T("validation.character.expressionKeyMissing"), "character.expressionKeyMissing"));
                else if (!seenExprKeys.Add(e.Key))
                    issues.Add(new(Severity.Error, $"{aWhere}.expressions[{e.Key}]",
                        Loc.F("validation.character.duplicateExpressionKey", "key", e.Key), "character.duplicateExpressionKey"));
            }
        }

        // ── Dialogues ─────────────────────────────────────────────
        var seenDialogueKeys = new HashSet<string>();
        foreach (var d in pack.Dialogues)
        {
            var dWhere = $"dialogues[{d.Key}]";
            if (string.IsNullOrWhiteSpace(d.Key))
                issues.Add(new(Severity.Error, dWhere, Loc.T("validation.dialogue.keyMissing"), "dialogue.keyMissing"));
            else if (!seenDialogueKeys.Add(d.Key))
                issues.Add(new(Severity.Error, dWhere, Loc.F("validation.dialogue.duplicateKey", "key", d.Key), "dialogue.duplicateKey"));

            // Where and when a dialogue starts is only the pack's business
            // when the pack is the one starting it.
            //
            // An extension of one of the game's own conversations is never
            // scheduled by the plugin at all: the room plays it, on the game's
            // own gate, and the pack has no level condition BECAUSE it has no
            // say. Asking one for a level is asking a question with no answer -
            // and it is unanswerable, so the error could not be cleared. Read
            // the gate beside the lines instead; VanillaDialogueSeed.StartGates
            // names the room's level where there is one.
            //
            // The level is what a dialogue is anchored to now — the roomtalk is
            // derived from it and only used for "Prioritize over vanilla", so
            // there is nothing to validate about the roomtalk itself.
            if (d.IsVanillaBased)
            {
                // Nothing here is theirs to get wrong.
            }
            else if (string.IsNullOrWhiteSpace(d.LevelToken))
            {
                issues.Add(new(Severity.Error, $"{dWhere}.startConditions",
                    Loc.T("validation.dialogue.noStartLevel"), "dialogue.noStartLevel"));
            }
            else if (d.DisableVanillaTrigger && !d.VanillaRoomTalkAvailable)
            {
                // Not an error: the dialogue still works, the checkbox just has
                // nothing to act on, which is worth saying out loud because the
                // author ticked it expecting an effect.
                issues.Add(new(Severity.Warning, $"{dWhere}.disableVanillaTrigger",
                    Loc.T("validation.dialogue.prioritizeNoEffect"), "dialogue.prioritizeNoEffect"));
            }

            for (int si = 0; si < d.StartConditions.Count; si++)
                ValidateNodeCondition(d.StartConditions[si], $"{dWhere}.startConditions[{si}]",
                                      packVarNames, issues);

            // Build node-id set + tag set so jumps/children can be cross-checked.
            //
            // Every node goes into the sets, including the game's own: a new
            // line's parent and a new jump's target are usually vanilla ones,
            // and a set built from the author's lines alone would call those
            // missing. Only the COMPLAINT is held back - an id or a tag the
            // game reused is not something a pack can fix.
            var mine = AuthorsOwn(d);
            var nodeIds = new HashSet<int>();
            var tags = new HashSet<string>();
            foreach (var n in d.Nodes)
            {
                bool ours = mine(n);
                if (!nodeIds.Add(n.Id) && ours)
                    issues.Add(new(Severity.Error, $"{dWhere}.nodes[id={n.Id}]",
                        Loc.F("validation.dialogue.duplicateNodeId", "id", n.Id), "dialogue.duplicateNodeId"));
                if (!string.IsNullOrEmpty(n.Tag) && !tags.Add(n.Tag) && ours)
                    issues.Add(new(Severity.Warning, $"{dWhere}.nodes[id={n.Id}].tag",
                        Loc.F("validation.dialogue.duplicateTag", "tag", n.Tag), "dialogue.duplicateTag"));
            }

            // Root list references must exist.
            foreach (var rid in d.RootNodeIds)
                if (!nodeIds.Contains(rid))
                    issues.Add(new(Severity.Error, $"{dWhere}.rootNodeIds",
                        Loc.F("validation.dialogue.rootIdMissing", "id", rid), "dialogue.rootIdMissing"));
            if (d.Nodes.Count > 0 && d.RootNodeIds.Count == 0)
                issues.Add(new(Severity.Warning, $"{dWhere}.rootNodeIds",
                    Loc.T("validation.dialogue.noRoot"), "dialogue.noRoot"));

            // Which nodes are options on a Choice. A choice child's text is
            // the label on the button the player clicks, so an empty one is a
            // blank button rather than a missing line.
            var choiceChildren = new HashSet<int>();
            foreach (var n in d.Nodes)
                if (n.Kind == DialogueNodeKind.Choice)
                    foreach (var cid in n.Children) choiceChildren.Add(cid);

            // Who each line is under, and which line a tag names, for what a
            // jump does once it lands (below).
            var parentOf = new Dictionary<int, int>();
            foreach (var p in d.Nodes)
                foreach (var cid in p.Children) parentOf.TryAdd(cid, p.Id);
            var byId = new Dictionary<int, DialogueNodeDef>();
            var byTag = new Dictionary<string, DialogueNodeDef>();
            foreach (var n in d.Nodes)
            {
                byId.TryAdd(n.Id, n);
                if (!string.IsNullOrEmpty(n.Tag)) byTag.TryAdd(n.Tag, n);
            }

            foreach (var n in d.Nodes)
            {
                if (!mine(n)) continue;
                var nWhere = $"{dWhere}.nodes[id={n.Id}]";

                // An empty line is the one thing that reaches the game looking
                // like a crash rather than a mistake, and nothing here used to
                // catch it. A node carrying only actions is a real pattern
                // though, so silence is fine when it has some.
                if (string.IsNullOrWhiteSpace(n.Text))
                {
                    if (choiceChildren.Contains(n.Id))
                        issues.Add(new(Severity.Error, $"{nWhere}.text",
                            Loc.T("validation.node.choiceOptionNoText"), "node.choiceOptionNoText"));
                    else if (n.Kind == DialogueNodeKind.Choice)
                        issues.Add(new(Severity.Warning, $"{nWhere}.text",
                            Loc.T("validation.node.choicePromptEmpty"), "node.choicePromptEmpty"));
                    else if (n.Kind == DialogueNodeKind.Text &&
                             n.ActionsOnStart.Count == 0 && n.ActionsOnFinish.Count == 0)
                        issues.Add(new(Severity.Warning, $"{nWhere}.text",
                            Loc.T("validation.node.emptyTextNode"), "node.emptyTextNode"));
                }

                // Actor + expression sanity.
                //
                // A change to one of the game's own conversations speaks with
                // the game's own cast: Anna and Adrian are not this pack's
                // actors and never will be, and a line the author has not
                // touched would otherwise be reported as a problem for saying
                // what it already said. The conversation's own roles are
                // therefore as good as a declared actor - which is also what
                // lets a NEW line be given to somebody already in the scene.
                if (!string.IsNullOrEmpty(n.Actor)
                    && !actorKeysInPack.Contains(n.Actor)
                    && !VanillaActors(d).Contains(n.Actor))
                    issues.Add(new(Severity.Warning, $"{nWhere}.actor",
                        Loc.F("validation.node.unknownActor", "actor", n.Actor), "node.unknownActor"));

                // Nobody speaking is a line with no name - a narrator's, and
                // fine. With an expression or an outfit as well, it is more
                // likely a speaker somebody forgot (the author, 1.8.0). An
                // option on a Choice has no speaker of its own to forget.
                // Neutral is no face: it is what every line falls back to, and
                // the editor offers it and "none" as one button, so a narrator's
                // line holding it could not be told apart, let alone cleared -
                // 98 such lines in one pack were all this warning said.
                // And a look that only repeats the line played just before it
                // changes nothing: lines nobody speaks are the norm in some packs
                // ("*splash*" between two lines of the same speaker, wearing
                // what the line before put on), and asking about them is noise.
                if (string.IsNullOrWhiteSpace(n.Actor) && !choiceChildren.Contains(n.Id)
                    && (!VanillaFaces.IsNoFace(n.Expression) || !string.IsNullOrWhiteSpace(n.Outfit))
                    && !RepeatsLineBefore(d, n))
                    issues.Add(new(Severity.Warning, $"{nWhere}.actor",
                        Loc.T("validation.node.lookWithoutActor"), "node.lookWithoutActor"));

                // Children must exist.
                foreach (var cid in n.Children)
                    if (!nodeIds.Contains(cid))
                        issues.Add(new(Severity.Error, $"{nWhere}.children",
                            Loc.F("validation.node.childIdMissing", "id", cid), "node.childIdMissing"));

                // Jump tag must exist when the mode is Jump.
                if (n.Jump != null && n.Jump.Mode == JumpMode.Jump)
                {
                    if (string.IsNullOrWhiteSpace(n.Jump.TargetTag))
                        issues.Add(new(Severity.Error, $"{nWhere}.jump",
                            Loc.T("validation.node.jumpTagEmpty"), "node.jumpTagEmpty"));
                    else if (!tags.Contains(n.Jump.TargetTag))
                        issues.Add(new(Severity.Error, $"{nWhere}.jump",
                            Loc.F("validation.node.jumpTagUnknown", "tag", n.Jump.TargetTag), "node.jumpTagUnknown"));
                    else if (byTag.TryGetValue(n.Jump.TargetTag, out var target))
                        CheckWhereJumpLands(n, target, d.RootNodeIds, parentOf, byId, $"{nWhere}.jump", issues);
                }

                // A node's own conditions are evaluated once, when GC2 reaches
                // the node — unlike the dialogue's start conditions above,
                // which the dispatcher polls every frame.
                // Indexed, so an issue on the third action says the THIRD. Without
                // it every action of the same type on a node produced the same
                // Where, and double-clicking any of them jumped to the first.
                for (int ci = 0; ci < n.Conditions.Count; ci++)
                    ValidateNodeCondition(n.Conditions[ci], $"{nWhere}.conditions[{ci}]",
                                          packVarNames, issues, ConditionContext.OneShot);
                for (int ai = 0; ai < n.ActionsOnStart.Count; ai++)
                    ValidateNodeAction(n.ActionsOnStart[ai], $"{nWhere}.actionsOnStart[{ai}]",
                                       packVarNames, actorKeysInPack, issues);
                for (int ai = 0; ai < n.ActionsOnFinish.Count; ai++)
                    ValidateNodeAction(n.ActionsOnFinish[ai], $"{nWhere}.actionsOnFinish[{ai}]",
                                       packVarNames, actorKeysInPack, issues);
            }
        }

        // The game's sounds it changes (2.0.0): one the game has not got changes nothing, and of two that change the same one
        // each sets what it sets over the other's.
        var soundChangedBy = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var s in pack.Sfx)
        {
            if (s.Changes?.Trim() is not { } changes) continue;
            string called = string.IsNullOrWhiteSpace(s.DisplayName) ? s.Key : s.DisplayName;
            if (VanillaSounds.Recordings.Count > 0 && VanillaSounds.Find(changes) == null)
                issues.Add(new(Severity.Warning, $"sfx[{s.Key}].changes", Loc.F("validation.sfx.noGameSound", "name", called, "sound", changes), "sfx.noGameSound"));
            else if (!soundChangedBy.TryAdd(changes, called))
                issues.Add(new(Severity.Warning, $"sfx[{s.Key}].changes", Loc.F("validation.sfx.changedTwice", "name", called, "other", soundChangedBy[changes], "sound", changes), "sfx.changedTwice"));
            // An edited one's file is made as the pack is saved.
            if (s.Edit == null) CheckOptionalFile(packRoot, s.AudioPath, $"sfx[{s.Key}].audioPath", issues);
        }

        // Wallpaper images: one the game cannot find means no wallpaper and no
        // button for it - the plugin skips it and says so only in its log.
        var wallpaperChangedBy = new Dictionary<string, string>(System.StringComparer.Ordinal);
        var wallpaperSounds = new HashSet<string>(pack.Sfx.Where(s => s.Changes == null).Select(s => s.Key).Concat(Rendering.VanillaUiLibrary.SoundNames), System.StringComparer.OrdinalIgnoreCase);
        var wallpaperTracks = new HashSet<string>(pack.Music.Where(m => m.Changes == null).Select(m => m.Key).Concat(VanillaMusic.All), System.StringComparer.Ordinal);
        foreach (var w in pack.Wallpapers)
        {
            string image = w.SpritePath ?? "";
            string called = string.IsNullOrWhiteSpace(w.DisplayName) ? w.Key : w.DisplayName;
            // One that changes the game's (2.0.0): a wallpaper the game has not got changes nothing, and of two that change
            // the same one only the last the game builds is seen.
            if (w.Changes is { } changes)
            {
                if (GameWallpapers.Find(changes) is not { } games)
                    issues.Add(new(Severity.Warning, $"wallpapers[{w.Key}].changes",
                                   Loc.F("validation.wallpaper.noGameWallpaper", "name", called, "wallpaper", changes), "wallpaper.noGameWallpaper"));
                else if (wallpaperChangedBy.TryGetValue(changes, out var first))
                    issues.Add(new(Severity.Warning, $"wallpapers[{w.Key}].changes",
                                   Loc.F("validation.wallpaper.changedTwice", "name", called, "other", first, "wallpaper", games.Name), "wallpaper.changedTwice"));
                else wallpaperChangedBy[changes] = called;
            }
            foreach (var (path, where) in w.Files())
            {
                if (where == "spritePath") continue;
                CheckFile(packRoot, path ?? "", $"wallpapers[{w.Key}].{where}", issues);
            }
            WallpaperChecks.Add(issues, packRoot, w, called, wallpaperSounds, wallpaperTracks);
            if (w.Changes != null)
            {
                if (string.IsNullOrWhiteSpace(image)) continue;   // it keeps the game's picture
            }
            if (string.IsNullOrWhiteSpace(image))
                issues.Add(new(Severity.Warning, $"wallpapers[{w.Key}].spritePath",
                               Loc.F("validation.wallpaper.noImage", "name", called),
                               "wallpaper.noImage"));
            else
                CheckFile(packRoot, image, $"wallpapers[{w.Key}].spritePath", issues);
        }

        // A track that plays in place of one of the game's (2026-12-08): a name the game does not have
        // replaces nothing, and of two tracks replacing the same one only the last the game builds is heard.
        var replacedBy = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var m in pack.Music)
        {
            if (string.IsNullOrEmpty(m.Replaces)) continue;
            string name = string.IsNullOrWhiteSpace(m.DisplayName) ? m.Key : m.DisplayName;
            if (!VanillaMusic.All.Contains(m.Replaces, System.StringComparer.Ordinal))
                issues.Add(new(Severity.Warning, $"music[{m.Key}].replaces",
                               Loc.F("validation.music.replacesUnknown", "name", name, "track", m.Replaces), "music.replacesUnknown"));
            else if (replacedBy.TryGetValue(m.Replaces, out var first))
                issues.Add(new(Severity.Warning, $"music[{m.Key}].replaces",
                               Loc.F("validation.music.replacesTwice", "name", name, "other", first, "track", m.Replaces),
                               "music.replacesTwice"));
            else replacedBy[m.Replaces] = name;
        }

        // The game's tracks it changes (2.0.0): one the game has not got changes nothing, one that another of the pack's
        // plays in place of is heard as that one is set, and of two that change the same one what both set is the last's.
        var trackChangedBy = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var m in pack.Music)
        {
            if (m.Changes?.Trim() is not { } track) continue;
            string name = string.IsNullOrWhiteSpace(m.DisplayName) ? m.Key : m.DisplayName;
            string where = $"music[{m.Key}].changes";
            if (!VanillaMusic.All.Contains(track, System.StringComparer.Ordinal))
                issues.Add(new(Severity.Warning, where, Loc.F("validation.music.noGameTrack", "name", name, "track", track), "music.noGameTrack"));
            else if (replacedBy.TryGetValue(track, out var instead))
                issues.Add(new(Severity.Warning, where, Loc.F("validation.music.changedAndReplaced", "name", name, "other", instead, "track", track), "music.changedAndReplaced"));
            else if (!trackChangedBy.TryAdd(track, name))
                issues.Add(new(Severity.Warning, where, Loc.F("validation.music.changedTwice", "name", name, "other", trackChangedBy[track], "track", track), "music.changedTwice"));
        }

        // Wallpaper unlock conditions — the standard condition list, polled
        // per frame by the runtime's visibility tick.
        foreach (var w in pack.Wallpapers)
        {
            for (int ui = 0; ui < w.UnlockConditions.Count; ui++)
                ValidateNodeCondition(w.UnlockConditions[ui],
                                      $"wallpapers[{w.Key}].unlockConditions[{ui}]",
                                      packVarNames, issues);
            for (int i = 0; i < w.Pictures.Count; i++)
                for (int ci = 0; ci < w.Pictures[i].Conditions.Count; ci++)
                    ValidateNodeCondition(w.Pictures[i].Conditions[ci], $"wallpapers[{w.Key}].pictures[{i}].conditions[{ci}]", packVarNames, issues);
        }

        // Integration rules — the IF conditions plus every else-if branch.
        // These carry the Rule context, the one host where a Timer's interval
        // actually restarts.
        foreach (var r in pack.IntegrationRules)
        {
            var rWhere = $"integrationRules[{r.Key}]";
            for (int ci = 0; ci < r.Conditions.Count; ci++)
                ValidateNodeCondition(r.Conditions[ci], $"{rWhere}.conditions[{ci}]",
                                      packVarNames, issues, ConditionContext.Rule);
            for (int i = 0; i < r.Branches.Count; i++)
                for (int ci = 0; ci < r.Branches[i].Conditions.Count; ci++)
                    ValidateNodeCondition(r.Branches[i].Conditions[ci],
                                          $"{rWhere}.branches[{i}].conditions[{ci}]", packVarNames,
                                          issues, ConditionContext.Rule);
            // Its actions too (2.0.0): until then only a conversation's and a quest's were checked.
            for (int ai = 0; ai < r.Actions.Count; ai++)
                ValidateNodeAction(r.Actions[ai], $"{rWhere}.actions[{ai}]", packVarNames, actorKeysInPack, issues);
            for (int i = 0; i < r.Branches.Count; i++)
                for (int ai = 0; ai < r.Branches[i].Actions.Count; ai++)
                    ValidateNodeAction(r.Branches[i].Actions[ai], $"{rWhere}.branches[{i}].actions[{ai}]",
                                       packVarNames, actorKeysInPack, issues);
        }

        foreach (var set in pack.ActionSets)
            for (int ai = 0; ai < set.Actions.Count; ai++)
                ValidateNodeAction(set.Actions[ai], $"actionSets[{set.Key}].actions[{ai}]", packVarNames, actorKeysInPack, issues);
        CheckActionSets(issues, pack);
        CameraChecks.Add(issues, pack);

        // ...and what is done as a place is entered or left, and as a screen's objects are clicked.
        foreach (var pl in pack.Places)
            foreach (var (list, hooks) in new[] { ("onEnter", pl.OnEnter), ("onExit", pl.OnExit) })
                for (int h = 0; h < hooks.Count; h++)
                    for (int ai = 0; ai < hooks[h].Actions.Count; ai++)
                        ValidateNodeAction(hooks[h].Actions[ai], $"places[{pl.Key}].{list}[{h}].actions[{ai}]",
                                           packVarNames, actorKeysInPack, issues);
        void Clicks(IEnumerable<UiNodeDef> nodes, string where)
        {
            foreach (var node in nodes)
            {
                string nw = $"{where}.nodes[{node.Name}]";
                for (int ai = 0; ai < node.OnClick.Count; ai++)
                    ValidateNodeAction(node.OnClick[ai], $"{nw}.onClick[{ai}]", packVarNames, actorKeysInPack, issues);
                Clicks(node.Children, nw);
            }
        }
        foreach (var ui in pack.Uis) Clicks(ui.Nodes, $"uis[{ui.Id}]");

        // A screen's "Opens when" list - which the game runs as a rule of its
        // own, so it is checked as one.
        foreach (var ui in pack.Uis)
            for (int ci = 0; ci < ui.OpenConditions.Count; ci++)
                ValidateNodeCondition(ui.OpenConditions[ci], $"uis[{ui.Id}].openConditions[{ci}]",
                                      packVarNames, issues, ConditionContext.Rule);

        // Quest start and completion lists get the same checks as every other
        // condition and action list: they are polled like dialogue start
        // conditions, and their actions run like a rule's.
        foreach (var q in pack.Quests)
        {
            var qWhere = $"quests[{q.Key}]";
            for (int ci = 0; ci < q.StartConditions.Count; ci++)
                ValidateNodeCondition(q.StartConditions[ci], $"{qWhere}.startConditions[{ci}]", packVarNames, issues);
            for (int ci = 0; ci < q.ResetConditions.Count; ci++)
                ValidateNodeCondition(q.ResetConditions[ci], $"{qWhere}.resetConditions[{ci}]", packVarNames, issues);
            // Asked continuously once the game's step has been reached, like
            // a quest's own start conditions.
            for (int si = 0; si < q.SiteConditions.Count; si++)
                for (int ci = 0; ci < q.SiteConditions[si].Conditions.Count; ci++)
                    ValidateNodeCondition(q.SiteConditions[si].Conditions[ci],
                                          $"{qWhere}.siteConditions[{si}].conditions[{ci}]", packVarNames, issues);
            string taskList = q.IsVanillaExtension ? "addedTasks" : "tasks";
            foreach (var t in q.AllTasks())
            {
                var tWhere = $"{qWhere}.{taskList}[{t.Key}]";
                for (int ci = 0; ci < t.Conditions.Count; ci++)
                    ValidateNodeCondition(t.Conditions[ci], $"{tWhere}.conditions[{ci}]", packVarNames, issues);
                for (int ci = 0; ci < t.ShowConditions.Count; ci++)
                    ValidateNodeCondition(t.ShowConditions[ci], $"{tWhere}.showConditions[{ci}]", packVarNames, issues);
                for (int ai = 0; ai < t.Actions.Count; ai++)
                    ValidateNodeAction(t.Actions[ai], $"{tWhere}.actions[{ai}]", packVarNames, actorKeysInPack, issues);
            }

            // The same for what the pack hangs on the game's own tasks in a
            // quest it extends - an action there is an action like any other.
            foreach (var h in q.VanillaTasks)
            {
                for (int ai = 0; ai < h.Actions.Count; ai++)
                    ValidateNodeAction(h.Actions[ai], $"{qWhere}.vanillaTasks[{h.Task}].actions[{ai}]",
                                       packVarNames, actorKeysInPack, issues);
                for (int ci = 0; ci < h.ShowConditions.Count; ci++)
                    ValidateNodeCondition(h.ShowConditions[ci], $"{qWhere}.vanillaTasks[{h.Task}].showConditions[{ci}]",
                                          packVarNames, issues);
            }
        }

        CheckLevelTokens(pack, issues);
        CheckParticleColours(pack, issues);
        QuestValidation.Check(pack, issues);
        VariableChecks.Check(pack, issues);

        return issues;
    }

    // ── Level tokens ─────────────────────────────────────────────────────

    /// <summary>
    /// Params that name a level but aren't declared on a schema: the Set-Active
    /// family's targeting row supplies <c>overlayLevel</c> itself, so a
    /// schema-driven sweep alone would miss it.
    /// </summary>
    private static readonly string[] UnschemadLevelParams = { "overlayLevel" };

    /// <summary>
    /// Resolves every level token in the pack and reports the ones that can't
    /// point at anything.
    /// <para/>
    /// This is the quietest failure the format has. A <c>LevelActive</c> whose
    /// token names no real level simply never passes, so the dialogue never
    /// starts — no error, no warning, nothing in the log, just a scene that
    /// doesn't happen. Real examples cost a playtest each:
    /// <c>vanilla:Downtown</c> for <c>26_Downtown</c>, and <c>vanilla:54_Mall</c>
    /// where the Mall is <c>25_Mall</c>.
    /// <para/>
    /// Driven off <see cref="ParamType.LevelRef"/> rather than a list of param
    /// names, so a new action or condition that takes a level is covered the day
    /// it's added.
    /// <para/>
    /// Deliberately NOT checking <c>roomTalk</c>: it also uses a
    /// <c>vanilla:</c> prefix but names a roomtalk NODE
    /// (<c>vanilla:Mall</c>), not a level GameObject (<c>vanilla:25_Mall</c>).
    /// Both are right in their own field, and validating one against the other's
    /// catalog would flag most of the pack.
    /// </summary>
    /// <summary>A particle colour the game cannot read: it reads #RRGGBB and
    /// #RRGGBBAA, and anything else leaves the particles as they were with
    /// only a line in its log.</summary>
    private static void CheckParticleColours(ModPack pack, List<ValidationIssue> issues)
    {
        var colour = new System.Text.RegularExpressions.Regex("^#?[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$");
        void Walk(IEnumerable<GameObjectDef> nodes, string where)
        {
            foreach (var n in nodes)
            {
                string at = $"{where}.{n.Name}";
                if (!string.IsNullOrWhiteSpace(n.ParticleColor) && !colour.IsMatch(n.ParticleColor.Trim()))
                    issues.Add(new(Severity.Error, at + ".particleColor",
                        Loc.F("validation.gameObject.particleColor", "name", n.Name, "colour", n.ParticleColor), "gameObject.particleColor"));
                Walk(n.Children, at);
            }
        }
        foreach (var place in pack.Places) Walk(place.GameObjects, $"places[{place.Key}]");
        foreach (var ext in pack.VanillaExtensions) Walk(ext.GameObjects, $"vanillaExtensions[{ext.Source}]");
    }

    /// <summary>A light the game cannot make (1.10.0): a free shape of fewer than three corners, which the plugin
    /// leaves out, and a picture light whose picture is not in the pack, which lights nothing. And the files of the
    /// object itself.</summary>
    private static void CheckLights(ModPack pack, string packRoot, List<ValidationIssue> issues)
    {
        void Walk(IEnumerable<GameObjectDef> nodes, string where)
        {
            foreach (var n in nodes)
            {
                string at = $"{where}.{n.Name}";
                if (n.Light is { } light && !n.RemoveLight)
                {
                    if (light.IsFree && light.Points.Count(p => p.Length >= 2) < 3)
                        issues.Add(new(Severity.Error, at + ".light.points", Loc.F("validation.light.fewPoints", "name", n.Name), "light.fewPoints"));
                    if (light.IsPicture)
                    {
                        if (string.IsNullOrWhiteSpace(light.Picture))
                            issues.Add(new(Severity.Error, at + ".light.picture", Loc.F("validation.light.noPicture", "name", n.Name), "light.noPicture"));
                        else
                            CheckFile(packRoot, light.Picture, at + ".light.picture", issues);
                    }
                }
                // Its picture, its own mask, its blink (2.0.0): nothing said that one was not there. One of the game's has them
                // only when the pack gives it one.
                if (n.GivesPicture || n.AppliesOwnVisuals && !string.IsNullOrWhiteSpace(n.Sprite)) CheckFile(packRoot, n.Sprite, at + ".sprite", issues);
                if ((n.GivesMovement || n.AppliesOwnVisuals) && n.MaskMeans is GameObjectDef.MaskLevel or GameObjectDef.MaskJiggle && !string.IsNullOrWhiteSpace(n.Mask))
                    CheckFile(packRoot, n.Mask, at + ".mask", issues);
                if (n.GivesBlink)
                {
                    CheckFile(packRoot, n.Blink!.Sprite, at + ".blink.sprite", issues);
                    if (n.Blink.MaxWait < n.Blink.MinWait)
                        issues.Add(new(Severity.Warning, at + ".blink",
                            Loc.F("validation.npc.blinkWaitRange", "max", n.Blink.MaxWait, "min", n.Blink.MinWait), "npc.blinkWaitRange"));
                }
                // Its effect (1.10.0): a template this ModForge has, a picture that is there.
                if (n.Effect is { } effect)
                {
                    if (Shared.Effects.Find(effect.Template) == null)
                        issues.Add(new(Severity.Error, at + ".effect.template", Loc.F("validation.effect.unknownTemplate", "name", n.Name, "template", effect.Template), "effect.unknownTemplate"));
                    if (!string.IsNullOrWhiteSpace(effect.Texture))
                        CheckFile(packRoot, effect.Texture!, at + ".effect.texture", issues);
                }
                Walk(n.Children, at);
            }
        }
        foreach (var place in pack.Places) Walk(place.GameObjects, $"places[{place.Key}]");
        foreach (var ext in pack.VanillaExtensions) Walk(ext.GameObjects, $"vanillaExtensions[{ext.Source}]");

        // Two whole-place lights always on in one place: only the last switched on is used (PackAmbient).
        void Ambients(IEnumerable<GameObjectDef> nodes, string where)
        {
            var always = new List<string>();
            void Find(IEnumerable<GameObjectDef> level)
            {
                foreach (var n in level)
                {
                    if (!n.StartActive || n.ActiveConditions.Count > 0) continue;
                    if (n.Light is { IsAmbient: true } && !n.RemoveLight) always.Add(n.Name);
                    Find(n.Children);
                }
            }
            Find(nodes);
            if (always.Count > 1)
                issues.Add(new(Severity.Warning, where + ".light", Loc.F("validation.light.twoAmbients", "names", Loc.JoinAnd(always)), "light.twoAmbients"));
        }
        foreach (var place in pack.Places) Ambients(place.GameObjects, $"places[{place.Key}]");
        foreach (var ext in pack.VanillaExtensions) Ambients(ext.GameObjects, $"vanillaExtensions[{ext.Source}]");
    }

    private static void CheckLevelTokens(ModPack pack, List<ValidationIssue> issues)
    {
        var goNames = new HashSet<string>(
            VanillaPlaces.All.Select(p => p.GoName), System.StringComparer.OrdinalIgnoreCase);
        if (VanillaLevelCatalog.IsAvailable)
            foreach (var l in VanillaLevelCatalog.All) goNames.Add(l.GoName);
        var placeKeys = new HashSet<string>(
            pack.Places.Select(p => p.Key), System.StringComparer.OrdinalIgnoreCase);

        void CheckToken(string token, string where)
        {
            if (string.IsNullOrWhiteSpace(token)) return;
            int colon = token.IndexOf(':');
            if (colon <= 0) return;                       // not a token; other rules cover shape
            var scheme = token.Substring(0, colon);
            var body = token.Substring(colon + 1);
            if (body.Length == 0 || IsTemplated(body) || body.StartsWith("$")) return;

            if (scheme.Equals("vanilla", System.StringComparison.OrdinalIgnoreCase))
            {
                if (goNames.Contains(body)) return;
                // The usual slip is dropping or mistyping the numeric prefix, so
                // match on the part after it and offer the real name.
                var bare = body.Contains('_') ? body.Substring(body.IndexOf('_') + 1) : body;
                var near = goNames.Where(v =>
                        v.Equals(bare, System.StringComparison.OrdinalIgnoreCase) ||
                        v.EndsWith("_" + bare, System.StringComparison.OrdinalIgnoreCase))
                    .OrderBy(v => v).Take(3).ToList();
                issues.Add(new(Severity.Error, where,
                    near.Count > 0
                        ? Loc.F("validation.level.unknownVanillaNear", "level", token,
                                "names", Loc.JoinOr(near.Select(n => "vanilla:" + n)))
                        : Loc.F("validation.level.unknownVanilla", "level", token), "level.unknownVanilla"));
            }
            else if (scheme.Equals("place", System.StringComparison.OrdinalIgnoreCase))
            {
                if (!placeKeys.Contains(body))
                    issues.Add(new(Severity.Error, where,
                        Loc.F("validation.level.unknownPlace", "level", token), "level.unknownPlace"));
            }
        }

        void CheckParams(System.Collections.Generic.Dictionary<string, string> ps,
                         ParamSchema[] schema, string where)
        {
            if (ps == null) return;
            foreach (var s in schema)
                if (s.Type == ParamType.LevelRef && ps.TryGetValue(s.Key, out var v))
                    CheckToken(v, $"{where}.{s.Key}");
            foreach (var key in UnschemadLevelParams)
                if (ps.TryGetValue(key, out var v)) CheckToken(v, $"{where}.{key}");
        }

        void WalkCondition(NodeConditionDef c, string where)
        {
            if (c == null) return;
            var cw = $"{where}.{c.Type}";
            if (NodeConditionTypes.IsGroup(c.Type))
            {
                if (c.Conditions != null)
                    foreach (var child in c.Conditions) WalkCondition(child, cw);
                return;
            }
            CheckParams(c.Params, ConditionSchemas.For(c.Type), cw);
        }

        void WalkAction(NodeActionDef a, string where)
        {
            if (a == null) return;
            var aw = $"{where}.{a.Type}";
            CheckParams(a.Params, ActionSchemas.For(a.Type), aw);
            for (int i = 0; i < a.OnlyIf.Count; i++) WalkCondition(a.OnlyIf[i], $"{aw}.onlyIf[{i}]");
            if (a.Branches != null)
                for (int i = 0; i < a.Branches.Count; i++)
                    WalkAction(a.Branches[i].Action, $"{aw}.branch[{i}]");
        }

        foreach (var d in pack.Dialogues)
        {
            var dw = $"dialogues[{d.Key}]";
            for (int i = 0; i < d.StartConditions.Count; i++)
                WalkCondition(d.StartConditions[i], $"{dw}.startConditions[{i}]");
            var mine = AuthorsOwn(d);
            foreach (var n in d.Nodes)
            {
                if (!mine(n)) continue;
                var nw = $"{dw}.nodes[id={n.Id}]";
                for (int i = 0; i < n.Conditions.Count; i++)
                    WalkCondition(n.Conditions[i], $"{nw}.conditions[{i}]");
                for (int i = 0; i < n.ActionsOnStart.Count; i++)
                    WalkAction(n.ActionsOnStart[i], $"{nw}.actionsOnStart[{i}]");
                for (int i = 0; i < n.ActionsOnFinish.Count; i++)
                    WalkAction(n.ActionsOnFinish[i], $"{nw}.actionsOnFinish[{i}]");
            }
        }

        foreach (var r in pack.IntegrationRules)
        {
            var rw = $"integrationRules[{r.Key}]";
            for (int i = 0; i < r.Conditions.Count; i++)
                WalkCondition(r.Conditions[i], $"{rw}.conditions[{i}]");
            for (int i = 0; i < r.Actions.Count; i++)
                WalkAction(r.Actions[i], $"{rw}.actions[{i}]");
            for (int i = 0; i < r.Branches.Count; i++)
            {
                for (int k = 0; k < r.Branches[i].Conditions.Count; k++)
                    WalkCondition(r.Branches[i].Conditions[k], $"{rw}.branches[{i}].conditions[{k}]");
                for (int k = 0; k < r.Branches[i].Actions.Count; k++)
                    WalkAction(r.Branches[i].Actions[k], $"{rw}.branches[{i}].actions[{k}]");
            }
        }

        foreach (var set in pack.ActionSets)
            for (int i = 0; i < set.Actions.Count; i++)
                WalkAction(set.Actions[i], $"actionSets[{set.Key}].actions[{i}]");

        foreach (var w in pack.Wallpapers)
        {
            for (int wi = 0; wi < w.UnlockConditions.Count; wi++)
                WalkCondition(w.UnlockConditions[wi], $"wallpapers[{w.Key}].unlockConditions[{wi}]");
            for (int i = 0; i < w.Pictures.Count; i++)
                for (int ci = 0; ci < w.Pictures[i].Conditions.Count; ci++)
                    WalkCondition(w.Pictures[i].Conditions[ci], $"wallpapers[{w.Key}].pictures[{i}].conditions[{ci}]");
        }
    }

    /// <summary>
    /// What a jump does once it lands, which is not "carry on from there".
    /// <para/>
    /// Game Creator rebuilds what is left to play as if the conversation had
    /// walked down to the target (Story.StackFromJump), and that puts every
    /// line ABOVE the target back on the list too: once the target and its
    /// lines are done, the plain line above it is said again, then that line's
    /// lines - the target among them. When the jumping line comes round with
    /// them, nothing breaks the circle and the conversation never ends; 1.8.0's
    /// in-game checks looped on exactly that ("One." jumping to "End." under
    /// "Skipped." under "One."). A target at the top level, or straight under
    /// a Choice or a Random, has no plain line above it and carries on as
    /// written.
    /// <para/>
    /// "Never ends" comes from playing the rebuilt list the way the game does:
    /// said only when this jump comes round with nothing on the way that could
    /// stop it - no Choice or Random (the player or the dice may go elsewhere)
    /// and no line with conditions.
    /// </summary>
    private static void CheckWhereJumpLands(DialogueNodeDef jumping, DialogueNodeDef target,
        IReadOnlyList<int> roots, Dictionary<int, int> parentOf, Dictionary<int, DialogueNodeDef> byId,
        string where, List<ValidationIssue> issues)
    {
        // The nearest plain line above the target; none, nothing comes back.
        DialogueNodeDef? above = null;
        var seen = new HashSet<int> { target.Id };
        for (int at = target.Id; above == null && parentOf.TryGetValue(at, out var up) && seen.Add(up) && byId.TryGetValue(up, out var line); at = up)
            if (line.Kind == DialogueNodeKind.Text) above = line;
        if (above == null) return;

        // The list the game makes on landing, as Story.StackFromJump makes it:
        // each line above, then whatever follows it, down to the target.
        var stack = new List<int>();
        var guard = new HashSet<int>();
        void Push(int id)
        {
            if (!guard.Add(id)) return;          // a broken tree must not recurse for ever
            IReadOnlyList<int> siblings = roots;
            if (parentOf.TryGetValue(id, out var p) && byId.TryGetValue(p, out var parent))
            {
                Push(p);
                if (parent.Kind != DialogueNodeKind.Text) { stack.Add(id); return; }
                siblings = parent.Children;
            }
            for (int i = siblings.Count - 1; i >= 0; i--)
            {
                stack.Add(siblings[i]);
                if (siblings[i] == id) break;
            }
        }
        Push(target.Id);

        // ...and played from the top: a line, then every line under it in
        // order, except where a choice, a dice or a condition decides.
        bool loops = false;
        var said = new HashSet<int>();
        for (int s = stack.Count - 1; s >= 0 && !loops; s--)
        {
            var next = new Stack<int>();
            next.Push(stack[s]);
            while (next.Count > 0 && !loops)
            {
                int id = next.Pop();
                if (!byId.TryGetValue(id, out var node) || node.Conditions.Count > 0) continue;
                if (ReferenceEquals(node, jumping)) { loops = true; break; }
                if (node.Kind != DialogueNodeKind.Text || !said.Add(id)) continue;
                for (int c = node.Children.Count - 1; c >= 0; c--) next.Push(node.Children[c]);
            }
        }

        string Name(DialogueNodeDef line) => Clip(string.IsNullOrWhiteSpace(line.Text) ? "#" + line.Id : line.Text);
        var nearest = above;
        issues.Add(new(Severity.Warning, where,
            Loc.F(loops ? "validation.node.jumpLoops" : "validation.node.jumpReplays",
                  "tag", target.Tag ?? "", "target", Name(target), "above", Name(nearest)),
            loops ? "node.jumpLoops" : "node.jumpReplays"));
    }

    /// <summary>Whether a List variable's default reads as the list of values
    /// the editor writes - a JSON array.</summary>
    private static bool IsList(string value)
    {
        try { Newtonsoft.Json.Linq.JArray.Parse(value); return true; }
        catch (Newtonsoft.Json.JsonException) { return false; }
    }

    /// <summary>A line as a warning quotes it: its first words.</summary>
    private static string Clip(string text)
    {
        string one = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return one.Length <= 40 ? one : one.Substring(0, 39).TrimEnd() + "…";
    }

    /// <summary>
    /// Validates one <see cref="NodeConditionDef"/>. Checks the type is
    /// known and that the params look reasonable for it (referenced
    /// variables exist, etc.). Unknown types are errors so a typo can't
    /// silently produce a no-op condition at runtime.
    /// </summary>
    /// <summary>Accepted <c>ListCount</c> comparison labels. Read off the schema
    /// so the validator can't drift from what the editor's dropdown offers.</summary>
    private static readonly string[] ListComparisons =
        ConditionSchemas.For(NodeConditionTypes.ListCount)
                        .First(s => s.Key == "comparison").FixedOptions;

    private static void ValidateNodeCondition(NodeConditionDef c, string whereParent,
        HashSet<string> packVarNames, List<ValidationIssue> issues,
        ConditionContext context = ConditionContext.Polled)
    {
        var cWhere = $"{whereParent}.{c.Type}";
        if (string.IsNullOrEmpty(c.Type))
        {
            issues.Add(new(Severity.Error, cWhere, Loc.T("validation.condition.typeMissing"), "condition.typeMissing"));
            return;
        }
        // AND/OR groups carry nested children instead of params. They're not in
        // AllRecognized (they're not leaf types, and the Type combo excludes
        // them), so check them before the unknown-type guard and recurse —
        // otherwise a perfectly valid group reads as an unknown type, and its
        // children escape validation entirely.
        if (NodeConditionTypes.IsGroup(c.Type))
        {
            if (c.Conditions != null)
                foreach (var child in c.Conditions)
                    ValidateNodeCondition(child, cWhere, packVarNames, issues, context);
            return;
        }
        if (System.Array.IndexOf(NodeConditionTypes.AllRecognized, c.Type) < 0)
        {
            issues.Add(new(Severity.Error, cWhere, Loc.F("validation.condition.unknownType", "type", c.Type), "condition.unknownType"));
            return;
        }

        // A variable the condition reads, in the pack's store or the game's.
        void Known(string n, bool vanilla)
        {
            if (vanilla)
            {
                if (!VanillaGameVariables.Contains(n))
                    issues.Add(new(Severity.Warning, cWhere,
                        UnknownVanillaText(n), "condition.unknownVanillaVariable"));
            }
            else if (!IsTemplated(n) && !packVarNames.Contains(n))
                issues.Add(new(Severity.Warning, cWhere,
                    Loc.F("validation.condition.undeclaredVariable", "name", n), "condition.undeclaredVariable"));
        }
        bool IsVanilla(string key) => c.Params.TryGetValue(key, out var s) &&
                                      string.Equals(s, "vanilla", System.StringComparison.OrdinalIgnoreCase);

        switch (c.Type)
        {
            // The one variable check since 1.2.0, folded from the ten types
            // below. It had no case here until 1.8.0, so every variable
            // condition in every pack escaped these checks: a misspelled name
            // read the default without a word.
            case NodeConditionTypes.VariableCompare:
            {
                if (!c.Params.TryGetValue("name", out var n) || string.IsNullOrWhiteSpace(n))
                    issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.nameMissing"), "condition.paramNameMissing"));
                else
                    Known(n, IsVanilla("source"));

                // The runtime treats a comparison it does not know as not met.
                string how = c.Params.TryGetValue("comparison", out var cmp) && !string.IsNullOrEmpty(cmp) ? cmp : "equals";
                c.Params.TryGetValue("value", out var value);
                c.Params.TryGetValue("valueTo", out var valueTo);
                bool between = how == Shared.VarChange.Between;
                if (System.Array.IndexOf(VariableMerge.Comparisons, how) < 0)
                    issues.Add(new(Severity.Error, cWhere,
                        Loc.F("validation.condition.unknownComparison", "comparison", how, "options", string.Join(", ", VariableMerge.Comparisons)),
                        "condition.unknownComparison"));
                // Between needs one end at least, and an end is a number (2.0.0).
                else if (between && string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(valueTo))
                    issues.Add(new(Severity.Warning, cWhere, Loc.T("validation.condition.valueMissing"), "condition.paramValueMissing"));
                else if (between && (VariableChecks.NotANumber(value) ?? VariableChecks.NotANumber(valueTo)) is { } odd)
                    issues.Add(new(Severity.Warning, cWhere, Loc.F("validation.condition.betweenNotNumber", "value", odd), "condition.betweenNotNumber"));
                // Equal to nothing is a fair question of a text; more or less
                // than nothing is not.
                else if (!between && how != "equals" && string.IsNullOrWhiteSpace(value))
                    issues.Add(new(Severity.Warning, cWhere, Loc.T("validation.condition.valueMissing"), "condition.paramValueMissing"));

                // A $name in the value reads a variable as well, from the store
                // valueSource names - through the runtime's own parser.
                foreach (var said in new[] { value, between ? valueTo : null })
                {
                    if (string.IsNullOrEmpty(said) || IsTemplated(said)) continue;
                    bool valueVanilla = IsVanilla("valueSource");
                    SMSModForge.Shared.VarText.Resolve(said, read => { Known(read, valueVanilla); return ""; });
                }
                break;
            }
            case NodeConditionTypes.VariableEquals:
            case NodeConditionTypes.VariableGreaterThan:
            case NodeConditionTypes.VariableLessThan:
            case NodeConditionTypes.VariableGreaterOrEqual:
            case NodeConditionTypes.VariableLessOrEqual:
            case NodeConditionTypes.VariableExists:
            {
                if (!c.Params.TryGetValue("name", out var n) || string.IsNullOrWhiteSpace(n))
                    issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.nameMissing"), "condition.paramNameMissing"));
                else
                    Known(n, IsVanilla("source"));
                if (c.Type != NodeConditionTypes.VariableExists &&
                    (!c.Params.ContainsKey("value") || string.IsNullOrWhiteSpace(c.Params["value"])))
                    issues.Add(new(Severity.Warning, cWhere, Loc.T("validation.condition.valueMissing"), "condition.paramValueMissing"));
                break;
            }
            case NodeConditionTypes.GameVariableEquals:
                if (!c.Params.ContainsKey("name")) issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.nameMissing"), "condition.paramNameMissing"));
                if (!c.Params.ContainsKey("value")) issues.Add(new(Severity.Warning, cWhere, Loc.T("validation.param.valueMissing"), "condition.paramValueMissing"));
                break;
            case NodeConditionTypes.LevelActive:
                if (!c.Params.ContainsKey("level")) issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.levelMissing"), "condition.paramLevelMissing"));
                break;
            case NodeConditionTypes.InputKey:
            {
                if (!c.Params.TryGetValue("key", out var ikey) || string.IsNullOrWhiteSpace(ikey))
                    issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.keyMissing"), "input.keyMissing"));
                else if (!InputKeys.IsKnown(ikey))
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.F("validation.input.unknownKey", "key", ikey),
                        "input.unknownKey"));

                string phase = c.Params.TryGetValue("phase", out var ph) ? ph : "";
                if (phase.Length > 0 && !InputPhases.All.Contains(phase))
                    issues.Add(new(Severity.Error, cWhere,
                        Loc.F("validation.input.badPhase", "phase", phase), "input.badPhase"));
                // An edge on a node's own conditions is this condition's one real
                // trap: GC2 checks those once, when it reaches the node, so "was it
                // pressed in that exact instant" is a coin flip the author will
                // read as the condition being broken.
                else if (context == ConditionContext.OneShot && InputPhases.IsEdge(phase))
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.F("validation.input.edgeInOneShot", "phase", phase),
                        "input.edgeInOneShot"));
                break;
            }
            case NodeConditionTypes.GameObjectActive:
                // 'target' is canonical. 'path' is the spelling from before the
                // category row and the runtime still reads it, so a pack that
                // predates the change is complete as it stands.
                if (!c.Params.ContainsKey("target") && !c.Params.ContainsKey("path"))
                    issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.targetMissing"), "condition.paramTargetMissing"));
                break;
            case NodeConditionTypes.VariableStartsWith:
            {
                bool vanillaPfx = c.Params.TryGetValue("source", out var psrc) &&
                                  string.Equals(psrc, "vanilla", System.StringComparison.OrdinalIgnoreCase);
                if (!c.Params.TryGetValue("name", out var pn) || string.IsNullOrWhiteSpace(pn))
                    issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.nameMissing"), "condition.paramNameMissing"));
                else if (vanillaPfx)
                {
                    if (!VanillaGameVariables.Contains(pn))
                        issues.Add(new(Severity.Warning, cWhere,
                            UnknownVanillaText(pn), "condition.unknownVanillaVariable"));
                }
                else if (!IsTemplated(pn) && !packVarNames.Contains(pn))
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.F("validation.condition.undeclaredVariable", "name", pn), "condition.undeclaredVariable"));

                // An empty prefix would match everything, so the runtime refuses
                // it; that's almost always a half-filled row rather than intent.
                if (!c.Params.TryGetValue("value", out var pv) || string.IsNullOrEmpty(pv))
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.T("validation.condition.emptyPrefix"), "condition.emptyPrefix"));
                break;
            }
            case NodeConditionTypes.ListContains:
            case NodeConditionTypes.ListCount:
            {
                if (!c.Params.TryGetValue("list", out var ln) || string.IsNullOrWhiteSpace(ln))
                    issues.Add(new(Severity.Error, cWhere, Loc.T("validation.param.listMissing"), "condition.paramListMissing"));
                else if (!IsTemplated(ln) && !packVarNames.Contains(ln))
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.F("validation.condition.undeclaredListVariable", "name", ln), "condition.undeclaredListVariable"));

                if (c.Type == NodeConditionTypes.ListContains)
                {
                    if (!c.Params.TryGetValue("value", out var lv) || string.IsNullOrEmpty(lv))
                        issues.Add(new(Severity.Warning, cWhere,
                            Loc.T("validation.condition.emptyListValue"), "condition.emptyListValue"));
                }
                else
                {
                    if (!c.Params.TryGetValue("value", out var cv) ||
                        !float.TryParse(cv, System.Globalization.NumberStyles.Float,
                                        System.Globalization.CultureInfo.InvariantCulture, out _))
                        issues.Add(new(Severity.Error, cWhere, Loc.T("validation.condition.valueNotNumber"), "condition.valueNotNumber"));

                    // Unknown comparison silently falls back to "equals" at
                    // runtime, which is a quiet wrong answer — flag the typo.
                    if (c.Params.TryGetValue("comparison", out var cmp) && !string.IsNullOrEmpty(cmp) &&
                        System.Array.IndexOf(ListComparisons, cmp) < 0)
                        issues.Add(new(Severity.Error, cWhere,
                            Loc.F("validation.condition.unknownComparison", "comparison", cmp, "options", string.Join(", ", ListComparisons)), "condition.unknownComparison"));
                }
                break;
            }
            case NodeConditionTypes.Timer:
            {
                // Only an integration rule has a "fired" event to restart the
                // interval on. Anywhere else the timer elapses once and then
                // stays permanently true — silently a no-op, so flag it.
                if (context != ConditionContext.Rule)
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.T("validation.condition.timerOutsideRule"), "condition.timerOutsideRule"));

                bool randomized = c.Params.TryGetValue("randomize", out var rz) &&
                                  string.Equals(rz, "true", System.StringComparison.OrdinalIgnoreCase);
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var num = System.Globalization.NumberStyles.Float;

                if (randomized)
                {
                    bool okMin = c.Params.TryGetValue("minSeconds", out var mn) &&
                                 float.TryParse(mn, num, inv, out var mnV) && mnV >= 0;
                    bool okMax = c.Params.TryGetValue("maxSeconds", out var mx) &&
                                 float.TryParse(mx, num, inv, out var mxV) && mxV >= 0;
                    if (!okMin) issues.Add(new(Severity.Error, cWhere,
                        Loc.T("validation.condition.timerMinNotNumber"), "condition.timerMinNotNumber"));
                    if (!okMax) issues.Add(new(Severity.Error, cWhere,
                        Loc.T("validation.condition.timerMaxNotNumber"), "condition.timerMaxNotNumber"));
                    if (okMin && okMax &&
                        float.TryParse(c.Params["minSeconds"], num, inv, out var a) &&
                        float.TryParse(c.Params["maxSeconds"], num, inv, out var b) && b < a)
                        issues.Add(new(Severity.Warning, cWhere,
                            Loc.F("validation.condition.timerMaxBelowMin", "max", b, "min", a), "condition.timerMaxBelowMin"));
                }
                else if (!c.Params.TryGetValue("seconds", out var sec) ||
                         !float.TryParse(sec, num, inv, out var secV) || secV < 0)
                {
                    issues.Add(new(Severity.Error, cWhere, Loc.T("validation.condition.timerSecondsNotNumber"), "condition.timerSecondsNotNumber"));
                }
                break;
            }
            case NodeConditionTypes.Random:
                // Fine in a one-shot host (node conditions, level hooks) — it's
                // rolled exactly once there. In a polled host it re-rolls every
                // frame, so the authored chance is meaningless: flag those.
                if (context == ConditionContext.Polled)
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.T("validation.condition.randomPerFrame"), "condition.randomPerFrame"));
                if (!c.Params.TryGetValue("chance", out var ch) ||
                    !float.TryParse(ch, System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out var chV) ||
                    chV < 0f || chV > 1f)
                    issues.Add(new(Severity.Warning, cWhere, Loc.T("validation.condition.chanceRange"), "condition.chanceRange"));
                break;
            case NodeConditionTypes.DailyChance:
                if (!c.Params.TryGetValue("chance", out var dch) ||
                    !float.TryParse(dch, System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out var dchV) ||
                    dchV < 0f || dchV > 100f)
                    issues.Add(new(Severity.Warning, cWhere,
                        Loc.T("validation.condition.dailyChanceRange"), "condition.dailyChanceRange"));
                break;
        }
    }

    /// <summary>Validates one <see cref="NodeActionDef"/>. Mirror of <see cref="ValidateNodeCondition"/>.</summary>
    private static void ValidateNodeAction(NodeActionDef a, string whereParent,
        HashSet<string> packVarNames, HashSet<string> actorKeysInPack, List<ValidationIssue> issues)
    {
        var aWhere = $"{whereParent}.{a.Type}";
        if (string.IsNullOrEmpty(a.Type))
        {
            issues.Add(new(Severity.Error, aWhere, Loc.T("validation.action.typeMissing"), "action.typeMissing"));
            return;
        }
        // A vanilla step is known but not offered: it is placed by seeding a
        // vanilla extension, never by an author, so it is missing from All on
        // purpose and must not read as a typo here.
        if (a.Type == NodeActionTypes.VanillaStep) return;

        for (int i = 0; i < a.OnlyIf.Count; i++)
            ValidateNodeCondition(a.OnlyIf[i], $"{aWhere}.onlyIf[{i}]", packVarNames, issues, ConditionContext.OneShot);

        if (System.Array.IndexOf(NodeActionTypes.All, a.Type) < 0)
        {
            issues.Add(new(Severity.Error, aWhere, Loc.F("validation.action.unknownType", "type", a.Type), "action.unknownType"));
            return;
        }

        switch (a.Type)
        {
            case NodeActionTypes.DiceRoll:
                {
                    if (a.Branches == null || a.Branches.Count < 2)
                    {
                        issues.Add(new(Severity.Error, aWhere,
                            Loc.T("validation.action.diceTooFewBranches"), "action.diceTooFewBranches"));
                        break;
                    }
                    int total = 0;
                    for (int i = 0; i < a.Branches.Count; i++)
                    {
                        var b = a.Branches[i];
                        if (b.Chance < 1)
                            issues.Add(new(Severity.Error, aWhere,
                                Loc.F("validation.action.diceBranchChanceLow", "branch", i + 1), "action.diceBranchChanceLow"));
                        total += b.Chance;
                        if (b.Action == null)
                            issues.Add(new(Severity.Error, aWhere,
                                Loc.F("validation.action.diceBranchNoAction", "branch", i + 1), "action.diceBranchNoAction"));
                        else
                            // 0-based, like actionsOnStart[i] and the rest. The
                            // message above stays 1-based because that one is read
                            // by a person.
                            ValidateNodeAction(b.Action, $"{aWhere}.branch[{i}]",
                                               packVarNames, actorKeysInPack, issues);
                    }
                    if (total != 100)
                        issues.Add(new(Severity.Error, aWhere,
                            Loc.F("validation.action.diceChancesWrongTotal", "total", total), "action.diceChancesWrongTotal"));
                    break;
                }
            case NodeActionTypes.SetVariable:
            case NodeActionTypes.IncrementVariable:
            case NodeActionTypes.ChangeVariable:
                bool varVanilla = a.Params.TryGetValue("source", out var aSrc) &&
                                  string.Equals(aSrc, "vanilla", System.StringComparison.OrdinalIgnoreCase);
                if (!a.Params.TryGetValue("name", out var n) || string.IsNullOrWhiteSpace(n))
                    issues.Add(new(Severity.Error, aWhere, Loc.T("validation.param.nameMissing"), "action.paramNameMissing"));
                else if (varVanilla)
                {
                    if (!VanillaGameVariables.Contains(n))
                        issues.Add(new(Severity.Warning, aWhere,
                            UnknownVanillaText(n), "action.unknownVanillaVariable"));
                }
                else if (!IsTemplated(n) && !packVarNames.Contains(n))
                    issues.Add(new(Severity.Warning, aWhere,
                        Loc.F("validation.action.undeclaredVariable", "name", n), "action.undeclaredVariable"));
                // An explicit empty value is legitimate — it clears the variable.
                // Only a wholly ABSENT key reads as an unfilled row.
                if (a.Type == NodeActionTypes.SetVariable && !a.Params.ContainsKey("value"))
                    issues.Add(new(Severity.Warning, aWhere,
                        Loc.T("validation.action.valueMissing"), "action.paramValueMissing"));
                if (a.Type == NodeActionTypes.IncrementVariable && !a.Params.ContainsKey("delta"))
                    issues.Add(new(Severity.Warning, aWhere, Loc.T("validation.param.deltaMissing"), "action.paramDeltaMissing"));
                break;
            case NodeActionTypes.LeaveBust:
                if (!a.Params.TryGetValue("actor", out var act) || string.IsNullOrWhiteSpace(act))
                    issues.Add(new(Severity.Error, aWhere, Loc.T("validation.param.actorMissing"), "action.paramActorMissing"));
                else if (!actorKeysInPack.Contains(act))
                    issues.Add(new(Severity.Warning, aWhere,
                        Loc.F("validation.action.unknownActor", "actor", act), "action.unknownActor"));
                break;
            case NodeActionTypes.SetGameObjectActive:
                // Unified Set-Active uses 'target' (+ 'kind'); 'path' is the
                // legacy param, still accepted for pre-unify packs.
                if (!a.Params.ContainsKey("target") && !a.Params.ContainsKey("path"))
                    issues.Add(new(Severity.Error, aWhere, Loc.T("validation.param.targetMissing"), "action.paramTargetMissing"));
                if (!a.Params.ContainsKey("active")) issues.Add(new(Severity.Warning, aWhere, Loc.T("validation.param.activeMissing"), "action.paramActiveMissing"));
                break;
            case NodeActionTypes.Animate:
                string whom = a.Params.TryGetValue("target", out var it) ? it : a.Params.TryGetValue("path", out var older) ? older : "";
                if (string.IsNullOrWhiteSpace(whom))
                    issues.Add(new(Severity.Error, aWhere, Loc.T("validation.param.targetMissing"), "action.paramTargetMissing"));
                else if (a.Params.TryGetValue("kind", out var kind) && kind == Shared.ObjectMoves.CharacterKind
                         && !IsTemplated(whom) && !VariableValues.IsBuilt(whom) && !actorKeysInPack.Contains(whom))
                    issues.Add(new(Severity.Warning, aWhere, Loc.F("validation.action.unknownActor", "actor", whom), "action.unknownActor"));
                if (a.Params.TryGetValue(Shared.ObjectMoves.MoveParam, out var anim) && anim is Shared.ObjectMoves.Tint or Shared.ObjectMoves.Flash
                    && a.Params.TryGetValue(Shared.ObjectMoves.ColorParam, out var colour) && !string.IsNullOrWhiteSpace(colour)
                    && !VariableValues.IsBuilt(colour) && !Shared.ObjectMoves.Colour(colour, out _, out _, out _))
                    issues.Add(new(Severity.Warning, aWhere, Loc.F("validation.action.notAColour", "value", colour), "action.notAColour"));
                break;
            case NodeActionTypes.EmitSignal:
                if (!a.Params.ContainsKey("signal")) issues.Add(new(Severity.Error, aWhere, Loc.T("validation.param.signalMissing"), "action.paramSignalMissing"));
                break;
            case NodeActionTypes.Music:
                if ((!a.Params.TryGetValue(Shared.MusicDo.DoParam, out var does) || does == Shared.MusicDo.Switch)
                    && (!a.Params.TryGetValue(Shared.MusicDo.TrackParam, out var track) || string.IsNullOrWhiteSpace(track)))
                    issues.Add(new(Severity.Error, aWhere, Loc.T("validation.action.musicNoTrack"), "action.paramMusicMissing"));
                break;
            case NodeActionTypes.Wait:
                if (!a.Params.TryGetValue("seconds", out var s) ||
                    !float.TryParse(s, System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out var sv) ||
                    sv < 0f)
                    issues.Add(new(Severity.Error, aWhere, Loc.T("validation.action.secondsNotNumber"), "action.secondsNotNumber"));
                break;
        }
    }

    /// <summary>
    /// True when a name carries a <c>{placeholder}</c> — a parameterized rule's
    /// per-value substitution (see <see cref="UpdateRuleDef.ForEach"/>). The real
    /// name only exists at runtime, so "is this variable declared?" can't be
    /// answered here and the check is skipped rather than reported as a miss.
    /// </summary>
    private static bool IsTemplated(string name)
        => !string.IsNullOrEmpty(name) && name.IndexOf('{') >= 0 && name.IndexOf('}') > name.IndexOf('{');

    /// <summary>
    /// What Validate says about a game variable it does not know. A name the
    /// game has with other capitals gets told so (1.9.0): the game tells
    /// capitals apart, so <c>Mei-Corrupted</c> reaches nothing, and an author
    /// reading only "isn't in the catalog" would look for a typo that is not
    /// there.
    /// </summary>
    internal static string UnknownVanillaText(string name)
    {
        string spelled = VanillaGameVariables.SpelledOtherwise(name);
        return spelled.Length > 0
            ? Loc.F("validation.vanillaVariableCapitals", "name", name, "game", spelled)
            : Loc.F("validation.unknownVanillaVariable", "name", name);
    }

    /// <summary>
    /// Every NPC placement in a GameObject tree, paired with the slash path of
    /// the node it hangs under — placements live wherever they're nested, so
    /// per-level checks (unknown NPC key, colliding names) walk the hierarchy.
    /// </summary>
    private static void CollectPlacements(List<GameObjectDef> nodes, string prefix,
        List<(NpcPlacementDef Placement, string Path)> into)
    {
        if (nodes == null) return;
        foreach (var n in nodes)
        {
            string name = string.IsNullOrWhiteSpace(n.Name) ? "(unnamed)" : n.Name;
            string path = string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
            foreach (var pl in n.Npcs)
            {
                into.Add((pl, path));
                // An NPC's own children are GameObjects that may host NPCs too.
                string plName = string.IsNullOrWhiteSpace(pl.Name) ? pl.Npc : pl.Name;
                CollectPlacements(pl.Children, path + "/" + plName, into);
            }
            CollectPlacements(n.Children, path, into);
        }
    }

    /// <summary>
    /// Shared check for a single <see cref="NavigatorButtonDef"/> target. The
    /// per-place and per-vanilla-extension paths in <see cref="Validate"/>
    /// both go through this method so the rules stay in sync.
    /// </summary>
    private static void ValidateNavigatorButton(NavigatorButtonDef btn, string whereParent,
        HashSet<string> placeKeysInPack, List<ValidationIssue> issues)
    {
        var bWhere = $"{whereParent}.navigatorButtons[→{btn.Target}]";

        if (!PlaceTargetRef.TryParse(btn.Target, out var tref))
        {
            issues.Add(new(Severity.Error, bWhere,
                Loc.F("validation.nav.targetMalformed", "target", btn.Target), "nav.targetMalformed"));
            return;
        }

        switch (tref.Kind)
        {
            case PlaceTargetKind.Vanilla:
                if (VanillaPlaces.FindByGoName(tref.Key) == null)
                    issues.Add(new(Severity.Warning, bWhere,
                        Loc.F("validation.unknownVanillaLevel", "level", tref.Key), "nav.unknownVanillaLevel"));
                break;
            case PlaceTargetKind.Self:
                if (!placeKeysInPack.Contains(tref.Key))
                    issues.Add(new(Severity.Error, bWhere,
                        Loc.F("validation.map.selfTargetMissing", "key", tref.Key), "nav.selfTargetMissing"));
                break;
            case PlaceTargetKind.Pack:
                // We can't verify a cross-pack reference at author time;
                // surface it as info so the user knows the dependency is implicit.
                issues.Add(new(Severity.Info, bWhere,
                    Loc.F("validation.nav.crossPackTarget", "target", tref.PackId + "." + tref.Key), "nav.crossPackTarget"));
                break;
        }
    }

    /// <summary>Flag a parallax strength outside the range the game itself uses.
    /// Vanilla's 221 ParallaxMouseEffect instances span 0 to 1.5, so that is the
    /// band — anything past it is not wrong, just far outside anything shipped.</summary>
    private static void CheckParallax(float strength, string where, List<ValidationIssue> issues)
    {
        if (strength < 0f || strength > 1.5f)
            issues.Add(new(Severity.Warning, where,
                Loc.F("validation.place.parallaxRange", "value", strength), "place.parallaxRange"));
    }

    /// <summary>
    /// Like <see cref="CheckFile"/>, but an empty path is a choice rather than
    /// an omission — used for the mask fields, where blank means "this sprite
    /// does not jiggle" and the runtime binds a fully transparent mask. A path
    /// that IS set still has to resolve, because that is a typo either way.
    /// </summary>
    private static void CheckOptionalFile(string packRoot, string relPath, string where, List<ValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(relPath)) return;
        CheckFile(packRoot, relPath, where, issues);
    }

    /// <summary>
    /// The faces one character's busts carry art for: the four every bust is
    /// built with, plus any the pack declared of its own.
    /// <para/>
    /// Kept in step with what the runtime loads (see <c>BustFactory.FacesOf</c>)
    /// and with what the editor shows under the prefix box. An entry mapping to
    /// an empty name is not a face - that is how every pack spells
    /// <c>neutral</c>, which means no face at all.
    /// </summary>
    private static IEnumerable<string> FacesOf(CharacterDef character)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in ExpressionSpec.Names)
            if (seen.Add(name)) yield return name;

        foreach (var e in character.Expressions)
        {
            // An empty child name is not a face. That is how every pack spells
            // <c>neutral</c> - it means no expression showing, the bust's own
            // face - and reading it as one had the validator asking every pack
            // character for a neutral.png that was never supposed to exist.
            if (string.IsNullOrEmpty(e.ExpressionGoName)) continue;
            if (seen.Add(e.ExpressionGoName)) yield return e.ExpressionGoName;
        }
    }

    /// <summary>Whether a full path is inside the pack's folder.</summary>
    private static bool Inside(string fullPath, string packRoot)
    {
        if (string.IsNullOrWhiteSpace(packRoot)) return false;
        try
        {
            string root = Path.GetFullPath(packRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                          + Path.DirectorySeparatorChar;
            return Path.GetFullPath(fullPath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// A part borrowed from one of the game's busts (<see cref="Shared.GameArt"/>): the
    /// game has to have that bust, or the part is left empty in game.
    /// </summary>
    private static void CheckBorrowed(string field, string where, List<ValidationIssue> issues)
    {
        string? bust = Shared.GameArt.BustOf(field);
        if (!string.IsNullOrEmpty(bust) && VanillaBusts.FindByGoName(bust) != null) return;
        issues.Add(new(Severity.Error, where, Loc.F("validation.outfit.borrowsUnknownBust", "bust", bust ?? ""),
                       "outfit.borrowsUnknownBust"));
    }

    private static void CheckFile(string packRoot, string relPath, string where, List<ValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(relPath))
        {
            issues.Add(new(Severity.Warning, where, Loc.T("validation.art.emptyPath"), "art.emptyPath"));
            return;
        }
        // A pack that has never been saved has no folder to resolve against, so
        // there is nothing to check the file against yet. Previously this threw
        // out of Path.Combine and took the whole validation pass with it —
        // reachable simply by typing a sprite path before the first save.
        // A full path on the author's machine. Path.Combine hands a full path
        // back unchanged, so this used to be checked against the author's own
        // disk - where it is - and pass, while players, who get only the
        // pack's files, had nothing there: a wallpaper pasted in this way was
        // skipped in the game and its button never appeared (2026-09-27).
        if (Shared.PackPaths.IsFullPath(relPath))
        {
            bool inPack = Inside(relPath, packRoot);
            issues.Add(new(Severity.Warning, where,
                           Loc.F(inPack ? "validation.art.fullPathInPack" : "validation.art.fullPathOutsidePack", "path", relPath),
                           inPack ? "art.fullPathInPack" : "art.fullPathOutsidePack"));
            return;
        }

        if (string.IsNullOrWhiteSpace(packRoot)) return;

        var abs = Path.Combine(packRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(abs))
            issues.Add(new(Severity.Warning, where, Loc.F("validation.art.fileNotFound", "path", abs), "art.fileNotFound"));
    }
}
