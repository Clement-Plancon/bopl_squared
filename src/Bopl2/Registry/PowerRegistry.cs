using System;
using System.Collections.Generic;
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
    /// Adds Bopl² powers to the game's master ability list (the "AbilityIcons" NamedSpriteList asset).
    ///
    /// Every ability-related system of the game reads that one asset — character select, the between-rounds
    /// picker, Random, dropped ability pickups, clones and online lobbies — and online lobbies exchange
    /// abilities as an index into it. Appending our entries once, in a fixed order, keeps indices identical
    /// for every player who runs Bopl² (all players of an online match must run the same mod set).
    /// </summary>
    internal static class PowerRegistry
    {
        public static readonly List<PowerDefinition> Definitions = new List<PowerDefinition>
        {
            // Filled by Powers.PowerCatalog in a fixed order. Do not reorder after release: online indices.
        };

        public static bool Injected { get; private set; }
        /// <summary>True after an injection failed: Bopl² then stays out of the list for the whole session (no
        /// half-registered set, no retry loop, one error in the log).</summary>
        public static bool Failed { get; private set; }
        private static int lastAttemptFrame = -1000;
        private static int pollCount;
        private static NamedSpriteList injectedInto;
        // The list is polled every 30 frames while it cannot be found: about ten minutes, then the menus' own
        // hooks (AbilityGrid / SelectAbility Awake) are the only remaining triggers.
        private const int MaxPolls = 1200;

        static PowerRegistry()
        {
            Powers.PowerCatalog.Register(Definitions);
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

        /// <summary>The master list, located by asset name with a structural fallback.</summary>
        public static NamedSpriteList MasterList()
        {
            NamedSpriteList best = null;
            foreach (var list in Resources.FindObjectsOfTypeAll<NamedSpriteList>())
            {
                if (list == null || list.sprites == null) continue;
                if (list.name == "AbilityIcons") return list;
                if (best == null || list.sprites.Count > best.sprites.Count) best = list;
            }
            if (best != null && best.IndexOf("Dash") >= 0 && best.IndexOf("Grenade") >= 0) return best;
            return null;
        }

        /// <summary>Called every frame by the plugin until injection succeeded; cheap afterwards.</summary>
        public static void TickInjection()
        {
            if (Failed || (Injected && injectedInto != null)) return;
            if (pollCount >= MaxPolls) return;
            if (Time.frameCount - lastAttemptFrame < 30) return;
            lastAttemptFrame = Time.frameCount;
            if (++pollCount == MaxPolls)
                Plugin.Log.LogWarning("Bopl²: the game's ability list was not found yet; waiting for the ability menus.");
            TryInject();
        }

        /// <summary>
        /// Appends every Bopl² entry to the master list, all at once or not at all: icons and templates are built
        /// first, and the list is only touched once every one of them exists. Any failure is reported once and
        /// disables Bopl² for the session.
        /// </summary>
        public static void TryInject()
        {
            if (!Plugin.Healthy || Failed) return;
            try
            {
                var list = MasterList();
                if (list == null) return;
                Sprite template = null;
                int dash = list.IndexOf("Dash");
                if (dash >= 0) template = list.sprites[dash].sprite;
                var pending = new List<NamedSprite>(Definitions.Count);
                foreach (var def in Definitions)
                {
                    if (list.IndexOf(def.Id) >= 0) continue;
                    EnsureTemplate(def, template);
                    pending.Add(new NamedSprite(def.Id, def.Icon, def.Template, def.Offensive));
                }
                list.sprites.AddRange(pending);
                injectedInto = list;
                Injected = true;
                if (pending.Count > 0) Plugin.Log.LogInfo($"Bopl²: added {pending.Count} powers to the ability list ({list.sprites.Count} entries).");
            }
            catch (Exception e)
            {
                Failed = true;
                Plugin.Log.LogError("Bopl²: could not add powers to the ability list; Bopl² stays disabled this session: " + e);
            }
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
                if (ab == null) throw new InvalidOperationException("cannot add " + def.Behaviour.Name);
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

    // Inject as early as the game's own menus need the list.
    [HarmonyPatch(typeof(AbilityGrid), "Awake")]
    internal static class AbilityGrid_Awake_Patch
    {
        [HarmonyPrefix]
        private static void Prefix() { if (!PowerRegistry.Injected && !PowerRegistry.Failed) PowerRegistry.TryInject(); }
    }

    [HarmonyPatch(typeof(SelectAbility), "Awake")]
    internal static class SelectAbility_Awake_Patch
    {
        [HarmonyPrefix]
        private static void Prefix() { if (!PowerRegistry.Injected && !PowerRegistry.Failed) PowerRegistry.TryInject(); }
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
