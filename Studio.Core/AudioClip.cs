using System.Text;

namespace Z18.Core;

public sealed record AudioClip
{
    public const int Rate = 44100;
    public const int MaximumFrames = Rate * 60 * 20;
    public float[] Samples { get; }
    public int Channels { get; }
    public int Frames => Samples.Length / Channels;
    public double Duration => Frames / (double)Rate;
    public AudioClip(float[] samples, int channels = 1)
    {
        if (channels is < 1 or > 2 || samples.Length % channels != 0 || samples.Length / channels > MaximumFrames)
            throw new InvalidDataException("Podporován je mono/stereo zvuk do 20 minut.");
        Samples = samples;
        Channels = channels;
    }
    public static AudioClip ReadWave(string path)
    {
        using var stream = File.OpenRead(path);
        return ReadWave(stream);
    }
    public static AudioClip ReadWave(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "RIFF") throw new InvalidDataException("Soubor není WAV.");
        reader.ReadUInt32();
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "WAVE") throw new InvalidDataException("Soubor není WAV.");
        int channels = 0, rate = 0, bits = 0, format = 0;
        byte[]? data = null;
        while (stream.Position + 8 <= stream.Length)
        {
            string id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            uint size = reader.ReadUInt32();
            if (size > stream.Length - stream.Position) throw new InvalidDataException("Poškozený WAV.");
            long next = stream.Position + size + (size & 1);
            if (id == "fmt " && size >= 16)
            {
                format = reader.ReadInt16(); channels = reader.ReadInt16(); rate = reader.ReadInt32();
                reader.ReadInt32(); reader.ReadInt16(); bits = reader.ReadInt16();
            }
            else if (id == "data")
            {
                if (size > MaximumFrames * 4L) throw new InvalidDataException("Nahrávka přesahuje limit 20 minut.");
                data = reader.ReadBytes(checked((int)size));
            }
            stream.Position = Math.Min(next, stream.Length);
        }
        if (format != 1 || channels is < 1 or > 2 || rate != Rate || bits != 16 || data == null || data.Length % (2 * channels) != 0)
            throw new InvalidDataException("WAV musí být PCM16 mono/stereo 44,1 kHz.");
        var samples = new float[data.Length / 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(data, i * 2) / 32768f;
        return new(samples, channels);
    }
    public void WriteWave(string path)
    {
        using var stream = File.Create(path);
        WriteWave(stream);
    }
    public void WriteWave(Stream stream)
    {
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + Samples.Length * 2);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)Channels);
        writer.Write(Rate); writer.Write(Rate * 2 * Channels); writer.Write((short)(2 * Channels)); writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(Samples.Length * 2);
        foreach (float sample in Samples) writer.Write((short)(Math.Clamp(float.IsFinite(sample) ? sample : 0, -1, 1) * 32767));
    }
    public AudioClip Stereo()
    {
        if (Channels == 2) return this;
        var result = new float[Samples.Length * 2];
        for (int i = 0; i < Samples.Length; i++) result[i * 2] = result[i * 2 + 1] = Samples[i];
        return new(result, 2);
    }
    public AudioClip Edit(double start, double end, double gain, bool reverse, double fadeIn, double fadeOut)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end > Duration + .001 ||
            !double.IsFinite(gain) || gain < 0 || !double.IsFinite(fadeIn) || !double.IsFinite(fadeOut) || fadeIn < 0 || fadeOut < 0)
            throw new ArgumentException("Neplatný výběr nebo nastavení efektu.");
        int first = Math.Clamp((int)Math.Round(start * Rate), 0, Frames);
        int last = Math.Clamp((int)Math.Round(end * Rate), first, Frames);
        int frames = last - first;
        var result = new float[frames * Channels];
        for (int frame = 0; frame < frames; frame++)
        {
            double envelope = Math.Min(1, Math.Min(fadeIn <= 0 ? 1 : frame / (fadeIn * Rate), fadeOut <= 0 ? 1 : (frames - 1 - frame) / (fadeOut * Rate)));
            int source = reverse ? last - frame - 1 : first + frame;
            for (int ch = 0; ch < Channels; ch++)
                result[frame * Channels + ch] = (float)Math.Clamp(Samples[source * Channels + ch] * gain * envelope, -1, 1);
        }
        return new(result, Channels);
    }
    public AudioClip Remove(double start, double end)
    {
        if (start < 0 || end <= start || end > Duration + .001 || !double.IsFinite(start) || !double.IsFinite(end))
            throw new ArgumentException("Neplatný výběr.");
        int first = Math.Clamp((int)Math.Round(start * Rate), 0, Frames) * Channels;
        int last = Math.Clamp((int)Math.Round(end * Rate), 0, Frames) * Channels;
        if (last - first == Samples.Length) throw new ArgumentException("Nelze odstranit celou nahrávku.");
        return new(Samples[..first].Concat(Samples[last..]).ToArray(), Channels);
    }
    public AudioClip Normalize()
    {
        float peak = Samples.Select(Math.Abs).DefaultIfEmpty(0).Max();
        return peak == 0 ? new((float[])Samples.Clone(), Channels) : new(Samples.Select(s => s * .95f / peak).ToArray(), Channels);
    }
    public static AudioClip Mix(IReadOnlyList<AudioClip> clips, IReadOnlyList<double> gains)
    {
        if (clips.Count == 0 || clips.Count != gains.Count || gains.Any(g => !double.IsFinite(g) || g < 0)) throw new ArgumentException("Vyberte stopy pro mix.");
        int channels = clips.Max(c => c.Channels);
        var output = new float[clips.Max(c => c.Frames) * channels];
        for (int n = 0; n < clips.Count; n++)
            for (int frame = 0; frame < clips[n].Frames; frame++)
                for (int ch = 0; ch < channels; ch++)
                    output[frame * channels + ch] += (float)(clips[n].Samples[frame * clips[n].Channels + Math.Min(ch, clips[n].Channels - 1)] * gains[n]);
        float peak = output.Select(Math.Abs).DefaultIfEmpty(0).Max();
        if (peak > .98f) for (int i = 0; i < output.Length; i++) output[i] *= .98f / peak;
        return new(output, channels);
    }
}

public sealed class BeatPattern
{
    public int Bpm { get; set; } = 120;
    public int Bars { get; set; } = 4;
    public bool[][] Steps { get; set; } = Enumerable.Range(0, 6).Select(_ => new bool[16]).ToArray();
    public double[] Volumes { get; set; } = Enumerable.Repeat(.8, 6).ToArray();
    public int[] Notes { get; set; } = [36, 38, 42, 33, 52, 57];
    public static readonly string[] Names = ["Kopák", "Virbl", "Hi-hat", "Basa", "Kytara", "Syntezátor"];
    public void Validate()
    {
        if (Bpm is < 40 or > 240 || Bars is < 1 or > 32 || Steps == null || Steps.Length != 6 || Steps.Any(r => r == null || r.Length != 16) ||
            Volumes == null || Volumes.Length != 6 || Volumes.Any(v => !double.IsFinite(v) || v < 0 || v > 1.5) ||
            Notes == null || Notes.Length != 6 || Notes.Any(n => n is < 24 or > 84))
            throw new InvalidDataException("Neplatný beat: tempo 40–240, délka 1–32 taktů, 6 × 16 kroků.");
    }
    public AudioClip Render()
    {
        Validate();
        double step = 60.0 / Bpm / 4;
        var output = new float[(int)Math.Round(Bars * 16 * step * AudioClip.Rate)];
        var sounds = Enumerable.Range(0, 6).Select(i => Synthesize(i, Notes[i])).ToArray();
        for (int bar = 0; bar < Bars; bar++)
            for (int row = 0; row < 6; row++)
                for (int col = 0; col < 16; col++)
                    if (Steps[row][col])
                    {
                        int offset = (int)Math.Round((bar * 16 + col) * step * AudioClip.Rate);
                        for (int i = 0; i < sounds[row].Samples.Length && offset + i < output.Length; i++)
                            output[offset + i] += (float)(sounds[row].Samples[i] * Volumes[row] * .6);
                    }
        return new AudioClip(output).Normalize().Stereo();
    }
    public static AudioClip Synthesize(int instrument, int note = 45)
    {
        var random = new Random(72 + instrument);
        double frequency = 440 * Math.Pow(2, (note - 69) / 12.0);
        var data = new float[(int)(AudioClip.Rate * (instrument == 2 ? .12 : .8))];
        int period = Math.Max(2, (int)(AudioClip.Rate / frequency));
        var stringBuffer = Enumerable.Range(0, period).Select(_ => random.NextDouble() * 2 - 1).ToArray();
        for (int i = 0; i < data.Length; i++)
        {
            double t = i / (double)AudioClip.Rate, noise = random.NextDouble() * 2 - 1;
            double stringSample = stringBuffer[i % period];
            stringBuffer[i % period] = .497 * (stringSample + stringBuffer[(i + 1) % period]);
            double value = instrument switch
            {
                0 => Math.Sin(2 * Math.PI * (48 * t + 5 * (1 - Math.Exp(-t * 35)))) * Math.Exp(-t * 11),
                1 => (noise * .8 + Math.Sin(2 * Math.PI * 180 * t) * .2) * Math.Exp(-t * 20),
                2 => noise * Math.Exp(-t * 55),
                3 => (Math.Sin(2 * Math.PI * frequency * t) + .25 * Math.Sin(2 * Math.PI * frequency * 2 * t)) * Math.Exp(-t * 6),
                4 => stringSample * Math.Exp(-t * 2),
                _ => (Math.Sin(2 * Math.PI * frequency * t) + .3 * Math.Sin(2 * Math.PI * frequency * 1.25 * t) + .3 * Math.Sin(2 * Math.PI * frequency * 1.5 * t)) * Math.Exp(-t * 5)
            };
            data[i] = (float)(value * Math.Min(1, t * 600) * .6);
        }
        return new(data);
    }
}
