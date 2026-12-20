using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Bopl2.Registry;
using Xunit;

namespace Bopl2.Simulation.Tests
{
    /// <summary>
    /// 1.0.2 — integration with the game's ability list. The rules that pick the list and the entries to add are
    /// Unity-free (src/Bopl2/Registry/RegistrationRules.cs) and run here. The plugin's lifecycle cannot run outside
    /// the game: it is guarded by static checks of the source, labelled as such.
    /// </summary>
    public class RegistrationTests
    {
        private static readonly string[] Ids = { "Contour", "Fatum", "Soleil", "Carambole", "Verre" };

        private static IReadOnlyList<string> Natives(int extra = 0)
        {
            var l = new List<string> { "Random", "Dash", "Grenade", "Bow", "Engine", "Blink gun", "Gust", "Growth ray" };
            for (int i = 0; i < extra; i++) l.Add("Native" + i);
            return l;
        }

        private static IReadOnlyList<string> Many(string prefix, int n) => Enumerable.Range(0, n).Select(i => prefix + i).ToList();

        [Fact]
        public void MasterList_IsChosenByAssetName_EvenWhenAnotherListIsLarger()
        {
            var names = new[] { "Hats", "AbilityIcons", "AbilityIcons_demo" };
            var entries = new[] { Many("hat", 120), Natives(), Natives() };
            Assert.Equal(1, RegistrationRules.ChooseLoadedList(names, entries));
        }

        [Fact]
        public void StructuralFallback_IgnoresALargerListOfSomethingElse()
        {
            // 1.0.1 took the largest list and then required Dash and Grenade in it: a larger cosmetics list made it
            // give up although the ability list was loaded.
            var names = new[] { "Skins", "Abilities_v2" };
            var entries = new[] { Many("skin", 200), Natives(20) };
            Assert.Equal(1, RegistrationRules.ChooseLoadedList(names, entries));
        }

        [Fact]
        public void StructuralFallback_NeverPicksTheFreeVersionList()
        {
            var names = new[] { "Abilities_Demo", "Abilities_v2" };
            var entries = new[] { Natives(30), Natives(20) };
            Assert.Equal(1, RegistrationRules.ChooseLoadedList(names, entries));
            Assert.True(RegistrationRules.IsDemoList("AbilityIcons_demo"));
            Assert.True(RegistrationRules.IsDemoList("abilityIconsDemo"));
            Assert.False(RegistrationRules.IsDemoList("AbilityIcons"));
        }

        [Fact]
        public void NoQualifyingList_ReturnsMinusOne()
        {
            Assert.Equal(-1, RegistrationRules.ChooseLoadedList(new[] { "Hats" }, new[] { Many("hat", 50) }));
            Assert.Equal(-1, RegistrationRules.ChooseLoadedList(new[] { "AbilityIcons" }, new IReadOnlyList<string>[] { null }));
            Assert.Equal(-1, RegistrationRules.ChooseLoadedList(new string[0], new IReadOnlyList<string>[0]));
        }

        [Fact]
        public void Missing_KeepsCatalogOrder_AndSkipsEntriesAlreadyThere()
        {
            var entries = Natives().Concat(new[] { "Fatum" }).ToList();
            Assert.Equal(new[] { "Contour", "Soleil", "Carambole", "Verre" }, RegistrationRules.Missing(entries, Ids));
            Assert.Empty(RegistrationRules.Missing(Natives().Concat(Ids).ToList(), Ids));
            Assert.Equal(Ids, RegistrationRules.Missing(Natives(), Ids));
        }

        [Fact]
        public void IndexOfName_IsExactAndOrdinal()
        {
            var entries = new[] { "Random", "dash", "Dash", "Dash " };
            Assert.Equal(2, RegistrationRules.IndexOfName(entries, "Dash"));
            Assert.Equal(-1, RegistrationRules.IndexOfName(entries, "DASH"));
            Assert.Equal(-1, RegistrationRules.IndexOfName(null, "Dash"));
            Assert.Equal(-1, RegistrationRules.IndexOfName(entries, null));
        }

        // ---- Static checks of the plugin's lifecycle (source text; the game is needed to run it) --------------

        private static string RepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "build.sh"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, relative));
        }

        private static string Code(string relative) =>
            string.Join("\n", RepoFile(relative).Split('\n').Select(l => { int c = l.IndexOf("//", StringComparison.Ordinal); return c >= 0 ? l.Substring(0, c) : l; }));

        [Fact]
        public void Plugin_DoesNotUnpatchWhenItsObjectIsDestroyed()
        {
            // Since Bopl Battle 2.4.3 the game destroys BepInEx's manager object at start-up with the default
            // BepInEx.cfg; 1.0.1 unpatched every hook in OnDestroy, so no power ever reached the menus.
            Assert.DoesNotContain("UnpatchSelf", Code("src/Bopl2/Core/Plugin.cs"));
        }

        [Fact]
        public void PerFrameWork_RunsOnTheHiddenRunner_NotOnThePluginComponent()
        {
            var plugin = Code("src/Bopl2/Core/Plugin.cs");
            Assert.False(Regex.IsMatch(plugin, @"void\s+(Update|LateUpdate|FixedUpdate)\s*\("), "Plugin must not rely on its own Update/LateUpdate.");
            var runner = Code("src/Bopl2/Core/Runner.cs");
            Assert.Contains("HideFlags.HideAndDontSave", runner);
            Assert.Contains("DontDestroyOnLoad", runner);
            Assert.Matches(@"void\s+Update\s*\(\)[\s\S]*PowerRegistry\.Tick\(\)", runner);
            Assert.Matches(@"void\s+LateUpdate\s*\(\)[\s\S]*FxDirector\.Tick\(\)", runner);
        }

        [Fact]
        public void Registration_IsTriggeredByGameHooks_NotOnlyByThePoll()
        {
            var registry = Code("src/Bopl2/Registry/PowerRegistry.cs");
            Assert.Contains("[HarmonyPatch(typeof(SteamManager), \"Awake\")]", registry);
            Assert.Contains("[HarmonyPatch(typeof(AbilityGrid), \"Awake\")]", registry);
            Assert.Contains("[HarmonyPatch(typeof(SelectAbility), \"Awake\")]", registry);
            Assert.Contains("added {pending.Count} powers to the ability list", registry);
        }
    }
}
