using System.Text;

namespace Z18.Core;

public sealed record AudioClip(float[] Samples)
{
    public const int Rate = 44100;
    public double Duration => Samples.Length / (double)Rate;

    public static AudioClip ReadWave(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "RIFF") throw new InvalidDataException("Soubor není WAV.");
        reader.ReadInt32();
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "WAVE") throw new InvalidDataException("Soubor není WAV.");
        int channels = 0, rate = 0, bits = 0, format = 0;
        byte[]? data = null;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            int size = reader.ReadInt32();
            if (size < 0 || size > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException("Poškozený WAV.");
            long next = reader.BaseStream.Position + size + (size & 1);
            if (id == "fmt " && size >= 16)
            {
                format = reader.ReadInt16(); channels = reader.ReadInt16(); rate = reader.ReadInt32();
                reader.ReadInt32(); reader.ReadInt16(); bits = reader.ReadInt16();
            }
            else if (id == "data") data = reader.ReadBytes(size);
            reader.BaseStream.Position = next;
        }
        if (format != 1 || channels != 1 || rate != Rate || bits != 16 || data == null || data.Length % 2 != 0)
            throw new InvalidDataException("Prímý import vyžaduje mono PCM WAV 44,1 kHz / 16 bit. Pro ostatní soubory nastavte FFmpeg.");
        var samples = new float[data.Length / 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(data, i * 2) / 32768f;
        return new(samples);
    }

    public void WriteWave(string path)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + Samples.Length * 2);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(Rate); writer.Write(Rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(Samples.Length * 2);
        foreach (float sample in Samples) writer.Write((short)(Math.Clamp(sample, -1, 1) * 32767));
    }

    public AudioClip Edit(double start, double end, double gain, bool reverse, double fadeIn, double fadeOut)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end > Duration + .001)
            throw new ArgumentException("Výber musí ležet v nahrávce a konec musí být za zacátkem.");
        int first = Math.Clamp((int)(start * Rate), 0, Samples.Length);
        int last = Math.Clamp((int)(end * Rate), first, Samples.Length);
        var result = Samples[first..last];
        if (reverse) Array.Reverse(result);
        for (int i = 0; i < result.Length; i++)
        {
            double envelope = Math.Min(1, Math.Min(fadeIn <= 0 ? 1 : i / (fadeIn * Rate), fadeOut <= 0 ? 1 : (result.Length - 1 - i) / (fadeOut * Rate)));
            result[i] = (float)Math.Clamp(result[i] * gain * envelope, -1, 1);
        }
        return new(result);
    }

    public AudioClip Normalize()
    {
        float peak = Samples.Select(Math.Abs).DefaultIfEmpty(0).Max();
        return peak == 0 ? new((float[])Samples.Clone()) : new(Samples.Select(s => s * .95f / peak).ToArray());
    }

    public static AudioClip Mix(IReadOnlyList<AudioClip> clips, IReadOnlyList<double> gains)
    {
        if (clips.Count == 0 || clips.Count != gains.Count) throw new ArgumentException("Vyberte stopy pro mix.");
        var output = new float[clips.Max(c => c.Samples.Length)];
        for (int n = 0; n < clips.Count; n++)
            for (int i = 0; i < clips[n].Samples.Length; i++) output[i] += (float)(clips[n].Samples[i] * gains[n]);
        return new AudioClip(output).Normalize();
    }
}

public sealed class BeatPattern
{
    public int Bpm { get; set; } = 120;
    public int Bars { get; set; } = 4;
    public bool[][] Steps { get; set; } = Enumerable.Range(0, 6).Select(_ => new bool[16]).ToArray();
    public static readonly string[] Names = ["Kopák", "Virbl", "Hi-hat", "Basa", "Kytara", "Syntezátor"];

    public AudioClip Render()
    {
        if (Bpm is < 40 or > 240 || Bars is < 1 or > 32 || Steps.Length != 6 || Steps.Any(r => r.Length != 16))
            throw new InvalidDataException("Neplatný beat: tempo 40–240, délka 1–32 taktu, 6 × 16 kroku.");
        double step = 60.0 / Bpm / 4;
        var output = new float[(int)Math.Round(Bars * 16 * step * AudioClip.Rate)];
        var sounds = Enumerable.Range(0, 6).Select(Synthesize).ToArray();
        for (int bar = 0; bar < Bars; bar++)
            for (int row = 0; row < 6; row++)
                for (int col = 0; col < 16; col++)
                    if (Steps[row][col])
                    {
                        int offset = (int)Math.Round((bar * 16 + col) * step * AudioClip.Rate);
                        for (int i = 0; i < sounds[row].Samples.Length && offset + i < output.Length; i++)
                            output[offset + i] += sounds[row].Samples[i] * .38f;
                    }
        return new AudioClip(output).Normalize();
    }

    public static AudioClip Synthesize(int instrument)
    {
        var random = new Random(72 + instrument);
        var data = new float[(int)(AudioClip.Rate * (instrument == 2 ? .12 : .6))];
        for (int i = 0; i < data.Length; i++)
        {
            double t = i / (double)AudioClip.Rate;
            double noise = random.NextDouble() * 2 - 1;
            double attack = Math.Min(1, t * 600);
            double value = instrument switch
            {
                0 => Math.Sin(2 * Math.PI * (48 * t + 5 * (1 - Math.Exp(-t * 35)))) * Math.Exp(-t * 11),
                1 => (noise * .8 + Math.Sin(2 * Math.PI * 180 * t) * .2) * Math.Exp(-t * 20),
                2 => noise * Math.Exp(-t * 55),
                3 => (Math.Sin(2 * Math.PI * 55 * t) + .25 * Math.Sin(2 * Math.PI * 110 * t)) * Math.Exp(-t * 6),
                4 => (Math.Sin(2 * Math.PI * 164.81 * t) + .5 * Math.Sin(2 * Math.PI * 329.62 * t) + .2 * Math.Sin(2 * Math.PI * 494.43 * t)) * Math.Exp(-t * 9),
                _ => (Math.Sin(2 * Math.PI * 220 * t) + .3 * Math.Sin(2 * Math.PI * 277.18 * t) + .3 * Math.Sin(2 * Math.PI * 329.63 * t)) * Math.Exp(-t * 5)
            };
            data[i] = (float)(value * attack * .6);
        }
        return new(data);
    }
}
