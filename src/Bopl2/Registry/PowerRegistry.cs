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
        private static int lastAttemptFrame = -1000;
        private static NamedSpriteList injectedInto;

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
            if (Injected && injectedInto != null) return;
            if (Time.frameCount - lastAttemptFrame < 30) return;
            lastAttemptFrame = Time.frameCount;
            TryInject();
        }

        public static void TryInject()
        {
            if (!Plugin.Healthy) return;
            try
            {
                var list = MasterList();
                if (list == null) return;
                Sprite template = null;
                int dash = list.IndexOf("Dash");
                if (dash >= 0) template = list.sprites[dash].sprite;
                int added = 0;
                foreach (var def in Definitions)
                {
                    if (list.IndexOf(def.Id) >= 0) continue;
                    EnsureTemplate(def, template);
                    list.sprites.Add(new NamedSprite(def.Id, def.Icon, def.Template, def.Offensive));
                    added++;
                }
                injectedInto = list;
                Injected = true;
                if (added > 0) Plugin.Log.LogInfo($"Bopl²: added {added} powers to the ability list ({list.sprites.Count} entries).");
            }
            catch (Exception e)
            {
                Injected = true; // do not spam; the error is reported once
                Plugin.Log.LogError("Bopl²: could not add powers to the ability list: " + e);
            }
        }

        private static void EnsureTemplate(PowerDefinition def, Sprite nativeTemplate)
        {
            if (def.Icon == null) def.Icon = Fx.IconFactory.Build(def.IconResource ?? def.Id, nativeTemplate);
            if (def.Template != null) return;
            var go = new GameObject("Bopl2_" + def.Id);
            go.SetActive(false); // instances are activated by the game when cast
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<FixTransform>();
            var ab = (AbilityMonoBehaviour)go.AddComponent(def.Behaviour);
            ab.OnlyCastableOnGround = def.OnlyCastableOnGround;
            def.Template = go;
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
        private static void Prefix() { if (!PowerRegistry.Injected) PowerRegistry.TryInject(); }
    }

    [HarmonyPatch(typeof(SelectAbility), "Awake")]
    internal static class SelectAbility_Awake_Patch
    {
        [HarmonyPrefix]
        private static void Prefix() { if (!PowerRegistry.Injected) PowerRegistry.TryInject(); }
    }

    /// <summary>
    /// The cooldown ring above a slime is drawn by a shader that needs the circle's extents inside the
    /// sprite. Our icons are laid out exactly like a native icon, so the native extents are restored on them
    /// (other mods sometimes zero them for custom sprites).
    /// </summary>
    [HarmonyPatch(typeof(AbilityReadyIndicator), "SetSprite")]
    internal static class AbilityReadyIndicator_SetSprite_Patch
    {
        private static readonly Vector4 NativeExtents = new Vector4(0.04882813f, 0.04882813f, 0.08300781f, 0.9287109f);

        [HarmonyPostfix]
        private static void Postfix(AbilityReadyIndicator __instance, Sprite sprite)
        {
            try
            {
                if (!PowerRegistry.IsBopl2Icon(sprite)) return;
                var ren = __instance.GetSpriteRen();
                if (ren != null && ren.material != null && ren.material.HasProperty("_CircleExtents"))
                    ren.material.SetVector("_CircleExtents", NativeExtents);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² indicator: " + e.Message); }
        }
    }
}
