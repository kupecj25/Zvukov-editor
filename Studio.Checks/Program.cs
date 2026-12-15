using Z18.Core;
var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav");
void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("OK: " + name); }
try
{
    var clip = new AudioClip([0, .5f, -1, .25f]);
    clip.WriteWave(path);
    var loaded = AudioClip.ReadWave(path);
    Check(loaded.Samples.Zip(clip.Samples).All(p => Math.Abs(p.First - p.Second) < .0001), "PCM WAV round trip");
    var source = new AudioClip(Enumerable.Repeat(.5f, 44100).ToArray());
    var edit = source.Edit(.1, .9, 1, false, .1, .1);
    Check(edit.Samples.Length == 35280 && edit.Samples[0] == 0 && edit.Samples[^1] == 0, "Trim and fades");
    Check(clip.Edit(0, clip.Duration, 1, true, 0, 0).Samples.SequenceEqual(clip.Samples.Reverse()), "Reverse");
    Check(Math.Abs(clip.Normalize().Samples.Min() + .95) < .0001, "Normalization");
    var pattern = new BeatPattern();
    pattern.Steps[0][0] = true; pattern.Steps[3][4] = true;
    var beat = pattern.Render();
    Check(beat.Duration == 8 && beat.Samples.Any(s => s != 0) && beat.Samples.All(s => Math.Abs(s) <= 1), "Beat duration, signal and headroom");
    foreach (int v in new[] { 0, 1 }) { var d = DemoSongs.Create(v); Check(d.Duration > 15 && d.Channels == 2 && d.Samples.Any(x => Math.Abs(x) > .1f) && d.Samples.All(x => Math.Abs(x) <= 1), "Demo song " + v); }
    Check(AudioClip.Mix([clip, clip], [1, 0]).Samples.Length == 4, "Mix length");
    bool rejected = false;
    try { source.Edit(.5, .1, 1, false, 0, 0); } catch (ArgumentException) { rejected = true; }
    Check(rejected, "Invalid selection rejected");
}
finally { File.Delete(path); }
if (args.Contains("--integration"))
{
    string folder = Path.Combine(Path.GetTempPath(), "Z18-check-" + Guid.NewGuid());
    Directory.CreateDirectory(folder);
    try
    {
        string input = Path.Combine(folder, "input.wav"), mp3 = Path.Combine(folder, "input.mp3");
        BeatPattern.Synthesize(4).WriteWave(input);
        await Z18.Studio.AudioFiles.Run("ffmpeg", ["-nostdin", "-v", "error", "-i", input, mp3], CancellationToken.None);
        var decoded = await Z18.Studio.AudioFiles.Import(mp3, "ffmpeg", folder);
        Check(Math.Abs(decoded.Duration - .6) < .05 && decoded.Samples.Any(s => Math.Abs(s) > .01), "Real MP3 encode and import");
        bool failed = false;
        try { await Z18.Studio.AudioFiles.Run("ffmpeg", ["-invalid-z18-option"], CancellationToken.None); }
        catch (InvalidOperationException) { failed = true; }
        Check(failed, "External tool failure reported");
        using var cts = new CancellationTokenSource(250);
        bool cancelled = false;
        try { await Z18.Studio.AudioFiles.Run("ffmpeg", ["-nostdin", "-v", "error", "-re", "-f", "lavfi", "-i", "sine=frequency=440", "-f", "null", "-"], cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "External process cancellation");
    }
    finally { Directory.Delete(folder, true); }
}
