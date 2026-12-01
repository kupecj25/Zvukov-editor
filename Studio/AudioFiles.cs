using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Z18.Core;

namespace Z18.Studio;

public sealed class Preferences
{
    public bool Light { get; set; }
    public bool SideMenu { get; set; }
    public double Scale { get; set; } = 1;
    public string Ffmpeg { get; set; } = "ffmpeg";
    public string Python { get; set; } = "python";
    public string[] Keys { get; set; } = ["Q", "W", "A", "S", "D1", "D2", "D3", "D4", "D5", "D6"];
}

public static class AudioFiles
{
    public static async Task<string> Run(string executable, IEnumerable<string> args, CancellationToken token, Action<string>? progress = null)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = info };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException($"Nelze spustit {executable}. Nastavte platnou cestu v Nastavení."); }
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
            await Run(ffmpeg, ["-nostdin", "-v", "error", "-i", path, "-ac", "1", "-ar", "44100", "-c:a", "pcm_s16le", output], token);
            return await Task.Run(() => AudioClip.ReadWave(output), token);
        }
        finally { if (File.Exists(output)) File.Delete(output); }
    }
}

