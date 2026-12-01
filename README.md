## Download / Release

Download one standalone EXE from [GitHub Releases](https://github.com/kupecj25/Zvukov-editor/releases/latest): `Z18-Studio-win-x64.exe` for normal Intel/AMD Windows PCs, or `Z18-Studio-win-arm64.exe` for Windows ARM. No .NET installation is needed. Native runtime files extract automatically to a temporary directory on first launch. FFmpeg for MP3 import and Python/Demucs for AI separation remain optional external dependencies configured in Settings. The executables are not code-signed.

# Z18 – Zvukový editor

Školní projekt v C# pro Windows: editor zvuku, beatové studio, DJ stůl a rozhraní pro oddělování nástrojů pomocí Demucs.

## Build from source

Vyžaduje Windows 10/11 a .NET 10 SDK. V kořeni projektu spusťte:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Runtime win-x64
& "$env:TEMP\Z18-build\single\win-x64\Z18.Studio.exe"
```

Na počítači s ARM procesorem použijte `-Runtime win-arm64`. Publikovany EXE obsahuje aplikaci i .NET runtime. Staci prenest jediny soubor EXE; SDK ani instalace .NET nejsou potreba. Výstupy sestavení jsou v `%TEMP%\Z18-build`, nikoli ve zdrojovém repozitáři.

Pro rychlé spuštění během vývoje:

```powershell
dotnet run --project Studio --artifacts-path "$env:TEMP\Z18-build"
```

## Funkce

- **Editor:** import, náhled průběhu, přehrávání, ořez výběru v sekundách, hlasitost, náběh, doznívání, obrácení, normalizace, vrácení úpravy a obnova originálu. Export do PCM WAV.
- **Beat studio:** šest syntetických nástrojů, šestnáct kroků v taktu, tempo 40–240 BPM, délka 1–32 taktů. Export WAV, přenos do editoru a uložení/načtení vzoru `.z18beat`.
- **DJ:** dva nezávislé decky, přehrávání/pauza, návrat na začátek, opakování, crossfader s konstantním výkonem a šest zvukových padů. Výchozí klávesy Q/W přehrávají decky, A/S vrací na začátek, 1–6 spouští pady. Zkratky platí pouze na DJ záložce mimo textová pole.
- **Oddělování nástrojů:** externí Demucs model `htdemucs_6s`, ovládání hlasitosti jednotlivých stop, mix a WAV export. Operaci lze zrušit.
- **Nastavení:** světlý/tmavý režim, navigace nahoře/vlevo, měřítko rozhraní a vlastní DJ klávesy. Nastavení uložte tlačítkem; soubor je v `%LOCALAPPDATA%\Z18.Studio\settings.json`.

## MP3 a další formáty

Přímý import mono PCM WAV 44,1 kHz / 16 bit nevyžaduje další program. MP3, stereo WAV a ostatní formáty vyžadují [FFmpeg](https://ffmpeg.org/download.html). Nainstalujte jej a v Nastavení vyplňte `ffmpeg` (pokud je v PATH) nebo plnou cestu k `ffmpeg.exe`.

Zpracování probíhá lokálně. Editor převádí vstup na **mono 44,1 kHz**. Původní soubor nemění; při exportu vybíráte cílový soubor. Zvuk je v paměti, takže projekt je vhodný především pro krátké skladby, nikoli několikahodinové nahrávky. Vyšší zesílení může zvuk oříznout na hranici amplitudy. Exportovaný mix se automaticky normalizuje na 95 %.

## Volitelné AI oddělování

Demucs není součástí programu ani automatickou instalací. Potřebuje samostatný Python s PyTorch, volné místo na model a při prvním spuštění internet. Doporučený výchozí postup na Windows x64 s Pythonem 3.11:

```powershell
py -3.11 -m venv "$env:LOCALAPPDATA\Z18-demucs"
& "$env:LOCALAPPDATA\Z18-demucs\Scripts\python.exe" -m pip install "torch==2.5.1" "torchaudio==2.5.1" "demucs==4.0.1" "numpy<2"
```

V nastavení aplikace nastavte skutečnou cestu k tomuto `python.exe`. FFmpeg musí být dostupný i tomuto Python prostředí. Na Windows ARM může být potřeba x64 Python pod emulací; tento postup zatím nebyl ověřen. Instalace závislostí a stažení modelu mohou zabrat několik GB.

[Dokumentace Demucs](https://github.com/facebookresearch/demucs) popisuje modely, závislosti a omezení kvality. Repozitář původního Demucs je archivovaný. Kytara a piano se nemusí oddělit čistě; nejde o získání původních studiových stop. Aplikace běží na CPU, takže zpracování nemusí být v reálném čase.

## Kontroly

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Check
dotnet run --project Studio.Checks --artifacts-path "$env:TEMP\Z18-build" -- --integration
```

První příkaz ověřuje WAV, ořez, fades, reverse, normalizaci, délku beatu, mix a odmítnutí chybného výběru. Druhý navíc vyžaduje FFmpeg v PATH a testuje skutečnou MP3 konverzi/import, hlášení chyby externího procesu a jeho zrušení.

Skutečné oddělení skladby modelem Demucs zatím nebylo otestováno. V tomto repozitáři nejsou žádné naučené modely ani cizí zvukové samply.

## Struktura

- `Studio.Core/AudioClip.cs`: PCM načítání/zápis, úpravy, mix a syntéza beatů; bez knihoven třetích stran.
- `Studio/MainWindow.xaml`: české WPF rozhraní a styly.
- `Studio/MainWindow.xaml.cs`: ovládání jednotlivých nástrojů a přehrávání přes Windows MediaPlayer.
- `Studio/AudioFiles.cs`: volání FFmpeg/Demucs bez shellové interpretace argumentů a ukládání nastavení.
- `Studio.Checks`: spustitelné kontroly audio jádra a integrace.

## Rozsah první verze

Nejde o plnohodnotnou DAW: chybí vícestopá časová osa, VST pluginy, nahrávání mikrofonu, MP3 export a záznam živého DJ setu. Rozložení se upravuje umístěním menu a měřítkem, panely nelze libovolně dokovat. Ukládají se beatové vzory a nastavení; editor exportuje hotový zvuk. Přehrávání beatu není průběžně synchronizováno se zvýrazňováním kroků.

## Git

Commity používají standardní zprávy `feat:`, `fix:`, `docs:` a `chore:`. Výstupy, uživatelská nastavení a importované skladby nepatří do repozitáře. Projekt zachovává původní licenci v souboru `LICENSE`.

## Overeni sestaveni

Na Windows byly uspesne publikovany samostatne verze win-x64 a win-arm64. Proslo 10 kontrol vcetne skutecneho MP3 importu, chyb FFmpeg a zruseni procesu. Na desktopu bylo overeno otevreni okna, prenos beatu do editoru, waveform, normalizace, svetly rezim a leva navigace. Desktop nemel dostupny vystup pro MediaPlayer (0xC00D11BA), proto poslech a soubezny zvuk DJ decku zustavaji k rucnimu overeni na PC se zvukovym vystupem.
