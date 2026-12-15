using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Z18.Core;

namespace Z18.Studio;

public partial class MainWindow
{
    sealed class Document
    {
        public string Name { get; set; } = "";
        public AudioClip Audio { get; set; } = new([]);
        public AudioClip Original { get; set; } = new([]);
        public AudioClip[] History { get; set; } = [];
        public override string ToString() => Name;
    }
    sealed record NoteOption(int Number)
    {
        public string Label => new[] { "C", "C♯", "D", "D♯", "E", "F", "F♯", "G", "G♯", "A", "A♯", "B" }[Number % 12] + (Number / 12 - 1);
    }
    readonly ObservableCollection<Document> documents = [];
    readonly List<ContentControl> floatingPanels = [];
    readonly List<TabItem> pages = [];
    readonly DispatcherTimer transportTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    Document? document;
    bool switching, dirty, closePending, confirmedClose, previewBeat, mainPlaying, updatingTransport;
    bool workspaceActive;
    int activePanel, zIndex;
    double selectionAnchor;
    Line? playbackLine;
    Rectangle? selectionRectangle;
    string? projectPath;

    void InitializeFeatures()
    {
        Library.ItemsSource = documents;
        foreach (TabItem page in Tabs.Items) pages.Add(page);
        for (int i = 0; i < pages.Count; i++)
        {
            int index = i;
            var button = new Button { Content = pages[i].Header, Padding = new Thickness(10, 6, 10, 6) };
            button.Click += (_, _) => Navigate(index);
            WorkspaceNavigation.Children.Add(button);
        }
        foreach (var box in keyBoxes)
        {
            box.IsReadOnly = true;
            box.ToolTip = "Klikněte a stiskněte požadovanou klávesu.";
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is Key.Tab or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt) return;
                box.Text = (e.Key == Key.System ? e.SystemKey : e.Key).ToString();
                e.Handled = true;
            };
        }
        Bpm.TextChanged += (_, _) => { if (ready) dirty = true; };
        Bars.TextChanged += (_, _) => { if (ready) dirty = true; };
        foreach (var cell in cells) { cell.Checked += (_, _) => dirty = true; cell.Unchecked += (_, _) => dirty = true; }
        foreach (var volume in beatVolumes) volume.ValueChanged += (_, _) => dirty = true;
        foreach (var note in beatNotes) note.SelectionChanged += (_, _) => dirty = true;
        Wave.MouseLeftButtonDown += (_, e) => { if (clip == null) return; selectionAnchor = Math.Clamp(e.GetPosition(Wave).X / Math.Max(1, Wave.ActualWidth), 0, 1) * clip.Duration; Wave.CaptureMouse(); };
        Wave.MouseMove += (_, e) =>
        {
            if (!Wave.IsMouseCaptured || clip == null) return;
            double end = Math.Clamp(e.GetPosition(Wave).X / Math.Max(1, Wave.ActualWidth), 0, 1) * clip.Duration;
            Start.Text = Math.Min(end, selectionAnchor).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            End.Text = Math.Max(end, selectionAnchor).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            DrawSelection();
        };
        Wave.MouseLeftButtonUp += (_, _) => Wave.ReleaseMouseCapture();
        Start.TextChanged += (_, _) => DrawSelection();
        End.TextChanged += (_, _) => DrawSelection();
        transportTimer.Tick += (_, _) => UpdateTransport();
        transportTimer.Start();
        player.MediaEnded += (_, _) =>
        {
            if (previewBeat && RepeatBeat.IsChecked == true) { player.Position = TimeSpan.Zero; player.Play(); }
            else mainPlaying = false;
        };
        player.MediaFailed += (_, _) => mainPlaying = false;
        deckA.MediaFailed += (_, _) => aPlaying = false;
        deckB.MediaFailed += (_, _) => bPlaying = false;
        LocalEngine.Consent = () => Dispatcher.InvokeAsync(() => MessageBox.Show(this, "Pro oddělení nástrojů a import MP3 se do složky " + LocalEngine.Root + " rozbalí lokální nástroje (FFmpeg, Python, AI model Demucs), asi 1 GB. Nic se nestahuje z internetu ani neodesílá, vše je uvnitř tohoto EXE. Nástroje můžete kdykoli smazat v Nastavení.\n\nRozbalit teď?", "Z18 – rozbalení lokálních nástrojů", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes).Task;
        RefreshEngineInfo();
        Closing += OnClosing;
        Closed += (_, _) => transportTimer.Stop();
        Loaded += (_, _) => { if (preferences.Workspace) ToggleWorkspace(this, new RoutedEventArgs()); };
    }
    Task<string> EnginePath() => LocalEngine.Ensure(message => Dispatcher.BeginInvoke(() => Status.Text = message), separation?.Token ?? default);
    async Task<string> FfmpegPath() => System.IO.Path.Combine(await EnginePath(), "ffmpeg.exe");

    void AddDocument(AudioClip audio, string name)
    {
        if (switching) return;
        StoreDocumentHistory();
        if (documents.Count >= 30) throw new InvalidOperationException("Projekt může obsahovat nejvýše 30 nahrávek.");
        if (documents.Sum(d => (long)d.Audio.Samples.Length * 4) + (long)audio.Samples.Length * 4 > 700_000_000)
            throw new InvalidOperationException("Projekt přesahuje paměťový limit 700 MB. Uložte jej a otevřete nový.");
        document = new Document { Name = name, Audio = audio, Original = audio };
        switching = true; documents.Add(document); Library.SelectedItem = document; switching = false;
        dirty = true;
    }
    void StoreDocumentHistory() { if (document != null) document.History = history.ToArray(); }
    void UpdateDocument(AudioClip audio)
    {
        if (document != null && !switching) { document.Audio = audio; dirty = true; }
    }
    void SelectDocument(object sender, SelectionChangedEventArgs e)
    {
        if (switching || Library.SelectedItem is not Document selected || selected == document) return;
        if (busy) { switching = true; Library.SelectedItem = document; switching = false; return; }
        StoreDocumentHistory(); document = selected; history.Clear();
        foreach (var previous in selected.History.Reverse()) history.Push(previous);
        original = selected.Original; clip = null; switching = true; SetClip(selected.Audio, selected.Name); switching = false;
    }
    void RemoveDocument(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (document == null) return;
        var removed = document; switching = true; documents.Remove(removed); switching = false;
        document = null; clip = original = null; history.Clear();
        if (documents.Count > 0) Library.SelectedIndex = 0;
        else { ClipInfo.Text = "Žádná nahrávka."; Wave.Children.Clear(); }
        dirty = true;
    });
    async void SaveProject(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        var dialog = new SaveFileDialog { Filter = "Projekt Z18|*.z18", FileName = projectPath == null ? "muj-projekt.z18" : System.IO.Path.GetFileName(projectPath) };
        if (dialog.ShowDialog() != true) return;
        var project = new StudioProject(Pattern(), documents.Select(d => new ProjectTrack(d.Name, d.Audio)).ToList());
        await Task.Run(() => ProjectFile.Save(dialog.FileName, project));
        projectPath = dialog.FileName; dirty = false; Status.Text = "Projekt uložen včetně všech nahrávek.";
    });
    async void LoadProject(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        if (dirty && MessageBox.Show(this, "Otevřením projektu zahodíte neuložené změny. Pokračovat?", "Z18", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var dialog = new OpenFileDialog { Filter = "Projekt Z18|*.z18" };
        if (dialog.ShowDialog() != true) return;
        var project = await Task.Run(() => ProjectFile.Load(dialog.FileName));
        switching = true; documents.Clear(); switching = false; document = null; clip = original = null; history.Clear();
        foreach (var track in project.Tracks) SetClip(track.Audio, track.Name, true);
        if (project.Tracks.Count == 0) { Wave.Children.Clear(); ClipInfo.Text = "Žádná nahrávka."; }
        SetPattern(project.Beat); projectPath = dialog.FileName; dirty = false;
        Status.Text = "Projekt načten."; Navigate(0);
    });
    void SetPattern(BeatPattern p)
    {
        p.Validate(); Bpm.Text = p.Bpm.ToString(); Bars.Text = p.Bars.ToString();
        for (int row = 0; row < 6; row++)
        {
            beatVolumes[row].Value = p.Volumes[row]; beatNotes[row].SelectedValue = p.Notes[row];
            for (int col = 0; col < 16; col++) cells[row, col].IsChecked = p.Steps[row][col];
        }
    }
    void RefreshEngineInfo()
    {
        long size = 0;
        try { if (Directory.Exists(LocalEngine.Root)) size = new DirectoryInfo(LocalEngine.Root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (IOException) { }
        EngineInfo.Text = size == 0 ? "Zatím nerozbaleno. Rozbalí se až při prvním importu MP3 nebo oddělení nástrojů, po vašem souhlasu. Složka: " + LocalEngine.Root : $"Rozbaleno v {LocalEngine.Root} ({size / 1048576} MB).";
    }
    void RemoveEngine(object sender, RoutedEventArgs e)
    {
        if (busy) { Status.Text = "Počkejte na dokončení operace."; return; }
        if (!Directory.Exists(LocalEngine.Root)) { Status.Text = "Žádné lokální nástroje nejsou rozbalené."; return; }
        if (MessageBox.Show(this, "Smazat rozbalené lokální nástroje? Při dalším importu MP3 nebo oddělení se rozbalí znovu.", "Z18", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { Directory.Delete(LocalEngine.Root, true); LocalEngine.Forget(); Status.Text = "Lokální nástroje smazány."; }
        catch (IOException ex) { Status.Text = "Smazání se nezdařilo: " + ex.Message; }
        catch (UnauthorizedAccessException ex) { Status.Text = "Smazání se nezdařilo: " + ex.Message; }
        RefreshEngineInfo();
    }
    void DeleteSelection(object sender, RoutedEventArgs e) => Guard(() => SetClip(Current().Remove(Number(Start, 0, Current().Duration), Number(End, 0, Current().Duration)), clipName));
    void PausePreview(object sender, RoutedEventArgs e)
    {
        if (mainPlaying) { player.Pause(); mainPlaying = false; }
        else if (player.Source != null) { player.Play(); mainPlaying = true; }
    }
    void PreviewSelection(object sender, RoutedEventArgs e) => Guard(() =>
    {
        previewBeat = false;
        Play(Current().Edit(Number(Start, 0, Current().Duration), Number(End, 0, Current().Duration + .001), Number(Gain, 0, 400) / 100, Reverse.IsChecked == true, Number(FadeIn, 0, 1200), Number(FadeOut, 0, 1200)));
    });
    void DrawSelection()
    {
        if (Wave == null || clip == null || !double.TryParse(Start.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double a) ||
            !double.TryParse(End.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double b)) return;
        if (selectionRectangle == null || !Wave.Children.Contains(selectionRectangle))
        {
            selectionRectangle = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(35, 40, 130, 255)), IsHitTestVisible = false };
            Wave.Children.Add(selectionRectangle);
        }
        Canvas.SetLeft(selectionRectangle, Math.Clamp(a / Math.Max(.001, clip.Duration), 0, 1) * Wave.ActualWidth);
        selectionRectangle.Width = Math.Clamp((b - a) / Math.Max(.001, clip.Duration), 0, 1) * Wave.ActualWidth;
        selectionRectangle.Height = Wave.ActualHeight;
    }
    void UpdateTransport()
    {
        updatingTransport = true;
        try
        {
            UpdateSlider(EditorPosition, player);
            UpdateSlider(DeckAPosition, deckA);
            UpdateSlider(DeckBPosition, deckB);
            MoveDeckLine(deckALine, DeckAWave, deckAClip, deckA); MoveDeckLine(deckBLine, DeckBWave, deckBClip, deckB);
            PositionInfo.Text = player.NaturalDuration.HasTimeSpan ? $"{player.Position:mm\\:ss} / {player.NaturalDuration.TimeSpan:mm\\:ss}" : "00:00";
            if (clip != null && !previewBeat && player.NaturalDuration.HasTimeSpan)
            {
                if (playbackLine == null || !Wave.Children.Contains(playbackLine))
                {
                    playbackLine = new Line { Stroke = Brushes.Orange, StrokeThickness = 2, Y1 = 0, Y2 = 155, IsHitTestVisible = false };
                    Wave.Children.Add(playbackLine);
                }
                playbackLine.X1 = playbackLine.X2 = Math.Clamp(player.Position.TotalSeconds / Math.Max(.001, clip.Duration), 0, 1) * Wave.ActualWidth;
            }
            int step = previewBeat && mainPlaying && int.TryParse(Bpm.Text, out int bpm) ? (int)(player.Position.TotalSeconds * bpm / 60 * 4) % 16 : -1;
            for (int row = 0; row < 6; row++) for (int col = 0; col < 16; col++)
            {
                cells[row, col].BorderBrush = col == step ? Brushes.Orange : Brushes.Transparent;
                cells[row, col].BorderThickness = new Thickness(col == step ? 3 : 0);
            }
        }
        finally { updatingTransport = false; }
    }
    static void UpdateSlider(Slider slider, MediaPlayer media)
    {
        slider.Maximum = media.NaturalDuration.HasTimeSpan ? Math.Max(.01, media.NaturalDuration.TimeSpan.TotalSeconds) : 1;
        if (!slider.IsMouseCaptureWithin) slider.Value = media.Position.TotalSeconds;
    }
    void SeekEditor(object s, RoutedPropertyChangedEventArgs<double> e) { if (!updatingTransport && player.NaturalDuration.HasTimeSpan) player.Position = TimeSpan.FromSeconds(e.NewValue); }
    void SeekA(object s, RoutedPropertyChangedEventArgs<double> e) { if (!updatingTransport && aLoaded) deckA.Position = TimeSpan.FromSeconds(e.NewValue); }
    void SeekB(object s, RoutedPropertyChangedEventArgs<double> e) { if (!updatingTransport && bLoaded) deckB.Position = TimeSpan.FromSeconds(e.NewValue); }
    static string StemName(string name) => name switch { "vocals" => "Hlas", "drums" => "Bicí", "bass" => "Basa", "guitar" => "Kytara", "piano" => "Piano", "other" => "Ostatní", _ => name };
    async void ExportStems(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        if (stems.Count == 0) throw new InvalidOperationException("Nejprve oddělte skladbu.");
        var dialog = new OpenFolderDialog { Title = "Vyberte složku pro jednotlivé stopy" };
        if (dialog.ShowDialog() != true) return;
        string folder = System.IO.Path.Combine(dialog.FolderName, "Z18-stopy-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(folder);
        for (int i = 0; i < stems.Count; i++)
        {
            string name = ((TextBlock)((DockPanel)Stems.Children[i]).Children[0]).Text;
            var audio = stems[i].Clip;
            await Task.Run(() => audio.WriteWave(System.IO.Path.Combine(folder, name + ".wav")));
        }
        Status.Text = "Jednotlivé stopy uloženy: " + folder;
    });

    void ToggleWorkspace(object sender, RoutedEventArgs e)
    {
        workspaceActive = !workspaceActive;
        if (workspaceActive)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                int index = i;
                var content = pages[i].Content; pages[i].Content = null;
                PanelLayout layout = preferences.Panels.TryGetValue(i.ToString(), out var saved) ? saved : new() { X = i * 36, Y = i * 28, Width = 900, Height = 580, Visible = i == Tabs.SelectedIndex };
                var frame = new ContentControl { Width = Safe(layout.Width, 500, 2200), Height = Safe(layout.Height, 300, 1600), Visibility = layout.Visible ? Visibility.Visible : Visibility.Collapsed };
                frame.SetResourceReference(BackgroundProperty, "Bg");
                var grid = new Grid();
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
                grid.RowDefinitions.Add(new RowDefinition());
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
                var move = new Thumb { Background = Brushes.SteelBlue, Opacity = .8 };
                grid.Children.Add(move);
                var title = new TextBlock { Text = pages[i].Header.ToString(), Foreground = Brushes.White, Margin = new Thickness(12, 8, 0, 0), IsHitTestVisible = false };
                grid.Children.Add(title);
                var hide = new Button { Content = "×", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0), Padding = new Thickness(12, 0, 12, 0) };
                hide.Click += (_, _) => frame.Visibility = Visibility.Collapsed; grid.Children.Add(hide);
                var host = new ContentControl { Content = content }; Grid.SetRow(host, 1); grid.Children.Add(host);
                var resize = new Thumb { Cursor = Cursors.SizeNWSE, HorizontalAlignment = HorizontalAlignment.Right, Width = 24, Background = Brushes.SteelBlue };
                Grid.SetRow(resize, 2); grid.Children.Add(resize);
                frame.Content = grid; Workspace.Children.Add(frame); floatingPanels.Add(frame);
                Canvas.SetLeft(frame, Safe(layout.X, 0, 2000)); Canvas.SetTop(frame, Safe(layout.Y, 0, 1600));
                move.DragDelta += (_, args) => { Canvas.SetLeft(frame, Math.Clamp(Canvas.GetLeft(frame) + args.HorizontalChange, 0, 2000)); Canvas.SetTop(frame, Math.Clamp(Canvas.GetTop(frame) + args.VerticalChange, 0, 1600)); UpdateWorkspaceSize(); };
                resize.DragDelta += (_, args) => { frame.Width = Math.Clamp(frame.Width + args.HorizontalChange, 500, 2200); frame.Height = Math.Clamp(frame.Height + args.VerticalChange, 300, 1600); UpdateWorkspaceSize(); };
                frame.PreviewMouseDown += (_, _) => { activePanel = index; Panel.SetZIndex(frame, ++zIndex); };
            }
            UpdateWorkspaceSize();
        }
        else
        {
            preferences.Panels = CaptureLayout();
            for (int i = 0; i < pages.Count; i++)
            {
                var grid = (Grid)floatingPanels[i].Content;
                var host = (ContentControl)grid.Children[3];
                var content = host.Content; host.Content = null; pages[i].Content = content;
            }
            floatingPanels.Clear(); Workspace.Children.Clear();
        }
        Tabs.Visibility = workspaceActive ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceScroller.Visibility = WorkspaceNavigation.Visibility = workspaceActive ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceButton.Content = workspaceActive ? "Zobrazení v záložkách" : "Vlastní rozložení";
    }
    static double Safe(double value, double min, double max) => double.IsFinite(value) ? Math.Clamp(value, min, max) : min;
    void UpdateWorkspaceSize()
    {
        Workspace.Width = Math.Max(1100, floatingPanels.Select(p => Canvas.GetLeft(p) + p.Width + 24).DefaultIfEmpty(1100).Max());
        Workspace.Height = Math.Max(650, floatingPanels.Select(p => Canvas.GetTop(p) + p.Height + 24).DefaultIfEmpty(650).Max());
    }
    Dictionary<string, PanelLayout> CaptureLayout()
    {
        if (floatingPanels.Count == 0) return preferences.Panels;
        return floatingPanels.Select((p, i) => new { Key = i.ToString(), Value = new PanelLayout { X = Canvas.GetLeft(p), Y = Canvas.GetTop(p), Width = p.Width, Height = p.Height, Visible = p.Visibility == Visibility.Visible } }).ToDictionary(p => p.Key, p => p.Value);
    }
    void Navigate(int index)
    {
        if (!workspaceActive) { Tabs.SelectedIndex = index; return; }
        var panel = floatingPanels[index]; panel.Visibility = Visibility.Visible; Panel.SetZIndex(panel, ++zIndex); activePanel = index;
        WorkspaceScroller.ScrollToHorizontalOffset(Canvas.GetLeft(panel)); WorkspaceScroller.ScrollToVerticalOffset(Canvas.GetTop(panel));
    }
    void ResetLayout(object sender, RoutedEventArgs e)
    {
        if (workspaceActive) ToggleWorkspace(this, e);
        preferences.Panels.Clear();
        ToggleWorkspace(this, e);
        Status.Text = "Výchozí rozložení obnoveno. Polohu a velikost panelů změníte tažením.";
    }
    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!confirmedClose && dirty)
        {
            if (MessageBox.Show(this, "Projekt obsahuje neuložené změny. Opravdu zavřít?", "Z18", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { e.Cancel = true; return; }
        }
        confirmedClose = true;
        if (busy) { closePending = true; separation?.Cancel(); e.Cancel = true; Status.Text = "Ukončuji zpracování…"; return; }
        preferences.Workspace = workspaceActive; preferences.Panels = CaptureLayout();
        preferences.Light = LightMode.IsChecked == true; preferences.SideMenu = SideMenu.IsChecked == true; preferences.Scale = UiScale.Value;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settingsPath)!);
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(preferences));
        }
        catch (IOException) { }
    }
}
