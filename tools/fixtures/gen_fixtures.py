"""Generates deterministic audio fixtures for Samaia tests.

Signal: silence with 20 ms 1 kHz tone bursts starting exactly at MARKERS seconds,
plus a -40 dBFS 220 Hz bed so lossy encoders never emit digital silence.
Tests seek to a time and measure where the next burst onset appears in decoded PCM.

Usage: python gen_fixtures.py <out_dir>
AAC/M4A and WMA are produced separately by gen_mf_fixtures.cs (Media Foundation).
"""
import sys, os
import numpy as np
import soundfile as sf

MARKERS = [1.0, 3.0, 5.0]
DURATION = 6.0


def signal(rate: int, channels: int) -> np.ndarray:
    n = int(DURATION * rate)
    t = np.arange(n) / rate
    x = 0.01 * np.sin(2 * np.pi * 220 * t)
    burst = int(0.020 * rate)
    for m in MARKERS:
        s = int(round(m * rate))
        x[s:s + burst] += 0.8 * np.sin(2 * np.pi * 1000 * np.arange(burst) / rate)
    return np.repeat(x[:, None], channels, axis=1).astype(np.float32)


def main(out: str) -> None:
    os.makedirs(out, exist_ok=True)
    s44 = signal(44100, 2)
    s48 = signal(48000, 2)
    sf.write(f"{out}/tone_pcm16.wav", s44, 44100, subtype="PCM_16")
    sf.write(f"{out}/tone_float32.wav", s44, 44100, subtype="FLOAT")
    sf.write(f"{out}/tone_mono_22k.wav", signal(22050, 1), 22050, subtype="PCM_16")
    sf.write(f"{out}/tone.flac", s44, 44100, format="FLAC", subtype="PCM_16")
    sf.write(f"{out}/tone_vorbis.ogg", s44, 44100, format="OGG", subtype="VORBIS")
    sf.write(f"{out}/tone.opus", s48, 48000, format="OGG", subtype="OPUS")
    sf.write(f"{out}/tone.mp3", s44, 44100, format="MP3", subtype="MPEG_LAYER_III")
    # Opus inside a .ogg name: decoder must be chosen by content, not extension.
    sf.write(f"{out}/opus_named.ogg", s48, 48000, format="OGG", subtype="OPUS")
    # WAV bytes behind an .mp3 extension.
    sf.write(f"{out}/wav_named.mp3", s44, 44100, format="WAV", subtype="PCM_16")
    # Truncated FLAC and random garbage.
    data = open(f"{out}/tone.flac", "rb").read()
    open(f"{out}/truncated.flac", "wb").write(data[: len(data) // 3])
    open(f"{out}/garbage.mp3", "wb").write(np.random.default_rng(1).bytes(4096))
    open(f"{out}/empty.wav", "wb").close()


if __name__ == "__main__":
    main(sys.argv[1])
