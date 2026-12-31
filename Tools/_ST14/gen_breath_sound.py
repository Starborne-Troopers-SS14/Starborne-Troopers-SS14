"""Makes the roar of the spitter's breath, Audio/_ST14/Mobs/Bugs/spitter_breath.ogg: acid under pressure out of a large throat.
It lasts as long as the breath (duration of ST14AcidBreath) and dies away while the stream tears off. Needs ffmpeg.

    python Tools/_ST14/gen_breath_sound.py .
"""
import os
import subprocess
import sys

import numpy as np

RATE = 44100
BREATH = 5.0
TAIL = 0.5
OUT = sys.argv[1] + "/Resources/Audio/_ST14/Mobs/Bugs/spitter_breath.ogg"

random = np.random.default_rng(14)
count = int(RATE * (BREATH + TAIL))
time = np.arange(count) / RATE
pitch = np.fft.rfftfreq(count, 1 / RATE)


def noise(loud):
    """Noise that is as loud at every pitch as the function says"""
    return np.fft.irfft(np.fft.rfft(random.normal(size=count)) * loud(np.maximum(pitch, 1.0)), count)


def even(sound):
    return sound / np.sqrt(np.mean(sound ** 2))


def bell(middle, wide):
    """Loudest at the middle, wide in octaves"""
    return lambda f: np.exp(-0.5 * (np.log2(f / middle) / wide) ** 2)


def sway(low, high, depth):
    """Something that wanders round 1 so many times a second"""
    return np.maximum(0.0, 1 + depth * even(noise(lambda f: ((f > low) & (f < high)) * 1.0)))


# the pressure, the throat it comes out of, and what is felt more than heard
jet = even(noise(bell(1700, 1.0))) * sway(3, 28, 0.2)
throat = even(noise(bell(430, 0.42))) * sway(1.5, 14, 0.3) + 0.7 * even(noise(bell(1050, 0.35))) * sway(1.5, 14, 0.3)
rumble = even(noise(bell(95, 0.5))) * sway(9, 26, 0.45)

# drops of acid that burst
sizzle = np.zeros(count)
for start in np.nonzero(random.random(count) < 110 / RATE)[0]:
    length = min(int(RATE * random.uniform(0.002, 0.009)), count - start)
    sizzle[start:start + length] += random.normal(size=length) * np.exp(-np.arange(length) / (length / 4)) * random.lognormal(0, 0.6)
sizzle = np.fft.irfft(np.fft.rfft(sizzle) * (1 / (1 + (3200 / np.maximum(pitch, 1.0)) ** 4)), count)

sound = 0.75 * jet + throat + 1.15 * rumble + 0.22 * even(sizzle)
# it bursts out, goes on evenly and dies away, the high part of it last
sound *= np.interp(time, [0, 0.05, 0.16, 0.45, BREATH, BREATH + TAIL * 0.4, BREATH + TAIL], [0, 1.35, 1.25, 1.0, 1.0, 0.35, 0])
sound = np.tanh(even(sound) * 0.2 / 0.85) * 0.85

result = subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "s16le", "-ar", str(RATE), "-ac", "1", "-i", "-", "-map_metadata", "-1",
                         "-c:a", "libvorbis", "-q:a", "5", OUT], input=(sound * 32767).astype("<i2").tobytes())
print(OUT, os.path.getsize(OUT) if result.returncode == 0 else "failed")
