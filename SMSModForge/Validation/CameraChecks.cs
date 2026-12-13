using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Shared;

namespace SMSModForge.Validation;

/// <summary>
/// A Camera controls movement that is kept and that nothing in the pack ends (2.0.0): no conversation's end ends it, so
/// the player has it until they leave for the main menu. Said as a hint, once for each movement: it may be what is meant.
/// An object's are left out - a fan that turns is meant to.
/// </summary>
internal static class CameraChecks
{
    public static void Add(List<ValidationIssue> issues, ModPack pack)
    {
        var all = PackWalk.ActionsAt(pack).Where(h => h.Action.Type == NodeActionTypes.CameraControls).ToList();
        if (all.Count == 0) return;
        var ended = new HashSet<string>();
        var kept = new List<(string Move, string Where)>();
        foreach (var (action, at) in all)
        {
            var order = CameraMoves.Read(new MoveFields(key => action.Params.TryGetValue(key, out var v) ? v : "", null!), out var clears);
            if (order.Move == CameraMoves.Clear) ended.Add(clears ?? CameraMoves.Everything);
            else if (order.Once) continue;
            // Brought back to where the game has it, as a zoom to 100% does: that ends it too. One given by a variable
            // may well be that.
            else if (CameraMoves.Is(CameraMoves.Held, order.Move) && (order.To.IsNone || action.Params.Values.Any(VariableValues.IsBuilt))) ended.Add(order.Move);
            else kept.Add((order.Move, at.Path));
        }
        if (ended.Contains(CameraMoves.Everything)) return;
        foreach (var (move, where) in kept.Where(k => !ended.Contains(k.Move)).DistinctBy(k => k.Move))
            issues.Add(new(Severity.Info, where, Loc.F("validation.action.cameraKept", "movement", ParamSchema.ChoiceText(CameraMoves.MoveParam, move)), "action.cameraKept"));
    }
}
