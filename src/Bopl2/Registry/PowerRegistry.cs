using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Bopl2.Registry
{
    /// <summary>Static description of one Bopl² power.</summary>
    internal sealed class PowerDefinition
    {
        /// <summary>Stable id used as the ability's name in the game's list. Never localised, never renamed.</summary>
        public string Id;
        public string DisplayName;
        /// <summary>File name (without extension) of the icon under assets/icons.</summary>
        public string IconResource;
        public Type Behaviour;
        public bool Offensive;
        public bool OnlyCastableOnGround;
        public Sprite Icon;
        public GameObject Template;
    }

    /// <summary>
    /// Adds Bopl² powers to the game's full ability list (the "AbilityIcons" NamedSpriteList asset).
    ///
    /// Every ability-related system of the game reads that one asset — character select, the between-rounds
    /// picker, Random, dropped ability pickups, clones and online lobbies — and online lobbies exchange
    /// abilities as an index into it. Appending our entries once, in a fixed order, keeps indices identical
    /// for every player who runs Bopl² (all players of an online match must run the same mod set).
    ///
    /// Where the list is (Bopl Battle 2.5.1, established from published mods that work on it, since the game's
    /// code is not available here): SteamManager holds it in <c>abilityIconsFull</c>; the character-select grid
    /// (<c>AbilityGrid.abilityIcons</c>) and the slot selectors (<c>SelectAbility.abilityIcons</c>) reference the same
    /// asset, and the grid lays its cells out from it in Awake. The free-version list (<c>abilityIcons_demo</c>) is
    /// never touched.
    ///
    /// Triggers, any one of which is enough: SteamManager.Awake (start-up), AbilityGrid.Awake and SelectAbility.Awake
    /// (prefixes: the grid must see the entries before it builds its cells) and a poll every 30 frames from
    /// <see cref="Runner"/>. Every step is logged once, so the log says which hook fired, which list was used and at
    /// which indices the powers are.
    /// </summary>
    internal static class PowerRegistry
    {
        public static readonly List<PowerDefinition> Definitions = new List<PowerDefinition>
        {
            // Filled by Powers.PowerCatalog in a fixed order. Do not reorder after release: online indices.
        };

        /// <summary>The game list the powers were added to first (the master list). Compared with Unity's null:
        /// it reads as null again if the game ever unloads that asset, and the powers are then added to the new one.</summary>
        private static NamedSpriteList master;
        private static bool everInjected;

        public static bool Injected => master != null;
        /// <summary>True after an injection failed: Bopl² then stays out of the list for the whole session (no
        /// half-registered set, no retry loop, one error in the log).</summary>
        public static bool Failed { get; private set; }

        // The list is polled every 30 frames while it cannot be found: about ten minutes, then the menus' own
        // hooks are the only remaining triggers.
        private const int PollInterval = 30;
        private const int MaxPolls = 1200;
        private static int lastPollFrame = -1000;
        private static int pollCount;
        private static string lastSurvey = "";
        private static readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
        private static readonly List<string> ids = new List<string>();

        static PowerRegistry()
        {
            Powers.PowerCatalog.Register(Definitions);
            foreach (var d in Definitions) ids.Add(d.Id);
        }

        public static PowerDefinition Find(string id)
        {
            for (int i = 0; i < Definitions.Count; i++)
                if (Definitions[i].Id == id) return Definitions[i];
            return null;
        }

        public static PowerDefinition FindByBehaviour(Type t)
        {
            for (int i = 0; i < Definitions.Count; i++)
                if (Definitions[i].Behaviour == t) return Definitions[i];
            return null;
        }

        /// <summary>True the first time <paramref name="key"/> is seen: each kind of message is logged once.</summary>
        private static bool Once(string key) => reported.Add(key);

        /// <summary>Runner poll: every 30 frames, while the powers are not in the game's list.</summary>
        public static void Tick()
        {
            if (Failed || !Plugin.Healthy) return;
            if (Time.frameCount - lastPollFrame < PollInterval) return;
            lastPollFrame = Time.frameCount;
            if (master != null || pollCount >= MaxPolls) return;
            if (++pollCount == MaxPolls)
                Plugin.Log.LogWarning("Bopl² registration: the game's ability list is still not loaded after about ten minutes; " +
                                      "polling stops, the menu hooks can still add the powers.");
            Request("poll", null, false);
        }

        // ---- Hook entry points (they run inside game methods: they never throw) --------------------------------

        public static void OnSteamManagerAwake() => Request("SteamManager.Awake", null, false);

        public static void OnAbilityGridAwake(AbilityGrid grid)
        {
            if (!Plugin.Healthy || Failed) return;
            var list = Read("AbilityGrid.abilityIcons", () => grid.abilityIcons, null);
            Request("AbilityGrid.Awake", list, true);
            ReportFreeVersion(grid);
        }

        public static void OnSelectAbilityAwake(SelectAbility selector)
        {
            if (!Plugin.Healthy || Failed) return;
            var list = Read("SelectAbility.abilityIcons", () => selector.abilityIcons, null);
            Request("SelectAbility.Awake", list, true);
        }

        /// <summary>
        /// Makes sure the powers are in the game's ability list. <paramref name="menuList"/> is the list read by the
        /// menu being built (null for start-up and the poll): it is checked, its Bopl² entries are repaired if the
        /// game destroyed their objects, and it receives the powers too if a menu ever reads a list other than the
        /// master list. Never throws.
        /// </summary>
        public static void Request(string source, NamedSpriteList menuList, bool fromMenu)
        {
            if (!Plugin.Healthy || Failed) return;
            try
            {
                Runner.Ensure();
                if (!fromMenu && Once("trigger:" + source))
                    Plugin.Log.LogInfo($"Bopl² registration: {source} reached{(master != null ? " (powers already registered)" : "")}.");
                if (master == null)
                {
                    if (everInjected && Once("reloaded"))
                        Plugin.Log.LogWarning("Bopl² registration: the game unloaded the ability list the powers were in; adding them to the list it loaded instead.");
                    var list = Locate(source, menuList, out string how);
                    if (list == null)
                    {
                        if (Once("waiting"))
                            Plugin.Log.LogInfo($"Bopl² registration: the game's ability list is not loaded yet ({source}; {lastSurvey}). " +
                                               "Retrying from the menu hooks and every 30 frames.");
                        return;
                    }
                    AddTo(list, how, true);
                    master = list;
                    everInjected = true;
                }
            }
            catch (Exception e)
            {
                Failed = true;
                Plugin.Log.LogError("Bopl²: could not add powers to the ability list; Bopl² stays disabled this session: " + e);
                return;
            }
            if (fromMenu) CheckMenuList(source, menuList);
        }

        // ---- Finding the list ---------------------------------------------------------------------------------

        /// <summary>The game's full ability list: the list the powers were added to, else the one the registration
        /// would pick now (null if none is loaded). Also used to find native prefabs.</summary>
        public static NamedSpriteList MasterList()
        {
            if (master != null) return master;
            try { return Locate("lookup", null, out _); }
            catch { return null; }
        }

        private static NamedSpriteList Locate(string source, NamedSpriteList menuList, out string how)
        {
            // 1. The reference the game itself starts local and online matches from.
            var full = Read("SteamManager.abilityIconsFull", ReadSteamFullList, null);
            if (Usable(full)) { how = "SteamManager.abilityIconsFull"; return full; }

            // 2. The list read by the menu being built.
            if (Usable(menuList) && !RegistrationRules.IsDemoList(menuList.name)) { how = source; return menuList; }

            // 3. The lists loaded in memory: the "AbilityIcons" asset, else the list holding the native abilities.
            var loaded = new List<NamedSpriteList>();
            var names = new List<string>();
            var entries = new List<IReadOnlyList<string>>();
            foreach (var l in Resources.FindObjectsOfTypeAll<NamedSpriteList>())
            {
                if (!Usable(l)) continue;
                loaded.Add(l);
                names.Add(l.name);
                entries.Add(EntryNames(l));
            }
            int pick = RegistrationRules.ChooseLoadedList(names, entries);
            if (pick < 0)
            {
                lastSurvey = Survey(loaded);
                how = null;
                return null;
            }
            how = names[pick] == RegistrationRules.MasterAssetName ? "asset name \"" + RegistrationRules.MasterAssetName + "\""
                                                                   : "content (native Dash and Grenade entries)";
            return loaded[pick];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static NamedSpriteList ReadSteamFullList()
        {
            var steam = SteamManager.instance;
            if (!((object)steam is UnityEngine.Object alive) || alive == null) return null;
            return steam.abilityIconsFull;
        }

        /// <summary>Reads a game field through <paramref name="read"/>; a field missing after a game update only
        /// removes that way of finding the list (one warning), it never disables Bopl².</summary>
        private static T Read<T>(string what, Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception e)
            {
                if (Once("read:" + what))
                    Plugin.Log.LogWarning($"Bopl² registration: cannot read {what} ({e.GetType().Name}: {e.Message}).");
                return fallback;
            }
        }

        private static bool Usable(NamedSpriteList list) => list != null && list.sprites != null;

        private static List<string> EntryNames(NamedSpriteList list)
        {
            var sprites = list.sprites;
            var names = new List<string>(sprites.Count);
            for (int i = 0; i < sprites.Count; i++) names.Add(sprites[i].name);
            return names;
        }

        private static string Survey(List<NamedSpriteList> lists)
        {
            if (lists.Count == 0) return "no NamedSpriteList in memory";
            var sb = new StringBuilder();
            sb.Append(lists.Count).Append(" NamedSpriteList in memory: ");
            for (int i = 0; i < lists.Count && i < 8; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('\'').Append(lists[i].name).Append("' (").Append(lists[i].sprites.Count).Append(')');
            }
            if (lists.Count > 8) sb.Append(", …");
            return sb.ToString();
        }

        /// <summary>"Contour #32, Fatum #33, …": where the powers are in <paramref name="list"/>.</summary>
        private static string Positions(NamedSpriteList list)
        {
            var names = EntryNames(list);
            var sb = new StringBuilder();
            for (int i = 0; i < ids.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                int at = RegistrationRules.IndexOfName(names, ids[i]);
                sb.Append(ids[i]).Append(at >= 0 ? " #" + at : " (absent)");
            }
            return sb.ToString();
        }

        // ---- Adding and checking ------------------------------------------------------------------------------

        /// <summary>
        /// Appends the Bopl² entries <paramref name="list"/> lacks, all at once or not at all: icons and templates are
        /// built first, and the list is only touched once every one of them exists. Returns how many were added.
        /// </summary>
        private static int AddTo(NamedSpriteList list, string how, bool isMaster)
        {
            var sprites = list.sprites;
            var names = EntryNames(list);
            var missing = RegistrationRules.Missing(names, ids);
            if (missing.Count == 0)
            {
                if (isMaster)
                    Plugin.Log.LogInfo($"Bopl² registration: the powers are already in '{list.name}' (found via {how}): {Positions(list)}.");
                return 0;
            }
            int before = sprites.Count;
            int dash = RegistrationRules.IndexOfName(names, "Dash");
            Sprite template = dash >= 0 ? sprites[dash].sprite : null;
            ReportTemplate(list, dash, template);
            var pending = new List<NamedSprite>(missing.Count);
            foreach (var id in missing)
            {
                var def = Find(id);
                EnsureTemplate(def, template);
                pending.Add(new NamedSprite(def.Id, def.Icon, def.Template, def.Offensive));
            }
            sprites.AddRange(pending);
            Plugin.Log.LogInfo($"Bopl²: added {pending.Count} powers to the ability list '{list.name}' " +
                               $"(found via {how}; {before} → {sprites.Count} entries): {Positions(list)}.");
            return pending.Count;
        }

        /// <summary>Logs once where the icon size comes from, and whether the game's IndexOf agrees with ours.</summary>
        private static void ReportTemplate(NamedSpriteList list, int dash, Sprite template)
        {
            if (!Once("template")) return;
            if (dash < 0 || template == null)
            {
                Plugin.Log.LogWarning("Bopl² registration: no native 'Dash' icon in the list; Bopl² icons are drawn at 256 px instead of the native icon size.");
                return;
            }
            int game = Read("NamedSpriteList.IndexOf", () => list.IndexOf("Dash"), -2);
            string agree = game == dash ? "the game's IndexOf agrees" : $"the game's IndexOf says {game}; Bopl² uses its own exact-name search";
            Plugin.Log.LogInfo($"Bopl² registration: icon size from native 'Dash' (entry #{dash}, " +
                               $"{Mathf.RoundToInt(template.rect.width)}×{Mathf.RoundToInt(template.rect.height)} px; {agree}).");
        }

        /// <summary>
        /// Checks the list a menu reads: same list as the master list (expected), or a second list, which then
        /// receives the powers too (same order, appended). Repairs Bopl² entries whose template the game destroyed.
        /// </summary>
        private static void CheckMenuList(string source, NamedSpriteList menuList)
        {
            try
            {
                if (!Usable(menuList))
                {
                    if (Once("menu-none:" + source))
                        Plugin.Log.LogInfo($"Bopl² registration: {source}: this component has no ability list (nothing to check).");
                    return;
                }
                bool same = menuList == master;
                if (!same && RegistrationRules.IsDemoList(menuList.name))
                {
                    if (Once("menu-demo:" + source))
                        Plugin.Log.LogInfo($"Bopl² registration: {source} reads the free-version list '{menuList.name}' " +
                                           $"({menuList.sprites.Count} entries); Bopl² powers are only in the full list.");
                    return;
                }
                if (!same && master != null) AddTo(menuList, source + " (a list other than the master list)", false);
                RepairTemplates(menuList);
                if (Once("menu:" + source))
                    Plugin.Log.LogInfo($"Bopl² registration: {source} reads '{menuList.name}' ({menuList.sprites.Count} entries), " +
                                       $"{(same ? "the list the powers were added to" : "a second list")}: {Positions(menuList)}.");
            }
            catch (Exception e)
            {
                if (Once("menu-error:" + source))
                    Plugin.Log.LogWarning($"Bopl² registration: could not check the list read by {source}: {e}");
            }
        }

        /// <summary>Rebuilds the icon or template of a Bopl² entry if the game destroyed it (an entry whose object
        /// is gone would break the cast).</summary>
        private static void RepairTemplates(NamedSpriteList list)
        {
            var sprites = list.sprites;
            for (int i = 0; i < sprites.Count; i++)
            {
                var def = Find(sprites[i].name);
                if (def == null) continue;
                if (sprites[i].associatedGameObject != null && sprites[i].sprite != null) continue;
                Sprite template = null;
                int dash = RegistrationRules.IndexOfName(EntryNames(list), "Dash");
                if (dash >= 0) template = sprites[dash].sprite;
                EnsureTemplate(def, template);
                sprites[i] = new NamedSprite(def.Id, def.Icon, def.Template, def.Offensive);
                if (Once("repair:" + def.Id))
                    Plugin.Log.LogWarning($"Bopl² registration: the game destroyed the object of '{def.Id}' (entry #{i}); rebuilt.");
            }
        }

        /// <summary>Once, at the first character-select grid: the free-version list, which Bopl² never changes.
        /// (Whether the player owns the full game is deliberately not read: it is account information.)</summary>
        private static void ReportFreeVersion(AbilityGrid grid)
        {
            if (!Once("free-version")) return;
            try
            {
                var demo = Read("AbilityGrid.abilityIcons_demo", () => grid.abilityIcons_demo, null);
                string demoText = Usable(demo) ? $"'{demo.name}' ({demo.sprites.Count} entries)" : "not found";
                Plugin.Log.LogInfo($"Bopl² registration: free-version list {demoText} left unchanged; the Bopl² powers come after " +
                                   "the native abilities of the full list, which the game may lock if the full game is not owned.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² registration: free-version check failed: " + e.Message); }
        }

        /// <summary>
        /// Checks at load that the game can load every power component. Unity reports a component type it cannot
        /// load only when AddComponent fails ("script could not be instantiated"); loading the types here names the
        /// cause instead, typically a member of a game interface the build does not implement (1.0.1 lacked
        /// IPlayerIdHolder.GetPlayerMaterial). Returns false if a power cannot be loaded: Bopl² then stays disabled
        /// rather than putting powers in the menu that the game cannot create.
        /// </summary>
        public static bool CheckPowerTypes()
        {
            bool ok = true;
            foreach (var def in Definitions)
            {
                try
                {
                    var problem = RegistrationRules.LoadProblem(def.Behaviour, typeof(PowerAbility));
                    if (problem == null) continue;
                    ok = false;
                    Plugin.Log.LogError($"Bopl²: the game cannot load the component of {def.Id} ({def.Behaviour.FullName}): {problem}");
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"Bopl²: unexpected error while checking the component of {def.Id}: {e.GetType().Name}: {e.Message}");
                }
            }
            return ok;
        }

        private static void EnsureTemplate(PowerDefinition def, Sprite nativeTemplate)
        {
            if (def.Icon == null) def.Icon = Fx.IconFactory.Build(def.IconResource ?? def.Id, nativeTemplate);
            if (def.Icon == null) throw new InvalidOperationException("no icon for " + def.Id);
            if (def.Template != null) return;
            var go = new GameObject("Bopl2_" + def.Id);
            try
            {
                go.SetActive(false); // instances are activated by the game when cast
                go.AddComponent<FixTransform>();
                var ab = go.AddComponent(def.Behaviour) as AbilityMonoBehaviour;
                if (ab == null)
                    throw new InvalidOperationException("cannot add " + def.Behaviour.Name +
                        " (Unity could not instantiate it: see the error just above, and the load-time component check)");
                ab.OnlyCastableOnGround = def.OnlyCastableOnGround;
                UnityEngine.Object.DontDestroyOnLoad(go);
                def.Template = go;
            }
            catch
            {
                UnityEngine.Object.Destroy(go);
                throw;
            }
        }

        public static bool IsBopl2Icon(Sprite s)
        {
            if (s == null) return false;
            for (int i = 0; i < Definitions.Count; i++)
                if (Definitions[i].Icon == s) return true;
            return false;
        }
    }

    // Start-up: the master list is referenced by SteamManager, created with the first scene.
    [HarmonyPatch(typeof(SteamManager), "Awake")]
    internal static class SteamManager_Awake_Patch
    {
        [HarmonyPostfix]
        private static void Postfix() => PowerRegistry.OnSteamManagerAwake();
    }

    // Character select: the grid builds its cells from its list in Awake, so the powers must be in it before.
    [HarmonyPatch(typeof(AbilityGrid), "Awake")]
    internal static class AbilityGrid_Awake_Patch
    {
        [HarmonyPrefix]
        private static void Prefix(AbilityGrid __instance) => PowerRegistry.OnAbilityGridAwake(__instance);
    }

    [HarmonyPatch(typeof(SelectAbility), "Awake")]
    internal static class SelectAbility_Awake_Patch
    {
        [HarmonyPrefix]
        private static void Prefix(SelectAbility __instance) => PowerRegistry.OnSelectAbilityAwake(__instance);
    }

    /// <summary>
    /// The cooldown ring above a slime is drawn by a shader that needs the circle's extents inside the
    /// sprite. Our icons are laid out exactly like a native icon, so the native extents are restored on them
    /// (other mods sometimes zero them for custom sprites).
    /// </summary>
    [HarmonyPatch(typeof(AbilityReadyIndicator), "SetSprite", new[] { typeof(Sprite), typeof(bool) })]
    internal static class AbilityReadyIndicator_SetSprite_Patch
    {
        private static readonly Vector4 NativeExtents = new Vector4(0.04882813f, 0.04882813f, 0.08300781f, 0.9287109f);

        [HarmonyPostfix]
        private static void Postfix(AbilityReadyIndicator __instance, Sprite __0)
        {
            try
            {
                if (!PowerRegistry.IsBopl2Icon(__0)) return;
                var ren = __instance.GetSpriteRen();
                if (ren != null && ren.material != null && ren.material.HasProperty("_CircleExtents"))
                    ren.material.SetVector("_CircleExtents", NativeExtents);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² indicator: " + e.Message); }
        }
    }
}
