using System;

namespace SMSModForge.ViewModel;

/// <summary>
/// What the place preview's hierarchy hands a move to (the drag, after 1.10.1): whoever holds the pack runs it so the
/// rows aimed at the object keep finding it (<see cref="Services.ReferenceRenamer.KeepLevelTargets"/>), and tells the
/// author how many were updated. The main window's view model; a preview with none moves the object alone.
/// </summary>
public interface ILevelObjectMoves
{
    /// <summary>Run <paramref name="move"/>, which moves <paramref name="holder"/> (a GameObjectDef or an
    /// NpcPlacementDef) called <paramref name="name"/>, keeping the rows that found it; how many were rewritten.</summary>
    int Moved(object holder, string name, Action move);
}
