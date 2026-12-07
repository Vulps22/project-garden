"""Synthesises the rain cloud's sounds (docs/rain-cloud.md) as mono 44.1 kHz WAVs beside this script.

- thunder.wav  4 s  a lightning strike close by: a sharp crack, then a rolling rumble that dies away.
Run: python3 rain_cloud_sounds.py   (needs numpy and scipy)
"""
import os

import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt

RATE = 44100
OUT = os.path.dirname(os.path.abspath(__file__))
rng = np.random.default_rng(29)


def band(x, low, high, order=4):
    return sosfilt(butter(order, [low, high], btype="band", fs=RATE, output="sos"), x)


def lowpass(x, cutoff, order=4):
    return sosfilt(butter(order, cutoff, btype="low", fs=RATE, output="sos"), x)


def save(name, x):
    x = x / np.max(np.abs(x)) * 0.9
    wavfile.write(os.path.join(OUT, name), RATE, (x * 32767).astype(np.int16))


def thunder(seconds=4.0):
    n = int(seconds * RATE)
    t = np.arange(n) / RATE
    crack = band(rng.standard_normal(n), 1200, 9000) * np.exp(-t / 0.05)
    crack += band(rng.standard_normal(n), 200, 2500) * np.exp(-t / 0.18) * 0.8
    roll = lowpass(np.cumsum(rng.standard_normal(n)), 140)
    roll -= lowpass(roll, 12, 2)
    roll /= np.max(np.abs(roll))
    swell = 1 + 0.6 * np.sin(2 * np.pi * 1.3 * t + 1) * np.sin(2 * np.pi * 0.4 * t)
    roll *= np.clip(t / 0.08, 0, 1) * np.exp(-t / 1.2) * swell
    return crack * 1.2 + roll


save("thunder.wav", thunder())
print("rain cloud sounds written")
