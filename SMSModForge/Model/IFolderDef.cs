using System.Collections;
using System.Collections.Generic;

namespace SMSModForge.Model;

/// <summary>
/// A folder of one of the editor's lists, as the pack keeps it: its name, its colour, the folders in it and the records
/// it holds by key. Four shapes in the manifest - the Dialogues, Variables and Rules lists had folders first, each
/// naming its records its own way ("dialogues", "variables", "rules"); every other list's are <see cref="UnitFolderDef"/>
/// ("items") - read and written through this one, so every list's folders behave as one (2.0.0, Arco's visual round:
/// "One shared folder control for every tab that has folders, so none behaves differently"). The shapes stay as they
/// are on disk: nothing to migrate.
/// </summary>
public interface IFolderDef
{
    string Name { get; set; }
    string? Color { get; set; }

    /// <summary>The folders in it, of its own kind.</summary>
    IList SubFolders { get; }

    /// <summary>The keys of the records directly in it, in order.</summary>
    List<string> Keys { get; }
}
