import os
import wave
import numpy as np

SAMPLE_RATE = 44100


def fft_bandpass(signal: np.ndarray, low_hz: float, high_hz: float, sr: int = SAMPLE_RATE) -> np.ndarray:
    """Apply an FFT-domain brick-wall/tapered bandpass filter."""
    n = len(signal)
    freqs = np.fft.rfftfreq(n, d=1.0 / sr)
    spec = np.fft.rfft(signal)

    mask = np.zeros_like(freqs)
    in_band = (freqs >= low_hz) & (freqs <= high_hz)
    mask[in_band] = 1.0

    # Smooth transition edges (~10% of cutoff) to prevent ringing
    low_width = max(20.0, low_hz * 0.15)
    high_width = max(40.0, high_hz * 0.12)
    low_edge = (freqs >= max(0.0, low_hz - low_width)) & (freqs < low_hz)
    high_edge = (freqs > high_hz) & (freqs <= high_hz + high_width)
    if np.any(low_edge):
        mask[low_edge] = 0.5 * (1.0 - np.cos(np.pi * (freqs[low_edge] - (low_hz - low_width)) / low_width))
    if np.any(high_edge):
        mask[high_edge] = 0.5 * (1.0 + np.cos(np.pi * (freqs[high_edge] - high_hz) / high_width))

    return np.fft.irfft(spec * mask, n=n)


def fft_lowpass(signal: np.ndarray, cutoff_hz: float, sr: int = SAMPLE_RATE) -> np.ndarray:
    return fft_bandpass(signal, 15.0, cutoff_hz, sr)


def damped_modes(t_local: np.ndarray, modes: list) -> np.ndarray:
    """Sum damped sinusoids; each tuple in modes is (freq_hz, amp, decay_rate, phase)."""
    out = np.zeros_like(t_local)
    active = t_local >= 0.0
    if not np.any(active):
        return out
    ta = t_local[active]
    val = np.zeros_like(ta)
    for freq, amp, decay, phase in modes:
        val += amp * np.exp(-decay * ta) * np.sin(2.0 * np.pi * freq * ta + phase)
    out[active] = val
    return out


def add_early_reflections(signal: np.ndarray, taps_ms_gain: list, sr: int = SAMPLE_RATE) -> np.ndarray:
    out = signal.copy()
    n = len(signal)
    for delay_ms, gain in taps_ms_gain:
        delay_samples = int(round(delay_ms * 0.001 * sr))
        if 0 < delay_samples < n:
            out[delay_samples:] += signal[: n - delay_samples] * gain
    return out


def finalize_and_save_wav(path: str, signal: np.ndarray, target_peak: float, sr: int = SAMPLE_RATE) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    # Remove DC offset
    sig = signal - np.mean(signal)

    # Short fade-in (1.5 ms) and clean fade-out (25 ms)
    fade_in = min(len(sig) // 10, int(0.0015 * sr))
    fade_out = min(len(sig) // 4, int(0.025 * sr))
    if fade_in > 0:
        sig[:fade_in] *= np.linspace(0.0, 1.0, fade_in)
    if fade_out > 0:
        sig[-fade_out:] *= np.linspace(1.0, 0.0, fade_out)

    peak = float(np.max(np.abs(sig)))
    if peak > 1e-8:
        sig = sig * (target_peak / peak)

    pcm = np.clip(np.round(sig * 32767.0), -32768, 32767).astype("<i2")
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def synthesize_shotgun_eject(out_path: str) -> None:
    rng = np.random.default_rng(12031)
    duration = 0.62
    n = int(round(duration * SAMPLE_RATE))
    t = np.arange(n, dtype=np.float64) / SAMPLE_RATE
    sig = np.zeros(n, dtype=np.float64)

    # Stage 1 (0.000-0.015s): sharp breech-lock release metallic transient
    t1 = t - 0.002
    s1_modes = damped_modes(t1, [
        (2400.0, 0.42, 260.0, 0.1),
        (4100.0, 0.36, 320.0, 0.7),
        (6800.0, 0.28, 410.0, 1.2),
    ])
    s1_imp = np.where((t >= 0.002) & (t < 0.015), np.exp(-520.0 * np.maximum(0.0, t - 0.002)), 0.0)
    s1_noise = fft_bandpass(rng.standard_normal(n), 1800.0, 8200.0) * s1_imp * 0.65
    sig += s1_modes + s1_noise

    # Stage 2 (0.015-0.145s): rearward pump action-bar slide friction + rear stop clack
    slide_back_env = np.zeros(n, dtype=np.float64)
    sb_mask = (t >= 0.015) & (t <= 0.130)
    if np.any(sb_mask):
        u = (t[sb_mask] - 0.015) / 0.115
        # Envelope with subtle rail micro-ticks (~95 Hz modulation)
        micro_ticks = 0.68 + 0.32 * np.maximum(0.0, np.sin(2.0 * np.pi * 95.0 * (t[sb_mask] - 0.015)))
        slide_back_env[sb_mask] = np.sin(np.pi * u) ** 0.65 * micro_ticks
    slide_back_noise = fft_bandpass(rng.standard_normal(n), 1200.0, 5200.0) * slide_back_env * 0.42
    sig += slide_back_noise

    # Rear stop clack (0.115-0.145s)
    t2 = t - 0.116
    s2_clack = damped_modes(t2, [
        (190.0, 0.45, 78.0, 0.0),
        (380.0, 0.34, 96.0, 0.4),
        (1850.0, 0.40, 165.0, 0.2),
        (3400.0, 0.35, 210.0, 0.9),
        (5900.0, 0.26, 280.0, 1.4),
    ])
    s2_burst = np.where(t >= 0.116, np.exp(-190.0 * np.maximum(0.0, t - 0.116)), 0.0)
    sig += s2_clack + fft_bandpass(rng.standard_normal(n), 900.0, 6800.0) * s2_burst * 0.48

    # Stage 3 (0.135-0.240s): ejector spring flick + hollow spent-shell pop + brass-rim clink
    t3 = t - 0.138
    s3_pop = damped_modes(t3, [
        (680.0, 0.34, 48.0, 0.0),
        (1380.0, 0.24, 62.0, 0.6),
        (4900.0, 0.22, 230.0, 0.3),
    ])
    # Subtle brass-rim tumble clink around 0.21s
    t3b = t - 0.210
    s3_clink = damped_modes(t3b, [
        (3750.0, 0.16, 130.0, 0.2),
        (6250.0, 0.14, 175.0, 1.1),
        (8100.0, 0.08, 220.0, 0.5),
    ])
    sig += s3_pop + s3_clink

    # Stage 4 (0.255-0.420s): forward pump slide + heavy steel breech lock-up double-clack
    slide_fwd_env = np.zeros(n, dtype=np.float64)
    sf_mask = (t >= 0.255) & (t <= 0.335)
    if np.any(sf_mask):
        u = (t[sf_mask] - 0.255) / 0.080
        micro_ticks_f = 0.72 + 0.28 * np.maximum(0.0, np.sin(2.0 * np.pi * 115.0 * (t[sf_mask] - 0.255)))
        slide_fwd_env[sf_mask] = (np.sin(np.pi * u) ** 0.55) * micro_ticks_f
    sig += fft_bandpass(rng.standard_normal(n), 950.0, 4400.0) * slide_fwd_env * 0.38

    # Primary slam at 0.322s
    t4a = t - 0.322
    s4_primary = damped_modes(t4a, [
        (145.0, 0.65, 62.0, 0.0),
        (310.0, 0.45, 78.0, 0.5),
        (1650.0, 0.48, 150.0, 0.2),
        (2950.0, 0.42, 185.0, 0.8),
        (4800.0, 0.34, 240.0, 1.3),
        (7200.0, 0.24, 310.0, 0.4),
    ])
    s4_burst = np.where(t >= 0.322, np.exp(-175.0 * np.maximum(0.0, t - 0.322)), 0.0)
    sig += s4_primary + fft_bandpass(rng.standard_normal(n), 750.0, 7200.0) * s4_burst * 0.52

    # Secondary latch click 16ms later (0.338s)
    t4b = t - 0.338
    s4_latch = damped_modes(t4b, [
        (210.0, 0.28, 95.0, 0.1),
        (2350.0, 0.34, 210.0, 0.6),
        (4300.0, 0.28, 260.0, 1.0),
        (6500.0, 0.18, 340.0, 0.2),
    ])
    sig += s4_latch

    # Early reflections for chambered mechanical realism
    sig = add_early_reflections(sig, [(4.0, 0.22), (9.0, 0.14), (16.0, 0.08)])
    sig = np.tanh(sig * 1.35)

    finalize_and_save_wav(out_path, sig, target_peak=0.92)


def synthesize_shotgun_fire(out_path: str) -> None:
    rng = np.random.default_rng(12032)
    duration = 1.20
    n = int(round(duration * SAMPLE_RATE))
    t = np.arange(n, dtype=np.float64) / SAMPLE_RATE
    sig = np.zeros(n, dtype=np.float64)

    # Layer 1 (0.000-0.007s): crisp trigger/hammer snap transient
    t1 = t - 0.0005
    hammer_modes = damped_modes(t1, [
        (2800.0, 0.26, 480.0, 0.0),
        (5400.0, 0.22, 620.0, 0.8),
    ])
    hammer_mask = (t >= 0.0005) & (t < 0.008)
    hammer_noise = np.where(hammer_mask, fft_bandpass(rng.standard_normal(n), 2000.0, 9000.0) * 0.25, 0.0)
    sig += hammer_modes + hammer_noise

    # Layer 2 (0.007-0.055s): supersonic muzzle shockwave crack (<0.8ms attack)
    t_blast = np.maximum(0.0, t - 0.007)
    crack_active = t >= 0.007
    attack = np.where(crack_active, np.minimum(1.0, t_blast / 0.0006), 0.0)
    crack_env = attack * np.exp(-t_blast / 0.016)
    crack_raw = rng.standard_normal(n) * crack_env
    crack_bite = fft_bandpass(rng.standard_normal(n), 1500.0, 7500.0) * crack_env
    crack = np.tanh((crack_raw * 1.4 + crack_bite * 1.8) * 1.9) * 0.95
    sig += crack

    # Layer 3 (0.007-0.240s): chest-thumping sub-bass boom (165Hz -> 42Hz over ~95ms)
    freq_inst = 42.0 + (165.0 - 42.0) * np.exp(-t_blast / 0.038)
    # Integrate instantaneous frequency carefully from t=0.007
    dt = 1.0 / SAMPLE_RATE
    phase = np.zeros(n, dtype=np.float64)
    idx0 = int(round(0.007 * SAMPLE_RATE))
    phase[idx0:] = 2.0 * np.pi * np.cumsum(freq_inst[idx0:]) * dt
    sub_env = np.where(crack_active, attack * np.exp(-t_blast / 0.082), 0.0)
    sub_sine = np.sin(phase) * sub_env * 0.95
    sub_noise = fft_bandpass(rng.standard_normal(n), 30.0, 260.0) * np.where(crack_active, attack * np.exp(-t_blast / 0.095), 0.0) * 1.35
    sig += sub_sine + sub_noise

    # Layer 4 (0.010-0.380s): dense barrel roar & propellant blast (240Hz-2.4kHz) + barrel resonance
    t_roar = np.maximum(0.0, t - 0.010)
    roar_active = t >= 0.010
    roar_env = np.where(roar_active, np.minimum(1.0, t_roar / 0.003) * np.exp(-t_roar / 0.115), 0.0)
    roar_noise = fft_bandpass(rng.standard_normal(n), 240.0, 2400.0) * roar_env * 0.85
    barrel_res = damped_modes(t - 0.010, [
        (410.0, 0.24, 24.0, 0.2),
        (880.0, 0.16, 36.0, 0.9),
    ])
    sig += roar_noise + barrel_res

    # Layer 5 (0.050-1.150s): outdoor battlefield echo tail
    t_tail = np.maximum(0.0, t - 0.050)
    tail_active = t >= 0.050
    tail_env = np.where(tail_active, np.minimum(1.0, t_tail / 0.025) * np.exp(-t_tail / 0.26), 0.0)
    tail_src = rng.standard_normal(n)
    tail_mid = fft_bandpass(tail_src, 140.0, 1400.0) * tail_env * np.exp(-t_tail / 0.35) * 0.42
    tail_low = fft_lowpass(tail_src, 480.0) * tail_env * 0.55

    # Slapback reflections from nearby structures/terrain
    dry_core = crack + sub_sine + sub_noise + roar_noise
    slap = add_early_reflections(
        dry_core,
        [(48.0, 0.19), (112.0, 0.13), (195.0, 0.08), (310.0, 0.045)]
    ) - dry_core
    slap = fft_lowpass(slap, 1100.0)

    sig += tail_mid + tail_low + slap

    sig = np.tanh(sig * 1.25)
    finalize_and_save_wav(out_path, sig, target_peak=0.95)


if __name__ == "__main__":
    script_dir = os.path.dirname(os.path.abspath(__file__))
    mod_root = os.path.abspath(os.path.join(script_dir, "..", ".."))
    sounds_dir = os.path.join(mod_root, "ModuleSounds")

    eject_path = os.path.join(sounds_dir, "ed_shotgun_eject.wav")
    fire_path = os.path.join(sounds_dir, "ed_shotgun_fire.wav")

    synthesize_shotgun_eject(eject_path)
    synthesize_shotgun_fire(fire_path)
    print(f"Generated: {eject_path}")
    print(f"Generated: {fire_path}")
