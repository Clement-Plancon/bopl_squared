using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Bopl2.Registry
{
    /// <summary>
    /// What the game's menus show for Bopl² powers: their names, and room for them in the character-select grid.
    /// Neither hook is critical: if one cannot be installed after a game update, the powers still work, with a raw
    /// label or a taller grid. Neither ever throws into the game.
    /// </summary>
    internal static class MenuIntegration
    {
        private static readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
        private static bool Once(string key) => reported.Add(key);

        // ---- Names -------------------------------------------------------------------------------------------------

        private static string[] ids;
        private static string[] labels;

        private static void EnsureLabels()
        {
            if (ids != null) return;
            var defs = PowerRegistry.Definitions;
            var i2 = new string[defs.Count];
            var l2 = new string[defs.Count];
            for (int i = 0; i < defs.Count; i++)
            {
                i2[i] = defs[i].Id;
                l2[i] = RegistrationRules.LabelOf(defs[i].DisplayName ?? defs[i].Id);
            }
            labels = l2;
            ids = i2;
        }

        /// <summary>The label to show for text key <paramref name="key"/> if it is a Bopl² power, else null.</summary>
        public static string LabelFor(string key)
        {
            if (key == null || !Plugin.Healthy) return null;
            EnsureLabels();
            return RegistrationRules.LabelFor(key, ids, labels);
        }

        /// <summary>First time the game asks for a Bopl² label, and for a native ability's: the log then shows how the
        /// game's own labels look next to Bopl²'s (case, spacing), which nothing outside the game can tell.</summary>
        public static void ReportLabel(string key, string result, bool ours)
        {
            if (ours)
            {
                if (Once("label:ours"))
                    Plugin.Log.LogInfo($"Bopl² names: the game asked for the label of '{key}'; Bopl² answers '{result}'.");
            }
            else if (string.Equals(key, "dash", StringComparison.OrdinalIgnoreCase) && Once("label:native"))
                Plugin.Log.LogInfo($"Bopl² names: for comparison, the game's own label for '{key}' is '{result}'.");
        }

        // ---- Grid --------------------------------------------------------------------------------------------------

        // The grid's cells, row count and cell size are not public in the game: they are reached by name, and
        // checked once. A missing field leaves the grid as the game built it (never a Harmony field injection,
        // which would break every later patch of AbilityGrid.Awake, other mods' included, if the field vanished).
        private static AccessTools.FieldRef<AbilityGrid, AbilityGridEntry[]> gridRef;
        private static AccessTools.FieldRef<AbilityGrid, int> rowsRef;
        private static AccessTools.FieldRef<AbilityGrid, float> sizeRef;
        private static int fieldState; // 0 unresolved, 1 ok, -1 unavailable

        private static bool ResolveGridFields()
        {
            if (fieldState != 0) return fieldState > 0;
            try
            {
                gridRef = AccessTools.FieldRefAccess<AbilityGrid, AbilityGridEntry[]>("grid");
                rowsRef = AccessTools.FieldRefAccess<AbilityGrid, int>("rows");
                sizeRef = AccessTools.FieldRefAccess<AbilityGrid, float>("entrySize");
                fieldState = 1;
            }
            catch (Exception e)
            {
                fieldState = -1;
                Plugin.Log.LogWarning("Bopl² grid: the grid's fields were not found (" + e.Message + "); the grid is left as the game built it.");
            }
            return fieldState > 0;
        }

        /// <summary>
        /// Runs after the game built the character-select grid. Bopl²'s five cells add rows below the game's, and the
        /// game's grid has no room under its last row: the rows are brought closer so that the grid keeps the height
        /// and the column spacing it had without Bopl² (the method CrocAbilities and BindingChains use on 2.5.1, so
        /// all three agree; their postfixes run after this one and recompute the same layout from their own count).
        /// </summary>
        public static void FitGrid(AbilityGrid grid)
        {
            if (!Plugin.Healthy || PowerRegistry.Failed || grid == null || !ResolveGridFields()) return;
            var cells = gridRef(grid);
            var list = grid.abilityIcons;
            int columns = grid.columns;
            if (cells == null || cells.Length < 2 || list == null || list.sprites == null || columns < 1) return;
            if (cells.Length != list.sprites.Count - 1)
            {
                // Cell i shows list entry i + 1 (entry 0 is "no ability"). Anything else is a grid this code does not know.
                if (Once("grid:mapping"))
                    Plugin.Log.LogWarning($"Bopl² grid: {cells.Length} cells for {list.sprites.Count} list entries (expected one less); grid left as built.");
                return;
            }
            int ours = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if (PowerRegistry.Find(list.sprites[i + 1].name) != null) ours++;
            }
            if (ours == 0) return;

            int nativeRows = rowsRef(grid);
            float nativeSize = sizeRef(grid);
            bool fit = RegistrationRules.FitGrid(cells.Length, ours, columns, out int rows, out int baseRows);
            rowsRef(grid) = rows; // every row reachable by the selection, whatever the game computed

            Rect rect = grid.GetComponent<RectTransform>().rect;
            string where = $"{cells.Length} cells ({ours} Bopl²) in {columns} columns, panel {rect.width:0}×{rect.height:0}";
            if (!fit || rect.width <= 1f || rect.height <= 1f)
            {
                if (Once("grid:nofit:" + cells.Length + ":" + columns))
                    Plugin.Log.LogInfo($"Bopl² grid: {where}: {rows} rows, as many as without Bopl²; layout left as built (cell size {nativeSize:0.#}).");
                return;
            }

            // Column step: the cell size of the grid without Bopl² (same formula as the game's: the panel's area
            // shared between the cells). Row step: shrunk so that the last row lands where it was without Bopl².
            float columnStep = Mathf.Sqrt(rect.width * rect.height * 0.9f / (columns * baseRows));
            float rowStep = RegistrationRules.CompressedRowStep(columnStep, rows, baseRows);
            Vector2 origin = cells[0].rectTrans.anchoredPosition;
            for (int i = 0; i < cells.Length; i++)
            {
                var rt = cells[i] != null ? cells[i].rectTrans : null;
                if (rt == null) continue;
                rt.anchoredPosition = origin + new Vector2(columnStep * (i % columns), -rowStep * (i / columns));
                // Cells are drawn at entrySize; if the game only scales them in Awake, scale them here too.
                Rect cr = rt.rect;
                if (cr.width > 0f && cr.height > 0f)
                    rt.localScale = new Vector3(grid.nonSelectedScale * rowStep / cr.width, grid.nonSelectedScale * rowStep / cr.height, 1f);
            }
            sizeRef(grid) = rowStep;
            if (grid.selectionCircle != null && nativeSize > 1f && Mathf.Abs(nativeSize - rowStep) > 0.01f)
                grid.selectionCircle.localScale *= rowStep / nativeSize;

            if (Once("grid:fit:" + cells.Length + ":" + columns))
            {
                float lastBottom = origin.y - rowStep * (rows - 1) - rowStep / 2f;
                Plugin.Log.LogInfo($"Bopl² grid: {where}: {baseRows} rows without Bopl², {rows} with; rows brought closer to keep the height " +
                                   $"(game: {nativeRows} rows, cell {nativeSize:0.#}; now column step {columnStep:0.#}, row step and cell {rowStep:0.#}; " +
                                   $"last row bottom {lastBottom:0} vs panel bottom {rect.yMin:0}).");
            }
        }
    }

    /// <summary>
    /// Bopl² power names. The game asks <c>LocalizationTable.GetText(key, language)</c> for an ability's label with the
    /// list entry's name in lower case, and its table has no Bopl² entries. The prefix answers for the five Bopl² keys
    /// only; the postfix, run last, restores that answer if another mod replaced GetText wholesale. Every other key is
    /// left to the game. Arguments are taken by position (<c>__0</c>): only the method's types are known for sure.
    /// </summary>
    [HarmonyPatch(typeof(LocalizationTable), "GetText", new[] { typeof(string), typeof(Language) })]
    internal static class LocalizationTable_GetText_Patch
    {
        [HarmonyPrefix]
        private static bool Prefix(string __0, ref string __result)
        {
            try
            {
                var label = MenuIntegration.LabelFor(__0);
                if (label == null) return true;
                __result = label;
                return false;
            }
            catch { return true; }
        }

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(string __0, ref string __result)
        {
            try
            {
                var label = MenuIntegration.LabelFor(__0);
                if (label != null) __result = label;
                MenuIntegration.ReportLabel(__0, __result, label != null);
            }
            catch { }
        }
    }

    /// <summary>Character select: makes room for Bopl²'s cells once the game has built the grid. Runs first among
    /// postfixes, so that a mod that lays the grid out its own way (scrolling, pages) has the last word.</summary>
    [HarmonyPatch(typeof(AbilityGrid), "Awake")]
    internal static class AbilityGrid_Awake_Layout_Patch
    {
        [HarmonyPostfix, HarmonyPriority(Priority.First)]
        private static void Postfix(AbilityGrid __instance)
        {
            try { MenuIntegration.FitGrid(__instance); }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² grid: layout skipped: " + e.Message); }
        }
    }
}
