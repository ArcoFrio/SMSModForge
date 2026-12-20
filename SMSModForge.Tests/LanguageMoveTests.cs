using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Services.Translation;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Texts typed in another language than the pack's, moved into that language's
/// translation from the issue that points at them (2.1.0, asked by the author):
/// the pack's own words for each are machine translated from it, and each so
/// written is a warning until read. Through the real window, the real save and
/// the real reading back.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class LanguageMoveTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir;

    private const string Hello = "Xin chào, hôm nay bạn có khỏe không?";
    private const string Thanks = "Cảm ơn bạn đã giúp tôi dọn dẹp căn phòng này.";
    private const string English = "Hello there, how are you doing today?";

    public LanguageMoveTests(ITestOutputHelper o)
    {
        _out = o;
        _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-langmove-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>An English pack with one English line and two typed in Vietnamese.</summary>
    private void Prepare(params string[] lines)
    {
        var pack = PackRepository.CreateEmpty("langmove.pack");
        var d = new DialogueDef { Key = "beach" };
        for (int i = 0; i < lines.Length; i++) d.Nodes.Add(new DialogueNodeDef { Id = i + 1, Text = lines[i] });
        pack.Dialogues.Add(d);
        PackRepository.Save(pack, _dir);
    }

    private const string HelloEn = "Hello, how are you today?";
    private const string ThanksEn = "Thank you for helping me clean this room.";

    /// <summary>What Google would answer: the English of each, from Vietnamese only.</summary>
    private static Task<IReadOnlyList<string>> Google(IReadOnlyList<string> texts, string from, string to, CancellationToken c)
    {
        Assert.Equal(("vi", "en"), (from, to));
        return Task.FromResult<IReadOnlyList<string>>(texts.Select(t => t.StartsWith("Xin chào") ? HelloEn : t.StartsWith("Cảm ơn") ? ThanksEn : "?").ToList());
    }

    private static Task<IReadOnlyList<string>> Unreachable(IReadOnlyList<string> texts, string from, string to, CancellationToken c)
        => throw new System.Net.Http.HttpRequestException("no network");

    private static Task NoWait(TimeSpan _, CancellationToken __) => Task.CompletedTask;

    private static DialogueNodeViewModel Line(MainViewModel vm, int id)
        => vm.Dialogues.Single(x => x.Key == "beach").Nodes.Single(n => n.Id == id);

    private static T Wait<T>(Task<T> task)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted && DateTime.UtcNow < until) WindowHarness.Pump();
        Assert.True(task.IsCompleted, "the move never finished");
        return task.Result;
    }

    private string Manifest() => File.ReadAllText(Path.Combine(_dir, "modpack.json"));

    private TextFile? Vietnamese() => Loc.Read(PackTranslations.PathOf(_dir, "vi"));

    private void Show(MainViewModel vm)
    {
        foreach (var i in vm.Issues) _out.WriteLine($"{i.Severity} {i.Code} {i.Where}: {i.Message}");
    }

    [Fact]
    public void TheIssueOffersTheMove_AndTakingItFilesTheTextsInTheirTranslation()
    {
        Prepare(English, Hello, Thanks);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.MoveTranslator = Google;
            vm.MoveWait = NoWait;
            vm.ValidateCommand.Execute(null);
            WindowHarness.Pump();
            Show(vm);

            var found = vm.Issues.Where(i => i.Code == TranslationValidation.OtherLanguage).ToList();
            Assert.Equal(2, found.Count);
            Assert.All(found, i => Assert.Equal("vi", i.Move?.Language));
            Assert.All(found, i => Assert.Equal(2, i.Move!.Texts.Count));

            // The menu says what it will do, in the menu the author opens.
            var list = (ListBox)window.FindName("IssueList");
            list.SelectedItem = found[0];
            typeof(MainWindow).GetMethod("IssueList_ContextMenuOpening",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(window, new object?[] { list, null });
            var item = (MenuItem)window.FindName("MenuFixIssue");
            _out.WriteLine($"{item.Header} (visible {item.Visibility}, enabled {item.IsEnabled})");
            Assert.Equal("Move every Tiếng Việt text to the Tiếng Việt translation", item.Header);
            Assert.Equal(System.Windows.Visibility.Visible, item.Visibility);
            Assert.True(item.IsEnabled);

            Assert.Equal(2, Wait(vm.MoveToTranslation(found[0])));
            WindowHarness.Pump();
            Show(vm);

            // The pack's own words are the machine's, the English one untouched.
            Assert.Equal(English, Line(vm, 1).Text);
            Assert.Equal(HelloEn, Line(vm, 2).Text);
            Assert.Equal(ThanksEn, Line(vm, 3).Text);
            Assert.DoesNotContain(vm.Issues, i => i.Code == TranslationValidation.OtherLanguage);
            Assert.Equal(2, vm.Issues.Count(i => i.Code == TranslationValidation.MachineWritten));
            Assert.Contains("Tiếng Việt", vm.Issues.First(i => i.Code == TranslationValidation.MachineWritten).Message);

            // Not written behind the author's back: held for the save, and listed before it.
            Assert.Null(Vietnamese());
            Assert.True(vm.HasUnsavedChanges);
            var listed = vm.TranslationChangesToSave();
            foreach (var c in listed) _out.WriteLine(c.Section + " | " + c.Path + " | " + c.Before + " -> " + c.After);
            Assert.Equal(2, listed.Count);

            Assert.True(vm.SavePack());
            var vi = Vietnamese();
            Assert.NotNull(vi);
            Assert.Equal(Hello, vi!.Translated("dialogue.beach.2"));
            Assert.Equal(HelloEn, vi.Find("dialogue.beach.2")!.English);
            Assert.Equal(Thanks, vi.Translated("dialogue.beach.3"));
            // The English line is not moved: the file holds it as the pack's own
            // words, untranslated, as every translation file does.
            Assert.Equal(English, vi.Translated("dialogue.beach.1"));
            Assert.Contains("\"machineWords\"", Manifest());

            // Shown in Vietnamese, the lines read as they were typed: the
            // translation applies, because its notes are what the pack says.
            vm.EditingLanguage = "vi";
            WindowHarness.Pump();
            Assert.Equal(Hello, Line(vm, 2).Text);
            Assert.Equal(Thanks, Line(vm, 3).Text);
            vm.EditingLanguage = "";
            WindowHarness.Pump();
        });

        // Read back from disk: the warnings come with the pack, and go when a
        // text is changed.
        var pack = PackRepository.Load(_dir);
        Assert.Equal(2, pack.MachineWords.Count);
        Assert.Equal("vi", pack.MachineWords["dialogue.beach.2"].From);
        Assert.Equal(2, PackValidator.Validate(pack, _dir).Count(i => i.Code == TranslationValidation.MachineWritten));
        pack.Dialogues[0].Nodes.Single(n => n.Id == 2).Text = "Hi! How are you doing today?";
        Assert.Single(PackValidator.Validate(pack, _dir), i => i.Code == TranslationValidation.MachineWritten);
    }

    [Fact]
    public void WithGoogleUnreachable_TheTextsStillMove_AndThePackSaysTheyHaveNoDefaultWords()
    {
        Prepare(English, Hello, Thanks);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.MoveTranslator = Unreachable;
            vm.MoveWait = NoWait;
            vm.ValidateCommand.Execute(null);
            WindowHarness.Pump();
            var issue = vm.Issues.First(i => i.Code == TranslationValidation.OtherLanguage);

            Assert.Equal(2, Wait(vm.MoveToTranslation(issue)));
            WindowHarness.Pump();
            Show(vm);

            Assert.Equal("", Line(vm, 2).Text);
            Assert.Equal("", Line(vm, 3).Text);
            Assert.DoesNotContain(vm.Issues, i => i.Code == TranslationValidation.MachineWritten);
            Assert.Empty(vm.Pack.MachineWords);

            // Saved, the check reads the translation and says so.
            Assert.True(vm.SavePack());
            WindowHarness.Pump();
            Show(vm);
            Assert.Equal(2, vm.Issues.Count(i => i.Code == TranslationValidation.OnlyInATranslation));
            Assert.Equal(Hello, Vietnamese()!.Translated("dialogue.beach.2"));
            Assert.Equal(Thanks, Vietnamese()!.Translated("dialogue.beach.3"));
            Assert.DoesNotContain("\"machineWords\"", Manifest());
        });
    }

    [Fact]
    public void ATextEditedSinceTheCheckStays_AndUndoPutsEverythingBack()
    {
        Prepare(English, Hello, Thanks);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.MoveTranslator = Google;
            vm.MoveWait = NoWait;
            vm.ValidateCommand.Execute(null);
            WindowHarness.Pump();
            var issue = vm.Issues.First(i => i.Code == TranslationValidation.OtherLanguage);

            // Edited after the check: the author's, and left where it is.
            Line(vm, 3).Text = Thanks + " Tạm biệt!";
            WindowHarness.Pump();

            Assert.Equal(1, Wait(vm.MoveToTranslation(issue)));
            WindowHarness.Pump();
            Assert.Equal(HelloEn, Line(vm, 2).Text);
            Assert.Equal(Thanks + " Tạm biệt!", Line(vm, 3).Text);

            vm.UndoCommand.Execute(null);
            WindowHarness.Pump();
            _out.WriteLine("after undo: " + Line(vm, 2).Text);
            Assert.Equal(Hello, Line(vm, 2).Text);
            Assert.Empty(vm.Pack.MachineWords);
        });
    }

    [Fact]
    public void APackTypedInAnotherLanguageOffersToSayWhichOne()
    {
        var lines = Enumerable.Range(1, 12).Select(i => $"Xin chào, hôm nay bạn có khỏe không? Số {i}.").ToArray();
        Prepare(lines);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.ValidateCommand.Execute(null);
            WindowHarness.Pump();
            Show(vm);

            var issue = Assert.Single(vm.Issues, i => i.Code == TranslationValidation.PackInOtherLanguage);
            Assert.Equal("vi", issue.WrittenIn);
            Assert.Null(issue.Move);

            var list = (ListBox)window.FindName("IssueList");
            list.SelectedItem = issue;
            typeof(MainWindow).GetMethod("IssueList_ContextMenuOpening",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(window, new object?[] { list, null });
            var item = (MenuItem)window.FindName("MenuFixIssue");
            Assert.Equal("Change Written in to Tiếng Việt", item.Header);

            Assert.True(vm.UseWrittenIn(issue));
            WindowHarness.Pump();
            Assert.Equal("vi", vm.Pack.OwnLanguage);
            Assert.DoesNotContain(vm.Issues, i => i.Code is TranslationValidation.PackInOtherLanguage or TranslationValidation.OtherLanguage);
            // Nothing else changed: every line is as typed.
            Assert.Equal(lines[0], Line(vm, 1).Text);

            Assert.True(vm.SavePack());
            Assert.Equal("vi", PackRepository.Load(_dir).OwnLanguage);
        });
    }

    [Fact]
    public void PortugueseGoesToThePacksOwnPortugueseFile()
    {
        // Control first: with no translation yet, Portuguese is filed as ModForge files it.
        Assert.Equal("pt-BR", TranslationValidation.CodeFor("pt", _dir));
        Assert.Equal("vi", TranslationValidation.CodeFor("vi", _dir));

        Directory.CreateDirectory(PackTranslations.FolderOf(_dir));
        File.WriteAllText(PackTranslations.PathOf(_dir, "pt-PT"), "");
        Assert.Equal("pt-PT", TranslationValidation.CodeFor("pt", _dir));
    }
}
