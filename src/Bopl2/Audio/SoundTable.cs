namespace Bopl2.Audio
{
    /// <summary>
    /// Mix settings of every Bopl² sound: gain trim, polyphony cap and minimum re-trigger interval.
    /// </summary>
    /// <remarks>
    /// The WAV files are already loudness-normalised by <c>tools/assetgen/sfxgen.py</c> to their category target
    /// (signatures -16 dBFS RMS, impacts -17, light feedback -24, loops -29; sample and true peaks at or below
    /// -1 dBFS). The gains here are fine trims (0..1) that balance the five timbre families against each other.
    /// They follow the generator's "in game" column (max 100 ms K-weighted loudness x gain x the loudest call-site
    /// volume), corrected by ear for each sound's role:
    /// <list type="bullet">
    /// <item>Signatures and the rarer impacts land within about 1 dB of each other (about -11.5 LUFS-like in game).
    /// Low, dull sounds (Contour) read quieter than their RMS, so they get the highest trims. Bright glass, ivory
    /// and small bells (Verre, Carambole, Fatum's mark) read louder, so they are trimmed down.</item>
    /// <item>The very frequent impacts (fling, clack, touch, mark, caught) sit about 1.5 dB under the other
    /// impacts and are capped at 3-4 voices with a 40-70 ms re-trigger guard, so a pile-up never machine-guns.</item>
    /// <item>Failed activations (fizzles) stay modest and even with each other (about -22.5 in game).</item>
    /// <item>Signatures play on 2 voices, so two players activating together are both heard. Loops are keyed per
    /// instance by <see cref="Sfx.Loop"/> and are not re-triggered, so their interval is unused (0).</item>
    /// </list>
    /// <c>sfxgen.py</c> parses this file to render its "mixtest" (every one-shot overlapped within 1.5 s, with
    /// these gains and the ducking curve of <see cref="Sfx"/>). Keep the <c>set("id", 0.00f, n, 0.00f);</c> layout.
    /// </remarks>
    internal static class SoundTable
    {
        /// <summary>Calls <paramref name="set"/>(id, gain, maxVoices, minIntervalSeconds) once per sound id.</summary>
        public static void Configure(System.Action<string, float, int, float> set)
        {
            // Contour: membrane, ground, rubber
            set("contour_slam", 1.00f, 2, 0.10f);
            set("contour_ripple", 0.90f, 2, 0.00f);
            set("contour_fling", 0.90f, 4, 0.05f);
            set("contour_crest", 0.75f, 2, 0.12f);
            set("contour_fizzle", 0.95f, 2, 0.15f);

            // Fatum: inharmonic metal, bell, gong
            set("fatum_gong", 0.85f, 2, 0.15f);
            set("fatum_mark", 0.50f, 3, 0.05f);
            set("fatum_pulse", 0.75f, 1, 0.00f);
            set("fatum_toll", 0.70f, 2, 0.08f);
            set("fatum_strike", 0.80f, 3, 0.06f);
            set("fatum_escape", 0.70f, 3, 0.06f);
            set("fatum_fizzle", 0.70f, 2, 0.15f);

            // Soleil: celesta, soft strings, shutter (chime is replayed at pitch 1 / 1.26 / 1.5, and 2 for the cue)
            set("soleil_chime", 0.80f, 3, 0.10f);
            set("soleil_open", 0.75f, 2, 0.20f);
            set("soleil_gaze", 0.80f, 1, 0.00f);
            set("soleil_caught", 0.75f, 4, 0.05f);
            set("soleil_close", 0.75f, 2, 0.15f);
            set("soleil_fizzle", 0.90f, 2, 0.15f);

            // Carambole: wood and ivory
            set("carambole_on", 0.95f, 2, 0.10f);
            set("carambole_clack", 0.85f, 4, 0.04f);
            set("carambole_off", 0.65f, 2, 0.10f);

            // Verre: glass and crystal
            set("verre_vitrify", 0.80f, 2, 0.15f);
            set("verre_touch", 0.65f, 3, 0.07f);
            set("verre_crack", 0.80f, 3, 0.05f);
            set("verre_shatter", 0.65f, 3, 0.05f);
            set("verre_revert", 0.80f, 2, 0.15f);
        }
    }
}
