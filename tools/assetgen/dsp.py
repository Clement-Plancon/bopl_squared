"""Bopl² — tiny deterministic DSP toolkit used to synthesise every sound effect of the mod.

No samples, no third-party audio: every sound is built from oscillators, noise from a seeded generator,
envelopes, filters and a small reverb, so the assets are 100 % original and reproducible bit-for-bit.
"""
import numpy as np
import wave

SR = 44100


def t_axis(dur):
    return np.arange(int(dur * SR)) / SR


def rng(seed):
    return np.random.default_rng(seed)


# ------------------------------------------------------------------ oscillators

def phase_from_freq(freq):
    """freq: scalar or per-sample array (Hz) -> running phase in cycles."""
    f = np.asarray(freq, dtype=np.float64)
    return np.cumsum(f) / SR


def sine(freq, n=None, phase0=0.0):
    if np.isscalar(freq):
        freq = np.full(n, float(freq))
    return np.sin(2 * np.pi * (phase_from_freq(freq) + phase0))


def tri(freq, n=None):
    if np.isscalar(freq):
        freq = np.full(n, float(freq))
    p = phase_from_freq(freq) % 1.0
    return 4 * np.abs(p - 0.5) - 1


def saw(freq, n=None):
    """Band-limited (PolyBLEP) sawtooth."""
    if np.isscalar(freq):
        freq = np.full(n, float(freq))
    freq = np.asarray(freq, dtype=np.float64)
    dt = freq / SR
    p = np.cumsum(dt) % 1.0
    y = 2 * p - 1
    # PolyBLEP correction around the discontinuity
    m1 = p < dt
    t1 = p[m1] / dt[m1]
    y[m1] -= t1 + t1 - t1 * t1 - 1
    m2 = p > 1 - dt
    t2 = (p[m2] - 1) / dt[m2]
    y[m2] -= t2 * t2 + t2 + t2 + 1
    return y


def square(freq, n=None, duty=0.5):
    if np.isscalar(freq):
        freq = np.full(n, float(freq))
    p = phase_from_freq(freq) % 1.0
    return onepole_lp(np.where(p < duty, 1.0, -1.0), 9000.0)


def fm(carrier, ratio, index, n=None):
    """Two-operator FM. carrier: Hz (scalar or array); index: modulation index (scalar or array)."""
    if np.isscalar(carrier):
        carrier = np.full(n, float(carrier))
    carrier = np.asarray(carrier, dtype=np.float64)
    mod = np.sin(2 * np.pi * phase_from_freq(carrier * ratio))
    return np.sin(2 * np.pi * phase_from_freq(carrier) + np.asarray(index) * mod)


def noise(n, seed):
    return rng(seed).uniform(-1, 1, n)


# ------------------------------------------------------------------ envelopes & curves

def env_adsr(n, a, d, s, r, sustain_level=0.7):
    """Times in seconds; total length n samples (release placed at the end)."""
    A, D, R = int(a * SR), int(d * SR), int(r * SR)
    S = max(0, n - A - D - R)
    e = np.concatenate([
        np.linspace(0, 1, max(A, 1), endpoint=False),
        np.linspace(1, sustain_level, max(D, 1), endpoint=False),
        np.full(S, sustain_level),
        np.linspace(sustain_level, 0, max(R, 1)),
    ])
    return fit(e, n)


def env_perc(n, attack=0.002, decay=0.2, curve=4.0):
    A = max(int(attack * SR), 1)
    t = np.arange(n - A) / SR
    e = np.concatenate([np.linspace(0, 1, A, endpoint=False), np.exp(-t * curve / max(decay, 1e-4))])
    return fit(e, n)


def ramp(n, a, b, shape=1.0):
    """a -> b over n samples; shape>1 eases in, <1 eases out; 'exp' via log spacing when both > 0."""
    x = np.linspace(0, 1, n) ** shape
    return a + (b - a) * x


def exp_ramp(n, a, b):
    return a * (b / a) ** np.linspace(0, 1, n)


def fit(x, n):
    if len(x) >= n:
        return x[:n]
    return np.concatenate([x, np.zeros(n - len(x))])


def fade(x, fin=0.002, fout=0.01):
    x = x.copy()
    a, b = int(fin * SR), int(fout * SR)
    if a > 0:
        x[:a] *= np.linspace(0, 1, a)
    if b > 0:
        x[-b:] *= np.linspace(1, 0, b)
    return x


# ------------------------------------------------------------------ filters

def onepole_lp(x, cutoff):
    """cutoff: Hz scalar or array."""
    c = np.broadcast_to(np.asarray(cutoff, dtype=np.float64), x.shape)
    a = 1 - np.exp(-2 * np.pi * c / SR)
    y = np.empty_like(x)
    s = 0.0
    for i in range(len(x)):
        s += a[i] * (x[i] - s)
        y[i] = s
    return y


def onepole_hp(x, cutoff):
    return x - onepole_lp(x, cutoff)


def svf(x, cutoff, q=0.7, mode="lp"):
    """Chamberlin state-variable filter with per-sample cutoff (Hz) — 'lp', 'bp', 'hp'."""
    c = np.broadcast_to(np.asarray(cutoff, dtype=np.float64), x.shape)
    f = 2 * np.sin(np.pi * np.minimum(c, SR / 6) / SR)
    damp = 1.0 / q
    low = band = 0.0
    y = np.empty_like(x)
    for i in range(len(x)):
        high = x[i] - low - damp * band
        band += f[i] * high
        low += f[i] * band
        y[i] = low if mode == "lp" else band if mode == "bp" else high
    return y


def comb_resonator(x, freq, feedback=0.9):
    d = max(int(SR / freq), 1)
    y = np.copy(x)
    for i in range(d, len(y)):
        y[i] += feedback * y[i - d]
    return y


# ------------------------------------------------------------------ effects

def saturate(x, drive=1.0):
    return np.tanh(x * drive) / np.tanh(drive)


def bitcrush(x, bits=8):
    q = 2 ** (bits - 1)
    return np.round(x * q) / q


def delay(x, time, feedback=0.35, mix=0.3, tail=0.0):
    d = int(time * SR)
    n = len(x) + int(tail * SR)
    y = fit(x, n).copy()
    buf = fit(x, n).copy()
    for i in range(d, n):
        buf[i] += feedback * buf[i - d]
    return fit(x, n) * (1 - mix) + buf * mix


def reverb(x, size=0.6, damp=0.4, mix=0.25, tail=0.6, seed=7):
    """Small Schroeder reverb (4 combs + 2 allpasses). Deterministic."""
    n = len(x) + int(tail * SR)
    dry = fit(x, n)
    combs = [1116, 1188, 1277, 1356]
    out = np.zeros(n)
    for c in combs:
        d = int(c * (0.6 + size * 0.8))
        buf = np.zeros(n)
        lp = 0.0
        fb = 0.70 + 0.25 * size
        for i in range(n):
            v = dry[i] + (fb * lp if i >= d else 0.0)
            if i >= d:
                lp = buf[i - d] * (1 - damp) + lp * damp
            buf[i] = v
        out += buf
    out /= len(combs)
    for a in (556, 441):
        buf = np.zeros(n)
        for i in range(n):
            bd = buf[i - a] if i >= a else 0.0
            buf[i] = -0.5 * out[i] + bd + 0.5 * (out[i - a] if i >= a else 0.0)
        out = buf
    return dry * (1 - mix) + out * mix


def pan_free(x):
    return x


# ------------------------------------------------------------------ mixing & output

def mix(*layers):
    n = max(len(l) for l in layers)
    out = np.zeros(n)
    for l in layers:
        out[: len(l)] += l
    return out


def at(x, start, total=None):
    """Place x starting at `start` seconds."""
    s = int(start * SR)
    n = total if total is not None else s + len(x)
    return fit(np.concatenate([np.zeros(s), x]), n)


def normalize(x, peak_db=-1.0, rms_db=None):
    """Peak-normalise, optionally constrain loudness so sounds sit together in the mix."""
    y = x - np.mean(x)
    if rms_db is not None:
        rms = np.sqrt(np.mean(y ** 2)) + 1e-12
        y = y * (10 ** (rms_db / 20) / rms)
    peak = np.max(np.abs(y)) + 1e-12
    limit = 10 ** (peak_db / 20)
    if peak > limit:
        # soft-knee limiting rather than hard clipping
        y = np.tanh(y / limit * 0.9) * limit / np.tanh(0.9) if rms_db is not None else y * (limit / peak)
    return y


def write_wav(path, x):
    x = np.clip(x, -1, 1)
    pcm = (x * 32767).astype("<i2")
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def loudness_report(x):
    rms = 20 * np.log10(np.sqrt(np.mean(x ** 2)) + 1e-12)
    peak = 20 * np.log10(np.max(np.abs(x)) + 1e-12)
    return rms, peak
