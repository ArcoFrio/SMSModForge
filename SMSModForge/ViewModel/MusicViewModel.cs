using System;
using System.Globalization;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Shared;

namespace SMSModForge.ViewModel;

/// <summary>
/// INPC wrapper around a <see cref="MusicDef"/> for the Music tab.
/// The loop / volume overrides are exposed as plain strings so the
/// UI can leave them empty (= use the cloned Beach template's
/// defaults) without forcing a numeric edit.
/// </summary>
public sealed class MusicViewModel : ObservableObject, IDerivesKey
{
    public MusicDef Model { get; }

    public MusicViewModel(MusicDef model) { Model = model; }

    // ── Runtime name, derived ──────────────────────────────────────
    //
    // See DerivedKey for the rule. In short: a NEW track takes its key from
    // whatever is typed as the display name, editing the key stops that for
    // good, and one loaded from disk follows only while its key is still
    // its display name made into a name (or a duplicate's "_copy").

    private readonly DerivedKey _derivedKey = new();

    /// <summary>Whether the runtime name still follows the display name.</summary>
    public bool KeyIsDerived => _derivedKey.IsDerived;

    /// <summary>Start deriving the key. Called for one the author has just
    /// added, duplicated or pasted.</summary>
    public void DeriveKeyFromDisplayName(System.Func<System.Collections.Generic.IEnumerable<string>> siblingKeys)
        => _derivedKey.Follow(siblingKeys);


    public void WatchDisplayName(System.Func<System.Collections.Generic.IEnumerable<string>> siblingKeys)
        => _derivedKey.Watch(siblingKeys, Model.DisplayName);

    public string Key
    {
        get => Model.Key;
        set
        {
            if (Model.Key == value) return;
            Model.Key = value;
            // Typing a key is a decision, and it sticks.
            _derivedKey.Stop();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
        }
    }

    public string DisplayName
    {
        get => Model.DisplayName;
        set
        {
            if (Model.DisplayName == value) return;
            Model.DisplayName = value;
            if (_derivedKey.Next(value, Model.Key) is { } derived && derived != Model.Key)
            {
                Model.Key = derived;
                OnPropertyChanged(nameof(Key));
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
        }
    }

    /// <summary>
    /// The recording, as the author picked it. An edited track plays a file
    /// made from it when the pack is saved (<see cref="MusicDef.Edit"/>); this
    /// stays the recording, which is what there is to pick.
    /// </summary>
    public string AudioPath
    {
        get => Model.Edit?.Source is { Length: > 0 } source ? source : Model.AudioPath;
        set
        {
            value ??= "";
            if (AudioPath == value) return;
            if (Model.Edit is { } edit)
            {
                // A different recording: the cuts were moments in the old one,
                // while the effects still say what the author wants done.
                bool neverMade = string.Equals(Model.AudioPath, edit.Source, System.StringComparison.OrdinalIgnoreCase);
                edit.Source = value;
                edit.Files = null;
                edit.Rendered = null;
                if (neverMade) Model.AudioPath = value;
                if (!edit.ChangesAnything)
                {
                    Model.Edit = null;
                    Model.AudioPath = value;
                }
            }
            else Model.AudioPath = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Loop override exposed as a tri-state through a string —
    /// empty = inherit from the Beach template (which loops),
    /// <c>true</c> / <c>false</c> = explicit override.
    /// </summary>
    public string LoopText
    {
        get => Model.Loop.HasValue ? Model.Loop.Value.ToString().ToLowerInvariant() : "";
        set
        {
            string s = (value ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) Model.Loop = null;
            else if (s == "true" || s == "1" || s == "yes") Model.Loop = true;
            else if (s == "false" || s == "0" || s == "no") Model.Loop = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Loops));
        }
    }

    /// <summary>
    /// The track's volume against the game's own level for a track: 1.0 is
    /// that level - the 0.5 of the game's Beach track, which every pack track
    /// is copied from - and what the box shows when the pack leaves it; 0 is
    /// silence and 5 five times as loud (the author, 1.7.0). The pack stores
    /// the AudioSource's own volume, half of what is shown - see
    /// <see cref="SMSModForge.Model.GameLoudness.MusicStored"/>.
    /// </summary>
    // Raw text backing so a mid-edit "0." / "0.0" isn't reformatted back to "0"
    // before you can type the fraction (see SfxViewModel.DefaultVolumeText).
    private string? _volumeText;
    public string VolumeText
    {
        get => _volumeText ??= SMSModForge.Model.GameLoudness.VolumeText(VolumeValue);
        set
        {
            _volumeText = value ?? "";
            if (SMSModForge.Model.GameLoudness.TryReadVolume(_volumeText, out float shown))
            {
                Model.Volume = VolumeStored(shown);
                OnPropertyChanged(nameof(VolumeValue));
            }
            OnPropertyChanged();
        }
    }

    /// <summary>The same volume for the slider beside the box.</summary>
    public double VolumeValue
    {
        get => ChangesGame ? Model.Volume ?? 1 : SMSModForge.Model.GameLoudness.MusicShown(Model.Volume);
        set
        {
            Model.Volume = VolumeStored(System.Math.Round(value, 2));
            _volumeText = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumeText));
        }
    }

    /// <summary>One that changes the game's keeps the number itself, times the game's own; a track of the pack's keeps its
    /// AudioSource's volume.</summary>
    private float? VolumeStored(double shown)
        => ChangesGame ? SMSModForge.Model.GameLoudness.SfxStored(shown) : SMSModForge.Model.GameLoudness.MusicStored(shown);

    public string VolumeTip => Loc.T(ChangesGame ? "music.game.volume.tip" : "music.01BlankInherit.tip");

    public string Display => ListNames.Of(DisplayName, Key);

    // ── One that changes the game's (2.0.0) ───────────────────────────

    public bool ChangesGame => Model.Changes != null;

    public string ChangedName => Model.Changes ?? "";

    /// <summary>Its recording and how long it is, or every song it picks from.</summary>
    public string ChangedAbout => GameTrackRow.AboutOf(Model.Changes);

    /// <summary>The track has one recording, so a part of it can be marked; the game's Music picks one of six each time.</summary>
    public bool HasOneSong => VanillaMusic.SongsOf(Model.Changes).Count == 1;

    /// <summary>Said where the strip would be, of a track that picks among songs.</summary>
    public bool SaysNoLoopPart => ChangesGame && !HasOneSong;

    /// <summary>Times as fast as the game has it, 0.5 to 2. Higher as it is faster: the game's player has the one dial.</summary>
    public double Speed
    {
        get => Model.Speed ?? 1;
        set
        {
            double s = Math.Round(MusicPlay.TrackSpeed(value), 2);
            if (Math.Abs(s - Speed) < 1e-9) return;
            Model.Speed = Math.Abs(s - 1) < 1e-9 ? null : s;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SpeedText));
        }
    }

    public string SpeedText => Speed == 1 ? Loc.T("music.game.asTheGame") : Speed.ToString("0.##", CultureInfo.CurrentCulture) + "×";

    /// <summary>It is a track of the pack's own from now on: another already changes that one.</summary>
    internal void LetGoOfTheGames()
    {
        double shown = VolumeValue;
        Model.Changes = null;
        Model.Volume = VolumeStored(shown);
        Model.Speed = null;
        Model.LoopFrom = Model.LoopTo = null;   // moments in the game's recording
        _volumeText = null;
        OnPropertyChanged("");
    }

    // ── How it plays in the game (2026-12-08) ─────────────────────────

    /// <summary>
    /// Whether the track starts again when it ends: a box, where it was a word typed in a box. A pack that
    /// leaves it unset loops, as the game's track it is copied from does; ticking it again after unticking
    /// puts it back to unset rather than writing a <c>true</c> the pack never had.
    /// </summary>
    public bool Loops
    {
        get => Model.Loop != false;
        set
        {
            if (value == Loops) return;
            Model.Loop = value ? null : false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LoopText));
        }
    }

    /// <summary>
    /// The game's track that plays this one instead, wherever the game plays it - its own places, scenes and
    /// buttons - or "" for none. A null from the list is ignored: a box whose list is being rebuilt gives one,
    /// and it is not the author's choice (see the warmed pages' dropdowns).
    /// </summary>
    public string Replaces
    {
        get => Model.Replaces ?? "";
        set
        {
            if (value == null) return;
            string? now = value.Length == 0 ? null : value;
            if (Model.Replaces == now) return;
            Model.Replaces = now;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ReplacesNote));
            OnPropertyChanged(nameof(HasReplaces));
        }
    }

    /// <summary>Whether it plays in place of one of the game's tracks.</summary>
    public bool HasReplaces => Model.Replaces is { Length: > 0 };

    /// <summary>A line under the box saying what replacing means, or nothing when it replaces none.</summary>
    public string ReplacesNote => Model.Replaces is { Length: > 0 } track
        ? VanillaMusic.SongsOf(track) switch
          {
              { Count: 0 } => Loc.F("music.replaces.noteUnknown", "track", track),
              { Count: 1 } songs => Loc.F("music.replaces.note", "track", track, "song", songs[0]),
              var songs => Loc.F("music.replaces.noteRandom", "track", track, "count", songs.Count, "songs", string.Join(", ", songs)),
          }
        : "";

    /// <summary>Seconds it comes up over each time it starts, 0 to 10.</summary>
    public double FadeIn
    {
        get => Model.FadeIn ?? 0;
        set
        {
            double s = MusicPlay.FadeSeconds(value);
            if (Math.Abs(s - FadeIn) < 1e-9) return;
            Model.FadeIn = s > 0 ? s : null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FadeInText));
        }
    }

    /// <summary>Seconds the music before it goes down over when the pack switches to it, 0 to 10.</summary>
    public double FadeOut
    {
        get => Model.FadeOut ?? 0;
        set
        {
            double s = MusicPlay.FadeSeconds(value);
            if (Math.Abs(s - FadeOut) < 1e-9) return;
            Model.FadeOut = s > 0 ? s : null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FadeOutText));
        }
    }

    public string FadeInText => FadeText(FadeIn);
    public string FadeOutText => FadeText(FadeOut);

    private static string FadeText(double seconds) => seconds <= 0
        ? Loc.T("music.fade.atOnce")
        : Loc.F("sfxEdit.seconds", "n", seconds.ToString("0.0", CultureInfo.CurrentCulture));
}
