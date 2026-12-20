using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using SMSModForge.Validation;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using SMSModForge.Localization;

namespace SMSModForge;

public partial class MainWindow : Window
{
    // Track mask editors by host (outfit or NPC) so we don't open two for the same one.

    public MainWindow()
    {
        InitializeComponent();
        // F11 puts the Places tab's preview over the whole screen and back; Esc back (MainWindow.FullScreen).
        KeyDown += OnFullScreenKey;

        // Clicking the picture selects what is under the pointer. Without it a
        // full-screen object's box covers the pane and nothing beneath it can
        // be reached at all.
        UiScreenPreview.NodePicked += node =>
        {
            if (DataContext is not MainViewModel vm || vm.SelectedUi is null) return;

            var row = FindUiRow(vm.SelectedUi.Nodes, node);
            if (row == null) return;

            // Opens the branch down to it and puts the tree's own highlight
            // there, or the tree and the picture disagree about what is
            // selected.
            vm.SelectedUi.SelectedNode = row;
        };

        // The colour button and Ctrl+Shift+C ask with the same wheel every other
        // colour in the editor uses. Never under the harness: a dialog there
        // stops the suite, so nothing is picked and nothing is written, the
        // same as cancelling.
        // Names typed in the line become their characters' tokens (1.10.0): which words are names is the pack's
        // to say, and which the author kept as plain words is the line's.
        NodeTextBox.FindNames = text => DataContext is MainViewModel names ? names.NamesToMakeTokens(text)
                                                                            : Array.Empty<(int, int, string)>();
        NodeTextBox.KeepPlain = name => (DataContext as MainViewModel)?.SelectedNode?.KeepNamePlain(name);

        // New asks for the pack's name and folder together (1.10.0), starting where the last pack was opened from.
        if (DataContext is MainViewModel creating)
            creating.ChooseNewPack = () => View.NewPackWindow.Ask(this,
                Services.DialogFoldersService.Get(Services.DialogFoldersService.Key.Open));

        NodeTextBox.PickColor = current =>
        {
            if (Services.TestMode.Active) return null;
            return ColorTagValue(View.ColorPickerWindow.Pick(this, current));
        };

        // A drag is neither a command nor a text field, so it is checkpointed
        // here or not at all - see UiPreview.EditBeginning. Before the first
        // pixel moves, so the stored step is where the object started.
        UiScreenPreview.EditBeginning += () =>
        {
            if (DataContext is MainViewModel vm) vm.Undo.Checkpoint();
        };

        // Dragging the gizmo changes the model directly, which nothing is
        // watching - so the boxes showing those same numbers, and the marker
        // saying the object has been changed, are told to re-read them.
        UiScreenPreview.RectEdited += _ =>
        {
            if (DataContext is MainViewModel vm)
                vm.SelectedUi?.SelectedNode?.RefreshAll();
        };

        // The tutorial overlay draws itself from the runner and reuses the same
        // amber flash that jumping to a validation issue uses, so "look here"
        // means one thing throughout the editor.
        Loaded += (_, _) =>
        {
            if (DataContext is ViewModel.MainViewModel vm)
            {
                Tutorial.Flash = FlashElement;
                Tutorial.SwitchTab = i =>
                {
                    ExpectTabChange("tutorial step");
                    MainTabs.SelectedIndex = i;
                };
                Tutorial.Attach(vm.TutorialRunner);
                // The coach docked beside the editor (1.10.0); the dim keeps clear of it, so its buttons stay lit.
                Coach.Attach(vm.TutorialRunner);
                // The ModForge tab's pages come in gently (1.10.0): the page shown, and a guide topic read.
                vm.PropertyChanged += (_, e) =>
                {
                    switch (e.PropertyName)
                    {
                        case nameof(MainViewModel.ShowHomeHome) when vm.ShowHomeHome: Services.Motion.Enter(HomePageHome); break;
                        case nameof(MainViewModel.ShowHomeTutorials) when vm.ShowHomeTutorials: Services.Motion.Enter(HomePageTutorials); break;
                        case nameof(MainViewModel.ShowHomeGuide) when vm.ShowHomeGuide: Services.Motion.Enter(HomePageGuide); break;
                        case nameof(MainViewModel.ShowHomeIssues) when vm.ShowHomeIssues: Services.Motion.Enter(HomePageIssues); break;
                        case nameof(MainViewModel.SelectedGuideEntry):
                            GuideReader.ScrollToTop();
                            Services.Motion.Enter(GuideReader);
                            break;
                    }
                };
                vm.PreviewPickRequested += row =>
                {
                    bool Picked()
                    {
                        foreach (var preview in FindVisualChildren<View.Controls.PlacePreview>(this))
                            if (preview.IsVisible && preview.PickRow(row)) return true;
                        return false;
                    }
                    // A place chosen just before (a tutorial step opening it): its preview comes on screen once laid out.
                    if (!Picked()) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => Picked()));
                };
                Coach.SizeChanged += (_, _) => KeepDimOffCoach();
                Coach.IsVisibleChanged += (_, _) => KeepDimOffCoach();
            }
        };
        if (DataContext is MainViewModel vm)
        {
            vm.Saved += OnPackSaved;
            // The places' pictures behind their rows in the Places lists (2.0.0), drawn again after each step,
            // and the dialogues' speakers behind theirs.
            View.PlaceArt.Watch(vm);
            View.DialogueBusts.Watch(vm);
            // Never under the harness (1.10.0): a prompt there stops the run, waiting for a name nobody
            // types - the pencils and Rename reached it unguarded until the walk over every control
            // (UndoEveryControlTests) was about to press them. Nothing entered is the same as Cancel; a
            // test that renames by prompt puts its own answer here.
            vm.PromptForText = (title, label, initial) => Services.TestMode.Active ? null : TextPromptWindow.Prompt(this, title, label, initial);
            vm.ShowInfo = (title, message) => Box( message, title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            vm.ShowNotice = ShowNotice;
            // Another pack, or a new one, asks the mask studio first.
            vm.LeaveMaskStudio = () => (_studio == null || _studio.TryClose()) && (_iconStudio == null || _iconStudio.TryClose());
            vm.CommitEditsInProgress = CommitPendingEdits;
            WatchRenamesThroughFocus();
            vm.ConfirmSave = (changes, packRoot) =>
            {
                bool ok = SaveConfirmWindow.Ask(this, changes, packRoot, out bool suppress);
                return (ok, suppress);
            };
            RegisterShortcuts(vm);
            RegisterListShortcuts(vm);
            FitActorPickerToItsNames(vm);
            // Switching tabs unloads the outgoing tab's visual tree, and a
            // LostFocus-bound editor (the node Timeout box, an editable combo
            // mid-type) can be torn down without ever firing LostKeyboardFocus
            // — its edit would be silently discarded. Commit on the way out:
            // PreviewMouseLeftButtonDown fires before the click changes tabs,
            // and SelectionChanged is the backstop for keyboard / programmatic
            // switches. CommitPendingEdits is idempotent, so double-firing is
            // harmless.
            MainTabs.PreviewMouseLeftButtonDown += (_, e) =>
            {
                // A click that lands on a TabItem is a click on the tab STRIP:
                // a tab’s content is hosted by the TabControl’s own presenter,
                // not inside the TabItem, so nothing in the page can match.
                if (Ancestor<System.Windows.Controls.TabItem>(e.OriginalSource) != null)
                    ExpectTabChange("clicked the tab strip");
                CommitPendingEdits();
            };
            _lastTabIndex = MainTabs.SelectedIndex;
            MainTabs.SelectionChanged += (s, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, MainTabs)) return;   // ignore inner selectors
                NoteTabChange();
                CommitPendingEdits();
                // The page that comes in, comes in (Services.Motion, 1.10.0).
                Services.Motion.Enter(MainTabs.Template?.FindName("PART_SelectedContentHost", MainTabs) as UIElement);
                // Its tab in sight: on EX's rail in a short window a tab chosen elsewhere (a tutorial, an issue)
                // could be under the fold. Nothing moves where every tab is shown.
                (MainTabs.ItemContainerGenerator.ContainerFromItem(MainTabs.SelectedItem) as FrameworkElement
                    ?? MainTabs.SelectedItem as FrameworkElement)?.BringIntoView();
            };
            // Each pack's dividers where they were left in it (2.0.0, View.Dividers); a pack saved somewhere new
            // takes its arrangement with it.
            var dividersPack = vm.Pack;
            View.Dividers.ShowPack(vm.PackRoot, samePack: false);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.PackRoot)) return;
                View.Dividers.ShowPack(vm.PackRoot, samePack: ReferenceEquals(vm.Pack, dividersPack));
                dividersPack = vm.Pack;
            };
            // And the tabs as a pack opens, the start page as none is.
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.IsPackOpen)) return;
                Services.Motion.Enter(vm.IsPackOpen ? PackArea : StartPage);
                // The pack's views built while the person is still looking at the first one (MainWindow.WarmUp).
                if (vm.IsPackOpen) WarmUpSoon();
            };
            // A bust picked by anything but its row lights its row (1.10.0): a tutorial's "her outfit is chosen"
            // showed no row chosen. Once the picks have settled, and again when the tree comes into view.
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(MainViewModel.SelectedOutfit) or nameof(MainViewModel.SelectedCharacter))
                    FollowInCharacterTreeSoon();
            };
            CharacterTree.IsVisibleChanged += (_, _) => { if (CharacterTree.IsVisible) FollowInCharacterTreeSoon(); };
            // A map button picked on the Map tab's picture of the map (or by an undo) brings its card into sight (2.0.0).
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.SelectedMapButton) && vm.SelectedMapButton is { } picked)
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => ShowMapCard(MapButtonList, picked)));
            };
            // One of the game's likewise (2.0.0, R4): its row, or its card once the pack changes it.
            vm.GameMap.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GameMapButtonList.Selected) && vm.GameMap.Selected is { } picked)
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => ShowMapCard(GameMapRows, picked)));
            };
            // A record just made opens at its top, where its name is (MainViewModel.RecordMade).
            vm.RecordMade += made => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                foreach (var pane in FindVisualChildren<ScrollViewer>(MainTabs))
                    if (ReferenceEquals(pane.DataContext, made) && pane.IsVisible) pane.ScrollToTop();
            }));
            // Every view built ahead, once the window is drawn; and the tutorials' pictures decoded off the UI thread.
            ContentRendered += (_, _) =>
            {
                ViewModel.TutorialRunner.PreloadArt(Tutorials.TutorialCatalog.All.Select(t => t.Id)
                    .Concat(Tutorials.TutorialCatalog.All.Select(t => t.GroupKey.Replace("tutorial.group.", "")))
                    .Append("home").Distinct());
                WarmUpSoon();
            };
            MainTabs.Loaded += (_, _) => KeepTabsClearOfLanguage();
            EditingLanguageBar.SizeChanged += (_, _) => KeepTabsClearOfLanguage();
            // A theme between Normal and EX rebuilds the tabs' frame, and the
            // room has to be made again in the new one, once it is laid out.
            Action retheme = () =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(KeepTabsClearOfLanguage));
                WarmUpSoon();   // a new look's templates, built ahead as the first look's were
                FollowInCharacterTreeSoon();   // its rows are built again, none of them lit
            };
            Services.ThemeManager.Changed += retheme;
            Closed += (_, _) => Services.ThemeManager.Changed -= retheme;

            // Shared unit trees: one handler set (selection, multi-select,
            // drag-drop) wired to each — the controllers hold the behavior.
            WireUnitTree(PlaceTreeView,     vm, vm.PlaceTree);
            WireUnitTree(SceneTreeView,     vm, vm.SceneTree);
            WireUnitTree(NpcTreeView,       vm, vm.NpcTree);
            WireUnitTree(WallpaperTreeView, vm, vm.WallpaperTree);
            WireUnitTree(MusicTreeView,     vm, vm.MusicTree);
            WireUnitTree(SfxTreeView,       vm, vm.SfxTree);
            WireUnitTree(QuestTreeView,     vm, vm.QuestTree);
            WireUnitTree(EffectTreeView,    vm, vm.EffectTree);
            WireUnitTree(DialogueTreeView,  vm, vm.DialogueTree);
            WireUnitTree(VariableTreeView,  vm, vm.VariableTree);
            WireUnitTree(IntegrationTreeView, vm, vm.IntegrationTree);
            WireUnitTree(ActionSetTreeView, vm, vm.ActionSetTree);
            // Checkpoint the undo history whenever a field loses focus — this
            // collapses a field's typing into a single undo step (committed when
            // you move off it). handledEventsToo so it fires even when inner
            // controls mark the event handled.
            AddHandler(LostKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler(OnAnyLostKeyboardFocus), handledEventsToo: true);

            // The Places-tab transform gizmo edits by mouse, so it never loses
            // keyboard focus — it raises EditCommitted at the end of a drag, and
            // we snapshot the undo history in response (one step per drag).
            AddHandler(PlacePreview.EditCommittedEvent,
                new RoutedEventHandler((_, _) => vm.Undo.Checkpoint()), handledEventsToo: true);

            // One history, wherever the keyboard is; a step where a person would say one ends; and the
            // keyboard kept where it was across an undo (1.10.0) - see MainWindow.History.cs.
            WireHistory(vm);

            WireUpdates(vm);

            // "Load this pack on start" (1.9.0): once the window is up and idle,
            // so whatever opening the pack has to say - a migration, a pack
            // from a newer editor - is said over the editor, not before it.
            Loaded += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                                                       new Action(vm.OpenPackOnStart));
        }

        // Switching language is done in place: see OnLanguageChanged. Let go
        // on the way out, or every window the tests build would be kept alive
        // by the event and told about every switch after it closed.
        Loc.Changed += OnLanguageChanged;
        Closed += (_, _) => Loc.Changed -= OnLanguageChanged;

        // The place preview's ambience: not while minimized (merely behind other windows it goes on), and none once the
        // window is gone. Closed rather than Closing: a close the unsaved-changes prompt cancels leaves the sound as it was.
        StateChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel m) return;
            m.WindowMinimized = WindowState == WindowState.Minimized;
            m.SyncAmbience();
        };
        Closed += (_, _) => { if (DataContext is MainViewModel m) m.StopAmbience(); };
    }


    // ── Updates ──────────────────────────────────────────────────────────

    /// <summary>Holds the callbacks; see Services.UpdateRunner for what each
    /// one is for. One instance, because a second check running over the top of
    /// an install would be two things writing the same folder.</summary>
    private readonly SMSModForge.Services.UpdateRunner _updates = new();


    /// <summary>Every element of a type under <paramref name="root"/>, depth first.</summary>
    private static System.Collections.Generic.IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var deeper in FindVisualChildren<T>(child)) yield return deeper;
        }
    }

    /// <summary>The tutorial's dim stops where the coach panel starts, so the panel is never dimmed or blocked.</summary>
    private void KeepDimOffCoach()
    {
        double w = Coach.IsVisible ? Coach.ActualWidth : 0;
        var m = new Thickness(0, 0, w, 0);
        if (Tutorial.Margin != m) Tutorial.Margin = m;
    }
    private void WireUpdates(MainViewModel vm)
    {
        _updates.Say  = text => ShowUpdateToast(text);
        _updates.Done = HideUpdateToast;

        // A window, always — even when the author asked for updates to install
        // without one. That setting is about the update happening quietly; it
        // was never about the update failing quietly.
        _updates.Problem = message =>
        {
            HideUpdateToast();
            Box( message, Loc.T("update.problem.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        };

        _updates.Ask = release =>
        {
            // Through the view model rather than the setting: both write the
            // same preference, but only this one tells the Options menu, whose
            // tick would otherwise still say the editor was checking.
            bool checkOnStart = vm.CheckForUpdatesOnStart;
            bool install = View.UpdateWindow.Ask(this, release, ref checkOnStart);

            if (checkOnStart != vm.CheckForUpdatesOnStart)
                vm.CheckForUpdatesOnStart = checkOnStart;
            return install;
        };

        // Ordinary Close, guard and all: an update is not a reason to lose
        // somebody’s unsaved pack, and cancelling it abandons the update.
        // Close() runs the ordinary guard, so an unsaved pack is asked about
        // exactly as it would be on the X. Cancelling leaves the window up,
        // which is the answer: no close, no swap, nothing replaced.
        _updates.CloseForUpdate = () => { Close(); return !IsVisible; };

        // Started, not awaited: the check is not something the editor should
        // wait on before letting somebody work, and nothing downstream of it
        // needs to happen in any particular order relative to the window.
        Loaded += async (_, _) =>
        {
            _updates.Report = ToastReport;

            // Once: the start that moved somebody's theme to EX says so, and
            // how to have the old look back (the author, 1.8.0). After the
            // window is up, so it is said over the new look, not before it.
            if (Services.ThemeManager.MovedAtStart is { } moved && !Services.TestMode.Active)
                _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
                    Box(
                        Loc.F("theme.moved.body", "from", moved.From.DisplayName, "to", moved.To.DisplayName),
                        Loc.T("theme.moved.title"), MessageBoxButton.OK, MessageBoxImage.Information)));

            // The other end of the update: this editor is the one that was just
            // put in place, and saying so is the only confirmation there is that
            // any of it worked.
            if (Services.UpdateApplier.WasJustUpdated(
                    Environment.GetCommandLineArgs(), out string from))
                ToastReport(from.Length > 0 && from != MainViewModel.AppVersion
                    ? Loc.F("update.updatedFrom", "from", from, "to", MainViewModel.AppVersion)
                    : Loc.F("update.updatedTo", "to", MainViewModel.AppVersion));

            await _updates.OnStartupAsync();
        };
    }


    // ── Language ─────────────────────────────────────────────────────────

    /// <summary>
    /// The Language menu, rebuilt each time it opens: Windows' own language,
    /// every language there is a file for, then the three things an author
    /// making or fixing a translation needs.
    /// </summary>
    /// <summary>
    /// The Editing in box never shows nothing. Should it lose its entry - the
    /// list refilled under it - it is set back to the language actually being
    /// edited, read from the view model, rather than left blank to look like
    /// no language at all.
    /// </summary>
    private void EditingLanguagePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EditingLanguagePicker.SelectedIndex >= 0 || EditingLanguagePicker.Items.Count == 0) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new System.Action(() =>
        {
            if (EditingLanguagePicker.SelectedIndex >= 0) return;
            System.Windows.Data.BindingOperations.GetBindingExpression(EditingLanguagePicker, ComboBox.SelectedValueProperty)?.UpdateTarget();
        }));
    }

    private void LanguageMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, LanguageMenu)) return;
        LanguageMenu.Items.Clear();

        string picked = Services.EditorPrefs.Language;
        var languages = Loc.Available();
        string NameOf(string code)
            => languages.FirstOrDefault(l => string.Equals(l.Code, code, System.StringComparison.OrdinalIgnoreCase))?.Name ?? code;

        void Choice(string header, string code, string? tip = null)
        {
            var item = new MenuItem
            {
                Header = new AccessText { Text = header.Replace("_", "__") },
                IsCheckable = true,
                IsChecked = string.Equals(picked, code, System.StringComparison.OrdinalIgnoreCase),
                ToolTip = tip,
            };
            item.Click += (_, _) => ChooseLanguage(code);
            LanguageMenu.Items.Add(item);
        }

        Choice(Loc.F("language.menu.windows", "language", NameOf(Loc.StartingCode(""))), "",
               Loc.T("language.menu.windows.tip"));
        LanguageMenu.Items.Add(new Separator());
        foreach (var language in languages)
        {
            var tip = new System.Collections.Generic.List<string>();
            if (language.IsMachine) tip.Add(Loc.T("language.menu.machine.tip"));
            // Laid over the one that shipped, or a language of the author's alone.
            if (language.IsUsers) tip.Add(Loc.T(language.ShippedPath != null ? "language.menu.yoursOver.tip" : "language.menu.yours.tip"));
            if (!string.IsNullOrWhiteSpace(language.Translators))
                tip.Add(Loc.F("language.menu.translators", "names", language.Translators));
            Choice(language.IsMachine ? Loc.F("language.menu.machine", "language", language.Name) : language.Name,
                   language.Code, tip.Count == 0 ? null : string.Join("\n\n", tip));
        }

        LanguageMenu.Items.Add(new Separator());
        void Action(string header, string tip, RoutedEventHandler click, bool enabled = true)
        {
            var item = new MenuItem { Header = header, ToolTip = tip, IsEnabled = enabled };
            // The tooltip is what says why it cannot be used.
            ToolTipService.SetShowOnDisabled(item, true);
            item.Click += click;
            LanguageMenu.Items.Add(item);
        }

        // Correcting the words on screen, where they are: a pencil beside each.
        // Not in English, which every translation is made from.
        bool english = Loc.Current.Code == Loc.EnglishCode;
        var onScreen = new MenuItem
        {
            Header = Loc.T("language.menu.editMode"),
            IsCheckable = true,
            IsChecked = UiTextMarks.IsOn(this),
            IsEnabled = !english,
            ToolTip = english ? Loc.T("language.menu.editMode.english") : Loc.T("language.menu.editMode.tip"),
        };
        ToolTipService.SetShowOnDisabled(onScreen, true);
        onScreen.Click += (_, _) => UiTextMarks.Set(this, onScreen.IsChecked);
        LanguageMenu.Items.Add(onScreen);
        Action(Loc.T("language.menu.findText"),
               english ? Loc.T("language.menu.editMode.english") : Loc.T("language.menu.findText.tip"),
               (_, _) => UiTextEditWindow.Open(this, null), enabled: !english);
        LanguageMenu.Items.Add(new Separator());

        Action(Loc.T("language.menu.newTranslation"), Loc.T("language.menu.newTranslation.tip"), (_, _) => NewTranslation());
        Action(Loc.T("language.menu.checkTranslation"), Loc.T("language.menu.checkTranslation.tip"), (_, _) => CheckTranslation());
        Action(Loc.T("language.menu.openFolder"), Loc.T("language.menu.openFolder.tip"), (_, _) => OpenLanguagesFolder());
    }

    /// <summary>
    /// Remember the choice, and switch to it - now, in place, with the pack
    /// and everything about it exactly as it was.
    /// </summary>
    private void ChooseLanguage(string code)
    {
        if (string.Equals(Services.EditorPrefs.Language, code, System.StringComparison.OrdinalIgnoreCase)) return;
        if (!Services.TestMode.Active) Services.EditorPrefs.Language = code;

        string effective = Loc.StartingCode(code);
        if (string.Equals(effective, Loc.Current.Code, System.StringComparison.OrdinalIgnoreCase)) return;
        SwitchLanguage(effective);
    }

    /// <summary>
    /// Show the editor in <paramref name="code"/> without closing it. The
    /// field being typed in is committed first, so nothing half-typed is
    /// caught between two languages; everything else follows
    /// <see cref="Loc.Changed"/>.
    /// </summary>
    internal void SwitchLanguage(string code)
    {
        CommitPendingEdits();
        Loc.Use(code);
    }

    /// <summary>
    /// Everything on screen, again, in the language just switched to.
    /// <para/>
    /// The texts the layout takes from <c>{l:T}</c> are bindings and have
    /// already changed by themselves. What is left is text worked out by code:
    /// the view model says its rows again, and every binding in the window is
    /// read again, so the ones that turn a value into words through a
    /// converter - a count's sentence, a choice's name - say it in the new
    /// language. Reading a binding again only ever sets what is shown; nothing
    /// is written back to the pack.
    /// <para/>
    /// Proven the only way that is certain, by looking: the screen walk builds
    /// the window in English, switches, and reads every tab - see
    /// <c>LanguageSwitchTests</c>.
    /// </summary>
    private void OnLanguageChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(OnLanguageChanged); return; }
        // English is what every translation is made from: nothing to correct.
        if (Loc.Current.Code == Loc.EnglishCode) UiTextMarks.Set(this, false);
        if (DataContext is MainViewModel vm) vm.RefreshLanguage();
        ReadBindingsAgain(this);
    }

    /// <summary>Every binding under <paramref name="root"/> - on screen or
    /// not, in the visual tree or only the logical one - read from its source
    /// again.</summary>
    internal static void ReadBindingsAgain(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        var found = new List<System.Windows.Data.BindingExpressionBase>();
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (!seen.Add(d)) continue;

            var values = d.GetLocalValueEnumerator();
            while (values.MoveNext())
            {
                var expression = System.Windows.Data.BindingOperations.GetBindingExpressionBase(d, values.Current.Property);
                if (expression != null) found.Add(expression);
            }

            if (d is System.Windows.Media.Visual || d is System.Windows.Media.Media3D.Visual3D)
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
                    stack.Push(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
            foreach (object child in LogicalTreeHelper.GetChildren(d))
                if (child is DependencyObject c) stack.Push(c);
            // What hangs off an element without being its child: a context
            // menu and a tooltip are built once and shown on demand.
            if (d is FrameworkElement fe)
            {
                if (fe.ContextMenu != null) stack.Push(fe.ContextMenu);
                if (fe.ToolTip is DependencyObject tip) stack.Push(tip);
            }
        }
        foreach (var expression in found) expression.UpdateTarget();
    }

    /// <summary>Start a translation of the author's own, or bring theirs up
    /// to date with this version's English.</summary>
    private void NewTranslation()
    {
        if (Services.TestMode.Active) return;
        string suggested = Loc.Current.Code != Loc.EnglishCode ? Loc.Current.Code
                         : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

        // The codes already here, so somebody updating one of theirs does not
        // have to guess whether typing it starts over. English is not one: it
        // is built in and there is no file to bring up to date.
        var here = Loc.Available()
                      .Where(l => l.Code != Loc.EnglishCode)
                      .Select(l => $"{l.Code} ({l.Name})")
                      .ToList();
        string message = Loc.T("language.new.prompt");
        if (here.Count > 0)
            message += "\n\n" + Loc.F("language.new.have", "codes", Loc.JoinAnd(here));

        string? code = TextPromptWindow.Prompt(this, Loc.T("language.new.title"), message, suggested);
        code = code?.Trim();
        if (string.IsNullOrEmpty(code)) return;
        if (TranslationFiles.NativeName(code) == null)
        {
            Box( Loc.F("language.new.unknownCode", "code", code), Loc.T("language.new.title"),
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var (path, existed) = TranslationFiles.CreateOrUpdate(code, Loc.UserFolder, Loc.ShippedFolder);
            Box( Loc.F(existed ? "language.new.updated" : "language.new.created", "path", path),
                            Loc.T("language.new.title"), MessageBoxButton.OK, MessageBoxImage.Information);
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            Box( ex.Message, Loc.T("language.new.title"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Read a translation file and say what is wrong with it, with
    /// the offer to put back keys a Replace All changed.</summary>
    private void CheckTranslation()
    {
        if (Services.TestMode.Active) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("language.check.dialogTitle"),
            Filter = Loc.T("language.check.filter") + " (*.txt)|*.txt",
            InitialDirectory = System.IO.Directory.Exists(Loc.UserFolder) ? Loc.UserFolder : Loc.ShippedFolder,
        };
        if (dialog.ShowDialog(this) != true) return;

        var file = Loc.Read(dialog.FileName);
        if (file == null)
        {
            Box( Loc.F("language.check.unreadable", "path", dialog.FileName),
                            Loc.T("language.check.dialogTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var result = Shared.TextCheck.Run(Loc.English, file, TranslationFiles.CodeOf(dialog.FileName));
        int fixable = result.Findings.Count(f => f.Kind == Shared.TextCheck.Kind.Unknown && f.Suggestion != null);
        bool fix = TextReportWindow.Show(this,
            Loc.F("language.check.reportTitle", "file", System.IO.Path.GetFileName(dialog.FileName)),
            TranslationFiles.Report(result),
            fixable > 0 ? Loc.P("language.check.fixKeys", fixable) : null);
        if (!fix) return;

        int done = TranslationFiles.PutKeysBack(dialog.FileName, result);
        Box( Loc.P("language.check.fixed", done, "backup", System.IO.Path.GetFileName(dialog.FileName) + ".bak"),
                        Loc.T("language.check.dialogTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ── File ▸ Pack translations ────────────────────────────────────

    /// <summary>The pack's folder, or null after saying the pack needs saving
    /// first: its translations live beside it.</summary>
    private string? PackFolderForTranslations()
    {
        string? root = ((MainViewModel)DataContext).PackRoot;
        if (root == null)
            Box( Loc.T("packText.saveFirst"), Loc.T("packText.title"),
                            MessageBoxButton.OK, MessageBoxImage.Information);
        return root;
    }

    /// <summary>Write the pack's text out to translate, or bring a
    /// translation up to date after the pack changed.</summary>
    private void PackTranslationNew_Click(object sender, RoutedEventArgs e)
    {
        if (Services.TestMode.Active) return;
        string? root = PackFolderForTranslations();
        if (root == null) return;

        string? code = TextPromptWindow.Prompt(this, Loc.T("packText.title"), Loc.T("language.new.prompt"), "");
        code = code?.Trim();
        if (string.IsNullOrEmpty(code)) return;
        if (TranslationFiles.NativeName(code) == null)
        {
            Box( Loc.F("language.new.unknownCode", "code", code), Loc.T("packText.title"),
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var (path, existed) = ((MainViewModel)DataContext).WithTranslationFilesCurrent(
                pack => PackTranslations.CreateOrUpdate(pack, root, code));
            Box( Loc.F(existed ? "packText.new.updated" : "packText.new.created", "path", path),
                            Loc.T("packText.title"), MessageBoxButton.OK, MessageBoxImage.Information);
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            Box( ex.Message, Loc.T("packText.title"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Translate the pack into the languages an author picks, by machine.
    /// <para/>
    /// A window rather than a prompt, because there are two things to decide -
    /// which languages, and whether to send the pack's text to somebody else's
    /// service at all - and the second one deserves to be read before the
    /// first is answered.
    /// </summary>
    private void PackTranslationTranslate_Click(object sender, RoutedEventArgs e)
    {
        if (Services.TestMode.Active) return;
        string? root = PackFolderForTranslations();
        if (root == null) return;

        ((MainViewModel)DataContext).WithTranslationFilesCurrent(pack =>
        {
            var window = new View.TranslatePackWindow(pack, root) { Owner = this };
            return window.ShowDialog();
        });
    }

    /// <summary>
    /// A guide picture clicked: open at full size, to zoom into (1.10.0). Its name over it is the section's heading
    /// or the topic's title (the button's Tag); the keyboard comes back to the picture on closing.
    /// </summary>
    private void GuidePicture_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Content: Image { Source: { } picture } } button) return;
        string caption = button.Tag as string is { Length: > 0 } heading ? heading
            : (DataContext as MainViewModel)?.GuideTopic?.Title ?? "";
        PictureViewer.Open(picture, caption, button);
    }

    /// <summary>
    /// A theme picked from the menu: the menu stays open for the next one to
    /// be tried (the author, 1.8.0) - the rows stay open on a click, and the
    /// menus above the row are opened again if putting the theme on closed
    /// them, which a change between EX and Classic does: it gives the menu
    /// templates of the other look.
    /// </summary>
    private void ThemeRow_Click(object sender, RoutedEventArgs e)
    {
        var open = new List<MenuItem>();
        for (var up = ItemsControl.ItemsControlFromItemContainer((DependencyObject)sender) as MenuItem; up != null;
             up = ItemsControl.ItemsControlFromItemContainer(up) as MenuItem)
            open.Insert(0, up);
        // After the command has put the theme on and the menu has been drawn
        // again in it.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            foreach (var menu in open)
                if (menu.IsLoaded && !menu.IsSubmenuOpen) menu.IsSubmenuOpen = true;
        }));
    }

    /// <summary>
    /// The status bar's issue count, clicked: the ModForge tab, on the list it
    /// counts (the author, 1.8.0: it "does nothing").
    /// </summary>
    private void StatusIssues_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        vm.SelectedTabIndex = MainTab.ModForge;
        if (vm.IsDocSearchActive) vm.DocQuery = "";
        vm.HomePage = SMSModForge.ViewModel.HomePage.Issues;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            IssueList.BringIntoView();
            if (IssueList.Items.Count > 0 && IssueList.SelectedIndex < 0) IssueList.SelectedIndex = 0;
            IssueList.Focus();
        }));
    }

    /// <summary>Go to one of the places a variable is used (1.8.0) - by the
    /// path the issue list goes to things by, so the two cannot disagree.</summary>
    private void VariableUse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkContentElement)?.DataContext is ViewModel.VariableUseRow { CanGo: true } row)
            NavigateToIssue(new ValidationIssue(Severity.Info, row.Use.Path, ""));
    }

    /// <summary>Go to one of the places that use a tab's record (Arco's visual round 2), by the same path.</summary>
    private void RecordUse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkContentElement)?.DataContext is ViewModel.RecordUseRow { CanGo: true } row)
            NavigateToIssue(new ValidationIssue(Severity.Info, row.Spot.Path, ""));
    }

    /// <summary>Go to one of the effects the picked one plays together with (2.0.0).</summary>
    private void EffectPartner_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkContentElement)?.DataContext is ViewModel.EffectPartnerRow row)
            NavigateToIssue(new ValidationIssue(Severity.Info, $"effects[{row.Effect.Key}]", ""));
    }

    /// <summary>Go to one of the places that switch to a music track (2026-12-08), by the same path.</summary>
    private void MusicUse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkContentElement)?.DataContext is ViewModel.MusicUseRow { CanGo: true } row)
            NavigateToIssue(new ValidationIssue(Severity.Info, row.Use.Path, ""));
    }

    /// <summary>Themes of one's own, made in a window of their own (1.8.0).</summary>
    private void CustomThemes_Click(object sender, RoutedEventArgs e)
    {
        if (Services.TestMode.Active) return;
        new View.CustomThemesWindow { Owner = this }.ShowDialog();
    }

    /// <summary>
    /// The pack's translations in a window of their own: how far along each
    /// is, and Transfer and Delete (<see cref="View.PackTranslationsWindow"/>).
    /// </summary>
    private void EditPackTranslations_Click(object sender, RoutedEventArgs e)
    {
        if (Services.TestMode.Active) return;
        string? root = PackFolderForTranslations();
        if (root == null) return;

        var vm = (MainViewModel)DataContext;
        var deleted = new List<string>();
        vm.WithTranslationFilesCurrent(pack =>
        {
            var window = new View.PackTranslationsWindow(pack, root, vm.TranslationSummaries) { Owner = this };
            window.ShowDialog();
            deleted.AddRange(window.Deleted);
            return window.Changed;
        });
        vm.AfterTranslationFilesEdited(deleted);
    }

    /// <summary>Check every translation the pack has against the pack as it
    /// stands, with the offer to put back keys a Replace All changed.</summary>
    private void PackTranslationCheck_Click(object sender, RoutedEventArgs e)
    {
        if (Services.TestMode.Active) return;
        string? root = PackFolderForTranslations();
        if (root == null) return;

        var all = ((MainViewModel)DataContext).WithTranslationFilesCurrent(
            pack => PackTranslations.CheckAll(pack, root));
        if (all.Count == 0)
        {
            Box( Loc.T("packText.check.none"), Loc.T("packText.title"),
                            MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var report = new System.Text.StringBuilder();
        foreach (var c in all)
        {
            if (report.Length > 0) report.AppendLine().AppendLine();
            string file = System.IO.Path.GetFileName(c.Path);
            string? language = TranslationFiles.NativeName(c.Code);
            report.AppendLine(language == null
                ? Loc.F("packText.check.unknownLanguage", "file", file)
                : Loc.F("packText.check.file", "language", language, "code", c.Code, "file", file));
            report.Append(TranslationFiles.Report(c.Result, pack: true));
        }

        int fixable = all.Sum(c => c.Result.Findings.Count(f => f.Kind == Shared.TextCheck.Kind.Unknown && f.Suggestion != null));
        bool fix = TextReportWindow.Show(this, Loc.T("packText.title"), report.ToString(),
                                         fixable > 0 ? Loc.P("language.check.fixKeys", fixable) : null);
        if (!fix) return;

        int done = 0;
        var backups = new List<string>();
        foreach (var c in all)
        {
            int put = TranslationFiles.PutKeysBack(c.Path, c.Result);
            if (put == 0) continue;
            done += put;
            backups.Add(System.IO.Path.GetFileName(c.Path) + ".bak");
        }
        Box( Loc.P("language.check.fixed", done, "backup", Loc.JoinAnd(backups)),
                        Loc.T("packText.title"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>The pack's translations folder, in Explorer.</summary>
    private void PackTranslationOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Services.TestMode.Active) return;
        string? root = PackFolderForTranslations();
        if (root == null) return;
        string folder = PackTranslations.FolderOf(root);
        System.IO.Directory.CreateDirectory(folder);
        System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\"");
    }

    /// <summary>The author's own languages folder, in Explorer.</summary>
    private void OpenLanguagesFolder()
    {
        if (Services.TestMode.Active) return;
        System.IO.Directory.CreateDirectory(Loc.UserFolder);
        System.Diagnostics.Process.Start("explorer.exe", "\"" + Loc.UserFolder + "\"");
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        // A check somebody asked for answers in a dialog, because they are
        // waiting for the answer. The automatic one uses the toast.
        _updates.Report = message => Box( message, Loc.T("update.report.title"),
            MessageBoxButton.OK, MessageBoxImage.Information);
        try { await _updates.OnDemandAsync(); }
        finally { _updates.Report = ToastReport; }
    }

    /// <summary>How the automatic path says something went wrong: the same
    /// line the progress uses, left up long enough to read. A window would
    /// undo the point of the setting that got us here.</summary>
    private void ToastReport(string message)
    {
        ShowUpdateToast(message);
        var hide = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(8),
        };
        hide.Tick += (_, _) => { hide.Stop(); HideUpdateToast(); };
        hide.Start();
    }

    private void SetGameFolder_Click(object sender, RoutedEventArgs e)
    {
        // Shared with the update prompt, which offers the same thing when it
        // notices the folder has never been set. Both have to agree about what
        // counts as a game folder - see View.GameFolderPrompt.
        if (View.GameFolderPrompt.Ask(this))
            Box( Loc.T("gameFolder.saved"),
                Loc.T("gameFolder.title"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowUpdateToast(string text)
    {
        UpdateToastText.Text = text;
        if (UpdateToast.Opacity < 1)
            UpdateToast.BeginAnimation(OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(
                    1, TimeSpan.FromSeconds(0.15)));
    }

    private void HideUpdateToast()
        => UpdateToast.BeginAnimation(OpacityProperty,
               new System.Windows.Media.Animation.DoubleAnimation(
                   0, TimeSpan.FromSeconds(0.3)));
    // ── Spell check on the node Text box ─────────────────────────────────

    /// <summary>
    /// Offers to put every name this pack invents — characters, actors, places,
    /// NPCs — into the Windows dictionary in one go, so the cast stops
    /// squiggling without the author right-clicking each one.
    /// <para/>
    /// It asks first, and it is a menu item rather than something that happens
    /// on load, because the destination is the author's machine-wide dictionary
    /// shared with every other app. WPF's app-scoped alternative
    /// (<c>SpellCheck.CustomDictionaries</c>) would have needed no permission at
    /// all, but it is silently ignored on Windows 11 — see
    /// <see cref="SMSModForge.Services.SpellingDictionary"/>.
    /// </summary>
    private void AddPackNamesToDictionary_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        var words = SMSModForge.Services.SpellingDictionary.CollectPackWords(vm.Pack);
        var known = new HashSet<string>(
            SMSModForge.Services.SpellingDictionary.ReadWindowsUserDictionary(),
            StringComparer.OrdinalIgnoreCase);
        var pending = words.Where(w => !known.Contains(w)).ToList();

        if (pending.Count == 0)
        {
            Box(
                Loc.T("spelling.allKnown"),
                Loc.T("spelling.addNames.title"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Every name, never an "…and N more": this is a prompt to write to the
        // author's machine-wide dictionary, so they get to read the whole list
        // before agreeing to it. Broken into short lines rather than one
        // paragraph — 60-odd comma-separated names are unreadable as prose.
        const int perLine = 6;
        string list = string.Join("\n", pending
            .Select((w, i) => new { w, i })
            .GroupBy(x => x.i / perLine)
            .Select(g => string.Join(", ", g.Select(x => x.w))));

        var answer = Box(
            Loc.P("spelling.addNames.ask", pending.Count, "names", list),
            Loc.T("spelling.addNames.title"), MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;

        int added = SMSModForge.Services.SpellingDictionary.AddToWindowsDictionary(pending);
        if (added < 0)
        {
            Box(
                Loc.F("spelling.writeFailed", "path", SMSModForge.Services.SpellingDictionary.WindowsUserDictionaryPath),
                Loc.T("spelling.addNames.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Windows' checker reloads the file on its own schedule (measured at
        // 0.5–2.5s), so re-run the text through it once that's elapsed rather
        // than leaving stale underlines on screen.
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = SMSModForge.Services.SpellingDictionary.ReloadDelay,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            // The rows' remembered answers are now out of date too.
            SMSModForge.Services.Speller.Forget();
            var text = NodeTextBox.Text;
            if (string.IsNullOrEmpty(text)) return;
            NodeTextBox.Text = "";
            NodeTextBox.Text = text;
        };
        timer.Start();

        Box( Loc.P("spelling.added", added),
            Loc.T("spelling.addNames.title"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>
    /// Builds the node Text box's context menu. WPF's own spelling menu is
    /// internal and disappears the moment a control carries a ContextMenu of
    /// its own, so the suggestions are reproduced here and joined by the two
    /// commands the editor adds: ignore for this session, or add the word to the
    /// Windows dictionary for good.
    /// <para/>
    /// Away from a misspelling this falls back to the ordinary editing
    /// commands, which would otherwise be lost along with the built-in menu.
    /// </summary>
    // ── The formatting buttons over the dialogue line ────────────────
    //
    // Thin on purpose: what a tag IS lives in MarkupTextBox.Markup, and what
    // wrapping MEANS lives in MarkupTextBox.Surround, which the keyboard
    // shortcuts go through as well. These four are the click half of it.

    private void MarkupBold_Click(object sender, RoutedEventArgs e)
        => NodeTextBox?.Surround(View.Controls.MarkupTextBox.Markup.OpenBold,
                                 View.Controls.MarkupTextBox.Markup.CloseBold);

    private void MarkupItalic_Click(object sender, RoutedEventArgs e)
        => NodeTextBox?.Surround(View.Controls.MarkupTextBox.Markup.OpenItalic,
                                 View.Controls.MarkupTextBox.Markup.CloseItalic);

    private void MarkupColor_Click(object sender, RoutedEventArgs e)
        => NodeTextBox?.SurroundWithColor();

    /// <summary>
    /// What the picker chose, as a value to write in a <c>&lt;color=…&gt;</c>
    /// tag - or null when it was cancelled.
    /// <para/>
    /// The picker hands back the pack's own form, <c>#RRGGBBAA</c>, which the
    /// game reads too; six digits are written where it is opaque because that
    /// is the form a person reads back. Separate from the lambda that calls it
    /// so a test can put the picker's own output through the same conversion
    /// the button uses, rather than a hex string somebody typed into a test.
    /// </summary>
    internal static string? ColorTagValue(string? picked)
        => picked != null
           && SMSModForge.Services.ColorMath.TryParse(picked, out byte r, out byte g, out byte b, out byte a)
            ? Rendering.TmpColor.ToTagValue(r, g, b, a)
            : null;

    private void MarkupSize_Click(object sender, RoutedEventArgs e)
        => NodeTextBox?.Surround(View.Controls.MarkupTextBox.Markup.OpenSize,
                                 View.Controls.MarkupTextBox.Markup.CloseSize);

    /// <summary>
    /// The pack's auto-trigger patterns, under the button: pick one to write
    /// it into the line, or press its play button to hear what it plays.
    /// </summary>
    private void SfxPattern_Click(object sender, RoutedEventArgs e)
    {
        if (NodeTextBox == null) return;
        var menu = SfxPatternMenu(NodeTextBox.InsertionPoint);
        if (menu == null) return;
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>
    /// The list behind that button, writing into the line at
    /// <paramref name="at"/> - read before the menu opens, since a menu takes
    /// the keyboard and the box only vouches for its caret while it has it.
    /// </summary>
    internal ContextMenu? SfxPatternMenu(int at)
    {
        if (DataContext is not MainViewModel vm || NodeTextBox == null) return null;
        var menu = new ContextMenu();
        var options = vm.SfxPatternOptions();
        if (options.Count == 0)
            menu.Items.Add(new MenuItem { Header = Loc.T("dialogues.sfxPattern.none"), IsEnabled = false });

        foreach (var option in options)
        {
            // The play button leads the row, so every one of them lines up.
            var play = new Button
            {
                Content = "▶",   // English on purpose: a play symbol, not a word.
                Width = 22, Height = 20, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0),
                Focusable = false,
                ToolTip = Loc.F("dialogues.sfxPattern.play.tip", "sound", option.SfxName),
                IsEnabled = vm.PlaySfxCommand.CanExecute(option.Sfx),
            };
            var sound = option.Sfx;
            play.Click += (_, args) => { vm.PlaySfxCommand.Execute(sound); args.Handled = true; };

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(play);
            row.Children.Add(new TextBlock { Text = option.Pattern, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = option.SfxName, Opacity = 0.6, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });

            var item = new MenuItem { Header = row, ToolTip = Loc.F("dialogues.sfxPattern.item.tip", "sound", option.SfxName) };
            string pattern = option.Pattern;
            item.Click += (_, _) => NodeTextBox.Insert(pattern, at);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void NameToken_Click(object sender, RoutedEventArgs e)
    {
        if (NodeTextBox == null) return;
        var menu = NameTokenMenu(NodeTextBox.InsertionPoint);
        if (menu == null) return;
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>
    /// The list behind the name button (1.9.0): a character's <c>{name:key}</c>,
    /// written into the line at <paramref name="at"/>. Who speaks here first, the
    /// pack's own next, the game's whole cast last and folded away.
    /// </summary>
    internal ContextMenu? NameTokenMenu(int at)
    {
        if (DataContext is not MainViewModel vm || NodeTextBox == null) return null;
        var (speaking, own, games) = vm.NameTokenOptions();
        var menu = new ContextMenu();

        MenuItem Row(MainViewModel.NameTokenOption option)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = option.Shown, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = option.Token, Opacity = 0.6, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var item = new MenuItem { Header = row, ToolTip = Loc.F("dialogues.nameToken.item.tip", "name", option.Shown) };
            string token = option.Token;
            item.Click += (_, _) => NodeTextBox.Insert(token, at);
            return item;
        }
        void Heading(string key) => HeadingText(Loc.T(key));
        void HeadingText(string text)
            => menu.Items.Add(new MenuItem { Header = text, IsEnabled = false, FontWeight = FontWeights.SemiBold });

        if (speaking.Count > 0)
        {
            Heading("dialogues.nameToken.speaking");
            foreach (var o in speaking) menu.Items.Add(Row(o));
        }
        if (own.Count > 0)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            // Under the pack's name (2.0.0, Arco's visual round); "This pack's characters" while it has none.
            HeadingText(OptionGroups.PackName == OptionGroups.ThisPack ? Loc.T("dialogues.nameToken.own") : OptionGroups.PackName);
            foreach (var o in own) menu.Items.Add(Row(o));
        }
        if (games.Count > 0)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var all = new MenuItem { Header = Loc.T("dialogues.nameToken.games") };
            foreach (var o in games) all.Items.Add(Row(o));
            menu.Items.Add(all);
        }
        return menu;
    }

    private void NodeTextBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var box = NodeTextBox;

        // Right-clicking doesn't move the caret, so the word under the POINTER
        // is what the user means. Keyboard-invoked menus (Shift+F10) report
        // -1 for position; fall back to the caret there.
        int index = e.CursorLeft < 0
            ? box.CaretIndex
            : box.GetCharacterIndexFromPoint(Mouse.GetPosition(box), snapToText: true);

        var menu = new System.Windows.Controls.ContextMenu();
        SpellingError? error = index >= 0 ? box.GetSpellingError(index) : null;

        if (error != null)
        {
            var suggestions = error.Suggestions.Take(6).ToList();
            if (suggestions.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = Loc.T("spelling.noSuggestions"), IsEnabled = false });
            }
            else
            {
                foreach (var suggestion in suggestions)
                {
                    var item = new MenuItem { Header = suggestion, FontWeight = FontWeights.Bold };
                    string chosen = suggestion;
                    item.Click += (_, _) => error.Correct(chosen);
                    menu.Items.Add(item);
                }
            }
            menu.Items.Add(new Separator());

            // The click lands wherever the pointer was, which is usually the
            // MIDDLE of the word — ask for the error's real extent rather than
            // slicing from the click position and capturing half a word.
            int start = box.GetSpellingErrorStart(index);
            int length = box.GetSpellingErrorLength(index);
            string word = start >= 0 && length > 0 && start + length <= box.Text.Length
                ? box.Text.Substring(start, length)
                : "";

            var ignore = new MenuItem { Header = Loc.T("spelling.ignoreAll"), ToolTip = Loc.T("spelling.ignoreAll.tip") };
            ignore.Click += (_, _) => error.IgnoreAll();
            menu.Items.Add(ignore);

            var add = new MenuItem
            {
                Header = string.IsNullOrEmpty(word) ? Loc.T("spelling.addToDictionary") : Loc.F("spelling.addWord", "word", word),
                IsEnabled = !string.IsNullOrEmpty(word),
                ToolTip = Loc.T("spelling.addToDictionary.tip"),
            };
            add.Click += (_, _) =>
            {
                if (!SMSModForge.Services.SpellingDictionary.AddToWindowsDictionary(word))
                {
                    Box(
                        Loc.F("spelling.writeFailed", "path", SMSModForge.Services.SpellingDictionary.WindowsUserDictionaryPath),
                        Loc.T("spelling.addToDictionary"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                // The platform checker reloads the file on its own schedule, so
                // the squiggle can linger for a moment after the write. Ignoring
                // it clears the underline now; the dictionary entry is what makes
                // it stick for every later session and every other app.
                error.IgnoreAll();

                // The rows in the list keep the answers they were given, so
                // they are told to ask again once Windows has read the file.
                var reload = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = SMSModForge.Services.SpellingDictionary.ReloadDelay,
                };
                reload.Tick += (_, _) => { reload.Stop(); SMSModForge.Services.Speller.Forget(); };
                reload.Start();
            };
            menu.Items.Add(add);
            menu.Items.Add(new Separator());
        }

        foreach (var (header, command) in new (string, RoutedUICommand)[]
                 {
                     (Loc.T("edit.cut"), ApplicationCommands.Cut),
                     (Loc.T("edit.copy"), ApplicationCommands.Copy),
                     (Loc.T("edit.paste"), ApplicationCommands.Paste),
                     (Loc.T("edit.selectAll"), ApplicationCommands.SelectAll),
                 })
        {
            menu.Items.Add(new MenuItem { Header = header, Command = command, CommandTarget = box });
        }

        box.ContextMenu = menu;
    }

    /// <summary>
    /// Commits the leaving field's edit (for LostFocus-bound boxes) and snapshots
    /// the undo history. Keeps text-field edits as one undo step each.
    /// </summary>
    private void OnAnyLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (e.OldFocus is System.Windows.Controls.TextBox tb) WriteIfTyped(tb.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty));
        // Only when something has been said to edit the pack since the last step (1.10.0): this comes with every
        // move of the keyboard's focus, and looking at the whole pack each time was 63 ms of it on a large pack.
        vm.Undo.CheckpointIfTouched();
    }

    /// <summary>
    /// Wires the File-menu accelerators (Ctrl+N/O/S, Ctrl+Shift+S, Ctrl+E, F5) to
    /// their commands. The menu items only carry <c>InputGestureText</c>, which is
    /// display-only — it shows the hint but registers nothing. WPF
    /// <see cref="KeyBinding"/>s don't inherit DataContext either, so a XAML
    /// <c>{Binding}</c> on their Command would bind to null; registering them here
    /// against the VM directly is what actually makes the shortcuts fire.
    /// </summary>
    private void RegisterShortcuts(MainViewModel vm)
    {
        void Bind(ICommand command, Key key, ModifierKeys modifiers)
            => InputBindings.Add(new KeyBinding(command, key, modifiers));

        // Keyboard shortcuts don't move focus, so a LostFocus-bound field being
        // edited wouldn't have committed yet. Flush first for anything that
        // reads/persists the model. (Menu clicks already move focus, so they're
        // fine without this.)
        //
        // Deliberately NOT a RelayCommand: RelayCommand.Executing is static and
        // the undo service subscribes to it, so wrapping one command in another
        // fired the checkpoint twice per keypress. On Ctrl+Z that meant pushing
        // the current state and immediately undoing back to it — the first
        // press appeared to do nothing at all.
        void BindFlush(RelayCommand command, Key key, ModifierKeys modifiers)
            => InputBindings.Add(new KeyBinding(
                new PassThroughCommand(() => { CommitPendingEdits(); command.Execute(null); },
                                       () => command.CanExecute(null)),
                key, modifiers));

        Bind(vm.NewPackCommand,      Key.N,  ModifierKeys.Control);
        Bind(vm.OpenPackCommand,     Key.O,  ModifierKeys.Control);
        BindFlush(vm.SavePackCommand,   Key.S,  ModifierKeys.Control);
        BindFlush(vm.SavePackAsCommand, Key.S,  ModifierKeys.Control | ModifierKeys.Shift);
        BindFlush(vm.ExportPackCommand,   Key.E,  ModifierKeys.Control);
        BindFlush(vm.ExportPackAsCommand, Key.E,  ModifierKeys.Control | ModifierKeys.Shift);
        Bind(vm.ValidateCommand,     Key.F5, ModifierKeys.None);
        // The node in the Dialogues tab when its nodes were clicked last; see
        // MainViewModel.NodeKeysActive.
        Bind(vm.DuplicateHereCommand, Key.D, ModifierKeys.Control);

        // Undo/redo. What is being typed is committed first, so a not-yet-left
        // edit is captured before the snapshot; the command itself checkpoints
        // (via RelayCommand.Executing) then undoes/redoes. The keys are the
        // window's whether or not there is anything to undo yet (1.10.0): that
        // is only known once what is being typed is in the pack - asked before,
        // Ctrl+Z in a box whose text is written as it is left did nothing.
        void BindHistory(RelayCommand command, Key key, ModifierKeys modifiers)
            => InputBindings.Add(new KeyBinding(new PassThroughCommand(() => History(command), () => true), key, modifiers));
        BindHistory(vm.UndoCommand, Key.Z, ModifierKeys.Control);
        BindHistory(vm.RedoCommand, Key.Y, ModifierKeys.Control);
        BindHistory(vm.RedoCommand, Key.Z, ModifierKeys.Control | ModifierKeys.Shift);

        // And the Undo and Redo commands themselves, which is how the key arrives from a text box: a box maps
        // Ctrl+Z and Ctrl+Y to its own Undo and Redo before the window's keys are asked, and WPF marks a key
        // mapped to a command as dealt with whether or not the command could run. With the boxes' own memory
        // off (MainWindow.History.cs) theirs never can - so the key, pressed in a box, did nothing at all,
        // which only a key really pressed showed (RealKeys, 1.10.0). A command nobody below could run comes
        // up to here, and here it always can.
        void AnswerHistory(RoutedUICommand asked, RelayCommand command)
            => CommandBindings.Add(new CommandBinding(asked,
                (_, e) => { History(command); e.Handled = true; },
                (_, e) => { e.CanExecute = true; e.Handled = true; }));
        AnswerHistory(ApplicationCommands.Undo, vm.UndoCommand);
        AnswerHistory(ApplicationCommands.Redo, vm.RedoCommand);
    }

    /// <summary>
    /// Hotkeys of the lists INSIDE a tab. The tabs' own lists get theirs from
    /// the bar over them (<see cref="View.Controls.NavigatorBar"/>), which binds
    /// each key from the same command as its button. All of them fire only
    /// while their list has keyboard focus, so Del can't nuke a unit while the
    /// user is editing in the right pane, and Ctrl+C/V never competes with a
    /// TextBox. (Ctrl+D duplicate is window-wide as well, see
    /// <see cref="RegisterShortcuts"/>.)
    /// </summary>
    private void RegisterListShortcuts(MainViewModel vm)
    {
        // The dialogue node list is its own clipboard scope: Ctrl+C/V there
        // move NODE SUBTREES, not pack units. Its keys come from the bar under
        // it, like a tab's list. Paste always lands the subtree as a sibling
        // directly below the selected node; the context menu offers "as child"
        // / "as new root" for the cases that need them.
        //
        // Which of the dialogue and its nodes the keys are about: whichever
        // was clicked last. Tunnelling, the outer pane hears a click first and
        // the node panes last, so a click on a node ends as "nodes".
        void Scope(UIElement pane, bool nodes)
        {
            pane.PreviewMouseDown += (_, _) => vm.NodeKeysActive = nodes;
            pane.PreviewGotKeyboardFocus += (_, _) => vm.NodeKeysActive = nodes;
        }
        Scope(DialogueListPane, false);
        Scope(VanillaDialogueList, false);
        Scope(DialogueMiddlePane, false);
        Scope(DialogueNodesBox, true);
        Scope(NodeEditorPane, true);

        vm.NodeMade += node => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            NodeList.ScrollIntoView(node);
            NodeList.UpdateLayout();
            if (NodeList.ItemContainerGenerator.ContainerFromItem(node) is ListBoxItem row) row.Focus();
        });

        // The UI tree is a third clipboard scope (a UI OBJECT), and the quest
        // task lists have keys too: all from the bars over them, bound to the
        // selected screen's or quest's commands as the selection moves.
    }

    /// <summary>
    /// The Actor picker as wide as the longest name it lists, with its face and
    /// its arrow (the author, 1.8.0: "Width fits the longest actor name") - a
    /// name is a few letters, and a box the width of the column read as a place
    /// for a sentence. Measured in the box's own font, so it is right in every
    /// theme and at every display scaling; again whenever the names change.
    /// </summary>
    private void FitActorPickerToItsNames(MainViewModel vm)
    {
        bool queued = false;
        void Fit()
        {
            queued = false;
            var typeface = new System.Windows.Media.Typeface(NodeActorPicker.FontFamily, NodeActorPicker.FontStyle,
                                                             NodeActorPicker.FontWeight, NodeActorPicker.FontStretch);
            double pixelsPerDip = System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double widest = 0;
            // As the names are shown: capitalised (View.CapitalizedBox).
            foreach (string name in vm.ActorOptions.Select(View.Converters.CapitalizedConverter.Of))
                widest = Math.Max(widest, new System.Windows.Media.FormattedText(
                    name, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface,
                    NodeActorPicker.FontSize, System.Windows.Media.Brushes.Black, pixelsPerDip).WidthIncludingTrailingWhitespace);
            // The face and its gap, then the arrow, the padding and the border.
            NodeActorPicker.Width = Math.Max(ActorPickerNarrowest, Math.Ceiling(widest) + 30 + 44);
        }
        vm.ActorOptions.CollectionChanged += (_, _) =>
        {
            if (queued) return;
            queued = true;
            Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Background);
        };
        Fit();
    }

    /// <summary>Wide enough to type a new name into while the list is short.</summary>
    internal const double ActorPickerNarrowest = 160;

    /// <summary>
    /// One handler set for every list with folders (Places, NPCs, Dialogues, Scenes, Music, Sounds, Wallpapers, FX,
    /// Quests, Variables, Rules): selection forwarding, Ctrl/Shift multi-selection, group drag-drop into folders, and a
    /// row brought into sight when the tree asks (a new one, 2.0.0) - wired once against <see cref="UnitTreeController"/>.
    /// </summary>
    private void WireUnitTree(System.Windows.Controls.TreeView tv, MainViewModel vm, UnitTreeController ctrl)
    {
        Point dragStart = default;
        UnitTreeItem? dragItem = null;

        // A new row is scrolled to once its folders have opened and the rows are made.
        ctrl.ShowRequested += node => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (!tv.IsVisible) return;
            tv.UpdateLayout();
            if (ContainerOf(tv, node) is { } row)
                (row.Template?.FindName("Bd", row) as FrameworkElement ?? row).BringIntoView();
        }));

        static UnitTreeItem? ItemAt(DependencyObject? src)
        {
            while (src != null && src is not System.Windows.Controls.TreeViewItem)
                src = View.TreeWalk.Up(src);
            return (src as System.Windows.Controls.TreeViewItem)?.DataContext as UnitTreeItem;
        }

        tv.SelectedItemChanged += (_, e) => ctrl.Selected = e.NewValue as UnitTreeItem;

        tv.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragStart = e.GetPosition(null);
            var item = ItemAt(e.OriginalSource as DependencyObject);

            if (item != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                item.IsMultiSelected = !item.IsMultiSelected;
                dragItem = null;
                e.Handled = true;   // anchor selection (and detail pane) stays put
                return;
            }
            if (item != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                var visible = ctrl.FlattenVisible().ToList();
                int a = ctrl.Selected != null ? visible.IndexOf(ctrl.Selected) : -1;
                int b = visible.IndexOf(item);
                if (b >= 0)
                {
                    if (a < 0) a = b;
                    for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++)
                        visible[i].IsMultiSelected = true;
                }
                dragItem = null;
                e.Handled = true;
                return;
            }
            // Plain click: a marked item keeps the group (so a group drag can
            // start from it); anywhere else dissolves it.
            if (item == null || !item.IsMultiSelected)
                ctrl.ClearMultiSelection();

            dragItem = item;
        };

        tv.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || dragItem == null) return;
            var pos = e.GetPosition(null);
            if (Math.Abs(pos.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(pos.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            DragDrop.DoDragDrop(tv, new DataObject("UnitTreeItem", dragItem), DragDropEffects.Move);
            dragItem = null;
        };

        tv.Drop += (_, e) =>
        {
            if (e.Data.GetData("UnitTreeItem") is not UnitTreeItem dragged) return;
            var target = ItemAt(e.OriginalSource as DependencyObject);
            // An item dragged from ANOTHER tab's tree isn't in this tree —
            // Move's parent lookup fails and it no-ops, so cross-tree drops
            // are inert rather than corrupting.
            if (dragged.IsMultiSelected) ctrl.MoveMultiSelected(target);
            else ctrl.Move(dragged, target);
            e.Handled = true;
        };
    }

    /// <summary>The row drawn for a node of a tree, its folders' rows made on the way down; null when it is not in it.</summary>
    internal static System.Windows.Controls.TreeViewItem? ContainerOf(System.Windows.Controls.ItemsControl parent, object node)
    {
        if (parent.ItemContainerGenerator.ContainerFromItem(node) is System.Windows.Controls.TreeViewItem direct) return direct;
        foreach (var item in parent.Items)
        {
            if (item is not UnitFolderNode folder || !folder.IsExpanded) continue;
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is not System.Windows.Controls.TreeViewItem row) continue;
            row.UpdateLayout();
            if (ContainerOf(row, node) is { } found) return found;
        }
        return null;
    }

    /// <summary>A map button's card clicked anywhere picks it: the Map tab's picture goes to its ring (2.0.0).</summary>
    private void MapButtonCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && (sender as FrameworkElement)?.DataContext is MapButtonViewModel b
            && !ReferenceEquals(vm.SelectedMapButton, b))
            vm.SelectedMapButton = b;
    }

    /// <summary>One of the game's map buttons clicked in its list picks it: the Map tab's picture shows it.</summary>
    private void GameMapRow_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && (sender as FrameworkElement)?.DataContext is GameMapRow row) vm.GameMap.Selected = row;
    }

    /// <summary>A map button's card scrolled to its top, when none of it is in sight: a card clicked into is left
    /// where it is.</summary>
    private void ShowMapCard(ItemsControl list, object picked)
    {
        if (list.ItemContainerGenerator.ContainerFromItem(picked) is not FrameworkElement card || !card.IsVisible) return;
        var at = card.TransformToAncestor(MapCards).TransformBounds(new Rect(card.RenderSize));
        if (at.Bottom > 0 && at.Top < MapCards.ViewportHeight) return;
        card.BringIntoView(new Rect(0, 0, card.ActualWidth, Math.Min(card.ActualHeight, MapCards.ViewportHeight)));
    }

    /// <summary>A slider let go of, or moved with the keys: one undo step for
    /// where it was left, rather than one for every value it passed.</summary>
    private void UndoStep_Event(object sender, RoutedEventArgs e)
        => (DataContext as MainViewModel)?.Undo.Checkpoint();

    /// <summary>Rename on a folder's right-click menu: its name becomes a box
    /// where it stands (see <see cref="FolderRename"/>).</summary>
    private void FolderRenameMenu_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is IRenamableFolder folder)
            folder.IsRenaming = true;
    }

    /// <summary>A colour on a folder's right-click menu (2.0.0): its Tag is the colour, "" none, "custom" the picker.</summary>
    private void FolderColour_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement item || item.DataContext is not UnitFolderNode folder || folder.Owner is null) return;
        var tag = item.Tag as string ?? "";
        if (tag == "custom")
        {
            // The picker guards itself under TestMode (returns null: nothing changes).
            if (View.ColorPickerWindow.Pick(this, folder.Color ?? "#E5484D") is not { } picked) return;
            tag = picked;
        }
        folder.Owner.SetColor(folder, tag);
    }

    private void UnitAddFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UnitTreeController ctrl) return;
        (DataContext as MainViewModel)?.Undo.Checkpoint();
        ctrl.AddFolder();
    }

    /// <summary>
    /// Commits the focused control's in-progress edit to its bound source. A
    /// TextBox with the default LostFocus trigger (e.g. the node Timeout box)
    /// hasn't written its text to the model while it still has keyboard focus;
    /// without this, a Ctrl+S / tab switch / close that doesn't move focus
    /// would persist the stale value. Safe to call when nothing relevant is
    /// focused.
    /// <para/>
    /// Also walks up to an enclosing editable ComboBox: while its edit box has
    /// focus, the focused element is the ComboBox's internal TextBox, whose
    /// binding is NOT the view-model one — the binding lives on the ComboBox's
    /// own Text property, so committing the inner box alone would be a no-op.
    /// </summary>
    /// <summary>
    /// A plain <see cref="ICommand"/> for input bindings that need to run
    /// something before delegating. Unlike <see cref="RelayCommand"/> it raises
    /// no static Executing event, so wrapping a command doesn't duplicate the
    /// undo checkpoint that event drives.
    /// </summary>
    private sealed class PassThroughCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public PassThroughCommand(Action execute, Func<bool> canExecute)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object? parameter) => _canExecute();
        public void Execute(object? parameter) => _execute();

        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
    }

    // ── Where did that tab change come from? ─────────────────────────────
    //
    // Written to catch the editor switching tabs on its own, and it caught it:
    // a toolbar button handing focus back to a tab header at the end of its
    // click (fixed in App.xaml, on the ToolBar style). Kept as a guard, since
    // nothing else about the editor makes a stray tab change visible.
    // Deliberate switches call ExpectTabChange first; whatever is left gets
    // logged with its stack. See Services.TabChangeWatch.

    private string? _expectedTabChange;
    private int _lastTabIndex = -1;

    /// <summary>Announce a tab switch that is somebody’s decision, so the
    /// watch below stays quiet about it.</summary>
    private void ExpectTabChange(string why)
    {
        _expectedTabChange = why;
        // Single-shot. A click on the tab already showing announces a switch
        // that never happens, and an expectation left lying around would go on
        // to excuse the next one - which is the one we are trying to catch.
        // Input priority runs once the click has been handled through, by
        // which time a real switch has already been noted.
        Dispatcher.BeginInvoke(new Action(() => _expectedTabChange = null),
                               System.Windows.Threading.DispatcherPriority.Input);
    }

    private void NoteTabChange()
    {
        int now = MainTabs.SelectedIndex;
        if (now != _lastTabIndex && _expectedTabChange == null)
        {
            var focused = Keyboard.FocusedElement;
            string focus = focused?.GetType().Name ?? "<none>";
            if (focused is DependencyObject d &&
                Ancestor<System.Windows.Controls.TabItem>(d) is { } owner)
                focus += " inside tab " + (owner.Header?.ToString() ?? "?");   // English on purpose: written to the tab-change log.
            if (focused is System.Windows.FrameworkElement { Name.Length: > 0 } named)
                focus += " named " + named.Name;

            Services.TabChangeWatch.Unexplained(
                TabLabel(_lastTabIndex), TabLabel(now), focus, Environment.StackTrace);
        }
        _lastTabIndex = now;
        _expectedTabChange = null;
    }

    private string TabLabel(int index)
    {
        if (index < 0 || index >= MainTabs.Items.Count) return index.ToString();
        var header = (MainTabs.Items[index] as System.Windows.Controls.TabItem)?.Header;
        return $"[{index}] {header}";
    }

    /// <summary>
    /// Keep the tab headers out from under "Editing in", which sits at the
    /// right end of their row. The row is the tab control's own, laid out by
    /// its own template, and knows nothing of what is drawn over it: without
    /// room kept at its end, a narrow window slides the last tabs underneath
    /// the language list, where they can be seen but not clicked. Their panel
    /// wraps onto a second row before it reaches the list instead.
    /// </summary>
    internal void KeepTabsClearOfLanguage()
    {
        double room = EditingLanguageBar.ActualWidth + EditingLanguageBar.Margin.Right + 8;

        // An EX theme stands the tabs down the side, and the language sits over
        // the pack's name in the header instead: that is what makes room.
        if (MainTabs.Template?.FindName("PackHeader", MainTabs) is FrameworkElement packHeader)
        {
            var at = packHeader.Margin;
            if (Math.Abs(at.Right - room) >= 0.5) packHeader.Margin = new Thickness(at.Left, at.Top, room, at.Bottom);
            return;
        }

        // Its own row: a page inside it can hold a tab control of its own.
        var headers = Descendant<System.Windows.Controls.Primitives.TabPanel>(
            MainTabs, p => ReferenceEquals(p.TemplatedParent, MainTabs));
        if (headers == null) return;
        var margin = headers.Margin;
        if (Math.Abs(margin.Right - room) < 0.5) return;
        headers.Margin = new Thickness(margin.Left, margin.Top, room, margin.Bottom);
    }

    /// <summary>First descendant of the given type in the visual tree that
    /// <paramref name="wanted"/> accepts.</summary>
    private static T? Descendant<T>(DependencyObject from, Func<T, bool> wanted) where T : DependencyObject
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(from);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(from, i);
            if (child is T hit && wanted(hit)) return hit;
            var deeper = Descendant(child, wanted);
            if (deeper != null) return deeper;
        }
        return null;
    }

    /// <summary>Nearest ancestor of the given type, walking the visual tree and
    /// stepping across to the logical one where the visual one runs out (a
    /// popup’s contents, a template’s host).</summary>
    private static T? Ancestor<T>(object? from) where T : DependencyObject
    {
        for (DependencyObject? d = from as DependencyObject; d != null;)
        {
            if (d is T hit) return hit;
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(d)
                  ?? System.Windows.LogicalTreeHelper.GetParent(d)
                : System.Windows.LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private static void CommitPendingEdits()
    {
        if (Keyboard.FocusedElement is not DependencyObject focused) return;

        if (focused is System.Windows.Controls.TextBox tb)
            WriteIfTyped(tb.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty));

        // Walk ancestors for an editable ComboBox hosting that TextBox.
        for (DependencyObject? d = focused; d != null; d = View.TreeWalk.Up(d))
        {
            if (d is System.Windows.Controls.ComboBox cb && cb.IsEditable)
            {
                WriteIfTyped(cb.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty));
                break;
            }
        }
    }

    /// <summary>
    /// Write a box's text into the pack when something was typed in it that is not there yet - and only then.
    /// Written whether or not anything had been typed (until 1.10.0), a box that shows a number shorter than
    /// the pack holds it (two decimals of a slider's 0.1234), or shows a value the pack leaves unsaid (a
    /// volume of 1), changed the pack just by losing the keyboard or by a shortcut being pressed in it: a
    /// step in the history nobody made - which, coming before Ctrl+Y, threw away what there was to redo.
    /// Found by the walk over every control (UndoEveryControlTests): Ctrl+Z in such a box, then Ctrl+Y, and
    /// nothing came back.
    /// </summary>
    private static void WriteIfTyped(System.Windows.Data.BindingExpression? binding)
    {
        if (binding != null && binding.IsDirty) binding.UpdateSource();
    }

    /// <summary>
    /// Flashes the top-right "Saved" toast: a quick fade-in, a short hold, then a
    /// fade-out. Driven entirely from code so it stays self-contained (no XAML
    /// trigger plumbing). The Saved event is raised on the UI thread, so touching
    /// <c>SaveToast</c> directly here is safe.
    /// </summary>
    private void OnPackSaved(object? sender, EventArgs e)
    {
        // Read at flash time rather than bound, because the toast is a snapshot
        // of one save rather than a live view of the field.
        SaveToastVersion.Text = DataContext is MainViewModel vm
                                && !string.IsNullOrEmpty(vm.Pack.Version)
            ? "v" + vm.Pack.Version : "";

        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.12))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.2))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.0))));
        SaveToast.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>
    /// A notice in passing, under the Saved toast's corner: in, a few seconds
    /// to read, out. Nothing to click and nothing in the way - it is said when
    /// a name box is left, so a dialog there would come up in the middle of the
    /// click that left it.
    /// </summary>
    private void ShowNotice(string message)
    {
        NoticeToastText.Text = message;
        double hold = Math.Clamp(message.Length / 18.0, 3.0, 8.0);
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.15))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(hold))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(hold + 0.8))));
        NoticeToast.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>
    /// Renames typed into a record's own boxes are followed when the author is
    /// done with the box (the author, 1.7.0: "on commit of the new name, or
    /// just moving away from it").
    /// <para/>
    /// Coming to any box of a record remembers the record's name; leaving the
    /// box, or pressing Enter in it, follows whatever it was renamed to. Done
    /// for the whole window rather than box by box, so a name box added later
    /// is covered without anybody remembering to - the view model decides what
    /// is a record with a name to follow, and ignores the rest.
    /// </summary>
    private void WatchRenamesThroughFocus()
    {
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.NewFocus is FrameworkElement { DataContext: { } record } && e.NewFocus is System.Windows.Controls.Primitives.TextBoxBase or ComboBox
                && DataContext is MainViewModel vm)
                vm.WatchRename(record);
        }), handledEventsToo: true);

        AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.OldFocus is System.Windows.Controls.Primitives.TextBoxBase or ComboBox && DataContext is MainViewModel vm)
                vm.CommitPendingRenames();
        }), handledEventsToo: true);

        AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key == Key.Enter && e.OriginalSource is TextBox { AcceptsReturn: false }
                && DataContext is MainViewModel vm)
                vm.CommitPendingRenames();
        }), handledEventsToo: true);
    }

    /// <summary>
    /// Guards against losing work: if the pack has unsaved edits, offer
    /// Save / Don't Save / Cancel before the window closes. Save runs the
    /// normal save command (which may open a Save-As dialog for a never-saved
    /// pack); if that's cancelled or fails, the changes are still pending, so
    /// we cancel the close too rather than silently discarding them.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        // An open mask studio is asked first: its strokes are saved, dropped, or
        // the window stays (1.9.0).
        if (_studio != null && !_studio.TryClose()) { e.Cancel = true; return; }
        if (_iconStudio != null && !_iconStudio.TryClose()) { e.Cancel = true; return; }

        // Under the harness, close and touch nothing. Both of the things below
        // reach out of the window and onto the machine of whoever is running
        // the tests: the layout write replaced their pane proportions with the
        // harness’s untouched ones, and the guard put a modal prompt on their
        // screen for a pack a test had edited. See Services.TestMode.
        if (Services.TestMode.Active) { base.OnClosing(e); return; }

        // Commit any field being edited first, so the dirty-check sees it and a
        // subsequent save persists it (the X / Alt+F4 don't move focus).
        CommitPendingEdits();

        if (DataContext is MainViewModel vm && vm.HasUnsavedChanges)
        {
            var choice = Box(
                Loc.T("unsaved.beforeClosing"),
                Loc.T("unsaved.title"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);

            switch (choice)
            {
                case MessageBoxResult.Yes:
                    vm.SavePackCommand.Execute(null);
                    if (vm.HasUnsavedChanges) e.Cancel = true; // save cancelled / failed
                    break;
                case MessageBoxResult.Cancel:
                    e.Cancel = true;
                    break;
                // No → fall through and close, discarding changes.
            }
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// TreeView's SelectedItem is read-only — bouncing it through the VM
    /// requires a code-behind nudge. Only outfit selection drives the editor;
    /// selecting a character is a no-op (the user can expand it).
    /// </summary>
    /// <summary>The row standing for a particular object, anywhere in the
    /// tree. By identity: names repeat, and the picture picked one object.</summary>
    private static UiNodeViewModel? FindUiRow(
        System.Collections.Generic.IEnumerable<UiNodeViewModel> rows, SMSModForge.Model.UiNodeDef node)
    {
        foreach (var row in rows)
        {
            if (ReferenceEquals(row.Model, node)) return row;
            var deeper = FindUiRow(row.Children, node);
            if (deeper != null) return deeper;
        }
        return null;
    }

    /// <summary>The UI tab's tree. TreeView.SelectedItem is read-only, so the
    /// selection has to be pushed to the view model from here - it is what the
    /// property panel edits and what the preview outlines.</summary>
    private void UiTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (vm.SelectedUi != null)
            vm.SelectedUi.SelectedNode = e.NewValue as UiNodeViewModel;
    }

    // ── Dragging a row to reorder it ────────────────────────────
    //
    // Among siblings only. A row's place in the tree is not decoration: for an
    // object the game owns it is also the path the pack finds it by, so
    // dropping one into a different parent would say "change that object over
    // there" while looking like "move this one here". Reordering is the part
    // that means something on a canvas, and it is the part this does.

    private Point _uiDragFrom;
    private UiNodeViewModel? _uiDragging;

    private void UiTree_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _uiDragFrom = e.GetPosition(null);

        // A press on a row's eye is a click on the eye. Moving a little while
        // pressing it should not pick the row up.
        _uiDragging = OnAButton(e.OriginalSource as DependencyObject) ? null : RowAt(e.OriginalSource as DependencyObject);
    }

    private void UiTree_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _uiDragging == null) return;

        // The system's own threshold, so a click with a shaky hand stays a
        // click rather than becoming a drag that moves something.
        var moved = e.GetPosition(null) - _uiDragFrom;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var dragged = _uiDragging;
        _uiDragging = null;
        try { DragDrop.DoDragDrop(UiTree, dragged, DragDropEffects.Move); }
        finally { ClearNodeDropAdorner(); }
    }

    /// <summary>A right click picks the row it is on, as a left one does: its menu is about the row picked.</summary>
    private void UiTree_RightDown(object sender, MouseButtonEventArgs e)
    {
        var from = e.OriginalSource as DependencyObject;
        while (from != null && from is not TreeViewItem) from = View.TreeWalk.Up(from);
        if (from is TreeViewItem row) row.IsSelected = true;
    }

    private void UiTree_DragOver(object sender, DragEventArgs e)
    {
        ClearNodeDropAdorner();
        var landing = Landing(e);
        e.Effects = landing == null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
        if (landing is not { } to) return;

        // Where it goes: past the one it is on when that is further down, else before it.
        var row = e.OriginalSource as DependencyObject;
        while (row != null && row is not TreeViewItem) row = View.TreeWalk.Up(row);
        if (row is TreeViewItem item)
            MarkDrop(item, to.Parent.Children.IndexOf(to.Onto) > to.Parent.Children.IndexOf(to.Moving) ? NodeDropMode.After : NodeDropMode.Before, 0);
    }

    private void UiTree_DragLeave(object sender, DragEventArgs e) => ClearNodeDropAdorner();

    private void UiTree_Drop(object sender, DragEventArgs e)
    {
        ClearNodeDropAdorner();
        var landing = Landing(e);
        e.Handled = true;
        if (landing == null) return;

        var (parent, moving, onto) = landing.Value;
        // Same as a gizmo drag: a drop is neither a command nor a field, so
        // without this the reorder never becomes a step of its own.
        (DataContext as MainViewModel)?.Undo.Checkpoint();

        // The move itself tells the preview: reordering raises the same change
        // that every other edit does, and what covers what has just changed.
        parent.MoveTo(moving, parent.Children.IndexOf(onto));
    }

    // ── Dragging a quest's task (2.0.0) ──────────────────────────
    //
    // Both lists of tasks, a quest's own and one of the game's as the pack leaves
    // it. Among the tasks it sits with, as its arrows moved it: another parent is
    // another edit, which a slip of the mouse should not make.

    private Point _taskDragFrom;
    private object? _taskDragging;

    private void TaskList_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _taskDragFrom = e.GetPosition(null);
        _taskDragging = OnAButton(e.OriginalSource as DependencyObject) ? null : FindNodeRow(e.OriginalSource as DependencyObject)?.DataContext;
    }

    private void TaskList_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _taskDragging == null) return;
        var moved = e.GetPosition(null) - _taskDragFrom;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var dragged = _taskDragging;
        _taskDragging = null;
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject("QuestTaskRow", dragged), DragDropEffects.Move); }
        finally { ClearNodeDropAdorner(); }
    }

    private void TaskList_DragOver(object sender, DragEventArgs e)
    {
        ClearNodeDropAdorner();
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (sender is not ListBox { DataContext: QuestViewModel quest } list) return;
        if (quest.DropPlace(e.Data.GetData("QuestTaskRow"), FindNodeRow(e.OriginalSource as DependencyObject)?.DataContext) is not { } place) return;
        e.Effects = DragDropEffects.Move;
        if (list.ItemContainerGenerator.ContainerFromItem(place.Row) is ListBoxItem row)
            MarkDrop(row, place.After ? NodeDropMode.After : NodeDropMode.Before, place.Depth * 18);
    }

    private void TaskList_DragLeave(object sender, DragEventArgs e) => ClearNodeDropAdorner();

    private void TaskList_Drop(object sender, DragEventArgs e)
    {
        ClearNodeDropAdorner();
        e.Handled = true;
        if (sender is not ListBox { DataContext: QuestViewModel quest }) return;
        var moving = e.Data.GetData("QuestTaskRow");
        var onto = FindNodeRow(e.OriginalSource as DependencyObject)?.DataContext;
        if (quest.DropPlace(moving, onto) == null) return;
        // Neither a command nor a field, so its step of undo is made here, as for an object's drop above.
        (DataContext as MainViewModel)?.Undo.Checkpoint();
        quest.DropRow(moving!, onto!);
    }

    /// <summary>What a drop here would do, or null when it would do nothing:
    /// the shared parent, the row being moved, and the row it lands on.</summary>
    private (UiNodeViewModel Parent, UiNodeViewModel Moving, UiNodeViewModel Onto)? Landing(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(UiNodeViewModel))) return null;
        if (e.Data.GetData(typeof(UiNodeViewModel)) is not UiNodeViewModel moving) return null;

        var onto = RowAt(e.OriginalSource as DependencyObject);
        if (onto == null || ReferenceEquals(onto, moving)) return null;

        var parent = moving.Parent;
        if (parent == null || !ReferenceEquals(parent, onto.Parent)) return null;

        return (parent, moving, onto);
    }

    /// <summary>The row under a point in the tree, found by walking up from
    /// whatever bit of the template was actually hit.</summary>
    private static bool OnAButton(DependencyObject? from)
    {
        while (from != null && from is not (TreeViewItem or ListBoxItem))
        {
            if (from is System.Windows.Controls.Primitives.ButtonBase) return true;
            from = View.TreeWalk.Up(from);
        }
        return false;
    }

    private static UiNodeViewModel? RowAt(DependencyObject? from)
    {
        while (from != null && from is not TreeViewItem)
            from = View.TreeWalk.Up(from);
        return (from as TreeViewItem)?.DataContext as UiNodeViewModel;
    }

    private void TreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (e.NewValue is OutfitViewModel outfit)
            vm.SelectedOutfit = outfit;
        // Selecting a character shows the bust they enter in, so you don't have
        // to drill into an outfit just to see one. WHICH bust that is belongs
        // to the view model and is not decided again here: this used to reach
        // past it and take Outfits[0], calling that "the default", and the two
        // are the same only until a pack says otherwise - at which point
        // clicking a character showed a bust the author had never edited.
        //
        // The character is set either way; one with no outfits at all is still
        // selectable, which is the whole point of a voice-only character. Their
        // row stands for the bust they enter in, so that is what it shows even
        // when another of their outfits was showing (2.0.0).
        else if (e.NewValue is CharacterViewModel ch) vm.PickCharacterRow(ch);
    }

    // ── Silencing a validation issue ────────────────────────────────────
    //
    // The ignore list lives in the pack, so the judgement travels with the
    // content it is about rather than sitting on one machine.

    private SMSModForge.Validation.ValidationIssue? SelectedIssue
        => IssueList?.SelectedItem as SMSModForge.Validation.ValidationIssue;

    /// <summary>
    /// Enable each entry by what the selected row actually is.
    /// <para/>
    /// All three used to be offered on every row. "Stop ignoring this" on an
    /// issue that is not ignored reads as an action with no way to reach it —
    /// silenced issues are hidden until Show ignored is ticked, so the question
    /// it raises is how anyone was ever meant to click it. Greying it out
    /// answers that: on a silenced row it lights up.
    /// </summary>
    private void IssueList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var issue = SelectedIssue;

        // No row under the pointer means nothing to act on. Cancelling beats
        // showing three greyed-out entries.
        if (issue == null) { e.Handled = true; return; }

        MenuIgnoreIssue.IsEnabled = !issue.Ignored;
        // A code-wide rule needs a code, and the older checks do not have one.
        MenuIgnoreCode.IsEnabled = !issue.Ignored && issue.Code.Length > 0;
        MenuUnignoreIssue.IsEnabled = issue.Ignored;

        MenuIgnoreCode.ToolTip = issue.Code.Length > 0
            ? Loc.T("issues.ignoreKind.tip")
            : Loc.T("issues.noCode");

        // Only on an issue that carries a change to make.
        bool fixable = issue.Fix != null || issue.Move != null || issue.WrittenIn != null;
        var fixVisibility = fixable ? Visibility.Visible : Visibility.Collapsed;
        MenuFixSeparator.Visibility = fixVisibility;
        MenuFixIssue.Visibility = fixVisibility;
        // The pack's own words are what each changes.
        bool translating = DataContext is MainViewModel { IsEditingTranslation: true };
        MenuFixIssue.IsEnabled = !translating;
        string own = DataContext is MainViewModel m ? m.PackLanguage : "";
        string ownName = TranslationFiles.NativeName(own) ?? own;
        if (issue.Fix != null)
        {
            MenuFixIssue.Header = Loc.F("home.menuUseNameToken", "token", issue.Fix.Becomes);
            MenuFixIssue.ToolTip = Loc.T(translating ? "home.menuUseNameToken.inTranslation" : "home.menuUseNameToken.tip");
        }
        else if (issue.Move != null)
        {
            string language = TranslationFiles.NativeName(issue.Move.Language) ?? issue.Move.Language;
            MenuFixIssue.Header = Loc.F("home.menuMoveToTranslation", "language", language);
            MenuFixIssue.ToolTip = translating
                ? Loc.T("home.menuUseNameToken.inTranslation")
                : Loc.F("home.menuMoveToTranslation.tip", "language", language, "own", ownName);
        }
        else if (issue.WrittenIn != null)
        {
            string language = TranslationFiles.NativeName(issue.WrittenIn) ?? issue.WrittenIn;
            MenuFixIssue.Header = Loc.F("home.menuChangeWrittenIn", "language", language);
            MenuFixIssue.ToolTip = translating
                ? Loc.T("home.menuUseNameToken.inTranslation")
                : Loc.F("home.menuChangeWrittenIn.tip", "language", language);
        }
    }

    private async void FixIssue_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || SelectedIssue is not { } i) return;
        if (i.Fix != null) { vm.FixIssue(i); return; }
        if (i.WrittenIn != null) { vm.UseWrittenIn(i); return; }
        if (i.Move == null) return;

        string language = TranslationFiles.NativeName(i.Move.Language) ?? i.Move.Language;
        string own = TranslationFiles.NativeName(vm.PackLanguage) ?? vm.PackLanguage;
        if (!Services.TestMode.Active
            && MessageBox.Show(this, Loc.P("issues.move.ask", i.Move.Texts.Count, "language", language, "own", own),
                               Loc.T("issues.move.title"), MessageBoxButton.OKCancel, MessageBoxImage.Question)
               != MessageBoxResult.OK)
            return;
        var was = Cursor;
        Cursor = System.Windows.Input.Cursors.Wait;
        try { await vm.MoveToTranslation(i); }
        finally { Cursor = was; }
    }

    private void IgnoreIssue_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && SelectedIssue is { } i)
            vm.IgnoreIssue(i, wholeCode: false);
    }

    private void IgnoreIssueCode_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || SelectedIssue is not { } i) return;
        if (i.Code.Length == 0)
        {
            // Nothing to key a type-wide rule on. Say so rather than silently
            // doing the single-issue thing under a menu item that promised more.
            Box(
                Loc.T("issues.noCode"),
                Loc.T("issues.ignoreKind.title"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        vm.IgnoreIssue(i, wholeCode: true);
    }

    private void UnignoreIssue_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && SelectedIssue is { } i)
            vm.UnignoreIssue(i);
    }

    private void ClearIgnoredIssues_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (Box(
                Loc.P("issues.unignoreAll.ask", vm.IgnoredIssueCount),
                Loc.T("issues.unignoreAll.title"), MessageBoxButton.OKCancel,
                MessageBoxImage.Question) == MessageBoxResult.OK)
            vm.ClearIgnoredIssues();
    }

    private void EditMask_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var outfit = vm.SelectedOutfit;
        if (outfit is null) return;
        string who = vm.SelectedCharacter?.Display ?? "";
        OpenMaskStudio(outfit, Loc.F("maskStudio.title", "name", who.Length > 0 ? who + " - " + outfit.Key : outfit.Key),
                       Loc.T("maskStudio.kind.bust"), () => BustPreviewFor(vm), "mask.saveFirst.diffuse");
    }

    /// <summary>
    /// The same studio, on a jiggle mask a pack is replacing on one of the GAME's
    /// busts. The host is the override row itself, not the outfit: the outfit here
    /// belongs to the game and carries none of the pack's art, so the path lives
    /// in the row.
    /// </summary>
    private void EditOverrideMask_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (sender is not Button { DataContext: SpriteOverrideViewModel row }) return;
        string who = vm.SelectedCharacter?.Display ?? "";
        OpenMaskStudio(row, Loc.F("maskStudio.title", "name", who), Loc.T("maskStudio.kind.gameBust"),
                       () => BustPreviewFor(vm), "mask.saveFirst");
    }

    /// <summary>
    /// Put the breathing depth back to what it started at.
    /// <para/>
    /// The number an author saw when the tab opened, so a calibration they
    /// dragged about can be put back without guessing at it.
    /// </summary>
    private void ResetBreathingDepth_Click(object sender, RoutedEventArgs e)
    {
        var slider = BreathingDepth;
        if (slider == null) return;

        slider.Value = BreathingDepthDefault;
    }

    /// <summary>The depth a freshly opened preview breathes at. Matches the
    /// slider's Value in MainWindow.xaml.</summary>
    // The game's: SpriteManager's breathingAmplitude, 0.1 world units, is 5
    // screen pixels at the preview's scale (the game's 960x540; 1.9.1, measured).
    private const double BreathingDepthDefault = 5;

    private void EditPlaceMask_Click(object sender, RoutedEventArgs e) => OpenPlaceMask(secondary: false);

    private void EditPlaceSecondaryMask_Click(object sender, RoutedEventArgs e) => OpenPlaceMask(secondary: true);

    /// <summary>The studio on one of the selected place's two masks: the front
    /// layer's or the one behind it.</summary>
    private void OpenPlaceMask(bool secondary)
    {
        if (DataContext is not MainViewModel vm) return;
        var place = vm.SelectedPlace;
        if (place is null) return;
        var host = secondary ? place.SecondaryMaskHost : place.BaseMaskHost;
        string name = place.DisplayName + " - " + Loc.T(secondary ? "maskStudio.layer.back" : "maskStudio.layer.front");
        OpenMaskStudio(host, Loc.F("maskStudio.title", "name", name), Loc.T("maskStudio.kind.level"),
                       () => PlacePreviewFor(vm, place), "mask.saveFirst.level",
                       shown => (shown as PlacePreview)?.PaintingLayer(secondary) ?? (() => null));
    }

    /// <summary>
    /// The studio on an object's own mask (after 1.10.0, the author: "a way to add masks to other GOs in the place ...
    /// edit like we'd edit either"): a level's one plane or a jiggle's three, over the object's picture, beside the
    /// place preview of whichever place it is in - one of the pack's or a game level the pack extends.
    /// </summary>
    private void EditObjectMask_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || (sender as FrameworkElement)?.DataContext is not GameObjectViewModel o) return;
        static bool Holds(IEnumerable<GameObjectViewModel> nodes, GameObjectViewModel o)
            => nodes.Any(n => ReferenceEquals(n, o) || Holds(n.Children, o));
        string name = Loc.F("maskStudio.object", "name", o.Display);
        string kind = Loc.T(o.MaskIsJiggle ? "maskStudio.kind.bust" : "maskStudio.kind.level");
        Func<FrameworkElement, Func<Rendering.MaskCover?>> cover = shown => (shown as PlacePreview)?.PaintingObject(o) ?? (() => null);
        if (vm.SelectedPlace is { } place && Holds(place.GameObjects, o))
            OpenMaskStudio(o.MaskHost, Loc.F("maskStudio.title", "name", name), kind, () => PlacePreviewFor(vm, place), "mask.saveFirst.level", cover);
        else if (vm.SelectedVanillaExtension is { } ext && Holds(ext.GameObjects, o))
            OpenMaskStudio(o.MaskHost, Loc.F("maskStudio.title", "name", name), kind, () => ExtensionPreviewFor(vm, ext), "mask.saveFirst.level", cover);
    }

    private void EditNpcMask_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var npc = vm.SelectedNpc;
        if (npc is null) return;
        OpenMaskStudio(npc, Loc.F("maskStudio.title", "name", npc.Display), Loc.T("maskStudio.kind.bust"),
                       () => NpcPreviewFor(vm), "mask.saveFirst.diffuse");
    }

    /// <summary>The studio on a wallpaper's jiggle mask, or on one of its layers' (2.0.0), beside the desktop it moves on.</summary>
    private void EditWallpaperMask_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { SelectedWallpaper: { } wallpaper } vm || (sender as FrameworkElement)?.DataContext is not WallpaperSheetViewModel sheet) return;
        string name = ReferenceEquals(sheet, wallpaper.Own) ? wallpaper.Display : wallpaper.Display + " - " + sheet.Heading;
        OpenMaskStudio(sheet, Loc.F("maskStudio.title", "name", name), Loc.T("maskStudio.kind.bust"), () => WallpaperPreviewFor(vm, wallpaper), "mask.saveFirst.diffuse");
    }

    private static FrameworkElement WallpaperPreviewFor(MainViewModel vm, WallpaperViewModel wallpaper)
    {
        var p = new WallpaperPreview { Wallpaper = wallpaper };
        p.SetBinding(WallpaperPreview.PackRootProperty, From(vm, nameof(MainViewModel.PackRoot)));
        p.SetBinding(WallpaperPreview.SceneProperty, new Binding(nameof(WallpaperViewModel.Scene)) { Source = wallpaper, Mode = BindingMode.OneWay });
        return Framed(p, "maskStudio.wallpaper");
    }

    // ── The mask studio (1.9.0) ──────────────────────────────────────────
    //
    // One at a time, in place of the tabs. The tabs are collapsed while it is
    // open, and every preview in them stops drawing on its own when it is no
    // longer visible - the bust's, the NPC's and the place's - so the only live
    // preview is the studio's.

    private MaskStudio? _studio;
    private Visibility _languageBarWas = Visibility.Visible;

    /// <summary>The studio open now, or null - for tests.</summary>
    internal MaskStudio? CurrentMaskStudio => _studio;

    private void OpenMaskStudio(IMaskEditorHost host, string title, string subtitle,
                                Func<FrameworkElement> preview, string saveFirstKey,
                                Func<FrameworkElement, Func<Rendering.MaskCover?>>? cover = null)
    {
        if (DataContext is not MainViewModel vm) return;
        if (string.IsNullOrWhiteSpace(vm.PackRoot))
        {
            if (!Services.TestMode.Active)
                Box( Loc.T(saveFirstKey), Loc.T("mask.title"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_studio != null)
        {
            if (ReferenceEquals(_studio.Host, host)) { _studio.Focus(); return; }
            if (!_studio.TryClose()) return;
        }
        if (_iconStudio != null && !_iconStudio.TryClose()) return;
        CommitPendingEdits();

        var shown = preview();
        var studio = new MaskStudio(host, vm.PackRoot!, title, subtitle, shown);
        // What covers the layer painted, from the place preview beside it (after 1.10.0).
        if (cover != null) studio.CoverSource = cover(shown);
        studio.Closed += (_, _) => PutTheTabsBack(studio);
        _studio = studio;
        _languageBarWas = EditingLanguageBar.Visibility;
        EditingLanguageBar.Visibility = Visibility.Collapsed;
        MaskStudioHost.Content = studio;
        MaskStudioHost.Visibility = Visibility.Visible;
        // In from the right while the tabs go out to the left (1.10.0); they are put away once gone - at once with
        // the movements off - unless this studio closed again on the way.
        Services.Motion.Slide(MaskStudioHost, MainTabs, fromRight: true, () =>
        {
            if (ReferenceEquals(_studio, studio)) MainTabs.Visibility = Visibility.Collapsed;
        });
    }

    private PackIconStudio? _iconStudio;

    /// <summary>The pack icon studio open now, or null - for tests.</summary>
    internal PackIconStudio? CurrentPackIconStudio => _iconStudio;

    private void PackIconButton_Click(object sender, RoutedEventArgs e) => OpenPackIconStudio();

    /// <summary>
    /// The pack's icon (2.1.0), framed in place of the tabs as a mask is painted:
    /// the same slide in and out, and never beside a mask studio.
    /// </summary>
    internal void OpenPackIconStudio()
    {
        if (DataContext is not MainViewModel vm) return;
        if (string.IsNullOrWhiteSpace(vm.PackRoot))
        {
            if (!Services.TestMode.Active)
                Box(Loc.T("packIcon.saveFirst"), Loc.T("packIcon.title"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_iconStudio != null) { _iconStudio.Focus(); return; }
        if (_studio != null && !_studio.TryClose()) return;
        CommitPendingEdits();

        var studio = new PackIconStudio(vm.PackRoot!, vm.PackName, vm.Pack.Icon, vm.SetPackIcon);
        studio.Closed += (_, _) => PutTheTabsBack(studio);
        _iconStudio = studio;
        _languageBarWas = EditingLanguageBar.Visibility;
        EditingLanguageBar.Visibility = Visibility.Collapsed;
        MaskStudioHost.Content = studio;
        MaskStudioHost.Visibility = Visibility.Visible;
        Services.Motion.Slide(MaskStudioHost, MainTabs, fromRight: true, () =>
        {
            if (ReferenceEquals(_iconStudio, studio)) MainTabs.Visibility = Visibility.Collapsed;
        });
    }

    private void PutTheTabsBack(PackIconStudio studio)
    {
        if (!ReferenceEquals(_iconStudio, studio)) return;
        _iconStudio = null;
        MainTabs.Visibility = Visibility.Visible;
        EditingLanguageBar.Visibility = _languageBarWas;
        Services.Motion.Slide(MainTabs, MaskStudioHost, fromRight: false, () =>
        {
            if (!ReferenceEquals(MaskStudioHost.Content, studio)) return;
            MaskStudioHost.Content = null;
            MaskStudioHost.Visibility = Visibility.Collapsed;
        });
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(KeepTabsClearOfLanguage));
    }

    private void PutTheTabsBack(MaskStudio studio)
    {
        if (!ReferenceEquals(_studio, studio)) return;
        _studio = null;
        LetGoOfThePreviews(studio);
        MainTabs.Visibility = Visibility.Visible;
        EditingLanguageBar.Visibility = _languageBarWas;
        // The studio goes back out to the right as the tabs come in from the left; it leaves the window once gone,
        // unless another studio took its place on the way.
        Services.Motion.Slide(MainTabs, MaskStudioHost, fromRight: false, () =>
        {
            if (!ReferenceEquals(MaskStudioHost.Content, studio)) return;
            MaskStudioHost.Content = null;
            MaskStudioHost.Visibility = Visibility.Collapsed;
        });
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(KeepTabsClearOfLanguage));
    }

    /// <summary>
    /// A closed studio's previews let go of what they showed. Each watches its
    /// record - an outfit's paths, an NPC's, a place's buttons and NPCs - and a
    /// studio is made anew every time, so one left watching would go on
    /// reloading pictures for a preview nobody will see again, once more per
    /// studio opened. Their bindings cleared, each is told its record is gone
    /// and takes its handlers off it.
    /// </summary>
    private static void LetGoOfThePreviews(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var at = stack.Pop();
            if (at is JigglePreview or NpcPreview or PlacePreview or WallpaperPreview)
            {
                BindingOperations.ClearAllBindings(at);
                ((FrameworkElement)at).DataContext = null;
                continue;
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) stack.Push(VisualTreeHelper.GetChild(at, i));
        }
    }

    /// <summary>A preview on the studio's dark plate, resizable from its corner
    /// and remembered (its own size, not the tab's).</summary>
    private static FrameworkElement Framed(FrameworkElement preview, string key)
        => new PreviewFrame
        {
            Key = key,
            HorizontalAlignment = HorizontalAlignment.Center,
            Preview = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)),
                Padding = new Thickness(4), ClipToBounds = true, Child = preview,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            },
        };

    private static Binding From(MainViewModel vm, string path) => new(path) { Source = vm, Mode = BindingMode.OneWay };

    /// <summary>The bust as the Characters tab shows it, breathing and blinking so
    /// the mask has something to move.</summary>
    private FrameworkElement BustPreviewFor(MainViewModel vm)
    {
        var p = new JigglePreview { Breathing = true, Blinking = true, BreathingAmplitude = BreathingDepthDefault,
                                    Margin = new Thickness(0, 12, 0, -20) };
        p.SetBinding(JigglePreview.OutfitProperty, From(vm, nameof(MainViewModel.SelectedOutfit)));
        p.SetBinding(JigglePreview.VanillaBustKeyProperty, From(vm, nameof(MainViewModel.VanillaPreviewBustKey)));
        p.SetBinding(JigglePreview.PackRootProperty, From(vm, nameof(MainViewModel.PackRoot)));
        return Framed(p, "maskStudio.bust");
    }

    private FrameworkElement NpcPreviewFor(MainViewModel vm)
    {
        var p = new NpcPreview();
        p.SetBinding(NpcPreview.NpcProperty, From(vm, nameof(MainViewModel.SelectedNpc)));
        p.SetBinding(NpcPreview.PackRootProperty, From(vm, nameof(MainViewModel.PackRoot)));
        return Framed(p, "maskStudio.npc");
    }

    /// <summary>The place as the Places tab shows it, its shaders on: what a level
    /// mask does is only seen through them.</summary>
    private FrameworkElement PlacePreviewFor(MainViewModel vm, PlaceViewModel place)
    {
        var p = new PlacePreview { DataContext = place, Shaders = true, ParallaxPreview = false,
                                   DimUnderInactiveParent = true, DimInactive = true };
        void Bind(DependencyProperty dp, string path) => p.SetBinding(dp, new Binding(path) { Mode = BindingMode.OneWay });
        p.SetBinding(PlacePreview.PackRootProperty, From(vm, nameof(MainViewModel.PackRoot)));
        p.SetBinding(PlacePreview.NpcCatalogProperty, From(vm, nameof(MainViewModel.Npcs)));
        // Without the place's own ambience (its seagulls moving over the art being painted): that is the Places tab's
        // preview's alone (DESIGN-PREVIEW-AMBIENCE, non-goals: any other preview).
        p.AmbientEffects = false;
        // Nor its weather button (the weather is the Places tab's preview's alone).
        p.HasWeatherButton = false;
        Bind(PlacePreview.BaseSpriteProperty, nameof(PlaceViewModel.BaseSprite));
        Bind(PlacePreview.SecondarySpriteProperty, nameof(PlaceViewModel.SecondarySprite));
        Bind(PlacePreview.MaskSpriteProperty, nameof(PlaceViewModel.MaskSprite));
        Bind(PlacePreview.SecondaryMaskSpriteProperty, nameof(PlaceViewModel.SecondaryMaskSprite));
        Bind(PlacePreview.LiveMaskBgraProperty, nameof(PlaceViewModel.LiveBaseMask));
        Bind(PlacePreview.LiveSecondaryMaskBgraProperty, nameof(PlaceViewModel.LiveSecondaryMask));
        Bind(PlacePreview.ButtonsProperty, nameof(PlaceViewModel.NavigatorButtons));
        Bind(PlacePreview.GameObjectsProperty, nameof(PlaceViewModel.GameObjects));
        Bind(PlacePreview.ObjectsProperty, nameof(PlaceViewModel.Objects));
        Bind(PlacePreview.LevelArtOrderProperty, nameof(PlaceViewModel.BaseSortingOrder));
        Bind(PlacePreview.LevelArtSecondaryOrderProperty, nameof(PlaceViewModel.SecondarySortingOrder));
        Bind(PlacePreview.LevelParallaxProperty, nameof(PlaceViewModel.ParallaxStrength));
        Bind(PlacePreview.LevelParallaxSecondaryProperty, nameof(PlaceViewModel.ParallaxSecondaryStrength));
        Bind(PlacePreview.LevelParallaxReversedProperty, nameof(PlaceViewModel.ParallaxReversed));
        Bind(PlacePreview.LevelParallaxSecondaryReversedProperty, nameof(PlaceViewModel.ParallaxSecondaryReversed));
        return p;
    }

    /// <summary>A game level the pack extends as the Places tab shows it, its shaders on: an object's mask is only
    /// seen moving through them.</summary>
    private FrameworkElement ExtensionPreviewFor(MainViewModel vm, VanillaPlaceExtensionViewModel ext)
    {
        var p = new PlacePreview { DataContext = ext, Shaders = true, ParallaxPreview = false, LevelArtIsTheGames = true,
                                   DimUnderInactiveParent = true, DimInactive = true };
        void Bind(DependencyProperty dp, string path) => p.SetBinding(dp, new Binding(path) { Mode = BindingMode.OneWay });
        p.SetBinding(PlacePreview.PackRootProperty, From(vm, nameof(MainViewModel.PackRoot)));
        p.SetBinding(PlacePreview.NpcCatalogProperty, From(vm, nameof(MainViewModel.Npcs)));
        Bind(PlacePreview.BaseSpriteProperty, nameof(VanillaPlaceExtensionViewModel.PreviewBaseSprite));
        Bind(PlacePreview.LevelArtOrderProperty, nameof(VanillaPlaceExtensionViewModel.PreviewArtOrder));
        Bind(PlacePreview.LevelParallaxProperty, nameof(VanillaPlaceExtensionViewModel.PreviewLevelParallax));
        Bind(PlacePreview.LevelParallaxReversedProperty, nameof(VanillaPlaceExtensionViewModel.PreviewLevelParallaxReversed));
        Bind(PlacePreview.HasBackLayerProperty, nameof(VanillaPlaceExtensionViewModel.PreviewHasBackLayer));
        Bind(PlacePreview.LevelParallaxSecondaryProperty, nameof(VanillaPlaceExtensionViewModel.PreviewBackParallax));
        Bind(PlacePreview.LevelParallaxSecondaryReversedProperty, nameof(VanillaPlaceExtensionViewModel.PreviewBackParallaxReversed));
        Bind(PlacePreview.LevelArtPpuProperty, nameof(VanillaPlaceExtensionViewModel.PreviewArtPpu));
        Bind(PlacePreview.LevelArtPivotXProperty, nameof(VanillaPlaceExtensionViewModel.PreviewArtPivotX));
        Bind(PlacePreview.LevelArtPivotYProperty, nameof(VanillaPlaceExtensionViewModel.PreviewArtPivotY));
        Bind(PlacePreview.LevelPositionXProperty, nameof(VanillaPlaceExtensionViewModel.PreviewLevelPositionX));
        Bind(PlacePreview.LevelPositionYProperty, nameof(VanillaPlaceExtensionViewModel.PreviewLevelPositionY));
        Bind(PlacePreview.LevelVideoScreenProperty, nameof(VanillaPlaceExtensionViewModel.PreviewVideoScreen));
        Bind(PlacePreview.LevelVideoStillProperty, nameof(VanillaPlaceExtensionViewModel.PreviewVideoStill));
        Bind(PlacePreview.LevelArtUnlitProperty, nameof(VanillaPlaceExtensionViewModel.PreviewArtUnlit));
        Bind(PlacePreview.LevelScaleProperty, nameof(VanillaPlaceExtensionViewModel.PreviewLevelScale));
        Bind(PlacePreview.NpcsObjectScaleProperty, nameof(VanillaPlaceExtensionViewModel.PreviewNpcsScale));
        Bind(PlacePreview.GameObjectsProperty, nameof(VanillaPlaceExtensionViewModel.GameObjects));
        Bind(PlacePreview.ObjectsProperty, nameof(VanillaPlaceExtensionViewModel.Objects));
        return p;
    }

    /// <summary>
    /// Map-button rows don't sit in a ListBox (each row is its own inline
    /// editor), so we bounce row clicks through the VM to drive
    /// <see cref="MainViewModel.SelectedMapButton"/> — the toolbar's
    /// "Remove selected" command keys off that selection.
    /// </summary>
    /// <summary>
    /// Pops the Win32 colour-picker dialog seeded with the actor's
    /// current name colour, and writes the chosen colour back as a
    /// <c>#RRGGBB</c> hex string. Bypassing a third-party colour-picker
    /// keeps the editor's package surface down to just Newtonsoft.Json.
    /// </summary>
    private void PickActorColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: ActorViewModel actor }) return;
        if (PickColor(actor.NameColorValue) is { } picked)
            WithUndo(() => actor.NameColorValue = picked);
    }

    /// <summary>
    /// Same picker for a character's speaker-name colour. Characters are the
    /// speakers since the Actors tab was folded in, and the button never made
    /// the move — the Characters tab was left with a hex box and a swatch.
    /// </summary>
    /// <summary>Leaving an emptied name box on one of the game's characters
    /// shows their own name again: empty means no new name.</summary>
    private void CharacterNameBox_LostKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox { DataContext: CharacterViewModel ch }) ch.ForgetTyping();
    }

    private void PickCharacterColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: CharacterViewModel ch }) return;
        if (!ch.CanEditNameColor) return;
        if (PickColor(ch.NameColorValue) is { } picked)
            WithUndo(() => ch.NameColorValue = picked);
    }

    /// <summary>The same wheel the Characters tab uses, for a UI object's
    /// sprite tint. Most of this game's interface is a white shape recoloured,
    /// so this is the field an author reaches for most.</summary>
    private void PickUiTint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: UiNodeViewModel node }) return;
        if (PickHex(node.Tint) is { } picked) WithUndo(() => node.Tint = picked);
    }

    /// <summary>
    /// The picture on a UI object.
    /// <para/>
    /// A dialog rather than a dropdown: 840 vanilla sprites is not a list
    /// anybody scrolls, and a dropdown bound to the value writes as you move
    /// through it - which is how looking at the list put sprites nobody chose
    /// onto the undo stack.
    /// </summary>
    // -- Playing an arrival animation in the preview ---------------------
    //
    // Frames are handed to the preview, which puts them on for the length of
    // one render and takes them straight off again. Nothing is written to the
    // model at any point, so "it will be exactly as it was" is a property of
    // how it is drawn rather than a cleanup step that has to be remembered.

    private System.Windows.Threading.DispatcherTimer? _uiOpenPlayer;
    private DateTime _uiOpenStarted;
    private Model.UiOpenDef? _uiOpenPlaying;
    private Model.UiNodeDef? _uiOpenTarget;
    private bool _uiOpenClosing;

    private void PlayUiOpenAnimation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: UiOpenViewModel open }) return;

        var def = open.Def;
        var target = open.Target();
        if (def == null || !def.DoesAnything || target == null) { StopUiOpenAnimation(); return; }

        // Restarting cleanly rather than layering a second play over the first.
        StopUiOpenAnimation();

        _uiOpenPlaying = def.Clone();          // a copy, so editing mid-play cannot confuse it
        _uiOpenClosing = open.Closing;
        _uiOpenStarted = DateTime.UtcNow;
        _uiOpenTarget = target;

        _uiOpenPlayer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Render)
        {
            // About 60 a second. The picture itself is slower than that to
            // draw, so this is an upper bound rather than a promise.
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _uiOpenPlayer.Tick += UiOpenTick;
        _uiOpenPlayer.Start();
        UiOpenTick(this, EventArgs.Empty);     // the first frame now, not in 16ms
    }

    private void UiOpenTick(object? sender, EventArgs e)
    {
        var def = _uiOpenPlaying;
        if (def == null) { StopUiOpenAnimation(); return; }

        double elapsed = (DateTime.UtcNow - _uiOpenStarted).TotalSeconds;
        if (def.Duration <= 0 || elapsed >= def.Duration) { StopUiOpenAnimation(); return; }

        double k = Model.UiOpenDef.Ease(elapsed / def.Duration, def.Easing);

        // A closing runs the other way: the stored scale is where it ENDS
        // rather than where it starts, and the fade goes down instead of up.
        double towards = _uiOpenClosing ? 1 - k : k;

        // One handover per frame: every property set redraws the whole
        // composite, so three of them meant three draws for one moment.
        UiScreenPreview.AnimationFrame = new View.Controls.UiAnimationFrame(
            _uiOpenTarget!,
            def.Fade ? towards : 1.0,
            def.ScaleFrom == null ? null : new[]
            {
                (float)(def.ScaleFrom[0] + (1 - def.ScaleFrom[0]) * towards),
                (float)(def.ScaleFrom[1] + (1 - def.ScaleFrom[1]) * towards),
            });
    }

    /// <summary>
    /// End the play and put the preview back to drawing the screen as authored.
    /// <para/>
    /// Safe to call at any time and more than once - which is why everything
    /// that could interrupt a play just calls it.
    /// </summary>
    private void StopUiOpenAnimation()
    {
        if (_uiOpenPlayer != null)
        {
            _uiOpenPlayer.Stop();
            _uiOpenPlayer.Tick -= UiOpenTick;
            _uiOpenPlayer = null;
        }
        _uiOpenPlaying = null;

        _uiOpenTarget = null;
        UiScreenPreview.AnimationFrame = null;
    }

    private void PickUiSprite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: UiNodeViewModel node }) return;
        if (DataContext is not MainViewModel vm) return;

        string? picked = View.SpritePickerWindow.Pick(this, vm.PackRoot, node.Sprite);
        if (picked == null) return;          // cancelled: leave it exactly as it was

        vm.EditWithUndo(() => node.Sprite = picked);   // one step for the choice
    }

    /// <summary>Hover tint.</summary>
    private void PickUiHoverTint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: UiNodeViewModel node }) return;

        // White when there is none: an unset hover parses as transparent black
        // and would open the picker on a colour nobody chose.
        string seed = string.IsNullOrEmpty(node.HoverTint) ? "#FFFFFFFF" : node.HoverTint;
        if (PickHex(seed) is { } picked) WithUndo(() => node.HoverTint = picked);
    }

    private void PickUiTextColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: UiNodeViewModel node }) return;
        if (PickHex(node.TextColor) is { } picked) WithUndo(() => node.TextColor = picked);
    }

    private void PickUiShadowColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: UiNodeViewModel node }) return;
        if (PickHex(node.ShadowColor) is { } picked) WithUndo(() => node.ShadowColor = picked);
    }

    private void PickUiOutlineColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: UiNodeViewModel node }) return;
        if (PickHex(node.OutlineColor) is { } picked) WithUndo(() => node.OutlineColor = picked);
    }

    /// <summary>The FX tab's colour: the picker on the effect's own (1.10.0).</summary>
    private void PickEffectColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: EffectViewModel effect }) return;
        if (PickHex(string.IsNullOrEmpty(effect.Color) ? "#FFFFFFFF" : effect.Color) is { } picked) WithUndo(() => effect.Color = picked);
    }

    /// <summary>A placed character's wet tint: the picker on its own (after 1.10.0).</summary>
    private void PickWetTint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: NpcPlacementViewModel placed }) return;
        if (PickHex(string.IsNullOrEmpty(placed.WetTint) ? "#FFFFFFFF" : placed.WetTint) is { } picked) WithUndo(() => placed.WetTint = picked);
    }

    /// <summary>The NPC's own wet tint (the NPCs tab), what every placement of it starts from.</summary>
    private void PickNpcWetTint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: NpcViewModel npc }) return;
        if (PickHex(string.IsNullOrEmpty(npc.WetTint) ? "#FFFFFFFF" : npc.WetTint) is { } picked) WithUndo(() => npc.WetTint = picked);
    }

    /// <summary>Win32 RGB picker seeded with <paramref name="current"/>; null on cancel.</summary>
    private System.Windows.Media.Color? PickColor(System.Windows.Media.Color current)
    {
        string? picked = View.ColorPickerWindow.Pick(
            this, SMSModForge.Services.ColorMath.ToHex(current.R, current.G, current.B, current.A));

        if (picked == null) return null;
        if (!SMSModForge.Services.ColorMath.TryParse(picked, out byte r, out byte g, out byte b, out byte a))
            return null;

        return System.Windows.Media.Color.FromArgb(a, r, g, b);
    }

    /// <summary>Open the picker on a hex string and hand back a new one, or
    /// null if it was cancelled. The alpha comes from the picker now rather
    /// than being carried over, since it can finally be chosen.</summary>
    private string? PickHex(string? current)
        => View.ColorPickerWindow.Pick(this, current);

    /// <summary>
    /// A message box - or, under the test harness, the answer nobody being there gives: OK to a notice, and no
    /// to a question, so nothing is discarded and nothing outside the editor is written. CLAUDE.md: a window a
    /// test run raises does not fail it, it STOPS it, on the screen of whoever started it. Every box of this
    /// window goes through here (ModalsAreGuardedTests holds the editor to it).
    /// </summary>
    private MessageBoxResult Box(string text, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        if (Services.TestMode.Active)
            return buttons switch
            {
                MessageBoxButton.OK => MessageBoxResult.OK,
                MessageBoxButton.YesNo => MessageBoxResult.No,
                _ => MessageBoxResult.Cancel,
            };
        return MessageBox.Show(this, text, title, buttons, image);
    }

    /// <summary>Apply an edit made by a dialog as one undo step. Every colour
    /// button goes through this - without it a picked colour was not a step at
    /// all, and Ctrl+Z skipped straight past it.</summary>
    private void WithUndo(Action change)
    {
        if (DataContext is MainViewModel vm) vm.EditWithUndo(change);
        else change();
    }

    /// <summary>
    /// Prompt for a custom roomtalk name and point the current dialogue at it
    /// (vanilla:&lt;name&gt;, created on the fly at runtime). Mirrors the host's
    /// CreateNewRoomTalk; registered pack-side so the picker + validator know it.
    /// </summary>
    private void NewRoomTalk_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.SelectedDialogue is null) return;
        var name = TextPromptWindow.Prompt(this, Loc.T("dialogues.newRoomTalk.title"), Loc.T("dialogues.newRoomTalk.prompt"));
        if (!string.IsNullOrWhiteSpace(name))
            vm.AddCustomRoomTalk(name);
    }

    /// <summary>
    /// Put a whole vanilla conversation back the way the game has it.
    /// <para/>
    /// Confirmed first, and not undoable by accident: it discards every change
    /// in the conversation at once, including lines the author removed, which
    /// is a great deal more than the button next to it does.
    /// </summary>
    private void ResetVanillaDialogue_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var dialogue = vm.SelectedDialogue;
        if (dialogue == null || !dialogue.IsVanillaBased) return;

        if (Box(
                Loc.T("dialogues.reset.ask") + Environment.NewLine + Environment.NewLine
                + Loc.F("dialogues.reset.discarded", "changes", dialogue.ChangeSummary),
                Loc.T("dialogues.reset.title"), MessageBoxButton.OKCancel, MessageBoxImage.Question)
            != MessageBoxResult.OK)
            return;

        vm.EditWithUndo(dialogue.ResetAll);
    }

    /// <summary>
    /// Put one of the game's quests back the way the game has it. Confirmed
    /// first: it discards everything the entry changes at once, and the
    /// conditions it puts back belong to the game's scripts and lines, which
    /// the Dialogues tab shows too.
    /// </summary>
    private void ResetVanillaQuest_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var quest = vm.SelectedQuest;
        if (quest == null || !quest.IsVanillaExtension || !quest.HasChanges) return;

        if (!Services.TestMode.Active
            && Box(
                   Loc.T("quests.reset.ask") + Environment.NewLine + Environment.NewLine
                   + Loc.F("quests.reset.discarded", "changes", quest.ChangeSummary),
                   Loc.T("quests.reset.title"), MessageBoxButton.OKCancel, MessageBoxImage.Question)
               != MessageBoxResult.OK)
            return;

        vm.EditWithUndo(quest.ResetAll);
    }

    /// <summary>
    /// From a place a game quest is changed to the conversation it is in, on
    /// the Dialogues tab, with the line in view.
    /// </summary>
    private void OpenGameConversation_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if ((sender as FrameworkElement)?.DataContext is not GameQuestSiteViewModel site) return;
        if (!vm.OpenVanillaConversation(site, () => ExpectTabChange("opened a game conversation from a quest")))
            return;

        // Deferred inside: the node list rebinds to the conversation first.
        if (vm.SelectedNode is { } node) Reveal("", NodeList, node);
    }

    // ──────────────────────────────────────────────────────────────────────
    // Issue navigation. Double-clicking a validation issue jumps to the tab
    // and selects the exact thing it refers to, then flashes it. The issue's
    // Where string is the source of truth, e.g.:
    //   dialogues[Key].nodes[id=-5].SetGameObjectActive
    //   dialogues[Key].roomTalk
    //   places[Key].baseSprite | actors[Key] | variables[Name]
    //   characters[Name].outfits[OutfitKey].mouth[2]
    //   vanillaExtensions[3:Beach] | mapButtons[1:District→Target]
    // ──────────────────────────────────────────────────────────────────────

    // Indices into MainTabs, from MainTab - the one record of the order. A
    // number kept here instead went stale silently whenever a tab moved, and
    // navigated to the wrong tab rather than failing.
    private const int TabBusts = MainTab.Characters, TabNpcs = MainTab.Npcs, TabPlaces = MainTab.Places,
                      TabMapButtons = MainTab.MapButtons, TabDialogues = MainTab.Dialogues, TabScenes = MainTab.Scenes, TabWallpapers = MainTab.Wallpapers,
                      TabVariables = MainTab.Variables, TabIntegration = MainTab.Integration, TabUi = MainTab.Ui, TabQuests = MainTab.Quests;

    private void IssueList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IssueList.SelectedItem is ValidationIssue issue)
            NavigateToIssue(issue);
    }

    /// <summary>Go to what an issue is about. False for an issue that names
    /// no one thing (the pack as a whole) or a kind of place this does not
    /// know - which <c>IssueNavigationTests</c> holds to none.</summary>
    internal bool NavigateToIssue(ValidationIssue issue)
    {
        if (DataContext is not MainViewModel vm) return false;
        var where = issue.Where ?? "";
        var head = Regex.Match(where, @"^(?<g>[A-Za-z]+)\[(?<inner>[^\]]*)\]");
        if (!head.Success) return false;   // "$.packId" and the like: no per-item target
        ExpectTabChange("jumped to a validation issue");
        string inner = head.Groups["inner"].Value;
        string field = ExtractField(where);   // the offending field, e.g. "defaultBustKey"

        // A problem in one translation is looked at in that translation: a
        // line too long in Spanish, shown in the pack's own words, is a line
        // that fits.
        if (issue.Language.Length > 0
            && !string.Equals(vm.EditingLanguage, issue.Language, StringComparison.OrdinalIgnoreCase))
            vm.EditingLanguage = issue.Language;

        switch (head.Groups["g"].Value)
        {
            case "dialogues":
            {
                MainTabs.SelectedIndex = TabDialogues;
                var dlg = vm.Dialogues.FirstOrDefault(d => d.Key == inner);
                if (dlg == null) return true;
                vm.SelectedDialogue = dlg;

                var nodeM = Regex.Match(where, @"nodes\[id=(?<id>-?\d+)\]");
                if (nodeM.Success && int.TryParse(nodeM.Groups["id"].Value, out var nid))
                {
                    var node = dlg.Nodes.FirstOrDefault(n => n.Id == nid);
                    if (node != null)
                    {
                        // Defer: the node list rebinds to the new dialogue first,
                        // then the node editor binds to SelectedNode.
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            vm.SelectedNode = node;
                            Reveal(field, NodeList, node);
                        }), System.Windows.Threading.DispatcherPriority.Background);
                        return true;
                    }
                }
                Reveal(field, null, null);   // roomTalk / node fields flash; editor already shows SelectedDialogue
                break;
            }
            case "places":
            {
                MainTabs.SelectedIndex = TabPlaces;
                var pl = vm.Places.FirstOrDefault(p => p.Key == inner);
                if (pl == null) return true;
                vm.SelectedPlace = pl;
                Reveal(field, PlaceTreeView, pl);
                if (IssueRowIn(pl.GameObjects, where[head.Length..]) is { } row) vm.PickInPreview(row);
                break;
            }
            case "vanillaExtensions":
            {
                MainTabs.SelectedIndex = TabPlaces;
                // By its place in the list, or (an object's issue) by the level it extends.
                int i = TryLeadingIndex(inner, vm.VanillaExtensions.Count, out var at) ? at
                      : vm.VanillaExtensions.ToList().FindIndex(x => string.Equals(x.Source, inner, StringComparison.Ordinal));
                if (i >= 0)
                {
                    vm.SelectedVanillaExtension = vm.VanillaExtensions[i];
                    Reveal(field, VanillaExtList, vm.VanillaExtensions[i]);
                    if (IssueRowIn(vm.VanillaExtensions[i].GameObjects, where[head.Length..]) is { } row) vm.PickInPreview(row);
                }
                break;
            }
            case "mapButtons":
            {
                MainTabs.SelectedIndex = TabMapButtons;
                if (TryLeadingIndex(inner, vm.MapButtons.Count, out var i))
                {
                    var mb = vm.MapButtons[i];
                    vm.SelectedMapButton = mb;
                    // Per-row editors share field tags, so a tree walk would hit the
                    // wrong row — just flash the selected row.
                    Reveal("", MapButtonList, mb, scroll: false);
                }
                break;
            }
            case "gameMapButtons":
            {
                MainTabs.SelectedIndex = TabMapButtons;
                vm.GameMap.Refresh();
                if (vm.GameMap.RowOf(inner) is { } row)
                {
                    vm.GameMap.Selected = row;
                    Reveal("", GameMapRows, row, scroll: false);
                }
                break;
            }
            // Kept for issue paths written before actors merged into
            // characters: same target, matched on the key rather than the name.
            case "actors":
            {
                MainTabs.SelectedIndex = TabBusts;
                var ac = vm.Characters.FirstOrDefault(c => c.Key == inner);
                if (ac == null) return true;
                Dispatcher.BeginInvoke(new Action(() => SelectInTree(ac, null)),
                                       System.Windows.Threading.DispatcherPriority.Loaded);
                break;
            }
            case "quests":
            {
                MainTabs.SelectedIndex = TabQuests;
                var quest = vm.Quests.FirstOrDefault(q => q.Key == inner);
                if (quest == null) return true;
                if (quest.ShowsVanillaPanel) vm.SelectedVanillaQuest = quest;
                else if (vm.QuestTree.FindLeaf(quest) is { } leaf) vm.QuestTree.Selected = leaf;
                else vm.SelectedQuest = quest;

                // One of the game's quests: its list holds the game's tasks
                // (vanillaTasks[id]) and the pack's (addedTasks[key]) together.
                var addedM = Regex.Match(where, @"addedTasks\[(?<k>[^\]]*)\]");
                var gameM = Regex.Match(where, @"vanillaTasks\[(?<k>[^\]]*)\]");
                if (addedM.Success || gameM.Success)
                {
                    object? row = addedM.Success
                        ? quest.ExtensionRows.OfType<QuestTaskViewModel>().FirstOrDefault(t => t.Key == addedM.Groups["k"].Value)
                        : quest.VanillaTaskRows.FirstOrDefault(t => t.Token == gameM.Groups["k"].Value);
                    if (row != null) quest.SelectedExtensionRow = row;
                    Reveal("", VanillaTaskList, row);
                    break;
                }

                var taskM = Regex.Match(where, @"(?<![A-Za-z])tasks\[(?<k>[^\]]*)\]");
                if (taskM.Success)
                    quest.SelectedTask = quest.TaskRows.FirstOrDefault(t => t.Key == taskM.Groups["k"].Value);
                Reveal("", QuestTaskList, quest.SelectedTask);
                break;
            }
            case "variables":
            {
                MainTabs.SelectedIndex = TabVariables;
                var va = vm.Variables.FirstOrDefault(v => v.Name == inner);
                if (va == null) return true;
                vm.SelectedVariable = va;
                Reveal(field, null, null);   // editor already shows SelectedVariable
                break;
            }
            case "characters":
            {
                MainTabs.SelectedIndex = TabBusts;
                var ch = vm.Characters.FirstOrDefault(c => c.Name == inner);
                if (ch == null) return true;
                var outfitM = Regex.Match(where, @"outfits\[(?<k>[^\]]+)\]");
                var outfit = outfitM.Success
                    ? ch.Outfits.FirstOrDefault(o => o.Key == outfitM.Groups["k"].Value)
                    : null;
                // Defer: lets the Busts tab content + tree containers realize, and
                // the outfit editor bind to the selection, before we look for the field.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var treeItem = SelectInTree(ch, outfit);
                    if (FindIssueElement(field) is FrameworkElement fe)
                    {
                        fe.BringIntoView();
                        FlashElement(fe);
                    }
                    else
                    {
                        FlashElement(treeItem);   // fall back to the outfit/character row
                    }
                }), System.Windows.Threading.DispatcherPriority.Background);
                break;
            }
            case "scenes":
                MainTabs.SelectedIndex = TabScenes;
                // A change to one of the game's scenes is in their own list, not the tree.
                SelectUnit(vm.Scenes.FirstOrDefault(x => x.Key == inner), vm.SceneTree,
                           v => { if (v.IsGameScene) vm.SelectedGameScene = v; else vm.SelectedScene = v; }, field);
                break;
            case "npcs":
            {
                MainTabs.SelectedIndex = TabNpcs;
                string key = inner.Contains(':') ? inner[(inner.IndexOf(':') + 1)..] : inner;
                SelectUnit(vm.Npcs.FirstOrDefault(x => x.Key == key), vm.NpcTree, v => vm.SelectedNpc = v, field);
                break;
            }
            case "wallpapers":
                MainTabs.SelectedIndex = TabWallpapers;
                SelectUnit(vm.Wallpapers.FirstOrDefault(x => x.Key == inner), vm.WallpaperTree, v => vm.SelectedWallpaper = v, field);
                break;
            case "music":
                MainTabs.SelectedIndex = MainTab.Music;
                SelectUnit(vm.Music.FirstOrDefault(x => x.Key == inner), vm.MusicTree, v => vm.SelectedMusic = v, field);
                break;
            case "sfx":
                MainTabs.SelectedIndex = MainTab.Sfx;
                SelectUnit(vm.Sfx.FirstOrDefault(x => x.Key == inner), vm.SfxTree, v => vm.SelectedSfx = v, field);
                break;
            case "effects":
                MainTabs.SelectedIndex = MainTab.Fx;
                SelectUnit(vm.Effects.FirstOrDefault(x => x.Key == inner), vm.EffectTree, v => vm.SelectedEffect = v, field);
                break;
            case Shared.ActionSets.ListKey:
                MainTabs.SelectedIndex = TabIntegration;
                SelectUnit(vm.ActionSets.FirstOrDefault(x => x.Key == inner), vm.ActionSetTree, v => vm.SelectedActionSet = v, field);
                break;
            case "integrationRules":
            {
                MainTabs.SelectedIndex = TabIntegration;
                var rule = vm.IntegrationRules.FirstOrDefault(r => r.Key == inner);
                if (rule != null) vm.SelectedIntegrationRule = rule;
                Reveal(field, null, null);
                break;
            }
            case "uis":
            {
                MainTabs.SelectedIndex = TabUi;
                var ui = vm.Uis.FirstOrDefault(u => u.Model.Id == inner || u.Model.Name == inner);
                if (ui != null) vm.SelectedUi = ui;
                Reveal("", UiList, ui);
                break;
            }
            case "vanillaGates":
                // A change to what starts one of the game's quests: the
                // Quests tab is where those are made.
                MainTabs.SelectedIndex = TabQuests;
                break;
            default:
                return false;
        }
        return true;
    }

    /// <summary>Select a record on a tab whose list is a folder tree, then
    /// flash the field the issue names, if it has one.</summary>
    private void SelectUnit<T>(T? record, ViewModel.UnitTreeController tree, Action<T> select, string field) where T : class
    {
        if (record == null) return;
        select(record);
        if (tree.FindLeaf(record) is { } leaf) tree.Selected = leaf;
        Reveal(field, null, null);
    }

    /// <summary>
    /// The offending field token, relative to the most specific item the issue
    /// names: everything after <c>group[key]</c> and any <c>.outfits[…]</c> /
    /// <c>.nodes[id=…]</c> sub-item identifier. e.g.
    /// <c>actors[K].defaultBustKey</c> → <c>defaultBustKey</c>;
    /// <c>characters[N].outfits[K].mouth[2]</c> → <c>mouth[2]</c>;
    /// <c>dialogues[K].nodes[id=5].actor</c> → <c>actor</c>. Empty when the
    /// issue is about the item itself.
    /// </summary>
    private static string ExtractField(string where)
    {
        var rest = Regex.Replace(where, @"^[A-Za-z]+\[[^\]]*\]", "");
        rest = Regex.Replace(rest, @"^\.outfits\[[^\]]*\]", "");
        rest = Regex.Replace(rest, @"^\.nodes\[id=[^\]]*\]", "");
        return rest.TrimStart('.');
    }

    /// <summary>Parses the leading integer of an issue index token ("3" in "3:Beach").</summary>
    /// <summary>
    /// The object or character of a place an issue is about, from what follows the place in its Where, to pick in
    /// the place preview - where every object's settings are, now that the GameObjects list below it is gone (after
    /// 1.10.0). An object's issues name it by the names down to it (<c>.Table.Cup.light.points</c>: the deepest
    /// name that is an object); a character's by where it is among the place's characters (<c>.npcs[2]</c>, in the
    /// order the check collects them). Null when it names neither.
    /// </summary>
    internal static object? IssueRowIn(IEnumerable<GameObjectViewModel> top, string rest)
    {
        var npc = Regex.Match(rest, @"\.npcs\[(?<i>\d+)\]");
        if (npc.Success && int.TryParse(npc.Groups["i"].Value, out int wanted))
        {
            int n = 0;
            NpcPlacementViewModel? Placements(IEnumerable<GameObjectViewModel> rows)
            {
                foreach (var r in rows)
                {
                    foreach (var p in r.Npcs)
                    {
                        if (n++ == wanted) return p;
                        if (Placements(p.Children) is { } deeper) return deeper;
                    }
                    if (Placements(r.Children) is { } under) return under;
                }
                return null;
            }
            return Placements(top);
        }
        GameObjectViewModel? found = null;
        IEnumerable<GameObjectViewModel> level = top;
        foreach (var name in rest.TrimStart('.').Split('.'))
        {
            var next = level.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
            if (next == null) break;
            found = next;
            level = next.Children;
        }
        return found;
    }

    private static bool TryLeadingIndex(string inner, int count, out int index)
    {
        index = -1;
        return int.TryParse(inner.Split(':')[0], out index) && index >= 0 && index < count;
    }

    /// <summary>
    /// Flash the exact offending field if one is tagged in the active tab
    /// (see <see cref="View.IssueTarget"/>); otherwise fall back to the item's
    /// row/container. Deferred so the tab switch + selection have laid out.
    /// </summary>
    private void Reveal(string field, System.Windows.Controls.ItemsControl? list, object? item, bool scroll = true)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (scroll && list is System.Windows.Controls.ListBox lb && item != null)
            {
                lb.ScrollIntoView(item);
                lb.UpdateLayout();
            }

            // 1) the precise field / list-row, if locatable in the active tab
            if (FindIssueElement(field) is FrameworkElement fe)
            {
                View.Controls.RowFold.Open(fe);   // an action's or a condition's row folded under its sentence
                UpdateLayout();
                fe.BringIntoView();
                FlashElement(fe);
                return;
            }
            // 2) fall back to the item's row/container
            if (list != null && item != null &&
                list.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement c)
                FlashElement(c);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// The element to flash for an issue's field. First a statically-tagged
    /// control (<c>actor</c>, <c>baseSprite</c>, <c>roomTalk</c>, …); failing
    /// that, the specific row in a tagged action/condition list — node actions
    /// arrive as <c>actionsOnFinish.LeaveBust</c>, start conditions as
    /// <c>startConditions.VariableEquals</c>, and a node condition as a bare
    /// type like <c>VariableEquals</c>.
    /// </summary>
    internal FrameworkElement? FindIssueElement(string field)
    {
        if (string.IsNullOrEmpty(field)) return null;

        // One of an action's "Only if" conditions is shown by its action.
        int onlyIf = field.IndexOf(".onlyIf[", StringComparison.Ordinal);
        if (onlyIf >= 0) field = field[..onlyIf];

        // List-row fields first: the list itself carries the tag (e.g.
        // "actionsOnFinish"), which would otherwise prefix-match the whole list.
        // The position is optional so that an issue recorded before Where
        // carried one still finds its row by type.
        var m = Regex.Match(field,
            @"^(?<list>actionsOnStart|actionsOnFinish|startConditions|conditions)\[(?<i>\d+)\]\.(?<type>.+)$");
        if (m.Success)
        {
            string rest = m.Groups["type"].Value;
            int at = int.Parse(m.Groups["i"].Value);

            // A DiceRoll holds an action per branch, so the offending one is a
            // row INSIDE the row. Locate the DiceRoll first, then the branch.
            var nested = Regex.Match(rest,
                @"^(?<outer>[A-Za-z]+)\.branch\[(?<b>\d+)\]\.(?<inner>.+)$");
            if (nested.Success)
                return FindBranchRow(m.Groups["list"].Value, at,
                                     int.Parse(nested.Groups["b"].Value),
                                     nested.Groups["inner"].Value);

            return FindListRow(m.Groups["list"].Value, rest, at);
        }

        m = Regex.Match(field, @"^(?<list>actionsOnStart|actionsOnFinish|startConditions)\.(?<type>.+)$");
        if (m.Success) return FindListRow(m.Groups["list"].Value, m.Groups["type"].Value);

        if (FindFieldElement(this, field) is FrameworkElement tagged)
        {
            // An optional field behind its tick is shown, ticked open, to be pointed at (2.0.0, View/Optional).
            if (!tagged.IsVisible && View.Optional.Reveal(tagged)) UpdateLayout();
            return tagged;
        }

        // A bare token with no matching static control is a node condition type.
        if (!field.Contains('.')) return FindListRow("conditions", field);
        return null;
    }

    /// <summary>
    /// The row in a tagged action/condition list that an issue is about.
    /// <para/>
    /// By POSITION when the issue names one, because a node commonly carries
    /// several actions of the same type — two Variable actions in a row is
    /// ordinary — and matching on type alone always found the first, so
    /// double-clicking the second issue flashed the wrong control.
    /// <para/>
    /// The type is still checked against whatever sits at that position: a
    /// pack edited since Validate last ran can have moved things, and
    /// flashing confidently at the wrong row is worse than the old fuzzy
    /// match. When they disagree it falls back to the search by type.
    /// </summary>
    private FrameworkElement? FindListRow(string listToken, string type, int index = -1)
    {
        if (FindFieldElement(this, listToken) is not System.Windows.Controls.ItemsControl list) return null;

        if (index >= 0 && index < list.Items.Count &&
            RowType(list.Items[index]) == type &&
            list.ItemContainerGenerator.ContainerFromItem(list.Items[index]) is FrameworkElement at)
            return at;

        foreach (var item in list.Items)
            if (RowType(item) == type &&
                list.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement fe)
                return fe;
        return null;
    }

    /// <summary>
    /// The row for an action nested inside a DiceRoll branch.
    /// <para/>
    /// These are rendered by the same action template as any other row, but
    /// they live inside the DiceRoll's own row rather than in the node's
    /// action list — so the list search that finds every other action cannot
    /// see them, and a warning on one used to fall back to flashing the whole
    /// node. Found by walking the DiceRoll row's subtree for the element
    /// bound to that branch's action.
    /// </summary>
    private FrameworkElement? FindBranchRow(string listToken, int actionIndex,
                                            int branchIndex, string innerType)
    {
        if (FindFieldElement(this, listToken) is not System.Windows.Controls.ItemsControl list) return null;
        if (actionIndex < 0 || actionIndex >= list.Items.Count) return null;

        if (list.Items[actionIndex] is not NodeActionViewModel dice) return null;
        if (branchIndex < 0 || branchIndex >= dice.DiceBranches.Count) return null;

        var wanted = dice.DiceBranches[branchIndex].Action;
        if (wanted == null || wanted.Type != innerType) return null;

        if (list.ItemContainerGenerator.ContainerFromItem(dice) is not DependencyObject host)
            return null;
        return FindByDataContext(host, wanted);
    }

    /// <summary>
    /// The OUTERMOST element bound to one particular view model, searching
    /// downwards from <paramref name="root"/>.
    /// <para/>
    /// Outermost, not innermost, because DataContext is inherited: every
    /// descendant of the branch's row reports the same one, so the deepest
    /// match is whatever leaf happens to be last — a label, in practice, which
    /// is why the flash showed as a faint glow around the word "Type". The
    /// first match on the way down is the root of that action's own template,
    /// which is the row a person is looking for.
    /// <para/>
    /// The DiceRoll's own row does not match: its DataContext is the DiceRoll
    /// action, and the branch action's begins at the element hosting the
    /// nested template.
    /// </summary>
    private static FrameworkElement? FindByDataContext(DependencyObject root, object target)
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && ReferenceEquals(fe.DataContext, target))
                return fe;
            if (FindByDataContext(child, target) is FrameworkElement deeper) return deeper;
        }
        return null;
    }

    private static string? RowType(object item) => item switch
    {
        NodeActionViewModel a => a.Type,
        NodeConditionViewModel c => c.Type,
        _ => null,
    };

    /// <summary>Depth-first search of the visual tree for the control tagged with a matching field token.</summary>
    private static FrameworkElement? FindFieldElement(DependencyObject root, string field)
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && View.IssueTarget.GetField(fe) is string tag && FieldMatches(tag, field))
                return fe;
            if (FindFieldElement(child, field) is FrameworkElement found)
                return found;
        }
        return null;
    }

    /// <summary>A tag matches its field, or stands in for an indexed/sub-field family ("mouth" ↦ "mouth[2]", "jiggle" ↦ "jiggle.strength").</summary>
    private static bool FieldMatches(string tag, string field)
        => field == tag || field.StartsWith(tag + "[") || field.StartsWith(tag + ".");

    private bool _characterFollowPending;

    private void FollowInCharacterTreeSoon()
    {
        if (_characterFollowPending) return;
        _characterFollowPending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            _characterFollowPending = false;
            FollowInCharacterTree();
        }));
    }

    /// <summary>
    /// Light the row of the bust picked, when the tree lights another or none. A character's own row stands for
    /// the bust they enter in, which is what picking it shows, so that is left lit.
    /// </summary>
    private void FollowInCharacterTree()
    {
        if (DataContext is not MainViewModel vm || !CharacterTree.IsVisible) return;
        var character = vm.SelectedCharacter;
        if (character == null) return;
        var outfit = vm.SelectedOutfit is { } o && character.Outfits.Contains(o) ? o : null;
        var lit = CharacterTree.SelectedItem;
        if ((outfit != null ? ReferenceEquals(lit, outfit) || ReferenceEquals(lit, character) : ReferenceEquals(lit, character))
            && LitRowShown(lit)) return;
        SelectInTree(character, outfit);
    }

    /// <summary>
    /// Whether the row drawn for <paramref name="lit"/> is selected. A new look's templates build the tree's rows
    /// again, none of them selected, while the tree still names the old row's item as its selection: the finish
    /// review's EX capture showed the picked outfit neither lit nor circled (2.0.0).
    /// </summary>
    private bool LitRowShown(object lit)
    {
        foreach (var row in FindVisualChildren<TreeViewItem>(CharacterTree))
            if (ReferenceEquals(row.DataContext, lit)) return row.IsSelected;
        return false;
    }

    /// <summary>Expand the character and select the offending outfit in the tree; returns the selected tree item (for fallback flashing).</summary>
    private FrameworkElement? SelectInTree(CharacterViewModel character, OutfitViewModel? outfit)
    {
        if (CharacterRow(character) is not TreeViewItem charItem) return null;
        charItem.IsExpanded = true;
        charItem.BringIntoView();
        charItem.UpdateLayout();

        if (outfit != null &&
            charItem.ItemContainerGenerator.ContainerFromItem(outfit)
                is TreeViewItem outfitItem)
        {
            outfitItem.IsSelected = true;   // drives SelectedOutfit via SelectedItemChanged
            outfitItem.BringIntoView();
            return outfitItem;
        }
        charItem.IsSelected = true;
        return charItem;
    }

    /// <summary>
    /// The tree row showing a character, opening the heading it is filed under
    /// so that there is one.
    /// <para/>
    /// This used to be a single call to the TreeView's own
    /// ItemContainerGenerator. That generator does reach into groups; what it
    /// cannot do is hand back a container that was never built, and the rows
    /// under a CLOSED heading have not been. CharacterTree files characters by
    /// bust source and the game's own cast starts closed - all hundred and
    /// nineteen of them - so the lookup returned null, <see cref="SelectInTree"/>
    /// gave up on its first line, and double-clicking a validation issue about
    /// one of the game's busts selected nothing, scrolled nowhere and flashed
    /// nothing.
    /// <para/>
    /// It worked perfectly for the pack's own characters, whose heading opens
    /// by default. That is why nobody saw it, and why the control that proves
    /// this fix has to use one of the game's.
    /// <para/>
    /// So the heading is opened first, and only then is the row looked for - by
    /// walking the tree WPF actually built, since the generator has no lookup
    /// that spans groups.
    /// </summary>
    private TreeViewItem? CharacterRow(CharacterViewModel character)
    {
        CharacterTree.UpdateLayout();

        // Already built: an open heading, or an ungrouped tree. This is the
        // answer for every character the pack wrote, which is exactly why the
        // bug only ever showed on the game's own cast.
        if (CharacterTree.ItemContainerGenerator.ContainerFromItem(character)
                is TreeViewItem direct)
            return direct;

        // Items.Groups, not Items: a grouped ItemsControl still reports every
        // item flat through Items, so walking THAT looking for a heading finds
        // a hundred and nineteen characters and no headings at all. (Written
        // the wrong way round first, which looks identical from the outside -
        // no heading is opened, no row is found, and the jump does nothing.)
        var headings = CharacterTree.Items.Groups;
        if (headings != null)
        {
            foreach (var entry in headings)
            {
                if (entry is not System.Windows.Data.CollectionViewGroup group) continue;
                if (!group.Items.Contains(character)) continue;

                // Tag, because a GroupItem has no IsExpanded of its own - it is
                // what the heading's template binds its expander to. See the
                // GroupStyle.ContainerStyle in MainWindow.xaml.
                if (CharacterTree.ItemContainerGenerator.ContainerFromItem(group) is GroupItem open)
                    open.Tag = true;
                break;
            }
        }
        CharacterTree.UpdateLayout();

        return RowShowing(CharacterTree, character);
    }

    /// <summary>The realised TreeViewItem whose row is <paramref name="item"/>,
    /// or null when the tree has not built one.</summary>
    private static TreeViewItem? RowShowing(DependencyObject root, object item)
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is TreeViewItem row && ReferenceEquals(row.DataContext, item)) return row;
            if (RowShowing(child, item) is TreeViewItem found) return found;
        }
        return null;
    }

    /// <summary>
    /// Brief gold glow that fades over ~1.7s — draws the eye to a just-
    /// navigated-to control without touching layout or selection colours.
    /// </summary>
    private void FlashElement(UIElement? target)
    {
        if (target == null) return;
        var prev = target.Effect;
        var glow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = System.Windows.Media.Color.FromRgb(255, 196, 40),
            ShadowDepth = 0,
            Opacity = 0.95,
            BlurRadius = 0,   // base; the animation drives it
        };
        target.Effect = glow;

        var anim = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(26, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(26, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.9))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0,  KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.7))));
        anim.Completed += (_, _) => target.Effect = prev;
        glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, anim);
    }

    /// <summary>
    /// When the node list can't scroll any further on its own (it's short, or
    /// already at a scroll limit), hand the wheel to the dialogue editor's
    /// outer ScrollViewer so hovering the node area still scrolls the whole tab.
    /// Otherwise the node list scrolls itself as usual.
    /// </summary>
    // ── Dialogue node drag & drop ───────────────────────────────────────
    // Reorder / reparent nodes by dragging a row. Which of the three things a
    // drop does is picked from where in the target row the cursor sits: the
    // top and bottom quarter-height bands mean "sibling before/after", the
    // middle half means "make it a child". A live adorner previews the result
    // so the distinction is visible before committing.

    private System.Windows.Point _nodeDragStart;
    private DialogueNodeViewModel? _nodeDragItem;
    private NodeDropAdorner? _nodeDropAdorner;

    private void NodeList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _nodeDragStart = e.GetPosition(null);
        _nodeDragItem = FindNodeRowData(e.OriginalSource as DependencyObject);
    }

    private void NodeList_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _nodeDragItem == null) return;
        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _nodeDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _nodeDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (sender is not System.Windows.Controls.ListBox lb) return;
        try
        {
            DragDrop.DoDragDrop(lb, new DataObject("DialogueNode", _nodeDragItem), DragDropEffects.Move);
        }
        finally
        {
            // DoDragDrop is modal — by the time it returns the drop (or the
            // cancel) is done, so this is the one place guaranteed to run.
            ClearNodeDropAdorner();
            _nodeDragItem = null;
        }
    }

    private void NodeList_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ClearNodeDropAdorner();

        if (e.Data.GetData("DialogueNode") is not DialogueNodeViewModel dragged ||
            sender is not System.Windows.Controls.ListBox lb)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        var row = FindNodeRow(e.OriginalSource as DependencyObject);
        if (row?.DataContext is not DialogueNodeViewModel target)
        {
            // Empty space below the rows — drop makes it a trailing root.
            e.Effects = DragDropEffects.Move;
            return;
        }

        var mode = DropModeFor(row, e.GetPosition(row));
        if (!CanDropNode(lb, dragged, target, mode))
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Move;

        // Indent the insertion line to the level the node would land at:
        // one deeper than the target for Into, otherwise the target's own.
        double indent = (target.Depth + (mode == NodeDropMode.Into ? 1 : 0)) * 16;
        MarkDrop(row, mode, indent);
    }

    /// <summary>The line where a dragged row would go, taking the place of the last one drawn.</summary>
    private void MarkDrop(FrameworkElement row, NodeDropMode mode, double indent)
    {
        ClearNodeDropAdorner();
        if (AdornerLayer.GetAdornerLayer(row) is not { } layer) return;
        _nodeDropAdorner = new NodeDropAdorner(row, mode, indent);
        layer.Add(_nodeDropAdorner);
    }

    private void NodeList_DragLeave(object sender, DragEventArgs e) => ClearNodeDropAdorner();

    private void NodeList_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ClearNodeDropAdorner();

        if (e.Data.GetData("DialogueNode") is not DialogueNodeViewModel dragged) return;
        if (sender is not System.Windows.Controls.ListBox lb) return;
        if (lb.DataContext is not DialogueViewModel dialogue) return;

        var row = FindNodeRow(e.OriginalSource as DependencyObject);
        var target = row?.DataContext as DialogueNodeViewModel;
        var mode = row != null ? DropModeFor(row, e.GetPosition(row)) : NodeDropMode.After;

        if (target != null && !CanDropNode(lb, dragged, target, mode)) return;

        var vm = DataContext as MainViewModel;
        vm?.Undo.Checkpoint();
        if (dialogue.MoveNode(dragged, target, mode) && vm != null)
        {
            // Keep the moved node selected so the detail pane doesn't jump
            // away from what the author just repositioned.
            vm.SelectedNode = dragged;
        }
    }

    /// <summary>Which drop band the cursor is in: top/bottom quarter = sibling
    /// before/after, middle half = child.</summary>
    private static NodeDropMode DropModeFor(System.Windows.Controls.ListBoxItem row, System.Windows.Point p)
    {
        double h = row.ActualHeight;
        if (h <= 0) return NodeDropMode.After;
        double r = p.Y / h;
        if (r < 0.25) return NodeDropMode.Before;
        if (r > 0.75) return NodeDropMode.After;
        return NodeDropMode.Into;
    }

    /// <summary>Mirrors <see cref="DialogueViewModel.MoveNode"/>'s rejection rules
    /// so DragOver can show "no drop" rather than letting the user commit a
    /// move that silently does nothing.</summary>
    private static bool CanDropNode(System.Windows.Controls.ListBox lb, DialogueNodeViewModel dragged,
                                    DialogueNodeViewModel target, NodeDropMode mode)
    {
        if (ReferenceEquals(dragged, target)) return false;
        if (lb.DataContext is not DialogueViewModel dialogue) return false;
        return dialogue.CanMoveNode(dragged, target, mode);
    }

    private void ClearNodeDropAdorner()
    {
        if (_nodeDropAdorner == null) return;
        AdornerLayer.GetAdornerLayer(_nodeDropAdorner.AdornedElement)?.Remove(_nodeDropAdorner);
        _nodeDropAdorner = null;
    }

    private static System.Windows.Controls.ListBoxItem? FindNodeRow(DependencyObject? src)
    {
        while (src != null && src is not System.Windows.Controls.ListBoxItem)
            src = View.TreeWalk.Up(src);
        return src as System.Windows.Controls.ListBoxItem;
    }

    private static DialogueNodeViewModel? FindNodeRowData(DependencyObject? src)
        => FindNodeRow(src)?.DataContext as DialogueNodeViewModel;

    private void NodeList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not System.Windows.Controls.ListBox lb) return;

        var inner = FindVisualChild<System.Windows.Controls.ScrollViewer>(lb);
        bool innerCanScroll = inner != null &&
            ((e.Delta > 0 && inner.VerticalOffset > 0) ||
             (e.Delta < 0 && inner.VerticalOffset < inner.ScrollableHeight));
        if (innerCanScroll) return;

        e.Handled = true;
        if (System.Windows.Media.VisualTreeHelper.GetParent(lb) is UIElement parent)
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = lb,
            });
    }

    /// <summary>First descendant of the given type in the visual tree, or null.</summary>
    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T hit) return hit;
            if (FindVisualChild<T>(child) is T found) return found;
        }
        return null;
    }
}
