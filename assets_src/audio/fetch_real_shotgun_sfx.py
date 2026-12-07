import os
import struct
import subprocess
import tempfile
import wave
import numpy as np

EJECT_URL = "https://opengameart.org/sites/default/files/shotguncock_0.wav"
FIRE_URL = "https://cdn.jsdelivr.net/gh/buddingmonkey/FreeFirearmsSFXLibrary@main/Prepared%20SFX/Nova/O_21P.wav"
TARGET_SR = 44100


def download_file(url: str, dest_path: str) -> None:
    cmd = ["curl.exe", "-fsSL", "--max-time", "30", "-o", dest_path, url]
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        raise RuntimeError(f"curl failed ({res.returncode}) for {url}: {res.stderr.strip()}")
    if not os.path.isfile(dest_path) or os.path.getsize(dest_path) < 1024:
        raise RuntimeError(f"Downloaded file missing or too small: {dest_path}")


def read_wav_float64(path: str):
    """Parse RIFF/WAVE chunks manually (supports 16/24-bit PCM & 32-bit float with extra chunks)."""
    with open(path, "rb") as f:
        data = f.read()

    if len(data) < 12 or data[:4] != b"RIFF" or data[8:12] != b"WAVE":
        raise ValueError(f"Not a valid RIFF/WAVE file: {path}")

    pos = 12
    fmt = None
    pcm_data = None
    while pos + 8 <= len(data):
        chunk_id = data[pos : pos + 4]
        chunk_size = struct.unpack("<I", data[pos + 4 : pos + 8])[0]
        chunk_body = data[pos + 8 : pos + 8 + chunk_size]
        if chunk_id == b"fmt ":
            fmt = struct.unpack("<HHIIHH", chunk_body[:16])
        elif chunk_id == b"data":
            pcm_data = chunk_body
        pos += 8 + chunk_size + (chunk_size & 1)

    if fmt is None or pcm_data is None:
        raise ValueError(f"Missing fmt or data chunk in {path}")

    fmt_tag, channels, sample_rate, _, block_align, bits_per_sample = fmt
    n_frames = len(pcm_data) // block_align
    raw_bytes = pcm_data[: n_frames * block_align]

    if fmt_tag == 1 and bits_per_sample == 16:
        arr = np.frombuffer(raw_bytes, dtype="<i2").reshape(n_frames, channels).astype(np.float64) / 32768.0
    elif fmt_tag == 1 and bits_per_sample == 24:
        u8 = np.frombuffer(raw_bytes, dtype=np.uint8).reshape(n_frames * channels, 3)
        vals = u8[:, 0].astype(np.int32) | (u8[:, 1].astype(np.int32) << 8) | (u8[:, 2].astype(np.int32) << 16)
        vals = np.where(vals >= 0x800000, vals - 0x1000000, vals)
        arr = vals.reshape(n_frames, channels).astype(np.float64) / 8388608.0
    elif fmt_tag == 3 and bits_per_sample == 32:
        arr = np.frombuffer(raw_bytes, dtype="<f4").reshape(n_frames, channels).astype(np.float64)
    else:
        raise ValueError(f"Unsupported WAV format: tag={fmt_tag}, bits={bits_per_sample}")

    return arr, sample_rate, channels


def fft_resample(arr: np.ndarray, src_sr: int, dst_sr: int) -> np.ndarray:
    """Resample (frames, channels) float64 array via frequency-domain truncation/zero-padding."""
    if src_sr == dst_sr:
        return arr.copy()
    src_len, channels = arr.shape
    dst_len = int(round(src_len * dst_sr / src_sr))
    out = np.zeros((dst_len, channels), dtype=np.float64)
    for ch in range(channels):
        spec = np.fft.rfft(arr[:, ch])
        dst_bins = dst_len // 2 + 1
        new_spec = np.zeros(dst_bins, dtype=np.complex128)
        copy_bins = min(len(spec), dst_bins)
        new_spec[:copy_bins] = spec[:copy_bins]
        # Preserve Nyquist bin amplitude cleanly if even length
        out[:, ch] = np.fft.irfft(new_spec, n=dst_len) * (dst_len / src_len)
    return out


def apply_fades_and_save_pcm16(path: str, arr: np.ndarray, sr: int, fade_in_ms: float, fade_out_ms: float, target_peak: float) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    sig = arr - np.mean(arr, axis=0, keepdims=True)

    fade_in = min(len(sig) // 4, max(1, int(round(fade_in_ms * 0.001 * sr))))
    fade_out = min(len(sig) // 2, max(1, int(round(fade_out_ms * 0.001 * sr))))
    sig[:fade_in, :] *= np.linspace(0.0, 1.0, fade_in)[:, None]
    sig[-fade_out:, :] *= np.linspace(1.0, 0.0, fade_out)[:, None]

    peak = float(np.max(np.abs(sig)))
    if peak > 1e-8:
        sig = sig * (target_peak / peak)

    pcm16 = np.clip(np.round(sig * 32767.0), -32768, 32767).astype("<i2")
    with wave.open(path, "wb") as wf:
        wf.setnchannels(sig.shape[1])
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm16.tobytes())


def apply_fire_eq_boost(arr: np.ndarray, sr: int) -> np.ndarray:
    """Boost low-mid punch (55-380 Hz, +4.5 dB) and presence (1.5-4.5 kHz, +2.5 dB) smoothly in FFT domain."""
    n_frames, channels = arr.shape
    freqs = np.fft.rfftfreq(n_frames, d=1.0 / sr)

    def smooth_band(f: np.ndarray, low: float, high: float, db: float) -> np.ndarray:
        gain_lin = 10.0 ** (db / 20.0) - 1.0
        w = np.zeros_like(f)
        in_band = (f >= low) & (f <= high)
        w[in_band] = 1.0
        low_t = low * 0.35
        high_t = high * 0.25
        low_edge = (f >= max(20.0, low - low_t)) & (f < low)
        high_edge = (f > high) & (f <= high + high_t)
        if np.any(low_edge):
            w[low_edge] = 0.5 * (1.0 - np.cos(np.pi * (f[low_edge] - max(20.0, low - low_t)) / (low - max(20.0, low - low_t))))
        if np.any(high_edge):
            w[high_edge] = 0.5 * (1.0 + np.cos(np.pi * (f[high_edge] - high) / high_t))
        return 1.0 + gain_lin * w

    eq_curve = smooth_band(freqs, 55.0, 380.0, 4.5) * smooth_band(freqs, 1500.0, 4500.0, 2.5)
    out = np.zeros_like(arr)
    for ch in range(channels):
        spec = np.fft.rfft(arr[:, ch])
        out[:, ch] = np.fft.irfft(spec * eq_curve, n=n_frames)
    return out


def process_eject(raw_path: str, out_path: str) -> None:
    arr, sr, _ = read_wav_float64(raw_path)
    if sr != TARGET_SR:
        arr = fft_resample(arr, sr, TARGET_SR)
        sr = TARGET_SR

    env = np.max(np.abs(arr), axis=1)
    peak = float(np.max(env))
    onset_idx = int(np.argmax(env > 0.03 * peak))
    start_idx = max(0, onset_idx - int(round(0.005 * sr)))
    trimmed = arr[start_idx:]

    apply_fades_and_save_pcm16(out_path, trimmed, sr, fade_in_ms=2.0, fade_out_ms=10.0, target_peak=0.98)


def process_fire(raw_path: str, out_path: str) -> None:
    arr, sr, _ = read_wav_float64(raw_path)
    env = np.max(np.abs(arr), axis=1)
    peak = float(np.max(env))

    onset_idx = int(np.argmax(env > 0.05 * peak))
    start_idx = max(0, onset_idx - int(round(0.005 * sr)))
    end_idx = min(len(arr), start_idx + int(round(1.10 * sr)))
    sliced = arr[start_idx:end_idx]

    resampled = fft_resample(sliced, sr, TARGET_SR)
    eq_boosted = apply_fire_eq_boost(resampled, TARGET_SR)

    # Strong game-mastering dynamic compression / soft-knee limiting
    gained = eq_boosted * 5.0
    mag = np.abs(gained)
    limited = np.where(
        mag <= 0.50,
        gained,
        np.sign(gained) * (0.50 + 0.45 * np.tanh((mag - 0.50) / 0.45)),
    )

    apply_fades_and_save_pcm16(out_path, limited, TARGET_SR, fade_in_ms=1.5, fade_out_ms=60.0, target_peak=0.98)


def main() -> None:
    script_dir = os.path.dirname(os.path.abspath(__file__))
    mod_root = os.path.abspath(os.path.join(script_dir, "..", ".."))
    sounds_dir = os.path.join(mod_root, "ModuleSounds")

    eject_out = os.path.join(sounds_dir, "ed_shotgun_eject.wav")
    fire_out = os.path.join(sounds_dir, "ed_shotgun_fire.wav")

    with tempfile.TemporaryDirectory() as tmpdir:
        raw_eject = os.path.join(tmpdir, "raw_eject.wav")
        raw_fire = os.path.join(tmpdir, "raw_fire.wav")

        print("Downloading shotguncock_0.wav (OpenGameArt CC0)...")
        download_file(EJECT_URL, raw_eject)
        print("Downloading Benelli Nova O_21P.wav (Free Firearm Sound Library CC0)...")
        download_file(FIRE_URL, raw_fire)

        process_eject(raw_eject, eject_out)
        print(f"Saved: {eject_out}")
        process_fire(raw_fire, fire_out)
        print(f"Saved: {fire_out}")


if __name__ == "__main__":
    main()
