using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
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

        // ---- Static checks of the power component against the game's interfaces ----------------------------------

        private const string StubPath = "lib/GameStubs/Generated/Assembly-CSharp.cs";
        private const string PowerAbilityPath = "src/Bopl2/Registry/PowerAbility.cs";

        /// <summary>Method names declared by a game interface in the generated stub.</summary>
        private static List<string> StubInterfaceMethods(string iface)
        {
            var m = Regex.Match(RepoFile(StubPath), @"public partial interface " + iface + @"\s*\{(?<body>[^}]*)\}");
            Assert.True(m.Success, iface + " is missing from the stub.");
            return Regex.Matches(m.Groups["body"].Value, @"(?<name>\w+)\s*(<[^>]*>)?\s*\([^)]*\)\s*;")
                .Select(x => x.Groups["name"].Value).ToList();
        }

        [Fact]
        public void Stub_IPlayerIdHolder_HasTheGamesThreeMembers()
        {
            // Bopl Battle 2.5.1's IPlayerIdHolder declares GetPlayerId, SetPlayerId and GetPlayerMaterial: every
            // published plugin that implements it implements all three. The stub generator used to see only members
            // that plugins call through the interface and dropped GetPlayerMaterial, so Bopl² 1.0.1 compiled
            // without it and the game could not instantiate any of the five powers.
            var members = StubInterfaceMethods("IPlayerIdHolder");
            Assert.Contains("GetPlayerId", members);
            Assert.Contains("SetPlayerId", members);
            Assert.Contains("GetPlayerMaterial", members);
        }

        [Fact]
        public void PowerAbility_ImplementsEveryMemberOfTheGameInterfacesItDeclares()
        {
            // A missing interface member is not reported by Unity until AddComponent: "The script ... could not be
            // instantiated", for all five powers, because they share this base class.
            var code = Code(PowerAbilityPath);
            var decl = Regex.Match(code, @"class\s+PowerAbility\s*:\s*(?<bases>[^{]+)\{");
            Assert.True(decl.Success);
            var interfaces = decl.Groups["bases"].Value.Split(',').Select(s => s.Trim()).Where(s => Regex.IsMatch(s, @"^I[A-Z]\w*$")).ToList();
            Assert.Contains("IPlayerIdHolder", interfaces);
            foreach (var iface in interfaces)
                foreach (var member in StubInterfaceMethods(iface))
                    Assert.True(Regex.IsMatch(code, @"public\s+[\w.<>\[\]]+\s+" + member + @"\s*\("),
                        $"PowerAbility does not implement {iface}.{member}.");
            Assert.Matches(@"public\s+Material\s+GetPlayerMaterial\s*\(\s*\)", code);
        }

        // ---- Load-time check of the power components (runs here: it is plain reflection) ---------------------------

        public interface IThree { int A(); void B(int x); string C(); }
        public abstract class Complete : IThree
        {
            public int A() => 0;
            public void B(int x) { }
            public string C() => "";
            protected abstract int Kind { get; }
        }
        public sealed class CompleteLeaf : Complete { protected override int Kind => 1; }
        public abstract class AbstractRoot { protected abstract void Extra(); }
        public abstract class MiddleWithoutOverride : AbstractRoot { }

        /// <summary>
        /// An abstract base class implementing only two of the three members of an interface, as 1.0.1's
        /// PowerAbility did against the game's IPlayerIdHolder. C# refuses to compile it, and that refusal is the
        /// protection from now on, so it is emitted at run time. The runtime loads the abstract class; its
        /// concrete subclasses fail.
        /// </summary>
        private static Type EmitBaseMissingOneMember(out Type iface)
        {
            var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Bopl2GapProbe"), AssemblyBuilderAccess.Run);
            var mb = ab.DefineDynamicModule("Bopl2GapProbe");
            var ib = mb.DefineType("IHolder", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            const MethodAttributes IfaceMethod = MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual |
                                                 MethodAttributes.NewSlot | MethodAttributes.HideBySig;
            ib.DefineMethod("GetPlayerId", IfaceMethod, typeof(int), Type.EmptyTypes);
            ib.DefineMethod("SetPlayerId", IfaceMethod, typeof(void), new[] { typeof(int) });
            ib.DefineMethod("GetPlayerMaterial", IfaceMethod, typeof(object), Type.EmptyTypes);
            iface = ib.CreateType();

            var cb = mb.DefineType("GapBase", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Class, typeof(object), new[] { iface });
            cb.DefineDefaultConstructor(MethodAttributes.Family);
            const MethodAttributes Impl = MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                                          MethodAttributes.NewSlot | MethodAttributes.HideBySig;
            var get = cb.DefineMethod("GetPlayerId", Impl, typeof(int), Type.EmptyTypes);
            var il = get.GetILGenerator(); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ret);
            var set = cb.DefineMethod("SetPlayerId", Impl, typeof(void), new[] { typeof(int) });
            set.GetILGenerator().Emit(OpCodes.Ret);
            return cb.CreateType();
        }

        [Fact]
        public void ComponentCheck_AcceptsATypeThatImplementsEverything()
        {
            Assert.Null(RegistrationRules.LoadProblem(typeof(CompleteLeaf), typeof(Complete)));
            Assert.Empty(RegistrationRules.UnimplementedMembers(typeof(Complete))); // its own abstract Kind is its subclasses' business
        }

        [Fact]
        public void ComponentCheck_NamesTheInterfaceMemberTheBaseClassLacks()
        {
            var gapBase = EmitBaseMissingOneMember(out var iface);
            Assert.Equal(new[] { "IHolder.GetPlayerMaterial" }, RegistrationRules.UnimplementedMembers(gapBase));
        }

        [Fact]
        public void ComponentCheck_NamesAnInheritedAbstractMemberNotOverridden()
        {
            Assert.Equal(new[] { "AbstractRoot.Extra (abstract)" }, RegistrationRules.UnimplementedMembers(typeof(MiddleWithoutOverride)));
        }

        private static List<KeyValuePair<string, Type>> Components(params (string id, Type type)[] items) =>
            items.Select(i => new KeyValuePair<string, Type>(i.id, i.type)).ToList();

        [Fact]
        public void ComponentCheck_FailsAndNamesTheMissingMember_WhenTheRuntimeRefusesAComponent()
        {
            // Mono raises the TypeLoadException only when the class is first initialised (verified by hand under
            // Mono 6.8, see CHANGELOG); here the runtime's refusal is simulated for one component out of three.
            var gapBase = EmitBaseMissingOneMember(out _);
            var errors = new List<string>();
            var warnings = new List<string>();
            bool ok = RegistrationRules.AllComponentsLoad(
                Components(("Contour", typeof(CompleteLeaf)), ("Fatum", typeof(string)), ("Soleil", typeof(int))), gapBase,
                errors.Add, warnings.Add,
                t => { if (t == typeof(string)) throw new TypeLoadException("VTable setup of type Bopl2.Powers.FatumAbility failed"); });
            Assert.False(ok);
            Assert.Empty(warnings);
            var e = Assert.Single(errors);
            Assert.Contains("component of Fatum", e);
            Assert.Contains("VTable setup", e);
            Assert.Contains("not implemented: IHolder.GetPlayerMaterial", e);
        }

        [Fact]
        public void ComponentCheck_PassesWithTheRuntimesOwnLoading_AndOnlyWarnsOnAnUnexpectedError()
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            Assert.True(RegistrationRules.AllComponentsLoad(Components(("Contour", typeof(CompleteLeaf))), typeof(Complete), errors.Add, warnings.Add));
            Assert.Empty(errors);
            Assert.True(RegistrationRules.AllComponentsLoad(Components(("Contour", typeof(CompleteLeaf))), typeof(Complete), errors.Add, warnings.Add,
                _ => throw new InvalidOperationException("boom")));
            Assert.Empty(errors);
            Assert.Single(warnings);
        }

        [Fact]
        public void Plugin_StaysDisabledIfAComponentCannotLoad()
        {
            // Static check: Plugin.Awake needs Unity and BepInEx.
            var plugin = Code("src/Bopl2/Core/Plugin.cs");
            Assert.Contains("PowerRegistry.CheckPowerTypes()", plugin);
            Assert.Matches(@"else if \(!typesLoad\)\s*\{\s*Healthy = false;", plugin);
            Assert.Contains("RegistrationRules.AllComponentsLoad(components, typeof(PowerAbility)", Code("src/Bopl2/Registry/PowerRegistry.cs"));
        }

        // ---- Names shown by the game's menus ------------------------------------------------------------------------

        /// <summary>Ids and display names as PowerCatalog declares them (the catalog itself needs Unity).</summary>
        private static (string[] ids, string[] labels) CatalogLabels()
        {
            var defs = Regex.Matches(Code("src/Bopl2/Powers/PowerCatalog.cs"), @"Def\(""(?<id>[^""]+)"",\s*""(?<name>[^""]+)""");
            var ids = defs.Select(m => m.Groups["id"].Value).ToArray();
            var labels = defs.Select(m => RegistrationRules.LabelOf(m.Groups["name"].Value)).ToArray();
            return (ids, labels);
        }

        [Fact]
        public void Names_EveryPowerHasAnUpperCaseLabel_FoundWhateverTheCaseOfTheKey()
        {
            var (ids, labels) = CatalogLabels();
            Assert.Equal(Ids, ids);
            Assert.Equal(new[] { "CONTOUR", "FATUM", "SOLEIL !", "CARAMBOLE", "VERRE" }, labels);
            // The grid asks with the entry's name lower-cased; other menus pass it as it is.
            Assert.Equal("CONTOUR", RegistrationRules.LabelFor("contour", ids, labels));
            Assert.Equal("CONTOUR", RegistrationRules.LabelFor("Contour", ids, labels));
            Assert.Equal("SOLEIL !", RegistrationRules.LabelFor("SOLEIL", ids, labels));
            Assert.Equal("VERRE", RegistrationRules.LabelFor("verre", ids, labels));
        }

        [Fact]
        public void Names_OtherKeysAreLeftToTheGame()
        {
            var (ids, labels) = CatalogLabels();
            foreach (var key in new[] { "dash", "play", "", null, "soleil !", "verres", "contour ", "random" })
                Assert.Null(RegistrationRules.LabelFor(key, ids, labels));
        }

        [Fact]
        public void Names_DoNotDependOnThePlayersCulture()
        {
            // Turkish casing turns "i" into "İ": culture-sensitive upper-casing or comparison would change labels with
            // the player's system language (SOLEİL) and miss keys that contain an i.
            var saved = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
                var (ids, labels) = CatalogLabels();
                Assert.Equal("SOLEIL !", RegistrationRules.LabelFor("soleil", ids, labels));
                Assert.Equal("CARAMBOLE", RegistrationRules.LabelOf("Carambole"));
                Assert.Equal("ID", RegistrationRules.LabelOf("id"));
            }
            finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
        }

        [Fact]
        public void Names_PatchAnswersOnlyForBopl2Keys_AndSurvivesAModReplacingGetText()
        {
            // Static check of the hook (the game's LocalizationTable is needed to run it; it was run by hand under
            // Mono with the HarmonyX of BepInExPack 5.4.2305, see CHANGELOG).
            var code = Code("src/Bopl2/Registry/MenuIntegration.cs");
            Assert.Contains("[HarmonyPatch(typeof(LocalizationTable), \"GetText\", new[] { typeof(string), typeof(Language) })]", code);
            Assert.Matches(@"bool Prefix\(string __0, ref string __result\)", code);
            Assert.Matches(@"\[HarmonyPostfix, HarmonyPriority\(Priority\.Last\)\]\s*private static void Postfix\(string __0, ref string __result\)", code);
            Assert.Matches(@"if \(label == null\) return true;", code);
        }

        // ---- Room in the character-select grid ------------------------------------------------------------------------

        [Theory]
        [InlineData(30, 0, 3, false, 10, 10)] // the game alone
        [InlineData(35, 5, 3, true, 12, 10)]  // 29 natives + Random + Bopl²: two more rows
        [InlineData(33, 3, 3, true, 11, 10)]
        [InlineData(36, 5, 3, true, 12, 11)]  // another mod's cell already in the baseline
        [InlineData(42, 5, 3, true, 14, 13)]
        [InlineData(32, 1, 3, false, 11, 11)] // no new row
        [InlineData(35, 5, 4, true, 9, 8)]    // if the game used 4 columns
        [InlineData(6, 5, 3, false, 2, 1)]    // a one-row baseline has no row step to shrink
        [InlineData(35, 5, 0, false, 0, 0)]
        public void Grid_RowsWithAndWithoutBopl2(int cells, int ours, int columns, bool fit, int rows, int baseRows)
        {
            Assert.Equal(fit, RegistrationRules.FitGrid(cells, ours, columns, out int r, out int b));
            Assert.Equal(rows, r);
            Assert.Equal(baseRows, b);
        }

        [Fact]
        public void Grid_CompressedRows_KeepTheGridsHeight()
        {
            // 12 rows in the height of 10: the last row's centre stays where it was.
            float step = RegistrationRules.CompressedRowStep(100f, 12, 10);
            Assert.Equal(900f, step * 11, 3);
            Assert.True(step < 100f);
            Assert.Equal(100f, RegistrationRules.CompressedRowStep(100f, 1, 1));
        }

        [Fact]
        public void Grid_LayoutUsesNoHarmonyFieldInjection()
        {
            // HarmonyX 2.9 keeps a patch whose ___field is missing registered, and every later patch of the same
            // method then fails, other mods' included: the grid's private fields are reached with FieldRefAccess.
            var code = Code("src/Bopl2/Registry/MenuIntegration.cs");
            Assert.DoesNotContain("___", code);
            Assert.Contains("FieldRefAccess<AbilityGrid, AbilityGridEntry[]>(\"grid\")", code);
            Assert.Matches(@"\[HarmonyPostfix, HarmonyPriority\(Priority\.First\)\]\s*private static void Postfix\(AbilityGrid __instance\)", code);
        }

        [Fact]
        public void AbilityTemplate_IsNamedLikeItsListEntry()
        {
            // The online host sends an ability as NamedSpriteList.IndexOf(ability object name): "Bopl2_Contour" was
            // not in the list (index -1, sent as 255).
            var code = Code("src/Bopl2/Registry/PowerRegistry.cs");
            Assert.Contains("new GameObject(def.Id)", code);
            Assert.DoesNotContain("\"Bopl2_\" + def.Id", code);
            Assert.Contains("new NamedSprite(def.Id, def.Icon, def.Template, def.Offensive)", code);
        }
    }
}
