import concurrent.futures
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile
import urllib.request
import zipfile


SOURCE = Path(__file__).resolve().parent
CACHE = Path(tempfile.gettempdir()) / "z18-engine-build"
LOCK = json.loads((SOURCE / "artifacts.json").read_text())


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def fetch(item):
    file = CACHE / item["file"]
    if file.exists() and digest(file) == item["sha256"]:
        return
    with tempfile.NamedTemporaryFile(dir=CACHE, delete=False) as target:
        partial = Path(target.name)
    try:
        with urllib.request.urlopen(item["url"], timeout=180) as stream, partial.open("wb") as target:
            shutil.copyfileobj(stream, target)
        if digest(partial) != item["sha256"]:
            raise RuntimeError(f"Incorrect digest for {file.name}")
        os.replace(partial, file)
    finally:
        partial.unlink(missing_ok=True)


def install(item, stage, work):
    file = CACHE / item["file"]
    python = stage / "python"
    site = python / "Lib" / "site-packages"
    name = item["name"]
    notice = stage / "notices" / name
    notice.mkdir(parents=True, exist_ok=True)
    if name == "htdemucs_6s":
        shutil.copyfile(file, stage / "models" / file.name)
    elif file.name.endswith(".tar.gz"):
        with tarfile.open(file) as archive:
            archive.extractall(work, filter="data")
        src = work / file.name.removesuffix(".tar.gz")
        package = {"antlr4-python3-runtime": "src/antlr4", "dora-search": "dora"}.get(name, name)
        shutil.copytree(src / package, site / Path(package).name)
        for path in [*src.glob("LICENSE*"), src / "PKG-INFO"]:
            shutil.copyfile(path, notice / path.name)
        if name == "demucs":
            shutil.copyfile(src / "demucs/remote/htdemucs_6s.yaml", stage / "models/htdemucs_6s.yaml")
    elif name == "ANTLR license":
        shutil.copyfile(file, notice / "LICENSE.txt")
    else:
        with zipfile.ZipFile(file) as archive:
            if name == "CPython":
                archive.extractall(python)
                return
            for entry in archive.infolist():
                path = Path(entry.filename)
                if entry.is_dir():
                    continue
                if name == "FFmpeg":
                    if path.name not in ("ffmpeg.exe", "LICENSE", "README.txt"):
                        continue
                    dest = (stage if path.name == "ffmpeg.exe" else notice) / path.name
                else:
                    if name == "torch" and (path.suffix == ".lib" or entry.filename.startswith(("torch/include/", "torch/bin/"))):
                        continue
                    if path.parts[0].endswith(".data") and path.parts[1] in ("platlib", "purelib"):
                        path = Path(*path.parts[2:])
                    dest = site / path
                dest.parent.mkdir(parents=True, exist_ok=True)
                with archive.open(entry) as src, dest.open("wb") as out:
                    shutil.copyfileobj(src, out)


def build():
    CACHE.mkdir(exist_ok=True)
    with concurrent.futures.ThreadPoolExecutor(5) as pool:
        list(pool.map(fetch, LOCK))
    with tempfile.TemporaryDirectory(prefix="z18-", dir=CACHE) as folder:
        work = Path(folder)
        stage = work / "runtime"
        (stage / "models").mkdir(parents=True)
        for item in LOCK:
            install(item, stage, work)
        python = stage / "python"
        (python / "python311._pth").write_text("python311.zip\n.\nLib/site-packages\n", encoding="ascii")
        vs = Path(os.environ["ProgramFiles"]) / "Microsoft Visual Studio/18/Community"
        crt = vs / "VC/Redist/MSVC/14.51.36231/x64/Microsoft.VC145.CRT"
        for dll in crt.glob("*.dll"):
            shutil.copyfile(dll, python / dll.name)
        if not (python / "msvcp140.dll").exists():
            raise RuntimeError(f"Missing desktop x64 redistributables in {crt}")
        notices = stage / "notices/Microsoft-CRT"
        notices.mkdir()
        for name in ("Redist.txt", "ThirdPartyNotices.txt"):
            shutil.copyfile(vs / "Licenses/1033" / name, notices / name)
        for name in ("AUDIT.md", "artifacts.json", "separate.py"):
            shutil.copyfile(SOURCE / name, stage / name)
        archive = work / "engine.zip"
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=5) as z:
            for file in sorted(stage.rglob("*")):
                if file.is_file():
                    z.write(file, file.relative_to(stage))
        extracted = work / "Extracted engine"
        with zipfile.ZipFile(archive) as z:
            z.extractall(extracted)
        subprocess.run([sys.executable, "-B", SOURCE / "verify.py", extracted, work], check=True)
        manifest = {"file": "engine.zip", "sha256": digest(archive), "size": archive.stat().st_size,
                    "model": "htdemucs_6s", "model_sha256": next(i["sha256"] for i in LOCK if i["name"] == "htdemucs_6s"),
                    "platform": "win-x64", "python": "3.11.9", "torch": "2.8.0+cpu", "demucs": "4.0.1",
                    "ffmpeg": "9.0.2", "sample_rate": 44100, "stems": ["vocals", "drums", "bass", "guitar", "piano", "other"]}
        payload = SOURCE / "payload"
        payload.mkdir(exist_ok=True)
        pending = payload / "engine.zip.partial"
        shutil.copyfile(archive, pending)
        if digest(pending) != manifest["sha256"]:
            raise RuntimeError("Payload copy failed verification")
        os.replace(pending, payload / "engine.zip")
        pending_manifest = payload / "manifest.json.partial"
        pending_manifest.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
        os.replace(pending_manifest, payload / "manifest.json")
        print(json.dumps(manifest), flush=True)


if __name__ == "__main__":
    build()
