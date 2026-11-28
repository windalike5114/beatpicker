"""Render an optional, original collection of percussion one-shots. Standard library only."""
import io
import math
import random
import struct
import sys
import wave
import zipfile

RATE = 22050
FAMILIES = [
    ("Snare", 56, "Alloy"), ("Kick", 8, "Sub"), ("Clap", 8, "Palm"),
    ("Closed Hat", 8, "Tick"), ("Open Hat", 8, "Air"),
    ("Tom", 8, "Shell"), ("Rim", 8, "Stick"), ("Cymbal", 8, "Brass")
]


def render(kind, index):
    rng = random.Random(19073 + index * 7 + sum(map(ord, kind)))
    brightness = (index % 7) / 6
    tail = (index // 7) / 7 if kind == "Snare" else index / 8
    decay = 0.023 + 0.084 * tail
    if kind in ("Open Hat", "Cymbal"):
        decay += 0.09
    if kind == "Closed Hat":
        decay *= 0.32
    body_hz = (150 if kind == "Tom" else 180) + 14 * (index % 5)
    samples = bytearray()
    prev = low = phase = 0.
    for frame in range(int(RATE * decay * 7) + 1):
        t = frame / RATE
        noise = rng.uniform(-1, 1)
        low += (0.07 + 0.83 * brightness) * (noise - low)
        env = math.exp(-t / decay)
        skin = math.sin(2 * math.pi * body_hz * t + 1.8 * (1 - math.exp(-t * 65)))
        if kind == "Kick":
            phase += 2 * math.pi * (45 + 75 * math.exp(-t * 33) + index) / RATE
            signal = math.sin(phase) * env + 0.14 * noise * math.exp(-t * 140)
        elif kind in ("Closed Hat", "Open Hat", "Cymbal"):
            metal = sum(math.sin(2 * math.pi * f * t) for f in (2383, 3361, 4597)) / 3
            signal = ((noise - prev) * 0.43 + metal * .31) * env
        elif kind == "Clap":
            bursts = sum(math.exp(-(t - x) * 310) for x in (0, .011, .023) if t >= x)
            signal = low * (.5 * env + .65 * bursts)
        elif kind == "Rim":
            signal = (.65 * math.sin(2 * math.pi * 780 * t) + .25 * skin) * math.exp(-t / (.009 + .018 * tail))
        elif kind == "Tom":
            signal = .9 * skin * env + .16 * low * math.exp(-t * 90)
        else:
            signal = .86 * low * env + (.26 + .06 * (index % 3)) * skin * math.exp(-t / (decay * .55))
        prev = noise
        start = min(1, (frame + 1) / 10)
        samples.extend(struct.pack("<h", round(26500 * start * math.tanh(signal * 1.4))))
    out = io.BytesIO()
    with wave.open(out, "wb") as audio:
        audio.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        audio.writeframes(samples)
    return out.getvalue()


if __name__ == "__main__":
    with zipfile.ZipFile(sys.argv[1], "w", zipfile.ZIP_DEFLATED) as pack:
        for family, count, name in FAMILIES:
            for n in range(count):
                pack.writestr(f"{family}/{name}_{family.replace(' ', '')}_{n + 1:02}.wav", render(family, n))

