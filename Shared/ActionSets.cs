using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The pack's sets of actions (2.0.0): a list of actions with a name, made once on the Integration tab and run from
    /// anywhere an action can be. What they are called in a pack, for the editor and the plugin.
    /// </summary>
    public static class ActionSets
    {
        public const string ListKey = "actionSets";
        public const string FoldersKey = "actionSetFolders";

        /// <summary>The action that runs one. What follows it in its own list waits for the set to finish.</summary>
        public const string ActionType = "RunActionSet";

        /// <summary>Which set: its key.</summary>
        public const string SetParam = "set";

        /// <summary>Every set of a pack by its key. The first wins where two share one, as the editor says they must not.</summary>
        public static Dictionary<string, JArray> Read(JObject manifest)
        {
            var found = new Dictionary<string, JArray>(StringComparer.Ordinal);
            var list = manifest == null ? null : manifest[ListKey] as JArray;
            if (list == null) return found;
            foreach (var token in list)
            {
                var set = token as JObject;
                string key = set == null ? null : (string)set["key"];
                if (string.IsNullOrEmpty(key) || found.ContainsKey(key)) continue;
                found[key] = set["actions"] as JArray ?? new JArray();
            }
            return found;
        }
    }
}
