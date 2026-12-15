# Z18 – Zvukový editor

Školní projekt v C# (WPF, .NET 10) pro Windows: editor zvuku, beatové studio, DJ stůl a oddělení skladby na jednotlivé nástroje pomocí lokální AI.

Aplikace nepoužívá žádné online služby ani API. Vše, co potřebuje (FFmpeg, Python, PyTorch a model Demucs), je přibalené přímo v EXE a běží jen na tomto počítači.

## Stažení

Jeden soubor z [GitHub Releases](https://github.com/kupecj25/Zvukov-editor/releases/latest):

- `Z18-Studio-win-x64.exe` – běžné Intel/AMD počítače
- `Z18-Studio-win-arm64.exe` – Windows na ARM (AI část běží v x64 emulaci Windows)

Instalace ani .NET nejsou potřeba. Při prvním importu MP3 nebo oddělení nástrojů se aplikace zeptá na souhlas a pak rozbalí lokální nástroje do `%LOCALAPPDATA%\Z18.Studio\engine` (asi 1 GB). Smazat je lze v Nastavení. EXE nejsou digitálně podepsané.

## Funkce

- **Editor:** knihovna více nahrávek v projektu, import MP3/WAV/FLAC/M4A/OGG, průběh zvuku s výběrem tažením myši, přehrávání celé skladby i výběru, posuvník pozice, ořez, smazání výběru, hlasitost, náběh, doznívání, obrácení, normalizace, historie úprav pro každou nahrávku. Export WAV nebo MP3. Stereo 44,1 kHz.
- **Oddělení nástrojů:** Demucs `htdemucs_6s` rozdělí skladbu na hlas, bicí, basu, kytaru, piano a ostatní. Každou stopu lze přehrát samostatně, ztlumit nebo zesílit, poslat do editoru, uložit zvlášť, nebo vyrenderovat upravený mix (WAV/MP3).
- **Beat studio:** kopák, virbl, hi-hat, basa, kytara a syntezátor, 16 kroků v taktu, hlasitost a tón každého nástroje, tempo 40–240 BPM, 1–32 taktů, přehrávání dokola se zvýrazněním kroku. Render WAV/MP3, přenos do editoru, uložení vzoru `.z18beat`.
- **DJ stůl:** dva decky s posuvníkem pozice, přehrávání/pauza, návrat na začátek, opakování, crossfader a šest padů. Vše ovladatelné klávesami.
- **Ukázky a nápověda:** ukázkové skladby pro editor, decky i oddělení nástrojů (bez vlastního souboru), stránka Nápověda s postupem pro začátečníky, průběh skladby na každém decku.
- **Nastavení kláves:** 13 akcí (decky, cue, pady, crossfader, stop). Klikněte do pole a stiskněte novou klávesu.
- **Vzhled:** tmavý a světlý režim, menu nahoře nebo vlevo, velikost rozhraní.
- **Vlastní rozložení:** tlačítko „Vlastní rozložení“ promění stránky na okna, která lze přesouvat, měnit jejich velikost a skrývat. Rozložení se uloží a obnoví při dalším spuštění.
- **Projekty:** soubor `.z18` uloží všechny nahrávky v projektu i beat.

## Sestavení ze zdrojového kódu

Vyžaduje Windows 10/11 a .NET 10 SDK.

```powershell
.\build-engine.ps1                      # jen jednou, na Windows x64 s Pythonem 3.11+ a VS 2026 (C++ redistributable)
.\build.ps1 -Runtime win-x64            # nebo win-arm64
& "$env:TEMP\Z18-build\single\win-x64\Z18.Studio.exe"
```

`build-engine.ps1` stáhne přesně dané verze balíčků (ověřené SHA-256 v `engine/artifacts.json`), sestaví lokální AI balíček do `engine/payload/` (není v gitu) a otestuje oddělení s vypnutou sítí. `build.ps1` pak balíček připojí na konec EXE. `build.ps1 -NoEngine` sestaví EXE bez AI a MP3 (WAV funguje). Při vývoji lze ukázat na rozbalený balíček parametrem `--engine-dir <složka>` nebo proměnnou `Z18_ENGINE_DIR`.

## Kontroly

```powershell
.\build.ps1 -Check
```

Ověřuje WAV, ořez, fades, reverse, normalizaci, délku beatu, mix a odmítnutí chybného výběru. `engine/verify.py` (spouští ho build-engine) testuje skutečné oddělení na 6 stop bez přístupu k síti a MP3 kódování přes FFmpeg.

## Struktura

- `Studio.Core/AudioClip.cs` – PCM načítání/zápis, úpravy, mix a syntéza beatů bez knihoven třetích stran.
- `Studio.Core/StudioProject.cs` – ukládání a načítání projektů `.z18`.
- `Studio/MainWindow.xaml(.cs)` – rozhraní a jednotlivé nástroje.
- `Studio/MainWindow.Features.cs` – knihovna nahrávek, projekty, přehrávání, vlastní rozložení.
- `Studio/LocalEngine.cs` – ověření a rozbalení lokálního balíčku připojeného k EXE.
- `Studio/AudioFiles.cs` – spouštění FFmpeg/Pythonu bez shellu, import a export.
- `engine/` – sestavení a test lokálního AI balíčku, `AUDIT.md` popisuje kontrolu cizího kódu.

## Poděkování a licence

Oddělení nástrojů používá [Demucs](https://github.com/facebookresearch/demucs) (Meta AI Research, Alexandre Défossez a kol., licence MIT) a model Hybrid Transformer Demucs `htdemucs_6s` – Rouard, Massa, Défossez: *Hybrid Transformers for Music Source Separation*, ICASSP 2023.

Dále PyTorch a torchaudio (BSD-3), Python (PSF), FFmpeg (GPL v3, build gyan.dev, zdrojový kód na ffmpeg.org/releases), NumPy, soundfile/libsndfile, lameenc a další balíčky uvedené v `engine/artifacts.json`. Plné texty licencí jsou ve složce `notices` lokálního balíčku. Stejné poděkování je v aplikaci na stránce „O aplikaci“.

Vlastní kód projektu je pod licencí v souboru `LICENSE`.
