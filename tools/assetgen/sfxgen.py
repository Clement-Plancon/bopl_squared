#!/usr/bin/env python3
"""Bopl² — sound effects generator (deterministic; re-run to regenerate assets/sfx/*.wav).

Every sound of the mod is synthesised here from oscillators, modal resonators and seeded noise (see dsp.py):
no samples, no third-party audio. The art direction is docs/design/02_art_and_audio.md, section 3.

Timbre families (one per power, shared building blocks so each power is recognisable by ear):
  Contour   membrane modes (Bessel ratios), pitch-swept thumps, packed-earth knocks, rubbery FM wobble,
            ground noise, water-drop "bloops".
  Fatum     inharmonic metal: plate-like gong modes, small-bell and church-bell partials split into beating
            doublets, felt mallets, muted chorale.
  Soleil    celesta (steel bar 1 : 2.756 : 5.404 + resonator), soft additive strings and choir, camera
            shutter. C major.
  Carambole ivory ball modes (2.5-5.6 kHz), wood resonances, pitched chalk stick-slip squeak. Dry room.
  Verre     glass / crystal modes (1 : 2.32 : 4.25 : 6.63), A major pentatonic cascades, glass grains,
            frost crackle, filtered shard noise.

Every file is finished the same way: high-pass at 40 Hz (no sustained sub), fades (one-shots), exact DC
removal, loudness normalisation to its category RMS target and a look-ahead limiter (capped gain reduction;
sample peak <= -1.05 dBFS, true peak <= -1.1 dBTP). Loops are built as exactly periodic signals (integer
cycles per loop, circular filtering / reverb / event placement), so they wrap without any crossfade.
The run ends with an objective report (levels, fades / wrap, HF, decay, tail, small-speaker translation, tonal
purity, transposition) and the in-game mix check against src/Bopl2/Audio/SoundTable.cs; it exits non-zero
if any sound fails.

Usage:  python3 tools/assetgen/sfxgen.py [--preview DIR]
        --preview renders a spectrogram PNG per sound, per-power contact sheets and a 'mixtest' (every
        one-shot overlapped within 1.5 s, as in a chaotic 4-player moment) into DIR.
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dsp  # noqa: E402
from dsp import (SR, band, biquad, doublets, env_exp, gnoise, hp_mag, lp_mag, modal, nsamp,  # noqa: E402
                 raised_cos, shaped_noise, space, stft_shape, tail_fade)

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
OUT = os.path.join(ROOT, "assets", "sfx")

# Category RMS targets (dBFS) from the art direction.
TARGETS = {"signature": -16.0, "impact": -17.0, "light": -24.0, "loop": -29.0}
GR_MAX = 4.0   # dB: most peak limiting allowed on a transient (very percussive sounds land a bit under target)
# dry, click-defined sounds: limiting them harder would only flatten the click (and duck what follows it)
GR_CAP = {"carambole_clack": 3.0, "carambole_on": 3.0, "soleil_caught": 3.0, "verre_crack": 3.0}

# ----------------------------------------------------------------------------------- shared material

MEMBRANE = [1.0, 1.594, 2.136, 2.296, 2.653, 2.918, 3.156, 3.501]       # circular membrane (Bessel zeros)
# minor-third bell partials (hum, prime, tierce, quint, nominal, ...), deliberately "untuned" (flat quint,
# stretched upper partials) so the bell does not collapse onto one harmonic series
BELL = [0.5, 1.0, 1.183, 1.47, 2.0, 2.53, 2.662, 2.98, 4.166, 5.433, 6.796]
BAR = [1.0, 2.756, 5.404, 8.933]                                         # free-free bar (celesta plate)
GLASS = [1.0, 2.32, 4.25, 6.63]                                          # goblet / crystal modes
# low gong: irregular plate-like ratios (no 2:3:4 relation between the strong low modes, so the sum never
# locks into a periodic buzz), then a sparse, roughly geometric shimmer region up to ~3.7 kHz
GONG = [1.00, 1.73, 2.33, 2.91, 3.91, 4.11, 4.87, 5.63, 6.30, 6.94, 7.79, 8.72, 9.6, 10.3,
        11.18, 12.2, 13.3, 14.5, 15.8, 17.3, 18.9, 20.6, 22.5, 24.6, 27.0, 29.7, 32.8, 36.2, 40.0, 44.3]

# Soleil: C major. Verre: A major pentatonic.
C3, C4, G4, C5, E5, G5, C6, D6, E6, G6, C7 = 130.81, 261.63, 392.00, 523.25, 659.26, 783.99, 1046.50, \
    1174.66, 1318.51, 1567.98, 2093.00
A_PENTA = [880.00, 987.77, 1108.73, 1318.51, 1479.98, 1760.00, 1975.53, 2217.46, 2637.02, 2959.96]
# Fatum: E (gong E2, toll E5, chorale E minor)
E2, E5 = 82.41, 659.26


def T(n):
    return np.arange(n) / SR


def rphases(count, seed):
    """Seeded random start phases for modal partials: lowers the crest factor of a strike (the partials do
    not all peak together) without changing its spectrum."""
    return list(dsp.rng(seed).uniform(0, 2 * np.pi, count))


def pair_phases(modes, seed):
    """Start phases for doublet-split modes: one random phase per mode, shared by both halves of its pair (a
    strike excites the two degenerate halves together; independent phases could cancel a mode outright)."""
    return [p for p in rphases(modes, seed) for _ in (0, 1)]


def place(buf, sig, t0, gain=1.0):
    """Add sig into buf starting at t0 seconds (truncated at the end)."""
    s = int(round(t0 * SR))
    if s < len(buf):
        m = min(len(sig), len(buf) - s)
        buf[s:s + m] += gain * sig[:m]
    return buf


def place_circ(buf, sig, t0, gain=1.0):
    """Circular add (loops): whatever passes the end wraps to the start."""
    n = len(buf)
    idx = (int(round(t0 * SR)) + np.arange(len(sig))) % n
    np.add.at(buf, idx, gain * sig)
    return buf


def sweep_sine(freq, harm=(), phase_harm=0.0):
    """Sine (plus optional harmonics given as amplitudes for 2f, 3f, ...) following a per-sample frequency."""
    ph = 2 * np.pi * (np.cumsum(freq) - freq[0]) / SR
    y = np.sin(ph)
    for k, a in enumerate(harm, start=2):
        y += a * np.sin(k * ph + phase_harm)
    return y


def thump(dur, f0, f1, sweep_tau, tau, attack=0.0015, drive=0.0, harm=0.0):
    """Pitch-swept low sine (membrane / ground hit): f0 -> f1 exponentially, decaying amplitude."""
    n = nsamp(dur)
    t = T(n)
    f = f1 + (f0 - f1) * np.exp(-t / sweep_tau)
    y = sweep_sine(f, (harm,) if harm else ()) * env_exp(n, 0, attack, tau)
    if drive:
        y = np.tanh(drive * y) / np.tanh(drive)
    return tail_fade(y, 0.004)


def raised_cos_ramp(n, dur):
    """Raised-cosine fade-in over `dur` seconds, then 1."""
    e = np.ones(n)
    k = min(n, nsamp(dur))
    e[:k] = raised_cos(k)
    return e


def burst(n, seed, fc, bw, t0, attack, tau):
    """Short band-limited noise burst (contact transient)."""
    return shaped_noise(n, seed, lambda f: band(f, fc, bw)) * env_exp(n, t0, attack, tau)


def celesta(f, dur, decay=1.0, bright=1.0, fmax=6000.0, attack=0.0025, sag=0.0, seed=0, hammer=0.10):
    """Celesta note: free-free steel bar modes (1 : 2.756 : 5.404 : 8.933, the inharmonic "plink" of the
    attack) over a resonator-reinforced fundamental (long, nearly pure tail), felt hammer noise. fmax = 6 kHz
    so the note can be replayed up to pitch 1.5 without pushing energy past 9 kHz."""
    n = nsamp(dur)
    F = [f, f, 2 * f, f * BAR[1], 3 * f, f * BAR[2], f * BAR[3]]
    A = [0.62, 0.45, 0.10, 0.50 * bright, 0.03 * bright, 0.16 * bright, 0.04 * bright]
    Ts = [0.26 * decay, 0.045, 0.16 * decay, 0.18 * decay, 0.07 * decay, 0.07 * decay, 0.02 * decay]
    base = f * (1 - sag) if sag else f
    if sag:
        F = [x * (1 - sag) for x in F]
    y = modal(n, F, A, Ts, attack=attack, glide=sag / (1 - sag) if sag else 0.0, glide_tau=0.08, fmax=fmax,
              phases=rphases(len(F), 930 + seed))
    hn = shaped_noise(n, 900 + seed, lambda q: band(q, min(2.5 * base, 3000), 2.0)) * env_exp(n, 0, 0.001, 0.004)
    return tail_fade(y + hammer * hn, 0.005)


def glass_ping(f, dur, tau=0.3, amps=(1.0, 0.38, 0.14, 0.05), split=None, attack=0.0006, fmax=8800.0,
               rel=(1.0, 0.45, 0.22, 0.12), fade=0.025):
    """Struck glass / crystal: inharmonic goblet modes (1 : 2.32 : 4.25 : 6.63), each a beating doublet, upper
    modes dying faster (rel = their decay times relative to tau). The ping lasts min(dur, 7 tau): long enough
    for its own ring to reach -60 dB, so a caller passing the time left in its buffer never chops a ringing
    partial; a short fade closes it."""
    n = nsamp(min(dur, 7.0 * tau))
    F = [f * r for r in GLASS]
    Ts = [tau * k for k in rel]
    sp = (0.0016 * f) if split is None else split
    F, A, Ts = doublets(F, amps, Ts, [sp, sp * 1.7, sp * 2.6, sp * 3.3])
    y = modal(n, F, A, Ts, attack=attack, fmax=fmax, phases=pair_phases(len(F) // 2, int(f * 10)))
    return tail_fade(y, min(fade, 0.25 * n / SR))


def ivory(n, t0, scale=1.0, tau=1.0, bright=1.0, seed=0):
    """Ivory / phenolic ball modes (2.5-5.6 kHz, at least ~400 Hz apart so no pair beats into a rattle)
    excited by a very short contact."""
    F = [2540, 2960, 3420, 3870, 4430, 5600]
    A = [1.0, 0.6, 0.75, 0.5, 0.32 * bright, 0.14 * bright]
    Ts = [0.034, 0.027, 0.022, 0.017, 0.011, 0.006]
    return modal(n, [x * scale for x in F], A, [x * tau for x in Ts], t0=t0, attack=0.0003,
                 phases=rphases(len(F), 7700 + seed))


def wood(n, t0, freqs=(640, 1050, 1490), amps=(1.0, 0.6, 0.35), taus=(0.045, 0.03, 0.02), attack=0.0004):
    return modal(n, list(freqs), list(amps), list(taus), t0=t0, attack=attack)


def noise_sweep(n, seed, fc_of_t, bw_oct, extra=None):
    """Noise through a band-pass whose centre follows fc_of_t(t) (vectorised, any curve)."""
    def g(t, f):
        G = band(f, fc_of_t(t), bw_oct)
        return G * extra(t, f) if extra is not None else G
    y = stft_shape(gnoise(n, seed), g)
    return y / (np.sqrt(np.mean(y ** 2)) + 1e-12)


def strings(n, notes, env, fc, detune_cents=(-5.0, 5.0), vib_rate=5.2, vib_depth=0.0025, fmax=7000.0, seed=0):
    """Soft additive string ensemble: band-limited saw-like spectra, per-voice vibrato, time-varying
    brightness fc (scalar or per-sample array, Hz)."""
    t = T(n)
    r = dsp.rng(seed)
    fc = np.broadcast_to(np.asarray(fc, dtype=float), (n,))
    out = np.zeros(n)
    for f in notes:
        for dc in detune_cents:
            f0 = f * 2 ** (dc / 1200)
            rate = vib_rate * r.uniform(0.9, 1.1)
            vph = r.uniform(0, 2 * np.pi)
            d = vib_depth * f0
            ph = f0 * t - d / (2 * np.pi * rate) * np.cos(2 * np.pi * rate * t + vph)
            h = 1
            while h * f0 < fmax:
                a = (1.0 / h) * lp_mag(h * f0, fc, 2)
                out += a * np.sin(2 * np.pi * h * ph + r.uniform(0, 2 * np.pi))
                h += 1
    return out * env / max(1, len(notes) * len(detune_cents)) ** 0.5


# ----------------------------------------------------------------------------------- CONTOUR (green)

def contour_slam():
    """Dull ground hit (pitch-swept thump, low membrane, packed-earth slab knock for small speakers) and a
    descending elastic wobble (rubbery FM tone 440 -> 150 Hz whose wobble slows down)."""
    n = nsamp(0.75)
    t = T(n)
    t0 = 0.002
    y = np.zeros(n)
    place(y, thump(0.7, 178, 52, 0.03, 0.15, attack=0.0015, drive=3.0, harm=0.12), t0)          # body thump
    y += 0.6 * modal(n, [90 * r for r in MEMBRANE[:6]], [1, .55, .42, .3, .22, .15],
                     [0.14, .1, .08, .06, .045, .035], t0=t0, attack=0.002, glide=0.3, glide_tau=0.04)
    # packed-earth slab: the 250-700 Hz knock that carries the hit on small speakers
    y += 0.8 * modal(n, [250, 365, 520, 700], [1, .7, .45, .3], [0.07, 0.05, 0.035, 0.025], t0=t0, attack=0.002,
                     glide=0.12, glide_tau=0.03, phases=rphases(4, 104))
    y += 0.20 * shaped_noise(n, 101, lambda f: hp_mag(f, 45, 2) * lp_mag(f, 260, 2)) * env_exp(n, t0, 0.004, 0.17)
    y += 0.22 * burst(n, 102, 1400, 2.5, t0, 0.0008, 0.006)                                   # contact
    y += 0.10 * shaped_noise(n, 103, lambda f: band(f, 2300, 1.8)) * env_exp(n, t0 + 0.01, 0.012, 0.08)  # dust
    # elastic wobble: rubbery FM tone sliding down while its wobble slows down
    w0, L = 0.04, 0.68
    m = t >= w0
    u = np.clip((t[m] - w0) / L, 0, 1)
    rate = 15 * (6 / 15) ** u
    wph = 2 * np.pi * np.cumsum(rate) / SR
    fcar = 440 * (150 / 440) ** (u ** 0.8) * (1 + 0.07 * np.sin(wph))
    ph = 2 * np.pi * (np.cumsum(fcar) - fcar[0]) / SR
    tone = np.sin(ph + (1.5 * (1 - u) + 0.35) * np.sin(ph))
    env = np.clip((t[m] - w0) / 0.025, 0, 1) ** 2 * (1 - u) ** 1.6 * (0.55 + 0.45 * np.cos(wph))
    wob = np.zeros(n)
    wob[m] = tone * env
    y += 1.25 * biquad(wob, "lp", 1800, 0.7)
    return y


def contour_ripple():
    """Loop 1.0 s: light rolling rumble pulsed by two fronts (4 + 4 pulses, offset by an eighth)."""
    n = nsamp(1.0)
    w1, w2 = [1.0, 0.8, 0.93, 0.84], [0.62, 0.55, 0.66, 0.52]
    p1, p2 = np.zeros(n), np.zeros(n)
    sh1, sh2 = env_exp(nsamp(0.95), 0, 0.035, 0.085), env_exp(nsamp(0.95), 0, 0.03, 0.07)
    for i in range(4):
        place_circ(p1, w1[i] * sh1, i * 0.25)
        place_circ(p2, w2[i] * sh2, 0.125 + i * 0.25)
    rum = shaped_noise(n, 201, lambda f: hp_mag(f, 55, 2) * lp_mag(f, 230, 2))
    grit = shaped_noise(n, 202, lambda f: band(f, 520, 1.3))
    y = rum * (0.12 + 1.0 * p1) + 0.55 * grit * (0.08 + p2)
    b1 = thump(0.8, 105, 68, 0.05, 0.09, attack=0.02)
    b2 = thump(0.8, 150, 96, 0.04, 0.06, attack=0.015)
    for i in range(4):
        place_circ(y, b1, i * 0.25, 0.55 * w1[i])
        place_circ(y, b2, 0.125 + i * 0.25, 0.3 * w2[i] / 0.62)
    r = dsp.rng(203)
    for _ in range(12):                                                          # pebbles in the soil
        f = r.uniform(900, 2400)
        peb = modal(nsamp(0.05), [f, f * 1.594], [1, .5], [0.006, 0.004], attack=0.0005)
        place_circ(y, tail_fade(peb, 0.003), r.uniform(0, 1), 0.05 * r.uniform(0.5, 1))
    return dsp.circ_filter(y, lambda f: hp_mag(f, 45, 2) * lp_mag(f, 2800, 2))


def contour_fling():
    """Rising rubbery plop (frequent)."""
    n = nsamp(0.36)
    t = T(n)
    t0 = 0.002
    y = np.zeros(n)
    tt = np.maximum(t - t0, 0)
    f = 620 * (170 / 620) ** np.exp(-tt / 0.028)                                # fast rise, then settles
    idx = 0.9 * np.exp(-tt / 0.05)
    ph = 2 * np.pi * (np.cumsum(f) - f[0]) / SR
    plop = (np.sin(ph + idx * np.sin(ph)) + 0.22 * np.sin(2 * ph)) * env_exp(n, t0, 0.0025, 0.065)
    y += plop
    place(y, thump(0.3, 150, 90, 0.015, 0.025, attack=0.002), t0, 0.5)            # contact
    # sproing tail: small rubber band twang going up with a fast vibrato
    m = t >= 0.03
    u = (t[m] - 0.03) / 0.33
    fs = (480 * (720 / 480) ** np.clip(u * 1.4, 0, 1)) * (1 + 0.03 * np.sin(2 * np.pi * 18 * (t[m] - 0.03)))
    spr = np.zeros(n)
    spr[m] = sweep_sine(fs, (0.0, 0.11))
    y += 0.30 * spr * env_exp(n, 0.03, 0.015, 0.07)
    # upward whoosh of the projection
    wh = noise_sweep(n, 301, lambda q: 700 * (2800 / 700) ** np.clip(q / 0.25, 0, 1), 0.8)
    y += 0.15 * wh * env_exp(n, t0 + 0.01, 0.05, 0.1)
    return biquad(y, "lp", 5000, 0.7)


def contour_crest():
    """Geyser: rising whoosh building to an eruption, splash and falling droplets."""
    n = nsamp(0.9)
    t = T(n)
    tb = 0.34                                                                     # eruption time
    y = np.zeros(n)
    fc = lambda q: np.where(q < tb, 260 * (3000 / 260) ** np.clip(q / tb, 0, 1),
                            3000 * (1800 / 3000) ** np.clip((q - tb) / 0.46, 0, 1))
    wh = noise_sweep(n, 401, fc, 1.0)
    env = np.where(t < tb, (t / tb) ** 2, np.exp(-(t - tb) / 0.05))
    y += 0.45 * wh * env * raised_cos_ramp(n, 0.01)
    # rising pressure gurgle under it
    fg = 70 * (160 / 70) ** np.clip(t / tb, 0, 1)
    gur = sweep_sine(fg, (0.3,)) * (0.6 + 0.4 * np.sin(2 * np.pi * 22 * t)) * np.where(t < tb, (t / tb) ** 1.5, np.exp(-(t - tb) / 0.05))
    y += 0.28 * gur
    # eruption: membrane boom + splash noise
    place(y, thump(0.45, 150, 60, 0.03, 0.1, attack=0.002, drive=1.4), tb, 0.8)
    y += 0.25 * modal(n, [95 * r for r in MEMBRANE[:4]], [1, .5, .35, .25], [0.12, .07, .05, .04], t0=tb, attack=0.002, glide=0.2)
    y += 0.5 * shaped_noise(n, 402, lambda f: hp_mag(f, 900, 2) * lp_mag(f, 5500, 4)) * env_exp(n, tb, 0.004, 0.06)
    # droplets: little rising "bloops" (bubble resonances) as the column falls back, 0.06-0.45 s after it
    r = dsp.rng(403)
    for i in range(30):
        tk = tb + 0.06 + 0.36 * r.beta(1.6, 2.2)
        f0 = np.exp(r.uniform(np.log(650), np.log(2300))) if i % 5 else r.uniform(380, 650)
        L = nsamp(0.12)
        tl = T(L)
        drop = sweep_sine(f0 * (1 + 0.7 * (1 - np.exp(-tl / 0.006)))) * env_exp(L, 0, 0.001, r.uniform(0.015, 0.025))
        place(y, tail_fade(drop, 0.01), tk, 0.8 * r.uniform(0.4, 1) * np.exp(-(tk - tb) / 0.35))
    return y


def contour_fizzle():
    """Small, dull clonk (failed activation)."""
    n = nsamp(0.3)
    t0 = 0.002
    y = 0.8 * modal(n, [235 * r for r in MEMBRANE[:5]], [1, .5, .35, .25, .15], [0.06, .04, .03, .025, .02],
                    t0=t0, attack=0.0025, glide=0.06, glide_tau=0.03)
    y += 0.3 * modal(n, [540, 790], [1, .6], [0.025, 0.018], t0=t0, attack=0.002, phases=rphases(2, 502))  # knock
    place(y, thump(0.25, 140, 95, 0.02, 0.04, attack=0.002), t0, 0.6)
    y += 0.12 * shaped_noise(n, 501, lambda f: lp_mag(f, 1800, 2)) * env_exp(n, t0, 0.001, 0.004)
    return biquad(y, "lp", 1600, 0.6)


# ----------------------------------------------------------------------------------- FATUM (violet)

def gong_modes(f0, count, seed, tau_low=0.42, tau_exp=0.25, bloom=0.12):
    """Gong partials: flat-ish amplitude law (a struck plate spreads its energy over many modes), decay time
    falling slowly with frequency so the upper modes outlive their bloom (the shimmer swells after the
    strike), every mode a slowly beating doublet."""
    r = dsp.rng(seed)
    ratios = GONG[:count]
    F = [f0 * x for x in ratios]
    A = [(k + 1) ** -0.3 * r.uniform(0.7, 1.3) for k in range(len(F))]
    A[0], A[1], A[2] = 1.0, 0.8, 0.75
    Ts = [tau_low * (f0 / f) ** tau_exp for f in F]
    Bl = [0.004 + bloom * (f / 4000) ** 0.7 for f in F]
    splits = [r.uniform(0.5, 2.5) for _ in F]
    Fd, Ad, Td = doublets(F, A, Ts, splits)
    Bd = [b for b in Bl for _ in (0, 1)]
    return Fd, Ad, Td, Bd


def fatum_gong():
    """Low inharmonic gong, felt mallet attack, upper partials blooming after the strike."""
    n = nsamp(1.4)
    t0 = 0.002
    F, A, Ts, Bl = gong_modes(E2, len(GONG), 601)
    # independent phases within each slowly beating pair: some modes swell in as their beat develops (the
    # living 'wah' of a gong) instead of every mode starting at its maximum
    y = modal(n, F, A, Ts, t0=t0, attack=0.014, glide=0.015, glide_tau=0.3, bloom=Bl, phases=rphases(len(F), 605))
    y += 0.25 * shaped_noise(n, 602, lambda f: lp_mag(f, 300, 2)) * env_exp(n, t0, 0.004, 0.02)   # felt thud
    # metallic wash: band noise around 3 kHz swelling after the strike (energy cascading up the plate)
    wash = shaped_noise(n, 603, lambda f: band(f, 3000, 1.2))
    t = T(n)
    y += 0.07 * wash * (1 - np.exp(-t / 0.08)) * np.exp(-t / 0.3)
    return space(y, rt60=1.2, mix=0.18, seed=604, damp_hz=5000)


def fatum_mark():
    """Discreet glassy shimmer: a tiny high bell (grace note + main strike) with fast beating."""
    n = nsamp(0.5)
    f = 1975.5
    sub = [1.0, 1.183, 1.47, 2.07, 2.66]          # small-bell partials, deliberately not 2:3:4:5
    def bell(fp, t0, amp):
        F, A, Ts = doublets([fp * r for r in sub], [1.0, 0.5, 0.4, 0.3, 0.18], [0.10, 0.075, 0.055, 0.04, 0.03],
                            [7.0, 9.0, 10.0, 11.0, 13.0], ratio=0.55)
        return amp * modal(n, F, A, Ts, t0=t0, attack=0.003)
    y = bell(f * 1.1225, 0.003, 0.4) + bell(f, 0.045, 1.0)
    y += 0.04 * shaped_noise(n, 701, lambda q: band(q, 4500, 1.0)) * env_exp(n, 0.04, 0.01, 0.05)
    return space(y, rt60=0.5, mix=0.25, seed=702, damp_hz=7000)


def fatum_pulse():
    """Loop 0.6 s: muffled diaphragm tick-tock (0 and 0.3 s) over a faint beating inharmonic drone."""
    n = nsamp(0.6)
    D = 1 / 0.6
    t = T(n)
    y = np.zeros(n)
    modes = [610, 935, 1418, 1960, 2630]
    def tick(level, det, seed):
        L = nsamp(0.3)
        m = modal(L, [f * det for f in modes], [1, .7, .45, .25, .12], [0.055, 0.04, 0.026, 0.017, 0.011], attack=0.0025)
        m = biquad(m, "lp", 1700, 0.6)
        th = thump(0.3, 170 * det, 115 * det, 0.02, 0.045, attack=0.003)
        felt = shaped_noise(L, seed, lambda f: lp_mag(f, 900, 2)) * env_exp(L, 0, 0.002, 0.008)
        blades = shaped_noise(L, seed + 1, lambda f: band(f, 4000, 0.8)) * env_exp(L, 0.004, 0.002, 0.006)
        return tail_fade(level * (0.6 * m + 0.8 * th + 0.15 * felt + 0.05 * blades), 0.01)
    place_circ(y, tick(1.0, 1.0, 801), 0.0)
    place_circ(y, tick(0.7, 0.94, 803), 0.3)
    drone = sum(a * np.sin(2 * np.pi * k * D * t) for k, a in [(118, .5), (119, .35), (180, .22), (273, .12), (274, .08)])
    y += 0.07 * drone
    return dsp.circ_filter(y, lambda f: hp_mag(f, 45, 2))


def fatum_toll():
    """Clear inharmonic bell (minor-third church-bell partials on E5), metal clapper."""
    n = nsamp(1.2)
    t0 = 0.003
    F = [E5 * r for r in BELL]
    A = [0.35, 0.7, 0.9, 0.25, 1.0, 0.4, 0.55, 0.28, 0.22, 0.15, 0.1]
    Ts = [0.42, 0.34, 0.3, 0.22, 0.26, 0.16, 0.15, 0.12, 0.08, 0.06, 0.045]
    F, A, Ts = doublets(F, A, Ts, [0.7, 1.1, 1.6, 0.9, 2.2, 1.4, 2.9, 1.8, 3.5, 4.1, 4.8])
    y = modal(n, F, A, Ts, t0=t0, attack=0.001, phases=rphases(len(F), 903))     # independent: slow bell 'wah'
    y += 0.12 * burst(n, 901, 4000, 1.6, t0, 0.0003, 0.0025)
    return space(y, rt60=1.0, mix=0.2, seed=902, damp_hz=6000)


def fatum_strike():
    """Brutal metal block over a muffled chorale (E minor), saturated."""
    n = nsamp(0.72)
    t = T(n)
    t0 = 0.003
    metal = modal(n, [523, 1187, 1791, 2470, 3120, 3905, 4710, 5800], [1, .8, .7, .55, .45, .3, .2, .12],
                  [0.12, 0.08, 0.06, 0.045, 0.035, 0.025, 0.018, 0.012], t0=t0, attack=0.0003)
    metal += 0.5 * burst(n, 1001, 3500, 3.0, t0, 0.0002, 0.0015)
    low = np.zeros(n)
    place(low, thump(0.5, 120, 55, 0.03, 0.09, attack=0.001), t0)
    hit = np.tanh(1.8 * (0.8 * metal + 0.9 * low)) / np.tanh(1.8)
    # chorale: 'oh' choir voices, heavily low-passed (behind a veil)
    notes = [164.81, 246.94, 329.63, 392.00, 493.88]
    r = dsp.rng(1002)
    ch = np.zeros(n)
    for f in notes:
        for dc in (-8, 0, 8):
            f0 = f * 2 ** (dc / 1200)
            ph = f0 * t + 0.002 * f0 / (2 * np.pi * 5) * np.sin(2 * np.pi * 5 * t + r.uniform(0, 6.28))
            h = 1
            while h * f0 < 3000:
                hf = h * f0
                a = (band(hf, 450, 1.0) + 0.5 * band(hf, 800, 0.8) + 0.08 * band(hf, 2600, 0.6)) / h ** 0.3
                ch += a * np.sin(2 * np.pi * h * ph + r.uniform(0, 6.28))
                h += 1
    ch = biquad(ch, "lp", 1100, 0.6)
    ch *= env_exp(n, t0, 0.03, 0.32) / 15.0
    return space(hit + 0.45 * ch / (np.max(np.abs(ch)) + 1e-9), rt60=0.6, mix=0.18, seed=1003, damp_hz=4500)


def fatum_escape():
    """Airy rising breath with two soft bell notes (B5 then E6): the ghost dissolves."""
    n = nsamp(0.7)
    t = T(n)
    wh = noise_sweep(n, 1101, lambda q: 500 * (2800 / 500) ** np.clip(q / 0.36, 0, 1), 1.1)
    env = np.sin(np.pi * np.clip(t / 0.5, 0, 1)) ** 1.3 * np.where(t < 0.25, 1.0, np.exp(-(t - 0.25) / 0.25))
    y = 0.4 * wh * env
    for f, t0, a in [(987.77, 0.10, 0.8), (1318.51, 0.24, 1.0)]:
        F, A, Ts = doublets([f, 1.98 * f, 2.66 * f, 3.27 * f], [1, .32, .18, .1], [0.13, .08, .05, .035], [3, 4, 5, 6])
        y += a * 0.5 * modal(n, F, A, Ts, t0=t0, attack=0.006)
        air = shaped_noise(n, 1102 + int(f), lambda q: band(q, f, 0.18))
        y += a * 0.1 * air * env_exp(n, t0, 0.02, 0.08)
    return space(y, rt60=0.6, mix=0.3, seed=1103, damp_hz=6000)


def fatum_fizzle():
    """Very short muffled gong (hand-choked)."""
    n = nsamp(0.4)
    t0 = 0.002
    F, A, Ts, Bl = gong_modes(123.47, 14, 1201, tau_low=0.11, tau_exp=0.3, bloom=0.02)
    y = modal(n, F, A, Ts, t0=t0, attack=0.008, glide=0.03, glide_tau=0.05, bloom=Bl)
    y += 0.3 * shaped_noise(n, 1202, lambda f: lp_mag(f, 300, 2)) * env_exp(n, t0, 0.004, 0.02)
    return biquad(y, "lp", 1800, 0.6)


# ----------------------------------------------------------------------------------- SOLEIL (gold)

def soleil_chime():
    """Single celesta note C5 (replayed at pitch 1 / 1.26 / 1.5 for un, deux, trois)."""
    y = celesta(C5, 0.9, decay=1.0, seed=1)
    return space(y, rt60=0.6, mix=0.18, seed=1301, damp_hz=6000)


def soleil_open():
    """Bright chord swelling into the eye opening, celesta arpeggio and an opening breath."""
    n = nsamp(1.15)
    t = T(n)
    pk = 0.2
    env = np.where(t < pk, (t / pk) ** 2, np.exp(-(t - pk) / 0.3))
    fc = np.where(t < pk, 700 * (5200 / 700) ** np.clip(t / pk, 0, 1), 5200 * (2600 / 5200) ** np.clip((t - pk) / 0.95, 0, 1))
    y = strings(n, [C4, G4, C5, E5, G5, D6], env, fc, seed=1401)
    y /= np.max(np.abs(y)) + 1e-9
    for f, t0 in [(C6, 0.10), (E6, 0.14), (G6, 0.18), (C7, 0.22)]:
        place(y, celesta(f, 0.9, decay=0.7, seed=int(f)), t0, 0.32)
    wh = noise_sweep(n, 1402, lambda q: 400 * (4500 / 400) ** np.clip(q / pk, 0, 1), 1.3)
    y += 0.3 * wh * np.where(t < pk, (t / pk) ** 2.2, np.exp(-(t - pk) / 0.06))
    bloom = sweep_sine(np.full(n, C3), (0.2,)) * env_exp(n, 0.17, 0.03, 0.3)
    y += 0.35 * bloom
    return space(y, rt60=1.1, mix=0.22, seed=1403, damp_hz=6000)


def soleil_gaze():
    """Loop 1.2 s: high soft held G5 (strings + 'ooh' choir). All partials are integer multiples of 1/1.2 Hz
    and every vibrato completes whole cycles, so the loop is exactly periodic."""
    n = nsamp(1.2)
    D = 1 / 1.2
    t = T(n)
    r = dsp.rng(1501)
    def voice(k0, amp_fn, vib_k, depth, phase, fmax=7000.0):
        f0, rate = k0 * D, vib_k * D
        ph = f0 * t - depth * f0 / (2 * np.pi * rate) * np.cos(2 * np.pi * rate * t + phase)
        y = np.zeros(n)
        h = 1
        while h * f0 < fmax:
            y += amp_fn(h * f0, h) * np.sin(2 * np.pi * h * ph + r.uniform(0, 2 * np.pi))
            h += 1
        return y
    string_amp = lambda hf, h: (1.0 / h) ** 1.1 * lp_mag(hf, 4000, 2)
    choir_amp = lambda hf, h: band(hf, 800, 1.0) + 0.5 * band(hf, 1150, 0.8) + 0.15 * band(hf, 2800, 0.6)
    # a lead voice plus several quiet detuned ones, all >= 3 bins (2.5 Hz) apart: a gentle chorus shimmer,
    # never a once-per-loop swell (a 1-bin beat would be a 0.83 Hz wah at exactly the loop period)
    y = sum(a * voice(k, string_amp, vk, 0.003, ph)
            for k, a, vk, ph in [(936, 0.1, 8, 5.0), (938, 0.15, 6, 0.0), (941, 1.0, 7, 2.1), (945, 0.13, 5, 4.2),
                                 (948, 0.09, 9, 1.3)]) / 1.47
    y += 0.7 * sum(a * voice(k, choir_amp, 7, 0.003, ph) for k, a, ph in [(941, 1.0, 2.1), (944, 0.18, 3.0)]) / 1.18
    y += 0.3 * sum(a * voice(k, choir_amp, 6, 0.005, ph) for k, a, ph in [(469, 1.0, 0.5), (472, 0.35, 2.5)]) / 1.35
    breath = shaped_noise(n, 1502, lambda f: band(f, 1100, 1.2) + 0.4 * band(f, 2800, 0.8))
    y += 0.04 * breath * (1 + 0.15 * np.sin(2 * np.pi * 6 * D * t))
    # bow noise: rosin hiss riding the bow pressure (periodic: whole cycles of the loop)
    bow = shaped_noise(n, 1504, lambda f: band(f, 3300, 1.4) * lp_mag(f, 6000, 2))
    y += 0.035 * bow * (1 + 0.3 * np.sin(2 * np.pi * 7 * D * t + 2.1))
    return space(y, rt60=0.5, mix=0.1, seed=1503, damp_hz=5000, circular=True)   # short: vibrato through a long
                                                                              # random response would wobble


def soleil_caught():
    """Camera-shutter double click (open / close) and a short golden zap."""
    n = nsamp(0.45)
    t = T(n)
    y = np.zeros(n)
    def click(t0, sc, amp, seed):
        c = modal(n, [1250 * sc, 2150 * sc, 3400 * sc, 5200 * sc], [0.5, 1, 0.8, 0.4], [0.014, 0.008, 0.006, 0.003],
                  t0=t0, attack=0.0003, phases=rphases(4, seed))
        c += 0.3 * burst(n, seed, 4000, 1.5, t0, 0.0002, 0.0008)
        return amp * c
    y += click(0.003, 1.0, 0.8, 1601) + click(0.07, 0.92, 1.0, 1602)
    # shutter mechanism whirr between the two clicks
    y += 0.07 * shaped_noise(n, 1604, lambda q: band(q, 3800, 1.0)) * np.clip((t - 0.004) / 0.066, 0, 1) ** 0.5 * (t < 0.07)
    # zap: brief descending FM 'pew' (2.8 kHz -> 300 Hz, no plateau), faint sub octave: secondary to the clicks
    m = t >= 0.012
    tz = t[m] - 0.012
    fz = 2800 * (300 / 2800) ** (np.clip(tz / 0.12, 0, 1) ** 0.6)
    ph = 2 * np.pi * (np.cumsum(fz) - fz[0]) / SR
    zap = np.zeros(n)
    zap[m] = np.sin(ph + (0.5 + 2.0 * np.exp(-tz / 0.04)) * np.sin(2 * ph)) + 0.15 * np.sin(0.5 * ph)
    y += 0.7 * biquad(zap * env_exp(n, 0.012, 0.002, 0.035), "lp", 6000, 0.7)
    place(y, thump(0.2, 200, 110, 0.01, 0.03, attack=0.001), 0.07, 0.4)
    # the golden flash: a short celesta sparkle (G6 + C7) right after the shutter closes
    place(y, celesta(G6, 0.4, decay=0.5, seed=7), 0.072, 1.0)
    place(y, celesta(C7, 0.35, decay=0.45, seed=8), 0.09, 0.6)
    return space(y, rt60=0.35, mix=0.12, seed=1603, damp_hz=6000)


def soleil_close():
    """Eyelid: descending breath, faint string sigh, low felt tap."""
    n = nsamp(0.6)
    t = T(n)
    wh = noise_sweep(n, 1701, lambda q: 3500 * (300 / 3500) ** np.clip(q / 0.38, 0, 1), 1.2)
    y = 0.4 * wh * np.where(t < 0.15, np.sin(np.pi / 2 * t / 0.15) ** 2, np.clip(1 - (t - 0.15) / 0.24, 0, 1) ** 1.5)
    f = G5 * (E5 / G5) ** np.clip(t / 0.3, 0, 1)
    sig = sweep_sine(f, (0.35, 0.15, 0.06)) * env_exp(n, 0.0, 0.06, 0.2)
    y += 0.2 * biquad(sig, "lp", 2000, 0.6)
    place(y, thump(0.24, 160, 85, 0.015, 0.05, attack=0.002), 0.36, 1.0)
    y += 0.12 * shaped_noise(n, 1702, lambda q: lp_mag(q, 600, 2)) * env_exp(n, 0.36, 0.002, 0.008)
    return space(y, rt60=0.5, mix=0.15, seed=1703, damp_hz=5000)


def soleil_fizzle():
    """Choked celesta: the felt damper lands right after the hammer, so the note dies in ~80 ms while it bends
    down 1.5 semitones (the bar is pressed), over a soft felt 'thunk' and the damper's own noise."""
    n = nsamp(0.3)
    t0 = 0.002
    bend = 1 - 2 ** (-1.5 / 12)
    f = C5 * (1 - bend)
    F = [f, 2 * f, f * BAR[1], f * BAR[2]]
    y = modal(n, F, [1.0, 0.12, 0.35, 0.08], [0.045, 0.035, 0.022, 0.012], t0=t0, attack=0.003,
              glide=bend / (1 - bend), glide_tau=0.05, phases=rphases(4, 1803))
    y += 0.35 * shaped_noise(n, 1801, lambda q: band(q, 700, 1.6)) * env_exp(n, t0, 0.002, 0.02)      # felt hammer
    y += 0.12 * shaped_noise(n, 1802, lambda q: band(q, 1500, 1.2)) * env_exp(n, 0.035, 0.01, 0.03)  # damper lands
    place(y, thump(0.2, 210, 140, 0.01, 0.03, attack=0.002), t0, 0.5)                               # wooden thunk
    return biquad(y, "lp", 1600, 0.6)


# ----------------------------------------------------------------------------------- CARAMBOLE (ivory / red)

def chalk_squeak(n, seed, strokes):
    """Chalk on a cue tip: a stick-slip pulse train at a steady rate (each stroke = (start, end, f_start, f_end),
    a slight glide, 2.5 % period jitter: a pitched crissement, not a scratch) ringing the tip / chalk
    resonances, plus a little grit."""
    r = dsp.rng(seed)
    exc = np.zeros(n)
    envs = np.zeros(n)
    for a, b, f0, f1 in strokes:
        tt = a
        while tt < b:
            u = (tt - a) / (b - a)
            exc[nsamp(tt)] += np.sin(np.pi * u) ** 0.6 * r.uniform(0.85, 1.0)
            tt += (1.0 + r.normal(0, 0.025)) / (f0 * (f1 / f0) ** u)
        k0, k1 = nsamp(a), nsamp(b)
        envs[k0:k1] = np.sin(np.pi * np.linspace(0, 1, k1 - k0)) ** 0.6
    ir = modal(nsamp(0.03), [1250, 2380, 3560, 5150], [0.7, 1.0, 0.6, 0.25], [0.005, 0.004, 0.003, 0.002],
               attack=0, phases=rphases(4, seed + 2))
    sq = dsp.fftconv(exc, ir)[:n]
    grit = shaped_noise(n, seed + 1, lambda f: band(f, 4200, 1.4)) * envs
    return sq / (np.max(np.abs(sq)) + 1e-9) + 0.12 * grit


def taps(x, delays_gains, lp=4500.0):
    """Discrete early reflections (table, rail, floor), low-passed: dry character, denser body."""
    h = np.zeros(nsamp(max(d for d, _ in delays_gains)) + 1)
    for d, g in delays_gains:
        h[nsamp(d)] += g
    return x + dsp.fftconv(biquad(x, "lp", lp, 0.6), h)[:len(x)]


def carambole_on():
    """Brief chalk squeak (two twists) then the ball 'tock'."""
    n = nsamp(0.42)
    y = 1.7 * chalk_squeak(n, 1901, [(0.004, 0.058, 1040, 1230), (0.07, 0.128, 1290, 1080)])
    tb = 0.15
    tock = ivory(n, tb, scale=0.74, tau=0.9, seed=1) + 0.9 * wood(n, tb)
    tock += 0.3 * burst(n, 1902, 3500, 2.0, tb, 0.0002, 0.0012)
    place(tock, thump(0.2, 230, 150, 0.01, 0.03, attack=0.001), tb, 0.7)
    y += taps(tock, [(0.011, 0.3), (0.035, 0.25), (0.052, 0.12)], lp=3000)              # table / rail echoes
    return space(y, rt60=0.3, mix=0.14, seed=1903, damp_hz=6000)


def carambole_clack():
    """Dry, bright ivory clack (ball-on-ball): well-spaced ball modes 2.5-5.6 kHz ringing only ~60 ms to -20 dB,
    crisp contact click, a small wooden knock, light table reflections, tiny room."""
    n = nsamp(0.25)
    t0 = 0.0025
    y = ivory(n, t0, tau=0.8)
    y += 0.45 * burst(n, 2001, 4500, 2.5, t0, 0.0001, 0.001)
    y += 0.4 * wood(n, t0, (720, 1130), (1.0, 0.6), (0.022, 0.016))
    y = taps(y, [(0.009, 0.28), (0.017, 0.16), (0.029, 0.09)])
    return space(y, rt60=0.25, mix=0.07, seed=2002, damp_hz=7000)


def carambole_off():
    """Ball rolling to a stop: ticks slowing down and fading, rolling rumble in sync."""
    n = nsamp(0.44)
    t = T(n)
    y = np.zeros(n)
    tk, dt, amp = 0.004, 0.045, 1.0
    times = []
    for k in range(6):
        times.append(tk)
        y += amp * (ivory(n, tk, scale=1.12 + 0.02 * k, tau=0.25, bright=0.6) + 0.4 * wood(n, tk, (880,), (1.0,), (0.012,)))
        y += amp * 0.4 * burst(n, 2101 + k, 4000, 2.0, tk, 0.0002, 0.0008)
        tk += dt
        dt *= 1.28
        amp *= 0.7
    end = times[-1] + 0.02
    roll = shaped_noise(n, 2110, lambda f: band(f, 350, 1.4))
    phase = np.interp(t, times + [end + 0.1], np.arange(len(times) + 1))      # one rotation per tick
    env = (0.5 + 0.5 * np.cos(2 * np.pi * phase)) ** 2 * np.clip(1 - t / (end + 0.02), 0, 1) ** 1.5
    y += 0.25 * roll * env * raised_cos_ramp(n, 0.004)
    return space(y, rt60=0.25, mix=0.08, seed=2111, damp_hz=6000)


# ----------------------------------------------------------------------------------- VERRE (cyan)

def verre_vitrify():
    """Rising crystalline cascade (A major pentatonic glass pings) riding a front of frost crackle and a rising
    icy hiss, ending on a short frozen two-note chord."""
    n = nsamp(1.05)
    t = T(n)
    y = np.zeros(n)
    r = dsp.rng(2201)
    count = 20
    last = 0
    for i in range(count):
        u = i / (count - 1)
        ti = 0.01 + 0.52 * u ** 1.15
        k = int(np.clip(round(8 * u ** 0.9 + r.integers(-1, 2) * (0 < i < count - 1)), max(0, last - 1), 9))
        last = k
        f = A_PENTA[k]
        place(y, glass_ping(f, 0.9, tau=0.22 * (880 / f) ** 0.5), ti, (0.5 + 0.5 * u) * r.uniform(0.8, 1.0))
    for f, a in [(A_PENTA[9], 0.8), (A_PENTA[5], 0.6)]:                        # final frozen chord
        place(y, glass_ping(f, 0.5, tau=0.11), 0.56, a)
    # frost crackle: crystalline micro ticks (two modes each) thickening along the front
    for _ in range(120):
        tk = 0.6 * np.sqrt(r.uniform())
        f = r.uniform(2800, 6200)
        tau = r.uniform(0.003, 0.005)
        tick = modal(nsamp(0.03), [f, f * 1.41], [1.0, 0.45], [tau, tau * 0.6], attack=0.0002,
                     phases=rphases(2, 2210 + int(f)))
        place(y, tail_fade(tick, 0.004), tk, 0.33 * r.uniform(0.3, 1))
    hiss = noise_sweep(n, 2202, lambda q: 2000 * (5500 / 2000) ** np.clip(q / 0.6, 0, 1), 1.0)
    y += 0.17 * hiss * np.where(t < 0.6, (t / 0.6) ** 1.5, np.exp(-(t - 0.6) / 0.07))
    y += 0.22 * modal(n, [190, 278, 341, 470, 590], [1, .7, .5, .35, .2], [0.09, .075, .06, .05, .04], t0=0.003, attack=0.004)
    return space(y, rt60=0.7, mix=0.28, seed=2203, damp_hz=7500)


def verre_touch():
    """Light glass 'tink': a small pane's first three modes on A6 (1 : 2.32 : 4.25, the upper two clearly
    audible), a 6 Hz doublet split on the fundamental (the shimmer of real glass), a 1 ms contact tick."""
    n = nsamp(0.3)
    y = np.zeros(n)
    place(y, glass_ping(1760.0, 0.3, tau=0.075, amps=(1.0, 0.7, 0.4, 0.0), split=6.0, attack=0.0003,
                        rel=(1.0, 0.75, 0.45, 0.2)), 0.002)
    y += 0.3 * burst(n, 2301, 5000, 1.5, 0.002, 0.0002, 0.001)
    return space(y, rt60=0.3, mix=0.12, seed=2302, damp_hz=7000)


def verre_crack():
    """Dry crackle burst (micro fractures), stressed-slab tock, then a short ringing of the cracked pane."""
    n = nsamp(0.42)
    r = dsp.rng(2401)
    y = np.zeros(n)
    tk = 0.003
    for i in range(14):
        f = r.uniform(1800, 6500)
        a = r.uniform(0.4, 1.0) * np.exp(-(tk - 0.003) / 0.03)
        place(y, tail_fade(modal(nsamp(0.02), [f, f * 1.41], [1.0, 0.5], [r.uniform(0.001, 0.003), 0.0012],
                                 attack=0.0002, phases=rphases(2, 2410 + i)), 0.002), tk, 0.5 * a)
        tk += r.exponential(0.003)
    y += 0.35 * burst(n, 2402, 3500, 2.0, 0.003, 0.0005, 0.012)
    y += 0.5 * modal(n, [310, 470, 720], [1, .7, .4], [0.04, 0.03, 0.02], t0=0.003, attack=0.001, phases=rphases(3, 2404))
    place(y, glass_ping(1480, 0.4, tau=0.10, split=3.0), 0.01, 0.8)
    place(y, glass_ping(2210, 0.38, tau=0.07, split=4.0), 0.03, 0.45)
    return space(y, rt60=0.45, mix=0.18, seed=2403, damp_hz=7000)


def verre_shatter():
    """Glass bursting: heavy crack, granular filtered shard noise, a cloud of high partials decaying."""
    n = nsamp(1.0)
    t = T(n)
    t0 = 0.003
    y = np.zeros(n)
    place(y, thump(0.4, 140, 62, 0.025, 0.07, attack=0.001, drive=1.4), t0, 0.5)
    y += 0.4 * burst(n, 2501, 3000, 3.5, t0, 0.0008, 0.02)
    sh = stft_shape(gnoise(n, 2502), lambda q, f: band(f, 4200 - 1500 * np.clip(q / 0.6, 0, 1), 2.2) * lp_mag(f, 8000, 4))
    sh /= np.sqrt(np.mean(sh ** 2)) + 1e-12
    r = dsp.rng(2503)
    gr = np.zeros(n)
    g1 = env_exp(nsamp(0.03), 0, 0.001, 0.006)
    for _ in range(90):                                                              # grain envelope
        place(gr, g1, t0 + min(r.exponential(0.12), 0.8), r.uniform(0.3, 1.0))
    y += 0.26 * sh * env_exp(n, t0, 0.002, 0.1) * (0.4 + 0.6 * np.minimum(gr, 1.5))
    for _ in range(90):                                                              # shard cloud
        tk = t0 + 0.004 + min(r.exponential(0.16), 0.85)
        f = np.exp(r.uniform(np.log(1900), np.log(6000))) * (1 - 0.25 * min(tk / 0.8, 1))
        a = r.uniform(0.25, 1.0) * np.exp(-tk / 0.25)
        # each shard rings out fully (glass_ping stops at 7 tau); only the file end can shorten it
        place(y, glass_ping(f, 1.0 - tk, tau=r.uniform(0.04, 0.2), split=r.uniform(2, 9)), tk, 0.5 * a)
    return space(y, rt60=0.7, mix=0.25, seed=2504, damp_hz=7000)


def verre_revert():
    """Descending crystalline glissando (a dense stream of tiny glass grains sliding down, under a descending
    A pentatonic run) landing on a stone 'tok'."""
    n = nsamp(0.68)
    y = np.zeros(n)
    r = dsp.rng(2603)
    tg = 0.004
    while tg < 0.40:                                                            # the glissando: glass grains
        u = tg / 0.4
        fg = 2600 * (620 / 2600) ** u * r.uniform(0.985, 1.015)
        g = glass_ping(fg, 0.3, tau=r.uniform(0.03, 0.06), amps=(1.0, 0.45, 0.15, 0.0), split=r.uniform(3, 8),
                       attack=0.002)                                               # soft: a sliding shimmer
        place(y, g, tg, 0.24 * r.uniform(0.7, 1.0) * (1 - 0.5 * u))
        tg += r.uniform(0.010, 0.016)
    scale = [2637.02, 2217.46, 1975.53, 1760.0, 1479.98, 1318.51, 1108.73, 987.77, 880.0]
    for i, fp in enumerate(scale):
        place(y, glass_ping(fp, 0.5, tau=0.08), 0.02 + 0.38 * i / 8, 0.55 * (1 - 0.04 * i))
    tb = 0.42
    y += modal(n, [420, 640, 905, 1210], [1, .7, .45, .3], [0.03, 0.022, 0.016, 0.012], t0=tb, attack=0.0008)
    y += 0.5 * shaped_noise(n, 2601, lambda q: hp_mag(q, 900, 2) * lp_mag(q, 2200, 2)) * env_exp(n, tb, 0.0005, 0.006)
    place(y, thump(0.15, 150, 100, 0.01, 0.035, attack=0.001), tb, 0.7)
    return space(y, rt60=0.45, mix=0.18, seed=2602, damp_hz=7000)


# ----------------------------------------------------------------------------------- table

# id, category, spec duration (s), generator, fade-out (s; 0 for loops)
SOUNDS = [
    ("contour_slam", "signature", 0.7, contour_slam, 0.08),
    ("contour_ripple", "loop", 1.0, contour_ripple, 0.0),
    ("contour_fling", "impact", 0.35, contour_fling, 0.05),
    ("contour_crest", "impact", 0.8, contour_crest, 0.1),
    ("contour_fizzle", "light", 0.3, contour_fizzle, 0.05),
    ("fatum_gong", "signature", 1.4, fatum_gong, 0.3),
    ("fatum_mark", "light", 0.5, fatum_mark, 0.1),
    ("fatum_pulse", "loop", 0.6, fatum_pulse, 0.0),
    ("fatum_toll", "impact", 1.2, fatum_toll, 0.3),
    ("fatum_strike", "impact", 0.7, fatum_strike, 0.12),
    ("fatum_escape", "light", 0.6, fatum_escape, 0.12),
    ("fatum_fizzle", "light", 0.4, fatum_fizzle, 0.08),
    ("soleil_chime", "impact", 0.8, soleil_chime, 0.2),
    ("soleil_open", "signature", 1.1, soleil_open, 0.25),
    ("soleil_gaze", "loop", 1.2, soleil_gaze, 0.0),
    ("soleil_caught", "impact", 0.45, soleil_caught, 0.12),
    ("soleil_close", "light", 0.6, soleil_close, 0.1),
    ("soleil_fizzle", "light", 0.3, soleil_fizzle, 0.06),
    ("carambole_on", "signature", 0.5, carambole_on, 0.08),
    ("carambole_clack", "impact", 0.35, carambole_clack, 0.06),
    ("carambole_off", "light", 0.4, carambole_off, 0.06),
    ("verre_vitrify", "signature", 0.9, verre_vitrify, 0.2),
    ("verre_touch", "light", 0.25, verre_touch, 0.1),
    ("verre_crack", "impact", 0.4, verre_crack, 0.08),
    ("verre_shatter", "impact", 1.0, verre_shatter, 0.15),
    ("verre_revert", "light", 0.6, verre_revert, 0.12),
]


# ----------------------------------------------------------------------------------- finishing

def finish(x, cat, fade_out, gr_max=GR_MAX):
    """High-pass, fades, exact DC removal, RMS normalisation to the category target, look-ahead limiting
    (never more than gr_max dB of gain reduction), true-peak safety trim."""
    target = TARGETS[cat]
    x = np.asarray(x, dtype=np.float64)
    if cat == "loop":
        x = dsp.circ_filter(x, lambda f: hp_mag(f, 40, 2))
        x = x - np.mean(x)
        x = rotate_to_quiet_start(x)
        y = x * 10 ** ((target - dsp.rms_db(x)) / 20)
        assert dsp.peak_db(y) < -1.0, "loop too peaky"
        return y, 0.0
    x = biquad(biquad(x, "hp", 40, 0.54), "hp", 40, 1.31)       # 4th-order Butterworth high-pass
    a = nsamp(0.002)
    x[:a] *= raised_cos(a)
    x = tail_fade(x, max(fade_out, 0.004))
    x = remove_dc(x)
    gain = 10 ** ((target - dsp.rms_db(x)) / 20)
    lim = lambda g: dsp.limiter(x * g, ceiling_db=-1.25, release=0.03)
    for _ in range(12):
        y, gr = lim(gain)
        err = target - dsp.rms_db(y)
        if abs(err) < 0.02:
            break
        gain *= 10 ** (err / 20)
    if gr > gr_max:
        # never squash a transient by more than gr_max: settle for a slightly lower RMS instead
        lo, hi = 10 ** (-1.25 / 20) / np.max(np.abs(x)), gain
        for _ in range(24):
            mid = np.sqrt(lo * hi)
            lo, hi = (mid, hi) if lim(mid)[1] <= gr_max else (lo, mid)
        y, gr = lim(lo)
    y = remove_dc(y)
    # sample peak and true (inter-sample, 4x oversampled) peak both kept under -1 dBFS
    over = max(dsp.peak_db(y) + 1.05, dsp.true_peak_db(y) + 1.1, 0.0)
    if over > 0:
        y *= 10 ** (-over / 20)
    return y, gr


def remove_dc(x):
    """Subtract the mean as a Hann-shaped bump (endpoints stay exactly zero, sub-Hz content only)."""
    w = 0.5 - 0.5 * np.cos(2 * np.pi * np.arange(len(x)) / (len(x) - 1))
    return x - (np.sum(x) / np.sum(w)) * w


def rotate_to_quiet_start(x):
    """Rotate a periodic loop so it starts in its quietest 20 ms, on the smallest sample there (Unity starts
    a looping source at sample 0 without a fade-in)."""
    n = len(x)
    w = nsamp(0.02)
    e = np.convolve(np.r_[x, x[:w]] ** 2, np.ones(w), "valid")[:n]
    s = int(np.argmin(e))
    seg = (s + np.arange(w)) % n
    k = seg[int(np.argmin(np.abs(x[seg])))]
    return np.roll(x, -k)


# ----------------------------------------------------------------------------------- analysis

# highest playback pitch / loudest volume each sound gets at its call sites (src/Bopl2/Fx/Presenters/*.cs)
CALL_PITCH = {"contour_fling": 1.284, "contour_ripple": 1.2, "fatum_mark": 1.06, "fatum_pulse": 1.35,
              "soleil_chime": 2.0, "carambole_clack": 1.111, "verre_touch": 1.1}
CALL_VOL = {"contour_ripple": 0.8, "contour_fizzle": 0.8, "fatum_pulse": 0.75, "soleil_gaze": 0.7,
            "soleil_fizzle": 0.8, "carambole_off": 0.85, "verre_touch": 0.7, "verre_revert": 0.85}


def loud100(x, loop=False):
    """Max K-weighted loudness over 100 ms windows (ungated, LUFS-like; circular for loops)."""
    k = dsp.kweight(np.r_[x, x] if loop else x)
    k = k[len(x):] if loop else k
    w = nsamp(0.1)
    e = np.r_[k[-w:], k] ** 2 if loop else np.r_[k, np.zeros(w)] ** 2
    c = np.cumsum(np.r_[0.0, e])
    return -0.691 + 10 * np.log10(np.max((c[w:] - c[:-w]) / w) + 1e-12)


def env10_db(x):
    """10 ms moving RMS envelope, dB re its maximum."""
    w = nsamp(0.01)
    c = np.cumsum(np.r_[0.0, np.r_[np.zeros(w // 2), x, np.zeros(w - w // 2)] ** 2])
    e = np.sqrt(np.maximum((c[w:] - c[:-w]) / w, 0))[:len(x)]
    return 20 * np.log10(e / (np.max(e) + 1e-12) + 1e-12)


def analyse(x, cat, spec_dur, raw=None, fade_out=0.0, sid=""):
    n = len(x)
    loop = cat == "loop"
    pk = dsp.peak_db(x)
    rms = dsp.rms_db(x)
    X = np.abs(np.fft.rfft(x)) ** 2
    f = np.fft.rfftfreq(n, 1 / SR)
    hf = X[f > 9000].sum() / X.sum()
    lf = X[f < 50].sum() / X.sum()
    # sustained HF: energy above 9 kHz in frames starting > 50 ms after the onset, over total energy
    onset = int(np.argmax(np.abs(x) > np.max(np.abs(x)) * 0.01))
    nfft, hop = 1024, 256
    xp = np.r_[x, np.zeros(nfft)]
    starts = np.arange(0, n, hop)
    fr = np.stack([xp[s:s + nfft] * np.hanning(nfft) for s in starts])
    P = np.abs(np.fft.rfft(fr, axis=1)) ** 2
    ff = np.fft.rfftfreq(nfft, 1 / SR)
    late = starts > onset + nsamp(0.05) if not loop else np.ones(len(starts), bool)
    hf_sus = P[late][:, ff > 9000].sum() / P.sum()
    d = np.abs(np.diff(x))
    res = dict(n=n, dur=n / SR, crest=pk - rms, spec=spec_dur, peak=pk, rms=rms, target=TARGETS[cat], dc=float(np.mean(x)),
               hf=hf, hf_sus=hf_sus, lf=lf, cat=cat, tp=dsp.true_peak_db(x))
    if loop:
        jump = abs(x[0] - x[-1])
        d2 = np.abs(np.diff(x, 2))
        wrap2 = max(abs(x[1] - 2 * x[0] + x[-1]), abs(x[0] - 2 * x[-1] + x[-2]))
        res.update(wrap_pct=100.0 * np.mean(d < jump), wrap=jump / np.percentile(d, 95), wrap2=wrap2 / np.percentile(d2, 95), start=abs(x[0]),
                   edge=None, tail=None, t20=None, t40=None, cut=None)
    else:
        k = nsamp(0.002)
        e = env10_db(x)
        im = int(np.argmax(e))
        res.update(edge=max(abs(x[0]), abs(x[-1])), out2=np.max(np.abs(x[-k:])),
                   in_env=bool(np.all(np.abs(x[:k]) <= 10 ** (-1.0 / 20) * raised_cos(k) + 1.5 / 32767)),
                   tail=dsp.rms_db(x[-nsamp(0.02):]) - pk, wrap=None,
                   t20=(np.nonzero(e > -20)[0][-1] - im) / SR, t40=(np.nonzero(e > -40)[0][-1] - im) / SR)
        # level of the unfaded recipe where the end fade starts: a ring still loud there would be chopped
        res["cut"] = float(env10_db(raw)[min(len(raw) - 1, len(raw) - nsamp(fade_out))]) if raw is not None else None
    res["lk100"] = loud100(x, loop)
    # small speakers (laptop, handheld): loudness lost through a 250 Hz 12 dB/oct high-pass
    Xc = np.fft.rfft(x)
    small = np.fft.irfft(Xc / np.sqrt(1 + (250 / np.maximum(f, 1e-3)) ** 4), n)
    res["spdrop"] = res["lk100"] - loud100(small, loop)
    # tonal purity: share of the energy within +-1.5 % of the strongest spectral peak
    i = int(np.argmax(X * (f > 80)))
    res["f0frac"] = X[(f > f[i] * 0.985) & (f < f[i] * 1.015)].sum() / X.sum()
    # energy above 9 kHz at the highest pitch the game plays the sound at
    res["pmax"] = CALL_PITCH.get(sid, 1.0)
    res["hf_pmax"] = X[f * res["pmax"] > 9000].sum() / X.sum()
    return res


def check(r):
    """Objective pass/fail list for one sound."""
    fails = []
    if r["peak"] > -1.0:
        fails.append("peak")
    if r["tp"] > -1.0:
        fails.append("truepeak")
    if abs(r["rms"] - r["target"]) > 2.0:
        fails.append("rms")
    if abs(r["dc"]) > 1e-4:
        fails.append("dc")
    if abs(r["dur"] - r["spec"]) > 0.3 * r["spec"]:
        fails.append("dur")
    if r["cat"] == "loop":
        if r["wrap"] > 1.0 or r["wrap2"] > 1.0:
            fails.append("wrap")
    else:
        # starts and ends on zero, the first 2 ms stay inside the raised-cosine fade-in envelope (no onset
        # click, whatever the attack), and the last 2 ms are at least 40 dB under the peak (no cut-off click)
        if r["edge"] > 1e-4 or not r["in_env"] or r["out2"] > 10 ** ((r["peak"] - 40) / 20):
            fails.append("fade")
    if r["hf_sus"] > 0.03 or r["hf_pmax"] > 0.03:
        fails.append("hf")
    if r["lf"] > 0.02:
        fails.append("lf<50")
    return fails


TABLE_CS = os.path.join(ROOT, "src", "Bopl2", "Audio", "SoundTable.cs")
FREQUENT = {"contour_fling", "carambole_clack", "verre_touch", "fatum_mark", "soleil_caught"}
BASE_GAIN = {"signature": 0.85, "impact": 0.8, "light": 0.8, "loop": 0.75}


def read_sound_table():
    """The in-game mix table (single source of truth): id -> (gain, maxVoices, minInterval)."""
    import re
    table = {}
    if os.path.exists(TABLE_CS):
        pat = r'set\(\s*"(\w+)"\s*,\s*([0-9.]+)f\s*,\s*(\d+)\s*,\s*([0-9.]+)f\s*\)'
        for sid, g, v, mi in re.findall(pat, open(TABLE_CS, encoding="utf-8").read()):
            table[sid] = (float(g), int(v), float(mi))
    return table


def suggested_gains(rows):
    """Fine trims: align each sound's max 100 ms K-weighted loudness on its category median (+-3 dB),
    category base gain for headroom, -1.4 dB for the very frequent impacts."""
    out = {}
    for cat in TARGETS:
        vals = [r["lk100"] for _, r in rows if r["cat"] == cat]
        med = float(np.median(vals))
        for sid, r in rows:
            if r["cat"] == cat:
                trim = np.clip(med - r["lk100"], -3.0, 3.0)
                g = BASE_GAIN[cat] * 10 ** (trim / 20) * (0.85 if sid in FREQUENT else 1.0)
                out[sid] = round(float(min(1.0, g)), 2)
    return out


def transpose(x, pitch):
    """What AudioSource.pitch does: play faster (linear-interpolated resampling)."""
    t = np.arange(0, len(x) - 1, pitch)
    return np.interp(t, np.arange(len(x)), x)


def mixtest(clips, MIX, seed=4242, window=1.2):
    """Every one-shot started at a random time within `window` s (all overlapping inside ~1.5 s), plus the
    three loops underneath; per-sound gains and Sfx.cs ducking (1/sqrt(1 + 0.19 x playing voices))."""
    r = dsp.rng(seed)
    ids = [i for i, c in clips.items() if c[1] != "loop"]
    starts = {i: r.uniform(0, window) for i in ids}
    n = nsamp(window + 1.5)
    raw, mixed = np.zeros(n), np.zeros(n)
    events = sorted(starts.items(), key=lambda kv: kv[1])
    active = []
    loops = [i for i, c in clips.items() if c[1] == "loop"]
    for i in loops:
        x = clips[i][0]
        reps = np.tile(x, n // len(x) + 1)[:n]
        raw += reps
        mixed += reps * MIX[i][0] / np.sqrt(1 + 0.1 * len(loops))
    for i, s in events:
        x = clips[i][0]
        active = [(a, e) for a, e in active if e > s]
        duck = 1 / np.sqrt(1 + 0.19 * (len(active) + len(loops)))
        place(raw, x, s)
        place(mixed, x, s, MIX[i][0] * duck)
        active.append((i, s + len(x) / SR))
    seg = slice(0, nsamp(1.5))
    return raw, mixed, dict(raw_peak=dsp.peak_db(raw), raw_rms=dsp.rms_db(raw[seg]),
                            mix_peak=dsp.peak_db(mixed), mix_rms=dsp.rms_db(mixed[seg]),
                            mix_max50=max(dsp.rms_db(mixed[k:k + nsamp(0.05)]) for k in range(0, nsamp(1.5), nsamp(0.025))))


# ----------------------------------------------------------------------------------- previews

def _palette(v):
    stops = np.array([[0.0, 0, 0, 4], [0.15, 30, 12, 70], [0.35, 110, 25, 110], [0.55, 200, 60, 80],
                      [0.75, 245, 140, 30], [0.9, 250, 210, 80], [1.0, 252, 255, 210]])
    out = np.empty(v.shape + (3,))
    for c in range(3):
        out[..., c] = np.interp(v, stops[:, 0], stops[:, c + 1])
    return out.astype(np.uint8)


def spectrogram_png(path, x, title, sub=""):
    from PIL import Image, ImageDraw, ImageFont
    n = len(x)
    W = int(np.clip(n / SR * 800, 420, 1100))
    H, WV, TOP = 260, 70, 26
    nfft = 1024
    hop = max(1, n // W)
    xp = np.r_[np.zeros(nfft // 2), x, np.zeros(nfft)]
    win = np.hanning(nfft)
    idx = (np.arange(W) * hop)[:, None] + np.arange(nfft)[None, :]
    P = np.abs(np.fft.rfft(xp[idx] * win, axis=1)) ** 2 / (np.sum(win) / 2) ** 2
    dB = 10 * np.log10(P + 1e-20)
    fmin, fmax = 40.0, 20000.0
    freqs = fmin * (fmax / fmin) ** (1 - np.arange(H) / (H - 1))
    b = freqs / (SR / nfft)
    lo = np.floor(b).astype(int)
    fr = b - lo
    img = dB[:, lo] * (1 - fr) + dB[:, lo + 1] * fr                         # (W, H)
    v = np.clip((img.T - (img.max() - 85)) / 85, 0, 1)
    # second panel: 40 Hz - 3 kHz (log) with a long window (pitch contours of low / tonal sounds)
    HZ, nz = 170, 4096
    xz = np.r_[np.zeros(nz // 2), x, np.zeros(nz)]
    idz = (np.arange(W) * hop)[:, None] + np.arange(nz)[None, :]
    Pz = 10 * np.log10(np.abs(np.fft.rfft(xz[idz] * np.hanning(nz), axis=1)) ** 2 + 1e-20)
    rows = np.round(40 * 75 ** (1 - np.arange(HZ) / (HZ - 1)) / (SR / nz)).astype(int)
    vz = Pz[:, rows].T
    vz = np.clip((vz - (vz.max() - 70)) / 70, 0, 1)
    canvas = Image.new("RGB", (W + 50, TOP + WV + H + 18 + HZ + 4), (18, 18, 24))
    canvas.paste(Image.fromarray(_palette(v)), (50, TOP + WV))
    canvas.paste(Image.fromarray(_palette(vz)), (50, TOP + WV + H + 22))
    d = ImageDraw.Draw(canvas)
    font = ImageFont.load_default()
    d.text((4, 4), title + "   " + sub, fill=(235, 235, 235), font=font)
    # waveform: linear peak (grey) + dB envelope (green, -60..0 dBFS)
    cols = [np.abs(x[i * hop:(i + 1) * hop]) for i in range(W)]
    pkc = np.array([c.max() if len(c) else 0 for c in cols])
    mid = TOP + WV // 2
    for i, p in enumerate(pkc):
        h = int(p * (WV // 2 - 2))
        d.line([(50 + i, mid - h), (50 + i, mid + h)], fill=(120, 120, 140))
    edb = np.clip((20 * np.log10(pkc + 1e-9) + 60) / 60, 0, 1)
    pts = [(50 + i, TOP + WV - 2 - int(e * (WV - 4))) for i, e in enumerate(edb)]
    d.line(pts, fill=(90, 230, 120))
    for fl, col in [(50, (90, 90, 200)), (100, (70, 70, 90)), (1000, (70, 70, 90)), (9000, (230, 60, 60))]:
        yy = TOP + WV + int(np.log(fmax / fl) / np.log(fmax / fmin) * (H - 1))
        for xx in range(50, W + 50, 6):
            d.point((xx, yy), fill=col)
        d.text((2, yy - 6), f"{fl / 1000:g}k" if fl >= 1000 else str(fl), fill=(200, 200, 200), font=font)
    for fl in (100, 250, 500, 1000, 2000):
        yy = TOP + WV + H + 22 + int(np.log(3000 / fl) / np.log(75) * (HZ - 1))
        d.text((2, yy - 6), f"{fl / 1000:g}k" if fl >= 1000 else str(fl), fill=(200, 200, 200), font=font)
        for xx in range(50, W + 50, 8):
            d.point((xx, yy), fill=(70, 70, 90))
    for k in range(int(n / SR / 0.1) + 1):
        xx = 50 + int(k * 0.1 * SR / hop)
        if xx < W + 50:
            d.line([(xx, TOP + WV + H), (xx, TOP + WV + H + 5)], fill=(200, 200, 200))
            if k % 2 == 0:
                d.text((xx - 6, TOP + WV + H + 6), f"{k / 10:.1f}", fill=(200, 200, 200), font=font)
    canvas.save(path)
    return canvas


def contact_sheet(path, images):
    from PIL import Image
    W = max(im.width for im in images)
    Hh = sum(im.height for im in images)
    sheet = Image.new("RGB", (W, Hh), (0, 0, 0))
    yy = 0
    for im in images:
        sheet.paste(im, (0, yy))
        yy += im.height
    sheet.save(path)


# ----------------------------------------------------------------------------------- main

def main(argv):
    preview = None
    if "--preview" in argv:
        preview = argv[argv.index("--preview") + 1]
        os.makedirs(preview, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    clips, rows = {}, []
    for sid, cat, spec, fn, fout in SOUNDS:
        rec = fn()
        y, gr = finish(rec, cat, fout, GR_CAP.get(sid, GR_MAX))
        path = os.path.join(OUT, sid + ".wav")
        dsp.write_wav16(path, y)
        x, sr = dsp.read_wav16(path)                       # measure what was actually written
        assert sr == SR
        r = analyse(x, cat, spec, rec, fout, sid)
        r["gr"] = gr
        r["fails"] = check(r)
        rows.append((sid, r))
        clips[sid] = (x, cat)
    hdr = (f"{'id':16s} {'cat':9s} {'dur':>5s} {'spec':>5s} {'peak':>6s} {'TP':>6s} {'rms':>6s} {'tgt':>4s} {'GR':>4s} "
           f"{'DC':>8s} {'fade/wrap':>13s} {'tail':>5s} {'HF%':>5s} {'HFs%':>5s} {'LF%':>5s}  check")
    print(hdr)
    print("-" * len(hdr))
    for sid, r in rows:
        if r["cat"] == "loop":
            fw = f"w{r['wrap']:.2f}/{r['wrap2']:.2f}"
            tail = "  -  "
        else:
            fw = f"e{20 * np.log10(r['edge'] + 1e-9):5.0f}dB"
            tail = f"{r['tail']:5.0f}"
        print(f"{sid:16s} {r['cat']:9s} {r['dur']:5.2f} {r['spec']:5.2f} {r['peak']:6.2f} {r['tp']:6.2f} {r['rms']:6.2f} "
              f"{r['target']:4.0f} {r['gr']:4.1f} {r['dc']:8.1e} {fw:>13s} {tail} "
              f"{100 * r['hf']:5.2f} {100 * r['hf_sus']:5.2f} {100 * r['lf']:5.2f}  {'OK' if not r['fails'] else 'FAIL ' + ','.join(r['fails'])}")
    print("columns: peak / TP (true peak, 4x oversampled) / rms in dBFS (whole file); GR = limiter max gain reduction\n"
          "dB; DC = mean; fade: e = |first|,|last| sample dBFS (one-shots; the first and last 2 ms are also checked);\n"
          "wrap (loops): |x[0]-x[-1]| / p95|diff| and 2nd-difference equivalent (<= 1 = seamless); tail = RMS of\n"
          "the last 20 ms re peak (dB); HF% = energy > 9 kHz; HFs% = that energy later than 50 ms after the onset;\n"
          "LF% = energy < 50 Hz.")
    print(f"\n{'id':16s} {'t20':>5s} {'t40':>5s} {'cut':>6s} {'LK100':>6s} {'small':>5s} {'f0%':>4s} {'pmax':>5s} {'HF%@p':>6s}")
    for sid, r in rows:
        dec = "    -     -      -" if r["cat"] == "loop" else f"{1000 * r['t20']:5.0f} {1000 * r['t40']:5.0f} {r['cut']:6.1f}"
        print(f"{sid:16s} {dec} {r['lk100']:6.1f} {r['spdrop']:5.1f} {100 * r['f0frac']:4.0f} {r['pmax']:5.2f} "
              f"{100 * r['hf_pmax']:6.3f}")
    print("character: t20/t40 = ms from the envelope peak to the last time above -20/-40 dB (dryness); cut = level\n"
          "(dB re max) of the unfaded recipe where the end fade starts (a ring still loud there would be chopped);\n"
          "LK100 = max 100 ms K-weighted loudness (LUFS-like); small = loudness lost through a 250 Hz 12 dB/oct\n"
          "high-pass (laptop / handheld speakers); f0% = energy within +-1.5 % of the strongest partial (tonal\n"
          "purity); HF%@p = energy > 9 kHz at pmax, the highest pitch the presenters play the sound at.")
    table = read_sound_table()
    sugg = suggested_gains(rows)
    missing = [sid for sid, _ in rows if sid not in table]
    MIX = {sid: table.get(sid, (sugg[sid], 2, 0.1)) for sid, _ in rows}
    print("\nmix table (src/Bopl2/Audio/SoundTable.cs) vs suggested gain from loudness analysis; 'in game' = LK100 x\n"
          "gain x the loudest call-site volume (dB):")
    for sid, r in rows:
        g, v, mi = MIX[sid]
        ig = r["lk100"] + 20 * np.log10(g * CALL_VOL.get(sid, 1.0))
        print(f"  {sid:16s} {r['cat']:9s} gain {g:4.2f} (suggested {sugg[sid]:4.2f})  voices {v}  minInterval {mi:.2f}s"
              f"  in game {ig:6.1f}" + ("   <- not in SoundTable.cs" if sid in missing else ""))
    raw, mixed, m = mixtest(clips, MIX)
    print(f"mixtest (23 one-shots within 1.2 s + 3 loops): raw sum peak {m['raw_peak']:+.1f} dBFS, RMS(1.5 s) "
          f"{m['raw_rms']:.1f} dBFS | with SoundTable gains + ducking: peak {m['mix_peak']:+.1f} dBFS, RMS(1.5 s) "
          f"{m['mix_rms']:.1f} dBFS, loudest 50 ms {m['mix_max50']:.1f} dBFS")
    print(f"  at the default MasterVolume 0.8 (and game SFX volume 1): peak {m['mix_peak'] + 20 * np.log10(0.8):+.1f} dBFS")
    # soleil_chime is replayed at pitch 1 / 1.26 / 1.5 (do-mi-sol): check what transposition does to it
    chime = clips["soleil_chime"][0]
    seq = np.zeros(nsamp(2.2))
    for k, p in enumerate((1.0, 1.26, 1.5, 2.0)):                 # 2.0: SoleilPresenter's chalk-circle cue
        tr = transpose(chime, p)
        X = np.abs(np.fft.rfft(tr)) ** 2
        f = np.fft.rfftfreq(len(tr), 1 / SR)
        print(f"  soleil_chime at pitch {p:4.2f}: {len(tr) / SR:.2f} s, fundamental {523.25 * p:6.1f} Hz, "
              f"energy > 9 kHz {100 * X[f > 9000].sum() / X.sum():.3f} %, peak {dsp.peak_db(tr):.1f} dBFS")
        if k < 3:
            place(seq, tr, 0.55 * k)
    failed = [sid for sid, r in rows if r["fails"]] + missing
    if preview:
        sheets = {}
        for sid, r in rows:
            sub = f"{r['cat']}  peak {r['peak']:.1f}  rms {r['rms']:.1f}  dur {r['dur']:.2f}s"
            im = spectrogram_png(os.path.join(preview, f"spec_{sid}.png"), clips[sid][0], sid, sub)
            sheets.setdefault(sid.split("_")[0], []).append(im)
        for power, ims in sheets.items():
            contact_sheet(os.path.join(preview, f"sheet_{power}.png"), ims)
        peak = np.max(np.abs(mixed))
        dsp.write_wav16(os.path.join(preview, "mixtest.wav"), mixed / max(1.0, peak / 0.89))
        spectrogram_png(os.path.join(preview, "spec_mixtest.png"), mixed, "mixtest",
                        f"peak {m['mix_peak']:+.1f} dBFS (file scaled to -1 dBFS)")
        dsp.write_wav16(os.path.join(preview, "chime_un_deux_trois.wav"), seq)
        spectrogram_png(os.path.join(preview, "spec_chime_un_deux_trois.png"), seq, "soleil_chime x 1 / 1.26 / 1.5")
        for sid, x in clips.items():   # also the loops twice in a row, to eyeball the wrap
            if x[1] == "loop":
                spectrogram_png(os.path.join(preview, f"spec_{sid}_x2.png"), np.r_[x[0], x[0]], sid + " x2", "wrap at centre")
        print("previews written to", preview)
    if failed:
        print("FAILED:", ", ".join(failed))
        return 1
    print(f"all {len(rows)} sounds pass.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
