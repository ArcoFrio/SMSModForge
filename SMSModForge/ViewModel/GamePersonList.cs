using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>What the pack does to one of the game's people: the object of its room, on a vanilla place of the pack's.</summary>
public sealed class ChangedPerson : ObservableObject
{
    internal ChangedPerson(string id, GameObjectViewModel there) { Id = id; There = there; }

    public string Id { get; }
    public GameObjectViewModel There { get; }

    protected override bool TouchesPack(string? name) => false;
}

/// <summary>One of the game's people in the NPCs tab's list.</summary>
public sealed class GamePersonRow : GameRow
{
    internal GamePersonRow(GamePeople.Person game) : base(game.Id, game.Path, game.Name, RoomOf(game.Level)) => Game = game;

    public GamePeople.Person Game { get; }

    /// <summary>The object it stands under, which tells one "NPC (2)" of a room from another.</summary>
    public override string Note => Game.Under;

    /// <summary>When it is there.</summary>
    public string When => Game.Groups > 1 ? Loc.F("npcs.game.when.group", "count", Game.Groups)
                        : Loc.T(Game.On ? "npcs.game.when.always" : "npcs.game.when.off");

    /// <summary>What it is drawn with: the pack's picture once it has one, else the game's.</summary>
    public string PictureFile
    {
        get
        {
            string own = (ChangeRecord as ChangedPerson)?.There.Sprite ?? "";
            if (!string.IsNullOrWhiteSpace(own) && PackRepository.ActivePackRoot is { Length: > 0 } root
                && System.IO.Path.Combine(root, own.Replace('/', System.IO.Path.DirectorySeparatorChar)) is var file && File.Exists(file)) return file;
            return Game.Art;
        }
    }

    protected override void ChangeSet() => OnPropertyChanged(nameof(PictureFile));

    private static string RoomOf(string level) => VanillaPlaces.FindByGoName(level)?.DisplayName ?? level;
}

/// <summary>The game's own people in the NPCs tab, under the pack's (2.0.0): <see cref="GameList{TRow,TRecord}"/>. What changes one
/// is its object in its room, on the Places tab, so a click on any shows its card, whose button leads there.</summary>
public sealed class GamePersonList : GameList<GamePersonRow, ChangedPerson>
{
    public GamePersonList(Func<IEnumerable<VanillaPlaceExtensionViewModel>> rooms, Action<GamePersonRow> open, Action showing)
        : base(() => ChangedIn(rooms()), _ => { }, open, showing) { }

    protected override bool AlwaysCard => true;

    private static IEnumerable<ChangedPerson> ChangedIn(IEnumerable<VanillaPlaceExtensionViewModel> rooms)
    {
        var byRoom = GamePeople.All.ToLookup(p => "vanilla:" + p.Level, StringComparer.OrdinalIgnoreCase);
        foreach (var room in rooms)
            foreach (var person in byRoom[room.Source ?? ""])
                if (Find(room.GameObjects, person.Path) is { HasVanillaChange: true } there) yield return new ChangedPerson(person.Id, there);
    }

    /// <summary>The object at a path of names below a room.</summary>
    internal static GameObjectViewModel? Find(IEnumerable<GameObjectViewModel> under, string path)
    {
        GameObjectViewModel? at = null;
        foreach (string name in path.Split('/'))
        {
            at = under.FirstOrDefault(o => o.Bind && string.Equals(o.Name, name, StringComparison.Ordinal));
            if (at == null) return null;
            under = at.Children;
        }
        return at;
    }

    protected override IEnumerable<GamePersonRow> MakeRows() => GamePeople.All.Select(p => new GamePersonRow(p));
    protected override string? IdChangedBy(ChangedPerson change) => change.Id;
    protected override string NameOf(ChangedPerson change) => change.There.Name;

    /// <summary>"changed: picture, blink", or that it is.</summary>
    protected override string ChangedBy(ChangedPerson change)
    {
        var what = new List<string>();
        var o = change.There.Model;
        if (o.GivesPicture) what.Add(Loc.T("npcs.game.changed.picture"));
        if (o.GivesMovement) what.Add(Loc.T("npcs.game.changed.movement"));
        if (o.GivesBlink) what.Add(Loc.T("npcs.game.changed.blink"));
        return what.Count == 0 ? Loc.T("npcs.game.changed") : Loc.F("npcs.game.changed.what", "what", string.Join(", ", what));
    }

    protected override string HeadingKey => "npcs.game.heading";
}
