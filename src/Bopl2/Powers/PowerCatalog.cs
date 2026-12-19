using System.Collections.Generic;
using Bopl2.Registry;
using Bopl2.Sim;

namespace Bopl2.Powers
{
    /// <summary>The single list of Bopl² powers: game-facing definitions, simulation rules and presenters.</summary>
    internal static class PowerCatalog
    {
        public static void Register(List<PowerDefinition> into) { }
        public static void RegisterLogic(PowerWorld world) { }
        public static void RegisterPresenters() { }
    }
}
