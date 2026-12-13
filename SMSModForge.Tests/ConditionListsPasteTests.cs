using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Every list of conditions or actions takes what was copied from any other (2.0.0, Arco's visual round: "Some tabs
/// show them differently and paste does not work there ... at least copy/paste must work across every instance").
/// </summary>
public sealed class ConditionListsPasteTests
{
    private static string Window([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "SMSModForge", "MainWindow.xaml"));

    private static bool IsList(XElement e)
    {
        if (e.Name.LocalName != "ItemsControl") return false;
        string rows = (string?)e.Attribute("ItemTemplateSelector") ?? (string?)e.Attribute("ItemTemplate") ?? "";
        return rows.Contains("ConditionTemplateSelector") || rows.Contains("ActionRowTemplate");
    }

    /// <summary>A Paste for the list among its neighbours: the panel holding the list, and the one round that.</summary>
    private static bool HasPaste(XElement list)
    {
        foreach (var around in new[] { list.Parent, list.Parent?.Parent })
            if (around != null && around.Descendants().Any(b => b.Name.LocalName == "Button"
                    && ((string?)b.Attribute("Command") ?? "").Contains("Paste")))
                return true;
        return false;
    }

    [Fact]
    public void EveryConditionAndActionListOfTheWindowHasPaste()
    {
        var xaml = XDocument.Load(Window(), LoadOptions.SetLineInfo);
        var lists = xaml.Descendants().Where(IsList).ToList();
        Assert.True(lists.Count >= 20, $"only {lists.Count} lists found: the scan is not reading the window");
        var without = lists.Where(l => !HasPaste(l))
            .Select(l => $"line {((System.Xml.IXmlLineInfo)l).LineNumber}: {(string?)l.Attribute("ItemsSource")}").ToList();
        Assert.True(without.Count == 0, "lists with no Paste beside them:\n" + string.Join("\n", without));
    }

    [Fact]
    public void ConditionsCopiedFromADialoguePasteIntoANavigatorButton_AsItsOwnRows()
    {
        var copied = new List<NodeConditionDef>
        {
            new() { Type = NodeConditionTypes.VariableEquals },
            new() { Type = NodeConditionTypes.GroupAny, Conditions = new() { new() { Type = NodeConditionTypes.VariableEquals } } },
        };
        EditorClipboard.SetConditions(copied);

        var button = new NavigatorButtonViewModel(new NavigatorButtonDef { Label = "Out", Target = "vanilla:2_Kitchen" });
        Assert.True(button.ConditionsClip.PasteCommand.CanExecute(null));
        button.ConditionsClip.PasteCommand.Execute(null);
        Assert.Equal(2, button.Model.Conditions.Count);
        Assert.Equal(2, button.Conditions.Count);
        Assert.NotSame(copied[0], button.Model.Conditions[0]);   // a copy, not the clipboard's
        Assert.Same(button.Model.Conditions[1], button.Conditions[1].Model);

        // A pasted row is the button's: its own remove takes it out of the button.
        button.Conditions[0].RemoveCommand.Execute(null);
        Assert.Single(button.Model.Conditions);
        Assert.Single(button.Conditions);

        // Overwrite: the clipboard's, and nothing of what was there.
        EditorClipboard.SetConditions(new[] { new NodeConditionDef { Type = NodeConditionTypes.VariableEquals } });
        button.ConditionsClip.OverwriteCommand.Execute(null);
        Assert.Single(button.Model.Conditions);
        Assert.False(button.Conditions[0].IsGroup);   // the group that was there is gone

        // And into a group of its own.
        button.ConditionsClip.AddGroupCommand.Execute(null);
        var group = button.Conditions.Last();
        Assert.True(group.IsGroup);
        group.GroupClip.PasteCommand.Execute(null);
        Assert.Single(group.Model.Conditions!);
        Assert.Single(group.Children);
    }
}
