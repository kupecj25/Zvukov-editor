import argparse
from fractions import Fraction
import hashlib
import os
from pathlib import Path
import sys
import tempfile


ROOT = Path(__file__).resolve().parent
STEMS = ("vocals", "drums", "bass", "guitar", "piano", "other")
MODEL = "5c90dfd2-34c22ccb.th"
MODEL_SHA256 = "34c22ccb381c6f9fdbf324f04e1e2fe21aaaf293f5ded163a162697ff9a02ddd"


def offline(event, args):
    if event.startswith("socket.") or event == "subprocess.Popen":
        raise PermissionError(f"Offline separation blocked {event}")


def separate(input_path, output):
    import numpy as np
    import soundfile as sf
    import torch
    from demucs.apply import apply_model
    from demucs.htdemucs import HTDemucs
    from demucs.repo import LocalRepo

    torch.set_num_threads(min(os.cpu_count() or 1, 8))
    with sf.SoundFile(input_path) as track:
        if track.format not in ("WAV", "WAVEX", "RF64") or track.channels != 2 or track.samplerate != 44100 or not len(track):
            raise ValueError("Expected a nonempty 44100 Hz stereo WAV")
        audio = track.read(dtype="float32")
    if not np.isfinite(audio).all():
        raise ValueError("Input contains non-finite samples")
    mix = torch.from_numpy(audio.T)
    if mix.count_nonzero():
        print("Loading htdemucs_6s", flush=True)
        repo = ROOT / "models"
        with (repo / MODEL).open("rb") as model_file:
            if hashlib.file_digest(model_file, "sha256").hexdigest() != MODEL_SHA256:
                raise ValueError("Model checksum mismatch")
        with torch.serialization.safe_globals([HTDemucs, Fraction]):
            model = LocalRepo(repo).get_model("5c90dfd2")
        if set(model.sources) != set(STEMS) or model.audio_channels != 2 or model.samplerate != 44100:
            raise ValueError("Unexpected model output layout")
        stride = int(0.75 * int(model.segment * model.samplerate))
        total = len(range(0, mix.shape[1], stride))
        completed = 0

        def progress(module, inputs, result):
            nonlocal completed
            completed += 1
            print(f"Separating {completed}/{total}", flush=True)

        model.register_forward_hook(progress)
        reference = mix.mean(0)
        center = reference.mean()
        scale = reference.std(unbiased=False)
        if scale < 1e-8:
            scale = mix.abs().max().clamp_min(1e-8)
        with torch.inference_mode():
            sources = apply_model(model, ((mix - center) / scale)[None], shifts=0, device="cpu")[0]
            sources.mul_(scale).add_(center)
        tracks = dict(zip(model.sources, sources))
    else:
        tracks = dict.fromkeys(STEMS, mix)

    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output) as temp:
        for name in STEMS:
            samples = tracks[name].T.numpy()
            if not np.isfinite(samples).all():
                raise ValueError(f"Model produced non-finite {name} samples")
            sf.write(Path(temp) / f"{name}.wav", samples, 44100, subtype="PCM_16")
        for name in STEMS:
            os.replace(Path(temp) / f"{name}.wav", output / f"{name}.wav")
    print("Completed 6 stems", flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    sys.addaudithook(offline)
    os.environ["TORCH_FORCE_WEIGHTS_ONLY_LOAD"] = "1"
    sys.dont_write_bytecode = True
    try:
        print("Reading audio", flush=True)
        separate(args.input, args.output)
    except Exception as error:
        print(f"Separation failed: {error}", file=sys.stderr, flush=True)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
