using System;
using System.Collections.Generic;

namespace Bopl2.Registry
{
    /// <summary>
    /// Unity-free rules of the ability-list registration: which loaded list is the game's full ability list, and
    /// which Bopl² entries a list still lacks. Compiled into the test project and tested there; the plugin feeds
    /// them the names it reads from the game's <c>NamedSpriteList</c> objects.
    /// </summary>
    internal static class RegistrationRules
    {
        /// <summary>Asset name of the game's full ability list, the one <c>SteamManager.abilityIconsFull</c> and the
        /// character-select grid reference.</summary>
        public const string MasterAssetName = "AbilityIcons";

        /// <summary>Native entries every version of the full list has: they recognise it if its asset is renamed.</summary>
        public static readonly string[] NativeMarkers = { "Dash", "Grenade" };

        /// <summary>The game keeps a second, shorter list for its free version; mods never add to it.</summary>
        public static bool IsDemoList(string listName) =>
            listName != null && listName.IndexOf("demo", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Position of the entry named exactly <paramref name="name"/> (ordinal, case-sensitive), or -1.
        /// Bopl² does its own search instead of relying on the game's <c>NamedSpriteList.IndexOf</c>.</summary>
        public static int IndexOfName(IReadOnlyList<string> entries, string name)
        {
            if (entries == null || name == null) return -1;
            for (int i = 0; i < entries.Count; i++)
                if (string.Equals(entries[i], name, StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>
        /// Picks the game's full ability list among the lists loaded in memory: the asset named
        /// <see cref="MasterAssetName"/>; otherwise the largest list that is not a free-version list and holds every
        /// native marker. Lists of anything else (cosmetics, colours…) are never chosen, however large. Returns -1
        /// when no list qualifies (not loaded yet). <paramref name="entries"/>[i] is null for a list without entries.
        /// </summary>
        public static int ChooseLoadedList(IReadOnlyList<string> listNames, IReadOnlyList<IReadOnlyList<string>> entries)
        {
            if (listNames == null || entries == null) return -1;
            int n = Math.Min(listNames.Count, entries.Count);
            for (int i = 0; i < n; i++)
                if (entries[i] != null && string.Equals(listNames[i], MasterAssetName, StringComparison.Ordinal)) return i;
            int best = -1;
            for (int i = 0; i < n; i++)
            {
                if (entries[i] == null || IsDemoList(listNames[i]) || !HasMarkers(entries[i])) continue;
                if (best < 0 || entries[i].Count > entries[best].Count) best = i;
            }
            return best;
        }

        /// <summary>The ids of <paramref name="ids"/> that <paramref name="entries"/> does not hold, in the order of
        /// <paramref name="ids"/> (the catalog order, which fixes the online indices).</summary>
        public static List<string> Missing(IReadOnlyList<string> entries, IReadOnlyList<string> ids)
        {
            var missing = new List<string>();
            if (ids == null) return missing;
            for (int i = 0; i < ids.Count; i++)
                if (IndexOfName(entries, ids[i]) < 0) missing.Add(ids[i]);
            return missing;
        }

        private static bool HasMarkers(IReadOnlyList<string> entries)
        {
            for (int i = 0; i < NativeMarkers.Length; i++)
                if (IndexOfName(entries, NativeMarkers[i]) < 0) return false;
            return true;
        }
    }
}
