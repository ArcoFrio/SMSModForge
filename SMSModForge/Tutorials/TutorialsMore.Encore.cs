using System.Linq;
using SMSModForge.Model;
using SMSModForge.ViewModel;

namespace SMSModForge.Tutorials;

/// <summary>
/// "Encore" (2.0.0): what came with that version's actions and conditions - a set of actions run from a line and from a
/// rule, the camera, Only if, a day of the week, a conversation that was played, the PC's wallpaper, another pack.
/// </summary>
internal static partial class TutorialsMore
{
    // English on purpose: the story pack's words, which the checks read back.
    internal const string EncoreName = "Encore", MondayRule = "Monday encore",
        RehearsalLine = "You came to my rehearsal today!",
        DeskLine = "Keep me on your desk.",
        OtherShowLine = "I hear there's another show in town.",
        PromiseWallpaper = "Promise kept";
    // English on purpose: an example of another author's Pack ID.
    private const string OtherPack = "friend.harbor-show";

    private static ActionSetViewModel? EncoreSet(MainViewModel vm) => vm.ActionSets.FirstOrDefault(s => Is(s.DisplayName, EncoreName));

    private static bool RunsEncore(NodeActionDef a, MainViewModel vm)
        => a.Type == NodeActionTypes.RunActionSet && EncoreSet(vm) is { } set && P(a, Shared.ActionSets.SetParam) == set.Key;

    private static void RunEncore(NodeActionViewModel a, MainViewModel vm)
    {
        a.DisplayType = NodeActionTypes.RunActionSet;
        Set(a, Shared.ActionSets.SetParam, EncoreSet(vm)!.Key);
    }

    private static string DeskWallpaper(MainViewModel vm)
        => (vm.Wallpapers.FirstOrDefault(w => Is(w.DisplayName, PromiseWallpaper)) ?? vm.Wallpapers[0]).Key;

    /// <summary>A step adding a line of hers with a condition on it.</summary>
    private static TutorialStep HerLineStep(string title, string body, string more, string hint, string line,
                                            System.Func<MainViewModel, bool> done, System.Action<MainViewModel> solve)
        => new()
        {
            Title = title,
            Body = body,
            More = more,
            Kind = StepKind.Do,
            Tab = TabDialogues,
            Anchor = "panel:nodeConditions",
            AlsoAllow = new[] { "panel:dialogueNodes", "panel:nodeEditor", "panel:dialogueList", "panel:actionsOnFinishBox" },
            OnShown = vm => ShowLine(vm, line),
            IsDone = (vm, s) => done(vm),
            Solve = (vm, s) => solve(vm),
            Hint = hint,
        };

    private static TutorialDef Encore() => new()
    {
        Id = "deeper-encore",
        Group = Group,
        Title = "tutorial.deeperEncore.title",
        Summary = "tutorial.deeperEncore.summary",
        Makes = "tutorial.deeperEncore.makes",
        ParentId = "rules",
        Level = 35,
        Leaves = vm => EncoreSet(vm) != null,
        Steps = new[]
        {
            new TutorialStep
            {
                Title = "tutorial.deeperEncore.story.title",
                Body = "tutorial.deeperEncore.story.body",
                More = "tutorial.deeperEncore.story.more",
                Kind = StepKind.Read,
                Tab = TabIntegration,
                Anchor = "btn:addActionSet",
            },
            new TutorialStep
            {
                Title = "tutorial.deeperEncore.set.title",
                Body = "tutorial.deeperEncore.set.body",
                More = "tutorial.deeperEncore.set.more",
                Kind = StepKind.Do,
                Tab = TabIntegration,
                Anchor = "btn:addActionSet",
                AlsoAllow = new[] { "panel:actionSetIdentity", "panel:actionSetActions" },
                IsDone = (vm, s) => EncoreSet(vm) is { } set && set.Model.Actions.Any(a => a.Type == NodeActionTypes.CameraControls
                                                                                           && P(a, Shared.CameraMoves.MoveParam) == Shared.CameraMoves.Zoom),
                Solve = (vm, s) =>
                {
                    vm.AddActionSetCommand.Execute(null);
                    var set = vm.SelectedActionSet!;
                    set.DisplayName = EncoreName;
                    var a = set.Actions.Add();
                    a.DisplayType = NodeActionTypes.CameraControls;
                    Set(a, Shared.CameraMoves.MoveParam, Shared.CameraMoves.Zoom);
                    Set(a, Shared.CameraMoves.PercentParam, "115");
                },
                Hint = "tutorial.deeperEncore.set.hint",
            },
            new TutorialStep
            {
                Title = "tutorial.deeperEncore.onlyIf.title",
                Body = "tutorial.deeperEncore.onlyIf.body",
                More = "tutorial.deeperEncore.onlyIf.more",
                Kind = StepKind.Do,
                Tab = TabIntegration,
                Anchor = "panel:actionSetActions",
                OnShown = vm => { if (EncoreSet(vm) is { } set) vm.SelectedActionSet = set; },
                IsDone = (vm, s) => EncoreSet(vm) is { } set && set.Model.Actions.Any(a => a.Type == NodeActionTypes.PlayEffect
                                                                                           && a.OnlyIf.Any(c => Is(P(c, "name"), Confidence))),
                Solve = (vm, s) =>
                {
                    vm.SelectedActionSet = EncoreSet(vm);
                    var a = vm.SelectedActionSet!.Actions.Add();
                    a.DisplayType = NodeActionTypes.PlayEffect;
                    Set(a, Shared.Effects.EffectParam, HeartsKey(vm));
                    a.HasOnlyIf = true;
                    Compare(a.OnlyIf!.Items[0], Confidence, "greater or equal", "3");   // English on purpose: a value the code compares.
                },
                Hint = "tutorial.deeperEncore.onlyIf.hint",
            },
            TestLineStep(new[] { "tutorial.deeperEncore.run.title", "tutorial.deeperEncore.run.body", "tutorial.deeperEncore.run.more", "tutorial.deeperEncore.run.hint" },
                         (vm, n) => n.Model.ActionsOnFinish.Any(a => RunsEncore(a, vm)),
                         (vm, n) => RunEncore(n.AddActionOnFinish(), vm)),
            new TutorialStep
            {
                Title = "tutorial.deeperEncore.monday.title",
                Body = "tutorial.deeperEncore.monday.body",
                More = "tutorial.deeperEncore.monday.more",
                Kind = StepKind.Do,
                Tab = TabIntegration,
                Anchor = "btn:addRule",
                AlsoAllow = new[] { "panel:ruleConditions", "panel:ruleActionsBox", "field:ruleActions", "panel:ruleIdentity", "field:triggerMode" },
                IsDone = (vm, s) => vm.IntegrationRules.Any(r => r.Model.Conditions.Any(c => c.Type == NodeConditionTypes.Day && P(c, Shared.GameDay.DaysParam).Contains("Monday"))   // English on purpose: the game's word.
                                                                 && r.Model.Actions.Any(a => RunsEncore(a, vm))),
                Solve = (vm, s) =>
                {
                    var r = NewRule(vm, MondayRule, UpdateRuleTriggerMode.OnRisingEdge);
                    AtTheGallery(vm, r.AddCondition());
                    var day = r.AddCondition();
                    day.DisplayType = NodeConditionTypes.Day;
                    Set(day, Shared.GameDay.DaysParam, Shared.GameDay.Weekdays[0]);
                    RunEncore(r.AddAction(), vm);
                },
                Hint = "tutorial.deeperEncore.monday.hint",
            },
            new TutorialStep
            {
                Title = "tutorial.deeperEncore.limit.title",
                Body = "tutorial.deeperEncore.limit.body",
                More = "tutorial.deeperEncore.limit.more",
                Kind = StepKind.Do,
                Tab = TabIntegration,
                Anchor = "panel:ruleActionsBox",
                AlsoAllow = new[] { "field:ruleActions" },
                OnShown = vm => { if (RuleNamed(vm, MondayRule) is { } r) vm.SelectedIntegrationRule = r; },
                IsDone = (vm, s) => vm.IntegrationRules.Any(r => r.Model.Actions.Any(a => a.Type == NodeActionTypes.ChangeVariable && Is(P(a, "name"), Confidence)
                                                                                         && P(a, Shared.VarChange.ToParam).Length > 0)),
                Solve = (vm, s) =>
                {
                    vm.SelectedIntegrationRule = RuleNamed(vm, MondayRule) ?? vm.IntegrationRules[^1];
                    var a = vm.SelectedIntegrationRule!.AddAction();
                    a.DisplayType = NodeActionViewModel.VariableFamilyType;
                    a.VarOperation = NodeActionViewModel.OpLimit;
                    a.VarName = Confidence;
                    Set(a, Shared.VarChange.ValueParam, "0");
                    Set(a, Shared.VarChange.ToParam, "10");
                },
                Hint = "tutorial.deeperEncore.limit.hint",
            },
            HerLineStep("tutorial.deeperEncore.rehearsal.title", "tutorial.deeperEncore.rehearsal.body", "tutorial.deeperEncore.rehearsal.more", "tutorial.deeperEncore.rehearsal.hint",
                RehearsalLine,
                vm => LineAsks(vm, RehearsalLine, c => c.Type == NodeConditionTypes.ConversationPlayed && P(c, Shared.DayLog.DialogueParam).Length > 0),
                vm =>
                {
                    var c = NewLineWithCondition(vm, RehearsalLine);
                    c.DisplayType = NodeConditionTypes.ConversationPlayed;
                    Set(c, Shared.DayLog.DialogueParam, TestTalk(vm)!.Key);
                    Set(c, Shared.DayLog.PlayedParam, Shared.DayLog.TodayOnly);
                }),
            HerLineStep("tutorial.deeperEncore.desk.title", "tutorial.deeperEncore.desk.body", "tutorial.deeperEncore.desk.more", "tutorial.deeperEncore.desk.hint",
                DeskLine,
                vm => LineAsks(vm, DeskLine, c => c.Type == NodeConditionTypes.PcWallpaperIs && c.Negate)
                      && LineSaying(vm, DeskLine)!.Model.ActionsOnFinish.Any(a => a.Type == NodeActionTypes.SelectPcWallpaper && P(a, Shared.PcWallpaper.WallpaperParam).Length > 0),
                vm =>
                {
                    var c = NewLineWithCondition(vm, DeskLine);
                    c.DisplayType = NodeConditionTypes.PcWallpaperIs;
                    Set(c, Shared.PcWallpaper.WallpaperParam, DeskWallpaper(vm));
                    c.Negate = true;
                    var a = vm.SelectedNode!.AddActionOnFinish();
                    a.DisplayType = NodeActionTypes.SelectPcWallpaper;
                    Set(a, Shared.PcWallpaper.WallpaperParam, DeskWallpaper(vm));
                }),
            HerLineStep("tutorial.deeperEncore.otherPack.title", "tutorial.deeperEncore.otherPack.body", "tutorial.deeperEncore.otherPack.more", "tutorial.deeperEncore.otherPack.hint",
                OtherShowLine,
                vm => LineAsks(vm, OtherShowLine, c => c.Type == NodeConditionTypes.PackInstalled && P(c, Shared.InstalledPack.PackParam).Trim().Length > 0),
                vm =>
                {
                    var c = NewLineWithCondition(vm, OtherShowLine);
                    c.DisplayType = NodeConditionTypes.PackInstalled;
                    Set(c, Shared.InstalledPack.PackParam, OtherPack);
                }),
            new TutorialStep
            {
                Title = "tutorial.deeperEncore.wrap.title",
                Body = "tutorial.deeperEncore.wrap.body",
                More = "tutorial.deeperEncore.wrap.more",
                Kind = StepKind.Read,
                Tab = TabIntegration,
                Anchor = "panel:actionSetActions",
                OnShown = vm => { if (EncoreSet(vm) is { } set) vm.SelectedActionSet = set; },
            },
        },
    };
}
