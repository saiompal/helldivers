"""Create original, restrained sci-fi countdown audio. Uses only Python's standard library."""

from pathlib import Path
import math
import random
import struct
import wave


RATE = 44100
DESTINATION = Path(__file__).resolve().parents[1] / "Assets" / "Audio" / "FX"


def filtered_noise(length, seed, low_hz, high_hz):
    rng = random.Random(seed)
    low = high = 0.0
    a_low = 1 - math.exp(-2 * math.pi * low_hz / RATE)
    a_high = 1 - math.exp(-2 * math.pi * high_hz / RATE)
    result = []
    for _ in range(length):
        noise = rng.uniform(-1, 1)
        low += a_low * (noise - low)
        high += a_high * (noise - high)
        result.append(high - low)
    return result


def normalize(samples, peak):
    gain = peak / max(max(abs(x) for x in samples), 1e-9)
    return [x * gain for x in samples]


def tick():
    duration = .29
    count = round(duration * RATE)
    texture = filtered_noise(count, 526, 650, 2800)
    result = []
    for i, noise in enumerate(texture):
        t = i / RATE
        attack = 1 - math.exp(-t / .004)
        release = min(1, (duration - t) / .045)
        body = (.60 * math.sin(2 * math.pi * 196 * t)
                + .09 * math.sin(2 * math.pi * 392 * t)) * math.exp(-t / .047)
        contact = (.075 * math.sin(2 * math.pi * 823 * t)
                   + .035 * math.sin(2 * math.pi * 1319 * t)) * math.exp(-t / .015)
        texture_layer = noise * (.36 * math.exp(-t / .012) + .04 * math.exp(-t / .05))
        result.append((body + contact + texture_layer) * attack * release)
    return normalize(result, .68)


def write_wav(name, mono):
    # Very quiet, short room reflections give the otherwise centred cue depth.
    left_delay, right_delay = round(.013 * RATE), round(.019 * RATE)
    frames = bytearray()
    for i, dry in enumerate(mono):
        left = dry + (mono[i - left_delay] * .055 if i >= left_delay else 0)
        right = dry + (mono[i - right_delay] * .045 if i >= right_delay else 0)
        for value in (left, right):
            frames.extend(struct.pack("<h", round(max(-1, min(1, value)) * 32767)))
    path = DESTINATION / name
    with wave.open(str(path), "wb") as output:
        output.setparams((2, 2, RATE, 0, "NONE", "not compressed"))
        output.writeframes(frames)
    print(f"Created {path.name}: {len(mono) / RATE:.2f}s, {path.stat().st_size:,} bytes")


def main():
    DESTINATION.mkdir(parents=True, exist_ok=True)
    pulse = tick()
    preview = [0.0] * round(3.1 * RATE)
    for start, clip, gain in ((.25, pulse, .82), (1.25, pulse, .9),
                              (2.25, pulse, 1)):
        offset = round(start * RATE)
        for i, value in enumerate(clip):
            preview[offset + i] += value * gain
    write_wav("Countdown_Tick.wav", pulse)
    write_wav("Countdown_Preview.wav", preview)


if __name__ == "__main__":
    main()
