namespace Bopl2.Sim
{
    /// <summary>The five Bopl² powers. Values are part of the simulation contract; never renumber.</summary>
    public enum PowerKind : byte
    {
        None = 0,
        Contour = 1,
        Fatum = 2,
        Soleil = 3,
        Carambole = 4,
        Verre = 5,
    }
}
