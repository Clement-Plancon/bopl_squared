namespace Bopl2.Sim
{
    /// <summary>
    /// A one-shot presentation cue emitted by the simulation (a cast, an impact, a pulse...). The presentation
    /// layer (visual effects, audio) drains these once per rendered frame. Data flows one way only: nothing the
    /// presentation layer does can reach back into the simulation.
    /// </summary>
    public struct FxEvent
    {
        public PowerKind Power;
        /// <summary>Power-specific cue identifier (see each power's <c>Cue</c> constants).</summary>
        public byte Cue;
        public int EffectId;
        public int PlayerId;
        public FV2 A;
        public FV2 B;
        public F Value;
        public long Tick;
    }

    /// <summary>
    /// Fixed-capacity ring buffer of <see cref="FxEvent"/>. Allocation free; when full, the oldest cue is
    /// dropped (a lost visual cue never matters for gameplay).
    /// </summary>
    public sealed class FxQueue
    {
        private readonly FxEvent[] items;
        private int head;
        private int count;

        public FxQueue(int capacity) { items = new FxEvent[capacity]; }

        public int Count => count;
        public int Dropped { get; private set; }

        public void Push(in FxEvent e)
        {
            if (count == items.Length)
            {
                head = (head + 1) % items.Length;
                count--;
                Dropped++;
            }
            items[(head + count) % items.Length] = e;
            count++;
        }

        public bool TryPop(out FxEvent e)
        {
            if (count == 0) { e = default; return false; }
            e = items[head];
            head = (head + 1) % items.Length;
            count--;
            return true;
        }

        public void Clear() { head = 0; count = 0; }
    }
}
