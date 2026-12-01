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
    Check(AudioClip.Mix([clip, clip], [1, 0]).Samples.Length == 4, "Mix length");
    bool rejected = false;
    try { source.Edit(.5, .1, 1, false, 0, 0); } catch (ArgumentException) { rejected = true; }
    Check(rejected, "Invalid selection rejected");
}
finally { File.Delete(path); }
