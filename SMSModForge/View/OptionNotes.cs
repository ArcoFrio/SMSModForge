using System;
using System.Collections.Generic;
using System.Windows;
using SMSModForge.Localization;
using SMSModForge.Model;

namespace SMSModForge.View;

/// <summary>
/// A short note beside a dropdown's items, the way the Direct Path list has
/// had one since 1.6.3 (the author, 1.7.0): what an action does, what a
/// category reaches, what one of the game's signals sets off, whose bust a
/// bust is.
/// <para/>
/// A ComboBox opts in with <see cref="KindProperty"/> and the
/// <c>DescribedItem</c> item style; the note shows only in the open list, never
/// in the closed box, and a search matches it as well as the item. Each list
/// says which kind of note it wants, because one string can mean different
/// things - "Variable" is a write among the actions and a question among the
/// conditions.
/// </summary>
public static class OptionNotes
{
    public static readonly DependencyProperty KindProperty =
        DependencyProperty.RegisterAttached("Kind", typeof(string), typeof(OptionNotes), new PropertyMetadata(""));

    public static string GetKind(DependencyObject o) => (string)o.GetValue(KindProperty);
    public static void SetKind(DependencyObject o, string value) => o.SetValue(KindProperty, value);

    /// <summary>
    /// The field whose words a list shows its options in (<see cref="ParamSchema.ChoiceText"/>), for a search to find them by
    /// those words as well as by what the pack stores (2.0.0: the Type lists show names in words, and "SetSprite" typed by an
    /// author who knew the old names still finds Change Texture).
    /// </summary>
    public static readonly DependencyProperty ShownAsProperty =
        DependencyProperty.RegisterAttached("ShownAs", typeof(string), typeof(OptionNotes), new PropertyMetadata(""));

    public static string GetShownAs(DependencyObject o) => (string)o.GetValue(ShownAsProperty);
    public static void SetShownAs(DependencyObject o, string value) => o.SetValue(ShownAsProperty, value);

    public const string ActionType = "actionType";
    public const string ConditionType = "conditionType";
    public const string Category = "category";
    public const string Signal = "signal";
    public const string VariableOperation = "variableOperation";
    /// <summary>The second list of a Type entry that stands for several (Lists, RNG Roll, ...): each member's own note.</summary>
    public const string TypeMember = "typeMember";
    public const string Component = "component";
    public const string Target = "target";
    public const string GameScreen = "gameScreen";
    public const string GameQuest = "gameQuest";

    /// <summary>An option that carries its own note (a scene's Sound and Effect choices, 2026-12-08).</summary>
    public const string Own = "own";

    /// <summary>
    /// One of the game's own variables: what the game does with it, from the
    /// research behind <see cref="VanillaVariableHints"/> (1.9.0). Drawn UNDER
    /// the name (the <c>HintedItem</c> item style), not beside it: a hint is a
    /// sentence or two, where the other notes are a few words.
    /// </summary>
    public const string GameVariable = "gameVariable";

    /// <summary>
    /// One of the pack's own variables: its Description from the Variables
    /// tab (the author, 1.9.0), drawn under the name as the game's hints are.
    /// Empty for a variable with none, so its row is the name alone.
    /// </summary>
    public const string PackVariable = "packVariable";

    /// <summary>
    /// The notes that depend on the pack open - whose bust a bust is, what a
    /// scene is called, what a variable is for. Set by the window's view
    /// model: (kind, value) to note.
    /// </summary>
    public static Func<string, string, string?>? FromPack { get; set; }

    private static readonly Dictionary<string, string> ActionNotes = new(StringComparer.Ordinal)
    {
        [NodeActionTypes.CharacterFocus] = "note.action.characterFocus",
        [NodeActionTypes.LeaveBust] = "note.action.leaveBust",
        [NodeActionTypes.SetGameObjectActive] = "note.action.setActive",
        [NodeActionTypes.SetSprite] = "note.action.setSprite",
        [NodeActionTypes.Animate] = "note.action.animate",
        [NodeActionTypes.PlayDialogue] = "note.action.playDialogue",
        [NodeActionTypes.SetComponentProperty] = "note.action.component",
        [NodeActionTypes.DeactivateAllScenes] = "note.action.deactivateAllScenes",
        [NodeActionTypes.Travel] = "note.action.travel",
        [NodeActionTypes.TransitionLevels] = "note.action.transitionLevels",
        [NodeActionTypes.Transitions] = "note.action.transitions",
        [NodeActionTypes.RunActionSet] = "note.action.runActionSet",
        [NodeActionTypes.PlayEffect] = "note.action.playEffect",
        [NodeActionTypes.StopEffect] = "note.action.stopEffect",
        [NodeActionTypes.LeaveUiFaded] = "note.action.leaveUiFaded",
        [NodeActionTypes.EmitSignal] = "note.action.emitSignal",
        [NodeActionTypes.SetWeather] = "note.action.setWeather",
        [NodeActionTypes.Music] = "note.action.music",
        [NodeActionTypes.PlaySFX] = "note.action.playSfx",
        [ViewModel.NodeActionViewModel.VariableFamilyType] = "note.action.variable",
        [NodeActionTypes.AddToList] = "note.action.addToList",
        [NodeActionTypes.RemoveFromList] = "note.action.removeFromList",
        [NodeActionTypes.ClearList] = "note.action.clearList",
        [ViewModel.TypeFamilies.Lists] = "note.action.lists",
        [NodeActionTypes.Wait] = "note.action.wait",
        [NodeActionTypes.DiceRoll] = "note.action.diceRoll",
        [NodeActionTypes.Quest] = "note.action.quest",
        [NodeActionTypes.SelectPcWallpaper] = "note.action.selectPcWallpaper",
        [NodeActionTypes.CameraControls] = "note.action.cameraControls",
    };

    private static readonly Dictionary<string, string> ConditionNotes = new(StringComparer.Ordinal)
    {
        [ViewModel.NodeConditionViewModel.VariableFamilyType] = "note.condition.variable",
        [NodeConditionTypes.VariableExists] = "note.condition.variableExists",
        [NodeConditionTypes.VariableStartsWith] = "note.condition.variableStartsWith",
        [NodeConditionTypes.ListContains] = "note.condition.listContains",
        [NodeConditionTypes.ListCount] = "note.condition.listCount",
        [NodeConditionTypes.LevelActive] = "note.condition.levelActive",
        [NodeConditionTypes.GameObjectActive] = "note.condition.gameObjectActive",
        [NodeConditionTypes.Weather] = "note.condition.weather",
        [NodeConditionTypes.Day] = "note.condition.day",
        [NodeConditionTypes.ConversationPlayed] = "note.condition.conversationPlayed",
        [NodeConditionTypes.PcWallpaperIs] = "note.condition.pcWallpaperIs",
        [NodeConditionTypes.PackInstalled] = "note.condition.packInstalled",
        [NodeConditionTypes.QuestState] = "note.condition.questState",
        [NodeConditionTypes.QuestCounter] = "note.condition.questCounter",
        [NodeConditionTypes.DailyChance] = "note.condition.dailyChance",
        [NodeConditionTypes.Random] = "note.condition.random",
        [NodeConditionTypes.Timer] = "note.condition.timer",
        [NodeConditionTypes.InputKey] = "note.condition.inputKey",
        [NodeConditionTypes.AlwaysTrue] = "note.condition.alwaysTrue",
        [ViewModel.TypeFamilies.ListConditions] = "note.condition.listConditions",
        [ViewModel.TypeFamilies.QuestConditions] = "note.condition.questConditions",
        [ViewModel.TypeFamilies.Chance] = "note.condition.chance",
    };

    private static readonly Dictionary<string, string> CategoryNotes = new(StringComparer.Ordinal)
    {
        [ViewModel.NodeActionViewModel.CatCharacter] = "note.kind.character",
        [ViewModel.NodeActionViewModel.CatBust] = "note.kind.bust",
        [ViewModel.NodeActionViewModel.CatOverlay] = "note.kind.gameObjects",
        [ViewModel.NodeActionViewModel.CatNpcs] = "note.kind.npcs",
        [ViewModel.NodeActionViewModel.CatPlaces] = "note.kind.places",
        [ViewModel.NodeActionViewModel.CatScene] = "note.kind.scene",
        [ViewModel.NodeActionViewModel.CatUi] = "note.kind.ui",
        [ViewModel.NodeActionViewModel.CatPath] = "note.kind.directPath",
    };

    // What each of the game's signals sets off, read from the triggers that
    // listen for them under 6_Effects (1.8E).
    private static readonly Dictionary<string, string> SignalNotes = new(StringComparer.Ordinal)
    {
        ["drink"] = "note.signal.drink",
        ["flash"] = "note.signal.flash",
        ["kiss"] = "note.signal.kiss",
        ["FadeUI"] = "note.signal.fadeUi",
        ["ForceEnableUI"] = "note.signal.forceEnableUi",
    };

    private static readonly Dictionary<string, string> OperationNotes = new(StringComparer.Ordinal)
    {
        ["Set"] = "note.operation.set",
        ["Increment"] = "note.operation.increment",
        [ViewModel.NodeActionViewModel.OpMultiply] = "note.operation.multiply",
        [ViewModel.NodeActionViewModel.OpRandomNumber] = "note.operation.randomNumber",
        [ViewModel.NodeActionViewModel.OpLimit] = "note.operation.limit",
        [ViewModel.NodeActionViewModel.OpAddText] = "note.operation.addText",
        [ViewModel.NodeActionViewModel.OpRandomFromList] = "note.operation.randomFromList",
        [ViewModel.NodeActionViewModel.OpCountList] = "note.operation.countList",
    };

    private static readonly Dictionary<string, string> ComponentNotes = new(StringComparer.Ordinal)
    {
        [PackComponentType.FadeInSprite] = "note.component.fadeIn",
        [PackComponentType.FadeOutSprite] = "note.component.fadeOut",
        [PackComponentType.RandomChildActivator] = "note.component.randomChild",
        [PackComponentType.BlinkingSprite] = "note.component.blinking",
        [PackComponentType.FloatingSprite] = "note.component.floating",
        // The game's scripts and Unity's, each by what it does (after 1.10.0, the author: "can we add hints for all
        // components available ... For the Unity ones' hints, I think we don't need to mention that they're Unity's
        // on every hint. Just saying what they do"). English on purpose: the types' own names.
        ["Actions"] = "note.component.actions",
        ["ButtonInstructions"] = "note.component.buttonInstructions",
        ["CFXR_Effect"] = "note.component.cfxrEffect",
        ["CFXR_ParticleText"] = "note.component.cfxrParticleText",
        ["CarInteriorShake"] = "note.component.carInteriorShake",
        ["CharacterIntroFade"] = "note.component.characterIntroFade",
        ["CinemaSpriteChanger"] = "note.component.cinemaSpriteChanger",
        ["ConcertLightSwing"] = "note.component.concertLightSwing",
        ["Conditions"] = "note.component.conditions",
        ["Dialogue"] = "note.component.dialogue",
        ["DisableChildren"] = "note.component.disableChildren",
        ["EnableChildren"] = "note.component.enableChildren",
        ["MapVariationActivator"] = "note.component.mapVariationActivator",
        ["OffsetScrolling"] = "note.component.offsetScrolling",
        ["ParallaxMouseEffect"] = "note.component.parallaxMouseEffect",
        ["RadioSimulator"] = "note.component.radioSimulator",
        ["RandomSpriteBlender"] = "note.component.randomSpriteBlender",
        ["Trigger"] = "note.component.trigger",
        ["UIHoverActivator"] = "note.component.uiHoverActivator",
        ["AudioDistortionFilter"] = "note.component.audioDistortionFilter",
        ["AudioLowPassFilter"] = "note.component.audioLowPassFilter",
        ["AudioSource"] = "note.component.audioSource",
        ["BoxCollider2D"] = "note.component.boxCollider2D",
        ["Canvas"] = "note.component.canvas",
        ["CanvasGroup"] = "note.component.canvasGroup",
        ["CanvasRenderer"] = "note.component.canvasRenderer",
        ["CanvasScaler"] = "note.component.canvasScaler",
        ["CircleCollider2D"] = "note.component.circleCollider2D",
        ["GraphicRaycaster"] = "note.component.graphicRaycaster",
        ["Image"] = "note.component.image",
        ["Light"] = "note.component.light",
        ["Light2D"] = "note.component.light2D",
        ["LineRenderer"] = "note.component.lineRenderer",
        ["MeshCollider"] = "note.component.meshCollider",
        ["MeshFilter"] = "note.component.meshFilter",
        ["MeshRenderer"] = "note.component.meshRenderer",
        ["ParticleSystem"] = "note.component.particleSystem",
        ["ParticleSystemRenderer"] = "note.component.particleSystemRenderer",
        ["Shadow"] = "note.component.shadow",
        ["ShadowCaster2D"] = "note.component.shadowCaster2D",
        ["SpriteMask"] = "note.component.spriteMask",
        ["SpriteRenderer"] = "note.component.spriteRenderer",
        ["TextMeshProUGUI"] = "note.component.textMeshProUgui",
        ["VideoPlayer"] = "note.component.videoPlayer",
        ["Volume"] = "note.component.volume",
    };

    /// <summary>Whether this kind of list is one of variables, whose notes the
    /// list's own toggle shows or hides (<see cref="VariableNotes"/>).</summary>
    public static bool IsVariableKind(string? kind) => kind == GameVariable || kind == PackVariable;

    /// <summary>The note beside <paramref name="item"/> in a list of this
    /// kind, or empty when it has none - or when it is a list of variables
    /// and their notes are switched off there, so they are neither drawn nor
    /// searched.</summary>
    public static string NoteFor(string? kind, object? item)
    {
        if (string.IsNullOrEmpty(kind) || item == null) return "";
        if (IsVariableKind(kind) && !VariableNotes.Instance.Show) return "";
        string? text = item as string;
        switch (kind)
        {
            case ActionType: return Keyed(ActionNotes, text);
            case ConditionType: return Keyed(ConditionNotes, text);
            case Category: return Keyed(CategoryNotes, text);
            case Signal: return Keyed(SignalNotes, text);
            case VariableOperation: return Keyed(OperationNotes, text);
            case TypeMember:
                return Keyed(ActionNotes, text) is { Length: > 0 } member ? member : Keyed(ConditionNotes, text);
            case Component:
                if (text == null) return "";
                return ComponentNotes.TryGetValue(text, out var key) ? Loc.T(key) : "";
            case GameScreen:
                return item is VanillaUiCatalog.Base screen ? screen.Summary : "";
            case GameQuest:
                return Short(VanillaQuests.Find(item is ViewModel.NavigatorTargetOption q ? q.Token : text)?.Description);
            case GameVariable:
                return VanillaVariableHints.For(text);
            case Own:
                return item is ViewModel.SceneShowOption own ? own.Note : "";
            case Target:
            case PackVariable:
                return text == null ? "" : FromPack?.Invoke(kind, text) ?? "";
            default:
                return "";
        }
    }

    private static string Keyed(Dictionary<string, string> notes, string? value)
        => value != null && notes.TryGetValue(value, out var key) ? Loc.T(key) : "";

    /// <summary>A journal description cut to its first sentence and a line's
    /// worth, with the game's markup taken out.</summary>
    private static string Short(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string plain = System.Text.RegularExpressions.Regex.Replace(text!, "<[^>]*>", "").Replace('\n', ' ').Trim();
        int stop = plain.IndexOfAny(new[] { '.', '!', '?' });
        if (stop > 0 && stop < 90) plain = plain.Substring(0, stop + 1);
        return plain.Length <= 90 ? plain : plain.Substring(0, 87).TrimEnd() + "...";
    }
}

/// <summary>
/// The toggle at the top of every open list of variables (the author,
/// 1.9.0): on, each variable's note is drawn under its name and typing
/// finds its words; off, the list is names only and typing matches names.
/// One setting for every such list, remembered (EditorPrefs). The lists
/// bind to <see cref="Show"/>, so flipping it redraws and refilters every
/// open one at once.
/// </summary>
public sealed class VariableNotes : System.ComponentModel.INotifyPropertyChanged
{
    public static VariableNotes Instance { get; } = new();

    private bool? _show;

    public bool Show
    {
        get => _show ??= Services.EditorPrefs.ShowVariableNotes;
        set
        {
            if (value == Show) return;
            _show = value;
            Services.EditorPrefs.ShowVariableNotes = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Show)));
        }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
