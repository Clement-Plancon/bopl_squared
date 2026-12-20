using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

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

        // ---- Names shown by the game -------------------------------------------------------------------------------

        /// <summary>
        /// Label the game should show for the text key <paramref name="key"/>, or null if the key is not a Bopl² power.
        /// The game looks an ability's label up with its list entry name, lower-cased (<c>"contour"</c>), in
        /// <c>LocalizationTable.GetText</c>, whose table has no entry for Bopl² powers; other menus pass the name as
        /// it is, so the match ignores case (ordinal, never culture-sensitive). <paramref name="labels"/> are already
        /// in the game's style (upper case).
        /// </summary>
        public static string LabelFor(string key, IReadOnlyList<string> ids, IReadOnlyList<string> labels)
        {
            if (key == null || ids == null || labels == null) return null;
            int n = Math.Min(ids.Count, labels.Count);
            for (int i = 0; i < n; i++)
                if (string.Equals(key, ids[i], StringComparison.OrdinalIgnoreCase)) return labels[i];
            return null;
        }

        /// <summary>The label of a power, in the style of the game's ability labels: upper case, culture-invariant.</summary>
        public static string LabelOf(string displayName) => displayName == null ? null : displayName.ToUpperInvariant();

        // ---- Room in the character-select grid -------------------------------------------------------------------

        /// <summary>
        /// Rows of the ability grid with <paramref name="cells"/> cells, <paramref name="ours"/> of them Bopl²'s, in
        /// <paramref name="columns"/> columns; and the rows without Bopl²'s cells. True when Bopl²'s cells add rows,
        /// which must then be fitted into the height the grid had without them (the game's grid has no room below
        /// its last row). Needs at least two rows without Bopl², so that there is a row step to shrink.
        /// </summary>
        public static bool FitGrid(int cells, int ours, int columns, out int rows, out int baseRows)
        {
            rows = columns > 0 && cells > 0 ? (cells + columns - 1) / columns : 0;
            baseRows = columns > 0 && cells - ours > 0 ? (cells - ours + columns - 1) / columns : 0;
            return columns > 0 && ours > 0 && baseRows >= 2 && rows > baseRows;
        }

        /// <summary>
        /// Row step that puts the last of <paramref name="rows"/> rows where the last of <paramref name="baseRows"/>
        /// rows was with a step of <paramref name="baseStep"/>: the grid keeps its height and its columns.
        /// </summary>
        public static float CompressedRowStep(float baseStep, int rows, int baseRows) =>
            rows <= 1 ? baseStep : baseStep * (baseRows - 1) / (rows - 1);

        // ---- Can the runtime load a power component? -------------------------------------------------------------

        /// <summary>
        /// Checks that the runtime can load every component; false if one cannot. Each failure is reported through
        /// <paramref name="error"/> with the component's id and <see cref="LoadProblem"/>; an unexpected exception is
        /// only a warning and does not fail the check. <paramref name="load"/> replaces the runtime's loading in tests.
        /// </summary>
        public static bool AllComponentsLoad(IReadOnlyList<KeyValuePair<string, Type>> components, Type inspect,
                                             Action<string> error, Action<string> warning, Action<Type> load = null)
        {
            bool ok = true;
            foreach (var c in components)
            {
                try
                {
                    var problem = LoadProblem(c.Value, inspect, load);
                    if (problem == null) continue;
                    ok = false;
                    error($"the game cannot load the component of {c.Key} ({c.Value.FullName}): {problem}");
                }
                catch (Exception e)
                {
                    warning($"unexpected error while checking the component of {c.Key}: {e.GetType().Name}: {e.Message}");
                }
            }
            return ok;
        }

        /// <summary>
        /// Null if the runtime can load <paramref name="type"/>, else why not. Unity reports a component type it
        /// cannot load only through AddComponent ("script could not be instantiated"), and Mono's own message
        /// ("VTable setup of type … failed") does not name the cause, so the members that
        /// <paramref name="inspect"/> (the shared base class, which the runtime does load) leaves unimplemented are
        /// listed as well. Mono loads a class lazily, so this is where the failure surfaces in Unity; CoreCLR fails
        /// earlier, when the type is first named.
        /// </summary>
        public static string LoadProblem(Type type, Type inspect, Action<Type> load = null)
        {
            try
            {
                if (load != null) load(type);
                else RuntimeHelpers.RunClassConstructor(type.TypeHandle);
                return null;
            }
            catch (TypeLoadException e)
            {
                string missing;
                try { missing = string.Join(", ", UnimplementedMembers(inspect ?? type)); }
                catch (Exception e2) { missing = "(cannot inspect: " + e2.GetType().Name + ")"; }
                return e.Message + (missing.Length > 0 ? "; not implemented: " + missing : "");
            }
        }

        /// <summary>
        /// Interface methods that <paramref name="t"/> has no public or protected instance method for (same name,
        /// parameters and return type), and abstract methods inherited from a base class that it does not override.
        /// Diagnostic only: an explicit interface implementation would be listed too.
        /// </summary>
        public static List<string> UnimplementedMembers(Type t)
        {
            const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var result = new List<string>();
            foreach (var iface in t.GetInterfaces())
                foreach (var m in iface.GetMethods())
                {
                    var ps = m.GetParameters();
                    var types = new Type[ps.Length];
                    for (int i = 0; i < ps.Length; i++) types[i] = ps[i].ParameterType;
                    var impl = t.GetMethod(m.Name, Flags, null, types, null);
                    if (impl == null || impl.ReturnType != m.ReturnType) result.Add(iface.Name + "." + m.Name);
                }
            foreach (var m in t.GetMethods(Flags))
                if (m.IsAbstract && m.DeclaringType != t && !m.DeclaringType.IsInterface)
                    result.Add(m.DeclaringType.Name + "." + m.Name + " (abstract)");
            return result;
        }
    }
}
