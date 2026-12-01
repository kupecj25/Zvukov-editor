import array
import hashlib
import math
from pathlib import Path
import random
import subprocess
import sys
import time
import wave


RATE = 44100
STEMS = {"vocals", "drums", "bass", "guitar", "piano", "other"}
BLOCK = """
import runpy, socket, sys
attempts = []
def denied(*args, **kwargs):
    attempts.append(1)
    raise PermissionError("test blocked network")
socket.socket.connect = socket.socket.connect_ex = denied
socket.socket.sendto = socket.getaddrinfo = socket.create_connection = denied
sys.argv = sys.argv[1:]
try:
    runpy.run_path(sys.argv[0], run_name="__main__")
finally:
    if attempts:
        raise RuntimeError("separation attempted networking")
"""


def fixture(path, silent):
    frames = array.array("h")
    rng = random.Random(18)
    for i in range(RATE * 4):
        t = i / RATE
        beat = t % 0.5
        note = (220, 261.63, 329.63, 293.66)[int(t * 2) % 4]
        bass = math.sin(math.tau * note / 4 * t) * 0.3
        kick = math.exp(-beat * 22) * math.sin(math.tau * (52 * t + 0.8 * (1 - math.exp(-beat * 32))))
        hat = rng.uniform(-0.2, 0.2) * math.exp(-(t % 0.25) * 45)
        for side in (0, 1):
            chord = sum(math.sin(math.tau * t * note * ratio + side * 0.3) for ratio in (1, 1.25, 1.5))
            sample = 0.15 * chord * math.exp(-beat * 3) + bass + 0.2 * kick + hat * (1 - 0.4 * side)
            frames.append(0 if silent else round(27000 * sample))
    with wave.open(str(path), "wb") as w:
        w.setparams((2, 2, RATE, 0, "NONE", "not compressed"))
        w.writeframes(frames.tobytes())


def check(stage, work):
    python = stage / "python/python.exe"
    for silent in (False, True):
        name = "silence" if silent else "music"
        mix = work / f"{name} mix.wav"
        output = work / f"{name} stems"
        fixture(mix, silent)
        args = ["separate.py", "--input", str(mix), "--output", str(output)]
        prefix = [] if silent else ["-c", BLOCK]
        start = time.monotonic()
        subprocess.run([python, "-u", *prefix, *args], cwd=stage, check=True)
        elapsed = time.monotonic() - start
        if {p.name for p in output.iterdir()} != {s + ".wav" for s in STEMS}:
            raise RuntimeError("Incorrect output set")
        fingerprints = set()
        for stem in sorted(STEMS):
            with wave.open(str(output / f"{stem}.wav"), "rb") as w:
                if (w.getnchannels(), w.getframerate(), w.getsampwidth(), w.getnframes(), w.getcomptype()) != (2, RATE, 2, 4 * RATE, "NONE"):
                    raise RuntimeError("Incorrect format or duration")
                pcm = w.readframes(w.getnframes())
            if len(pcm) != 4 * RATE * 4:
                raise RuntimeError("Truncated WAV")
            samples = array.array("h", pcm)
            rms = math.sqrt(sum(x * x for x in samples) / len(samples)) / 32768
            if not math.isfinite(rms) or (rms == 0) != silent:
                raise RuntimeError(f"Incorrect signal in {stem}")
            print(f"{name} {stem}: RMS {rms:.7f}")
            fingerprints.add(hashlib.sha256(pcm).digest())
        if not silent and len(fingerprints) != 6:
            raise RuntimeError("Duplicate stems")
        print(f"{name}: {elapsed:.2f} seconds", flush=True)
    missing = subprocess.run([python, "-u", "separate.py", "--input", work / "absent.wav", "--output", work / "missing"], cwd=stage)
    if missing.returncode == 0:
        raise RuntimeError("Missing input accepted")
    encoded = work / "music.mp3"
    subprocess.run([stage / "ffmpeg.exe", "-nostdin", "-v", "error", "-y", "-i", work / "music mix.wav", "-c:a", "libmp3lame", encoded], check=True)
    subprocess.run([stage / "ffmpeg.exe", "-nostdin", "-v", "error", "-i", encoded, "-f", "null", "-"], check=True)


if __name__ == "__main__":
    check(Path(sys.argv[1]), Path(sys.argv[2]))
