using System.Collections.Generic;
using Bopl2.Fx;
using Bopl2.Fx.Presenters;
using Bopl2.Registry;
using Bopl2.Sim;
using Bopl2.Sim.Powers;

namespace Bopl2.Powers
{
    /// <summary>
    /// The single list of Bopl² powers: game-facing definitions, simulation rules and presenters.
    ///
    /// The order of <see cref="Register"/> is part of the online protocol (the game exchanges abilities as an index
    /// into its master list): never reorder or remove an entry after a release, only append.
    /// </summary>
    internal static class PowerCatalog
    {
        public static void Register(List<PowerDefinition> into)
        {
            into.Add(Def("Contour", "Contour", "contour", typeof(ContourAbility)));
            into.Add(Def("Fatum", "Fatum", "fatum", typeof(FatumAbility)));
            into.Add(Def("Soleil", "Soleil !", "soleil", typeof(SoleilAbility)));
            into.Add(Def("Carambole", "Carambole", "carambole", typeof(CaramboleAbility)));
            into.Add(Def("Verre", "Verre", "verre", typeof(VerreAbility)));
        }

        private static PowerDefinition Def(string id, string name, string icon, System.Type behaviour) => new PowerDefinition
        {
            Id = id,
            DisplayName = name,
            IconResource = icon,
            Behaviour = behaviour,
            // Every Bopl² power can take a life, directly or through the arena.
            Offensive = true,
            // All five work in the air (Contour has its own air rule, Verre aims, the others are global or personal).
            OnlyCastableOnGround = false,
        };

        public static void RegisterLogic(PowerWorld world)
        {
            world.Register(new ContourLogic());
            world.Register(new FatumLogic());
            world.Register(new SoleilLogic());
            world.Register(new CaramboleLogic());
            world.Register(new VerreLogic());
        }

        public static void RegisterPresenters()
        {
            FxDirector.Register(new ContourPresenter());
            FxDirector.Register(new FatumPresenter());
            FxDirector.Register(new SoleilPresenter());
            FxDirector.Register(new CarambolePresenter());
            FxDirector.Register(new VerrePresenter());
        }
    }

    // The components the game instantiates for each slot. They carry no state: the simulation owns it.
    public sealed class ContourAbility : PowerAbility { protected override PowerKind Kind => PowerKind.Contour; }
    public sealed class FatumAbility : PowerAbility { protected override PowerKind Kind => PowerKind.Fatum; }
    public sealed class SoleilAbility : PowerAbility { protected override PowerKind Kind => PowerKind.Soleil; }
    public sealed class CaramboleAbility : PowerAbility { protected override PowerKind Kind => PowerKind.Carambole; }
    public sealed class VerreAbility : PowerAbility { protected override PowerKind Kind => PowerKind.Verre; }
}
