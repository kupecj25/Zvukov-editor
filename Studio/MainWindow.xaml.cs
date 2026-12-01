using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using Z18.Core;

namespace Z18.Studio;

public partial class MainWindow : Window
{
    readonly string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Z18-" + Guid.NewGuid());
    readonly string settingsPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Z18.Studio", "settings.json");
    readonly MediaPlayer player = new(), deckA = new(), deckB = new();
    readonly List<MediaPlayer> padPlayers = [];
    readonly List<string> padPaths = [];
    readonly ToggleButton[,] cells = new ToggleButton[6, 16];
    readonly List<(AudioClip Clip, Slider Gain)> stems = [];
    readonly List<TextBox> keyBoxes = [];
    readonly string[] actions = ["Deck A play", "Deck B play", "Deck A cue", "Deck B cue", "Kopák", "Virbl", "Hi-hat", "Basa", "Kytara", "Syntezátor"];
    Preferences preferences = new();
    AudioClip? clip, original;
    readonly Stack<AudioClip> history = new();
    CancellationTokenSource? separation;
    bool ready, aPlaying, bPlaying, aLoaded, bLoaded, busy;
    string clipName = "Zvuk";
    string? previewPath;

    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(temp);
        try { if (File.Exists(settingsPath)) preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(settingsPath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException) { Status.Text = "Nastavení se nepodarilo nacíst; používám výchozí hodnoty."; }
        if (preferences.Keys == null || preferences.Keys.Length != actions.Length) preferences.Keys = new Preferences().Keys;
        Ffmpeg.Text = preferences.Ffmpeg; Python.Text = preferences.Python;
        LightMode.IsChecked = preferences.Light; SideMenu.IsChecked = preferences.SideMenu; UiScale.Value = Math.Clamp(preferences.Scale, .85, 1.2);
        for (int i = 0; i < actions.Length; i++)
        {
            var panel = new StackPanel { Width = 145 };
            panel.Children.Add(new TextBlock { Text = actions[i] });
            var box = new TextBox { Text = preferences.Keys[i] }; keyBoxes.Add(box); panel.Children.Add(box); KeySettings.Children.Add(panel);
        }
        Sequencer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        for (int col = 0; col < 16; col++) Sequencer.ColumnDefinitions.Add(new ColumnDefinition());
        for (int row = 0; row < 7; row++) Sequencer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        for (int col = 0; col < 16; col++)
        {
            var label = new TextBlock { Text = (col + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(label, col + 1); Sequencer.Children.Add(label);
        }
        for (int row = 0; row < 6; row++)
        {
            var label = new TextBlock { Text = BeatPattern.Names[row], VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row + 1); Sequencer.Children.Add(label);
            for (int col = 0; col < 16; col++)
            {
                var cell = new ToggleButton { Margin = new Thickness(3), Content = "", Background = new SolidColorBrush(col % 4 == 0 ? Color.FromRgb(90, 110, 140) : Color.FromRgb(50, 65, 85)) };
                cell.Checked += (_, _) => cell.Background = Brushes.DodgerBlue;
                cell.Unchecked += (_, _) => cell.Background = new SolidColorBrush(Color.FromRgb(50, 65, 85));
                cell.ToolTip = $"{BeatPattern.Names[row]}, krok {col + 1}";
                Grid.SetRow(cell, row + 1); Grid.SetColumn(cell, col + 1); Sequencer.Children.Add(cell); cells[row, col] = cell;
            }
            int instrument = row;
            var pad = new Button { Content = BeatPattern.Names[row] }; pad.Click += (_, _) => Guard(() => PlayPad(instrument)); Pads.Children.Add(pad);
            var sound = BeatPattern.Synthesize(row); string path = System.IO.Path.Combine(temp, $"pad-{row}.wav"); sound.WriteWave(path);
            var media = new MediaPlayer(); padPaths.Add(path); padPlayers.Add(media);
        }
        cells[0, 0].IsChecked = cells[0, 8].IsChecked = cells[1, 4].IsChecked = cells[1, 12].IsChecked = true;
        for (int i = 0; i < 16; i += 2) cells[2, i].IsChecked = true;
        deckA.MediaEnded += (_, _) => DeckEnded(deckA, true);
        deckB.MediaEnded += (_, _) => DeckEnded(deckB, false);
        foreach (var media in new[] { player, deckA, deckB }.Concat(padPlayers)) media.MediaFailed += (_, e) => Status.Text = "Nelze přehrát zvuk. Zkontrolujte výstupní zvukové zařízení Windows. Podrobnosti: " + e.ErrorException.Message;
        Closed += (_, _) => { separation?.Cancel(); player.Close(); deckA.Close(); deckB.Close(); foreach (var p in padPlayers) p.Close(); try { Directory.Delete(temp, true); } catch (IOException) { } };
        ready = true; ApplyTheme(); ApplyLayout(); Crossfade(this, new RoutedPropertyChangedEventArgs<double>(0, .5));
    }

    void Guard(Action action)
    {
        try { action(); } catch (Exception ex) { Status.Text = "Chyba: " + ex.Message; }
    }
    async Task Work(Func<Task> action)
    {
        if (busy) { Status.Text = "Počkejte na dokončení aktuální operace."; return; }
        busy = true;
        try { await action(); } catch (OperationCanceledException) { Status.Text = "Zpracování zrušeno."; }
        catch (Exception ex) { Status.Text = "Chyba: " + ex.Message; }
        finally { busy = false; }
    }
    static double Number(TextBox box, double min, double max)
    {
        if (!double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || value < min || value > max)
            throw new ArgumentException($"Hodnota musí být od {min} do {max}.");
        return value;
    }
    static string? PickAudio()
    {
        var dialog = new OpenFileDialog { Filter = "Zvuk|*.mp3;*.wav;*.flac;*.m4a;*.ogg|Všechny soubory|*.*" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
    void SetClip(AudioClip audio, string name, bool reset = false)
    {
        if (reset) { original = audio; history.Clear(); }
        else if (clip != null) { if (history.Count >= 10) history.Clear(); history.Push(clip); }
        clip = audio; clipName = name; Start.Text = "0"; End.Text = audio.Duration.ToString("0.000000", CultureInfo.InvariantCulture);
        ClipInfo.Text = $"{name}  •  {audio.Duration:0.00} s  •  mono / 44,1 kHz"; DrawWave();
    }
    AudioClip Current() => clip ?? throw new InvalidOperationException("Nejprve importujte zvuk.");
    async void Import(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        string? path = PickAudio(); if (path == null) return;
        Status.Text = "Importuji zvuk…";
        var audio = await AudioFiles.Import(path, Ffmpeg.Text, temp);
        SetClip(audio, System.IO.Path.GetFileName(path), true); Status.Text = "Skladba načtena.";
    });
    void Play(AudioClip audio)
    {
        player.Close();
        if (previewPath != null) { try { File.Delete(previewPath); } catch (IOException) { } }
        previewPath = System.IO.Path.Combine(temp, Guid.NewGuid() + ".wav"); audio.WriteWave(previewPath);
        player.Open(new Uri(previewPath)); player.Volume = .8; player.Play(); Status.Text = "Přehrávání…";
    }
    void Export(AudioClip audio)
    {
        var dialog = new SaveFileDialog { Filter = "WAV audio|*.wav", FileName = "export.wav" };
        if (dialog.ShowDialog() != true) return;
        audio.WriteWave(dialog.FileName); Status.Text = "Export uložení: " + dialog.FileName;
    }
    void PlayEditor(object sender, RoutedEventArgs e) => Guard(() => Play(Current()));
    void ExportEditor(object sender, RoutedEventArgs e) => Guard(() => Export(Current()));
    void ApplyEdit(object sender, RoutedEventArgs e) => Guard(() => SetClip(Current().Edit(Number(Start, 0, Current().Duration), Number(End, 0, Current().Duration + .001), Number(Gain, 0, 400) / 100, Reverse.IsChecked == true, Number(FadeIn, 0, 1200), Number(FadeOut, 0, 1200)), clipName));
    void Normalize(object sender, RoutedEventArgs e) => Guard(() => SetClip(Current().Normalize(), clipName));
    void Undo(object sender, RoutedEventArgs e) => Guard(() => { if (!history.TryPop(out var previous)) return; clip = null; SetClip(previous, clipName); });
    void ResetClip(object sender, RoutedEventArgs e) => Guard(() => { if (original != null) SetClip(original, clipName); });
    void WaveSizeChanged(object sender, SizeChangedEventArgs e) => DrawWave();
    void DrawWave()
    {
        if (Wave == null) return;
        Wave.Children.Clear(); if (clip == null || clip.Samples.Length == 0) return;
        int width = Math.Max(1, (int)Wave.ActualWidth);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (int x = 0; x < width; x += 2)
            {
                int first = (int)((long)x * clip.Samples.Length / width), last = Math.Min(clip.Samples.Length, (int)((long)(x + 2) * clip.Samples.Length / width));
                float peak = 0; for (int i = first; i < last; i++) peak = Math.Max(peak, Math.Abs(clip.Samples[i]));
                context.BeginFigure(new Point(x, 77 - peak * 70), false, false); context.LineTo(new Point(x, 77 + peak * 70), true, false);
            }
        }
        Wave.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Stroke = Brushes.DodgerBlue, StrokeThickness = 1 });
    }
    BeatPattern Pattern()
    {
        double bpm = Number(Bpm, 40, 240), bars = Number(Bars, 1, 32);
        if (bpm % 1 != 0 || bars % 1 != 0) throw new ArgumentException("Tempo a počet taktů zadejte jako celé číslo.");
        var p = new BeatPattern { Bpm = (int)bpm, Bars = (int)bars };
        for (int row = 0; row < 6; row++) for (int col = 0; col < 16; col++) p.Steps[row][col] = cells[row, col].IsChecked == true;
        return p;
    }
    void PlayBeat(object sender, RoutedEventArgs e) => Guard(() => Play(Pattern().Render()));
    void ExportBeat(object sender, RoutedEventArgs e) => Guard(() => Export(Pattern().Render()));
    void BeatToEditor(object sender, RoutedEventArgs e) => Guard(() => { SetClip(Pattern().Render(), "Můj beat", true); Tabs.SelectedIndex = 0; });
    void ClearBeat(object sender, RoutedEventArgs e) { foreach (var cell in cells) cell.IsChecked = false; }
    void SaveBeat(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var pattern = Pattern(); var dialog = new SaveFileDialog { Filter = "Z18 beat|*.z18beat", FileName = "muj-beat.z18beat" };
        if (dialog.ShowDialog() == true) { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(pattern)); Status.Text = "Vzor uložen."; }
    });
    void LoadBeat(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var dialog = new OpenFileDialog { Filter = "Z18 beat|*.z18beat" }; if (dialog.ShowDialog() != true) return;
        var p = JsonSerializer.Deserialize<BeatPattern>(File.ReadAllText(dialog.FileName)) ?? throw new InvalidDataException("Neplatný vzor.");
        p.Render(); Bpm.Text = p.Bpm.ToString(); Bars.Text = p.Bars.ToString();
        for (int row = 0; row < 6; row++) for (int col = 0; col < 16; col++) cells[row, col].IsChecked = p.Steps[row][col];
    });
    async Task LoadDeck(bool a) => await Work(async () =>
    {
        string? path = PickAudio(); if (path == null) return; Status.Text = "Načítám deck…";
        var audio = await AudioFiles.Import(path, Ffmpeg.Text, temp);
        var media = a ? deckA : deckB; media.Close();
        string target = System.IO.Path.Combine(temp, a ? "deck-a.wav" : "deck-b.wav"); audio.WriteWave(target); media.Open(new Uri(target));
        if (a) { aPlaying = false; aLoaded = true; DeckAInfo.Text = System.IO.Path.GetFileName(path); }
        else { bPlaying = false; bLoaded = true; DeckBInfo.Text = System.IO.Path.GetFileName(path); }
        Status.Text = "Deck připraven.";
    });
    async void LoadA(object s, RoutedEventArgs e) => await LoadDeck(true);
    async void LoadB(object s, RoutedEventArgs e) => await LoadDeck(false);
    void Toggle(bool a)
    {
        if (!(a ? aLoaded : bLoaded)) { Status.Text = "Nejprve načtete skladbu do decku."; return; }
        var media = a ? deckA : deckB; bool playing = a ? aPlaying : bPlaying;
        if (playing) media.Pause(); else media.Play();
        if (a) aPlaying = !playing; else bPlaying = !playing;
    }
    void ToggleA(object s, RoutedEventArgs e) => Toggle(true);
    void ToggleB(object s, RoutedEventArgs e) => Toggle(false);
    void CueA(object s, RoutedEventArgs e) { deckA.Position = TimeSpan.Zero; }
    void CueB(object s, RoutedEventArgs e) { deckB.Position = TimeSpan.Zero; }
    void DeckEnded(MediaPlayer media, bool a)
    {
        media.Position = TimeSpan.Zero;
        if (LoopDecks.IsChecked == true) media.Play(); else { media.Pause(); if (a) aPlaying = false; else bPlaying = false; }
    }
    void Crossfade(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready) return;
        deckA.Volume = Math.Cos(Crossfader.Value * Math.PI / 2); deckB.Volume = Math.Sin(Crossfader.Value * Math.PI / 2);
    }
    void PlayPad(int i) { padPlayers[i].Close(); padPlayers[i].Open(new Uri(padPaths[i])); padPlayers[i].Play(); }
    void StopAll(object s, RoutedEventArgs e)
    {
        player.Stop(); deckA.Stop(); deckB.Stop(); foreach (var p in padPlayers) p.Stop(); aPlaying = bPlaying = false; Status.Text = "Přehrávání zastaveno.";
    }
    void OnKey(object sender, KeyEventArgs e)
    {
        if (!ready || Tabs.SelectedIndex != 2 || e.IsRepeat || Keyboard.FocusedElement is TextBox || Keyboard.Modifiers != ModifierKeys.None) return;
        int index = Array.FindIndex(preferences.Keys, k => k.Equals(e.Key.ToString(), StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        Guard(() => { if (index < 2) Toggle(index == 0); else if (index == 2) deckA.Position = TimeSpan.Zero; else if (index == 3) deckB.Position = TimeSpan.Zero; else PlayPad(index - 4); }); e.Handled = true;
    }
    async void Separate(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        string? path = PickAudio(); if (path == null) return;
        separation = new CancellationTokenSource(); SeparateButton.IsEnabled = false; SeparationLog.Clear();
        string output = System.IO.Path.Combine(temp, "stems-" + Guid.NewGuid());
        string python = Python.Text, ffmpeg = Ffmpeg.Text;
        try
        {
            Status.Text = "Oddeluji nástroje pomocí Demucs…";
            await AudioFiles.Run(python, ["-m", "demucs", "-n", "htdemucs_6s", "-d", "cpu", "-o", output, path], separation.Token,
                line => Dispatcher.BeginInvoke(() => { SeparationLog.AppendText(line + Environment.NewLine); if (SeparationLog.Text.Length > 12000) SeparationLog.Text = SeparationLog.Text[^10000..]; SeparationLog.ScrollToEnd(); }));
            var files = Directory.GetFiles(output, "*.wav", SearchOption.AllDirectories);
            if (files.Length == 0) throw new InvalidDataException("Demucs nevytvořil žádné stopy.");
            var loaded = new List<(AudioClip Clip, string Name)>();
            foreach (var file in files) loaded.Add((await AudioFiles.Import(file, ffmpeg, temp, separation.Token), System.IO.Path.GetFileNameWithoutExtension(file)));
            stems.Clear(); Stems.Children.Clear();
            foreach (var item in loaded)
            {
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 10) };
                row.Children.Add(new TextBlock { Text = item.Name, Width = 100 });
                var slider = new Slider { Minimum = 0, Maximum = 1.5, Value = 1, TickFrequency = .1, ToolTip = "Hlasitost stopy, 0 = ztlumit" };
                row.Children.Add(slider); stems.Add((item.Clip, slider)); Stems.Children.Add(row);
            }
            Status.Text = $"Hotovo: {stems.Count} oddělených stop.";
        }
        finally { SeparateButton.IsEnabled = true; separation.Dispose(); separation = null; }
    });
    void CancelSeparation(object sender, RoutedEventArgs e) => separation?.Cancel();
    AudioClip Mix() => AudioClip.Mix(stems.Select(s => s.Clip).ToArray(), stems.Select(s => s.Gain.Value).ToArray());
    void PlayMix(object s, RoutedEventArgs e) => Guard(() => Play(Mix()));
    void ExportMix(object s, RoutedEventArgs e) => Guard(() => Export(Mix()));
    void MixToEditor(object s, RoutedEventArgs e) => Guard(() => { SetClip(Mix(), "Mix oddělených stop", true); Tabs.SelectedIndex = 0; });
    void ThemeChanged(object s, RoutedEventArgs e) { if (ready) ApplyTheme(); }
    void ApplyTheme()
    {
        bool light = LightMode.IsChecked == true;
        Resources["Bg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(light ? "#F4F6FA" : "#10141C"));
        Resources["Panel"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(light ? "#FFFFFF" : "#1A2130"));
        Resources["Ink"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(light ? "#172236" : "#EDF2FA"));
        Resources["Muted"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(light ? "#52637A" : "#99A9C0"));
    }
    void LayoutChanged(object s, RoutedEventArgs e) { if (ready) ApplyLayout(); }
    void ScaleChanged(object s, RoutedPropertyChangedEventArgs<double> e) { if (ready) ApplyLayout(); }
    void ApplyLayout()
    {
        Tabs.TabStripPlacement = SideMenu.IsChecked == true ? Dock.Left : Dock.Top;
        Tabs.LayoutTransform = new ScaleTransform(UiScale.Value, UiScale.Value);
    }
    void SaveSettings(object s, RoutedEventArgs e) => Guard(() =>
    {
        string[] keys = keyBoxes.Select(b => b.Text.Trim()).ToArray();
        if (keys.Any(k => !Enum.TryParse<Key>(k, true, out var key) || key == Key.None || !Enum.IsDefined(key)) || keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Length)
            throw new ArgumentException("Použijte jedinecné klávesy, napr. Q, W, A, S, D1…D6.");
        preferences = new Preferences { Keys = keys, Light = LightMode.IsChecked == true, SideMenu = SideMenu.IsChecked == true, Scale = UiScale.Value, Ffmpeg = Ffmpeg.Text.Trim(), Python = Python.Text.Trim() };
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settingsPath)!);
        File.WriteAllText(settingsPath, JsonSerializer.Serialize(preferences, new JsonSerializerOptions { WriteIndented = true })); Status.Text = "Nastavení uloženo.";
    });
}
