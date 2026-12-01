# Audit of the local separation engine

All third-party files are downloaded only while building, from the URLs listed in artifacts.json, and every file is checked against its pinned SHA-256 before use.

- Demucs 4.0.1 (MIT, Meta Platforms / Alexandre Defossez) source was read before packaging. Only demucs, dora, julius, openunmix, omegaconf, antlr4, treetable and submitit sources are copied; no setup scripts are executed.
- The htdemucs_6s checkpoint 5c90dfd2-34c22ccb.th matches the hash published by Meta. It is loaded with PyTorch weights-only loading and only the HTDemucs and Fraction types are allowed.
- separate.py installs a Python audit hook that blocks any socket or subprocess use during separation, so no audio leaves the computer.
- verify.py runs a full separation with networking disabled and fails if any connection is attempted.
- CPython 3.11.9 embeddable, PyTorch 2.8.0 CPU and torchaudio come from python.org and download.pytorch.org official builds.
- FFmpeg 9.0.2 essentials build comes from gyan.dev, the build linked from ffmpeg.org for Windows.
- License notices of every component are in the notices folder of the engine.
