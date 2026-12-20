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


# ====================================================================== v2 — building blocks used by sfxgen.py
# Everything below is vectorised (FFT / modal synthesis) or uses tight scalar loops, so the whole sound set
# renders in seconds. All randomness comes from explicitly seeded generators: output is bit-reproducible.

def nsamp(dur):
    return int(round(dur * SR))


def gnoise(n, seed):
    """Seeded gaussian white noise."""
    return rng(seed).standard_normal(n)


def raised_cos(n):
    """0 -> 1 over n samples (half Hann)."""
    if n <= 0:
        return np.ones(0)
    return 0.5 - 0.5 * np.cos(np.pi * np.arange(n) / n)


def env_exp(n, t0=0.0, attack=0.002, tau=0.1, hold=0.0):
    """Raised-cosine attack starting at t0 (s), optional hold, then exponential decay (time constant tau)."""
    t = np.arange(n) / SR - t0
    e = np.zeros(n)
    m = t >= 0
    tt = t[m]
    a = np.clip(tt / attack, 0, 1) if attack > 0 else np.ones_like(tt)
    e[m] = (0.5 - 0.5 * np.cos(np.pi * a)) * np.exp(-np.maximum(tt - attack - hold, 0) / tau)
    return e


def tail_fade(x, dur):
    """Raised-cosine fade over the last `dur` seconds (in place on a copy)."""
    x = np.array(x, dtype=np.float64)
    k = min(len(x), nsamp(dur))
    if k > 0:
        x[-k:] *= raised_cos(k)[::-1]
    return x


def modal(n, freqs, amps, taus, t0=0.0, attack=0.0005, glide=0.0, glide_tau=0.05, phases=None,
          fmax=9000.0, bloom=None):
    """Modal synthesis: a sum of exponentially decaying sinusoids struck at t0 (s).

    glide: relative pitch offset at the strike relaxing with glide_tau, f(t) = f (1 + glide e^(-t/glide_tau))
    (tension / stiffening pitch drop of membranes and gongs). bloom: optional per-mode build-up time constants
    (delayed energy transfer to upper modes, as in a gong). Modes above fmax are skipped (no sustained HF).
    """
    out = np.zeros(n)
    s = int(round(t0 * SR))
    if s >= n:
        return out
    tt = np.arange(n - s) / SR
    gl = glide * glide_tau * (1 - np.exp(-tt / glide_tau)) if glide else 0.0
    for i, (f, a, tau) in enumerate(zip(freqs, amps, taus)):
        if fmax is not None and f > fmax:
            continue
        ph = 0.0 if phases is None else phases[i]
        y = np.sin(2 * np.pi * f * (tt + gl) + ph) * np.exp(-tt / tau)
        if bloom is not None and bloom[i] > 0:
            y *= 1 - np.exp(-tt / bloom[i])
        out[s:] += a * y
    if attack > 0:
        A = min(n - s, max(1, int(attack * SR)))
        out[s:s + A] *= raised_cos(A)
    return out


def doublets(freqs, amps, taus, split, ratio=0.6):
    """Split every mode into a slightly detuned pair (asymmetric amplitudes): slow beating, 'living' metal."""
    F, A, T = [], [], []
    for f, a, t, s in zip(freqs, amps, taus, np.broadcast_to(np.asarray(split, dtype=float), (len(freqs),))):
        F += [f - s / 2, f + s / 2]
        A += [a * ratio, a * (1 - ratio)]
        T += [t, t * 0.92]
    return F, A, T


# ---- frequency-domain helpers (magnitude curves take an array of frequencies in Hz)

def band(f, fc, bw_oct):
    """Gaussian bump in log-frequency, full width at half maximum = bw_oct octaves."""
    s = bw_oct / 2.3548
    return np.exp(-0.5 * (np.log2(np.maximum(f, 1.0) / fc) / s) ** 2)


def lp_mag(f, fc, order=2):
    return 1.0 / np.sqrt(1.0 + (np.asarray(f) / fc) ** (2 * order))


def hp_mag(f, fc, order=2):
    return 1.0 / np.sqrt(1.0 + (fc / np.maximum(np.asarray(f), 1e-3)) ** (2 * order))


def shaped_noise(n, seed, mag_fn):
    """Stationary noise with magnitude response mag_fn(f); circular (exactly periodic over n), unit RMS."""
    X = np.fft.rfft(gnoise(n, seed))
    f = np.fft.rfftfreq(n, 1.0 / SR)
    y = np.fft.irfft(X * mag_fn(f), n)
    return y / (np.sqrt(np.mean(y ** 2)) + 1e-12)


def circ_filter(x, mag_fn):
    """Zero-phase circular filtering (for loops: output stays exactly periodic)."""
    f = np.fft.rfftfreq(len(x), 1.0 / SR)
    return np.fft.irfft(np.fft.rfft(x) * mag_fn(f), len(x))


def stft_shape(x, gain_fn, nfft=1024, hop=256, circular=False):
    """Time-varying spectral shaping (weighted overlap-add). gain_fn(t, f) receives frame-centre times (s,
    column vector) and bin frequencies (Hz, row vector) and returns the gain matrix. With circular=True the
    frames wrap around, so a periodic input with a periodic gain gives an exactly periodic output."""
    n = len(x)
    win = 0.5 - 0.5 * np.cos(2 * np.pi * np.arange(nfft) / nfft)
    if circular:
        K = int(np.ceil(n / hop))
        starts = np.arange(K) * hop - nfft // 2
        idx = (starts[:, None] + np.arange(nfft)[None, :]) % n
        src, centers, total, off = x, (starts + nfft // 2) / SR, n, 0
    else:
        src = np.concatenate([np.zeros(nfft), x, np.zeros(nfft)])
        K = (len(src) - nfft) // hop + 1
        starts = np.arange(K) * hop
        idx = starts[:, None] + np.arange(nfft)[None, :]
        centers, total, off = (starts + nfft // 2 - nfft) / SR, len(src), nfft
    S = np.fft.rfft(src[idx] * win, axis=1)
    f = np.fft.rfftfreq(nfft, 1.0 / SR)
    G = np.broadcast_to(gain_fn(centers[:, None], f[None, :]), S.shape)
    yf = np.fft.irfft(S * G, n=nfft, axis=1) * win
    out = np.zeros(total)
    norm = np.zeros(total)
    np.add.at(out, idx, yf)
    np.add.at(norm, idx, np.broadcast_to(win ** 2, yf.shape))
    out /= np.maximum(norm, 1e-9)
    return out[off:off + n]


def fftconv(x, h):
    """Linear convolution via FFT (full length)."""
    n = len(x) + len(h) - 1
    m = 1 << (n - 1).bit_length()
    return np.fft.irfft(np.fft.rfft(x, m) * np.fft.rfft(h, m), m)[:n]


def cconv(x, h):
    """Circular convolution of a periodic signal x with an impulse response h folded onto len(x)."""
    n = len(x)
    hf = np.zeros(n)
    for k in range(0, len(h), n):
        seg = h[k:k + n]
        hf[:len(seg)] += seg
    return np.fft.irfft(np.fft.rfft(x) * np.fft.rfft(hf), n)


# ---- IIR filters (RBJ biquads, constant coefficients, tight scalar loop)

def biquad(x, kind, f0, q=0.7071, gain_db=0.0):
    """kind: 'lp', 'hp', 'bp' (0 dB peak), 'peak', 'hs' (high shelf), 'ls' (low shelf)."""
    w0 = 2 * np.pi * f0 / SR
    cw, sw = np.cos(w0), np.sin(w0)
    alpha = sw / (2 * q)
    A = 10 ** (gain_db / 40)
    if kind == "lp":
        b, a = [(1 - cw) / 2, 1 - cw, (1 - cw) / 2], [1 + alpha, -2 * cw, 1 - alpha]
    elif kind == "hp":
        b, a = [(1 + cw) / 2, -(1 + cw), (1 + cw) / 2], [1 + alpha, -2 * cw, 1 - alpha]
    elif kind == "bp":
        b, a = [alpha, 0.0, -alpha], [1 + alpha, -2 * cw, 1 - alpha]
    elif kind == "peak":
        b, a = [1 + alpha * A, -2 * cw, 1 - alpha * A], [1 + alpha / A, -2 * cw, 1 - alpha / A]
    elif kind in ("hs", "ls"):
        sq = 2 * np.sqrt(A) * alpha
        if kind == "hs":
            b = [A * ((A + 1) + (A - 1) * cw + sq), -2 * A * ((A - 1) + (A + 1) * cw), A * ((A + 1) + (A - 1) * cw - sq)]
            a = [(A + 1) - (A - 1) * cw + sq, 2 * ((A - 1) - (A + 1) * cw), (A + 1) - (A - 1) * cw - sq]
        else:
            b = [A * ((A + 1) - (A - 1) * cw + sq), 2 * A * ((A - 1) - (A + 1) * cw), A * ((A + 1) - (A - 1) * cw - sq)]
            a = [(A + 1) + (A - 1) * cw + sq, -2 * ((A - 1) + (A + 1) * cw), (A + 1) + (A - 1) * cw - sq]
    else:
        raise ValueError(kind)
    return iir2(x, [v / a[0] for v in b], [1.0, a[1] / a[0], a[2] / a[0]])


def iir2(x, b, a):
    """Direct-form-I second-order section."""
    b0, b1, b2 = (float(v) for v in b)
    a1, a2 = float(a[1]), float(a[2])
    x1 = x2 = y1 = y2 = 0.0
    out = [0.0] * len(x)
    for i, xi in enumerate(np.asarray(x, dtype=np.float64).tolist()):
        yi = b0 * xi + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1, y2, y1 = x1, xi, y1, yi
        out[i] = yi
    return np.array(out)


# ---- space

def room_ir(rt60, seed, damp_hz=6000.0, predelay=0.008, lo_cut=150.0):
    """Synthetic diffuse impulse response: seeded noise with a frequency-dependent exponential decay
    (high frequencies die faster, like air and soft walls). Unit energy."""
    n = nsamp(min(3.0, rt60 * 1.15 + 0.03))
    def g(t, f):
        rt = rt60 / (1.0 + (f / damp_hz) ** 2)
        return 10 ** (-3.0 * np.maximum(t, 0.0) / rt) * hp_mag(f, lo_cut, 1)
    ir = stft_shape(gnoise(n, seed), g, nfft=512, hop=128)
    A = nsamp(0.005)
    ir[:A] *= raised_cos(A)
    ir = tail_fade(ir, 0.02)
    ir = np.concatenate([np.zeros(nsamp(predelay)), ir])
    return ir / np.sqrt(np.sum(ir ** 2))


def space(x, rt60=0.6, mix=0.2, seed=11, damp_hz=6000.0, predelay=0.008, circular=False):
    """Dry signal + `mix` x convolution reverb (same length as x; circular for loops)."""
    ir = room_ir(rt60, seed, damp_hz, predelay)
    if circular:
        return x + mix * cconv(x, ir)
    return x + mix * fftconv(x, ir)[:len(x)]


# ---- dynamics & loudness

def rms_db(x):
    return 20 * np.log10(np.sqrt(np.mean(np.asarray(x) ** 2)) + 1e-12)


def peak_db(x):
    return 20 * np.log10(np.max(np.abs(x)) + 1e-12)


def true_peak_db(x, oversample=4):
    """Inter-sample peak estimate (dBTP): band-limited (FFT) oversampling of the whole clip. One-shots start
    and end on zero and loops are periodic, so the circular interpolation is exact for both."""
    x = np.asarray(x, dtype=np.float64)
    y = np.fft.irfft(np.fft.rfft(x), oversample * len(x)) * oversample
    return 20 * np.log10(np.max(np.abs(y)) + 1e-12)


def limiter(x, ceiling_db=-1.25, lookahead=0.0015, release=0.06):
    """Offline look-ahead peak limiter. Returns (y, max gain reduction in dB). The gain is the box-average
    over the look-ahead window of a release-smoothed gain that is never above ceiling/max(|x| ahead), which
    guarantees |y| <= ceiling with a smooth, click-free gain curve."""
    from numpy.lib.stride_tricks import sliding_window_view
    n = len(x)
    L = max(1, int(lookahead * SR))
    pk = sliding_window_view(np.concatenate([np.abs(x), np.zeros(L)]), L + 1).max(axis=1)[:n]
    thr = 10 ** (ceiling_db / 20)
    g = np.minimum(1.0, thr / np.maximum(pk, 1e-12))
    rc = 1 - np.exp(-1.0 / (release * SR))
    s = 1.0
    gs = [0.0] * n
    for i, gi in enumerate(g.tolist()):
        s = gi if gi < s else s + rc * (gi - s)
        gs[i] = s
    gs = np.array(gs)
    gsm = np.convolve(np.concatenate([np.full(L, gs[0]), gs]), np.ones(L + 1) / (L + 1), mode="valid")
    return x * gsm, float(-20 * np.log10(np.min(gsm)))


def kweight(x):
    """ITU-R BS.1770 K-weighting (pre-filter + RLB high-pass), coefficients derived for SR."""
    f0, G, Q = 1681.974450955533, 3.999843853973347, 0.7071752369554196
    K = np.tan(np.pi * f0 / SR)
    Vh, Vb = 10 ** (G / 20), (10 ** (G / 20)) ** 0.4996667741545416
    a0 = 1 + K / Q + K * K
    y = iir2(x, [(Vh + Vb * K / Q + K * K) / a0, 2 * (K * K - Vh) / a0, (Vh - Vb * K / Q + K * K) / a0],
             [1.0, 2 * (K * K - 1) / a0, (1 - K / Q + K * K) / a0])
    f0, Q = 38.13547087602444, 0.5003270373238773
    K = np.tan(np.pi * f0 / SR)
    a0 = 1 + K / Q + K * K
    return iir2(y, [1.0, -2.0, 1.0], [1.0, 2 * (K * K - 1) / a0, (1 - K / Q + K * K) / a0])


def write_wav16(path, x):
    """16-bit mono PCM, rounded to nearest (deterministic)."""
    pcm = np.round(np.clip(x, -1, 1) * 32767).astype("<i2")
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def read_wav16(path):
    with wave.open(path, "rb") as w:
        assert w.getnchannels() == 1 and w.getsampwidth() == 2
        sr = w.getframerate()
        data = np.frombuffer(w.readframes(w.getnframes()), dtype="<i2").astype(np.float64) / 32767.0
    return data, sr
