using System.Diagnostics;
using System.IO;
using Z18.Core;

namespace Z18.Studio;

public sealed class PanelLayout
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 800;
    public double Height { get; set; } = 540;
    public bool Visible { get; set; } = true;
}
public sealed class Preferences
{
    public bool Light { get; set; }
    public bool SideMenu { get; set; }
    public double Scale { get; set; } = 1;
    public bool Workspace { get; set; }
    public Dictionary<string, PanelLayout> Panels { get; set; } = [];
    public string[] Keys { get; set; } = ["Q", "W", "A", "S", "D1", "D2", "D3", "D4", "D5", "D6", "Left", "Right", "Space"];
}
public static class AudioFiles
{
    public static async Task<string> Run(string executable, IEnumerable<string> args, CancellationToken token, Action<string>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        info.Environment["PYTHONNOUSERSITE"] = "1";
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment["OMP_NUM_THREADS"] = "4";
        info.Environment.Remove("PYTHONPATH");
        info.Environment.Remove("PYTHONHOME");
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = info };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("Lokální nástroj nelze spustit. Zkontrolujte úplnost instalace aplikace."); }
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
        var errors = new Queue<string>();
        async Task Drain(StreamReader reader)
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                lock (errors) { errors.Enqueue(line); if (errors.Count > 30) errors.Dequeue(); }
                progress?.Invoke(line);
            }
        }
        await Task.WhenAll(Drain(process.StandardOutput), Drain(process.StandardError), process.WaitForExitAsync());
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        return string.Join(Environment.NewLine, errors);
    }
    public static async Task<AudioClip> Import(string path, string ffmpeg, string temp, CancellationToken token = default)
    {
        if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            try { return await Task.Run(() => AudioClip.ReadWave(path), token); }
            catch (InvalidDataException) { }
        }
        string output = Path.Combine(temp, Guid.NewGuid() + ".wav");
        try
        {
            await Run(ffmpeg, ["-nostdin", "-v", "error", "-i", path, "-t", "1201", "-ac", "2", "-ar", "44100", "-c:a", "pcm_s16le", output], token);
            return await Task.Run(() => AudioClip.ReadWave(output), token);
        }
        finally { if (File.Exists(output)) File.Delete(output); }
    }
    public static async Task Export(AudioClip audio, string destination, string ffmpeg, string temp, CancellationToken token = default)
    {
        string wav = Path.Combine(temp, Guid.NewGuid() + ".wav");
        string extension = Path.GetExtension(destination).ToLowerInvariant();
        string staging = Path.Combine(Path.GetDirectoryName(destination)!, "." + Guid.NewGuid() + extension);
        try
        {
            await Task.Run(() => audio.WriteWave(wav), token);
            if (extension == ".wav") File.Copy(wav, staging);
            else if (extension == ".mp3") await Run(ffmpeg, ["-nostdin", "-v", "error", "-i", wav, "-c:a", "libmp3lame", "-b:a", "320k", staging], token);
            else throw new ArgumentException("Export podporuje WAV a MP3.");
            token.ThrowIfCancellationRequested();
            File.Move(staging, destination, true);
        }
        finally
        {
            if (File.Exists(wav)) File.Delete(wav);
            if (File.Exists(staging)) File.Delete(staging);
        }
    }
}
