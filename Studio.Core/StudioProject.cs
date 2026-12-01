using System.IO.Compression;
using System.Text.Json;

namespace Z18.Core;

public sealed record ProjectTrack(string Name, AudioClip Audio);
public sealed record StudioProject(BeatPattern Beat, List<ProjectTrack> Tracks);
public static class ProjectFile
{
    sealed record Manifest(int Version, BeatPattern Beat, string[] Names);
    public static void Save(string path, StudioProject project)
    {
        project.Beat.Validate();
        if (project.Tracks.Count > 30) throw new InvalidDataException("Projekt může obsahovat nejvýše 30 nahrávek.");
        string staging = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var archive = ZipFile.Open(staging, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("project.json").Open()))
                    writer.Write(JsonSerializer.Serialize(new Manifest(1, project.Beat, project.Tracks.Select(t => t.Name).ToArray())));
                for (int i = 0; i < project.Tracks.Count; i++)
                {
                    using var stream = archive.CreateEntry($"audio/{i}.wav", CompressionLevel.Fastest).Open();
                    project.Tracks[i].Audio.WriteWave(stream);
                }
            }
            File.Move(staging, path, true);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
    public static StudioProject Load(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var metadata = archive.GetEntry("project.json") ?? throw new InvalidDataException("Chybí metadata projektu.");
        if (metadata.Length > 100_000) throw new InvalidDataException("Neplatná metadata projektu.");
        using var reader = new StreamReader(metadata.Open());
        var manifest = JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd()) ?? throw new InvalidDataException("Neplatný projekt.");
        if (manifest.Version != 1 || manifest.Names == null || manifest.Names.Length > 30 || manifest.Beat == null)
            throw new InvalidDataException("Nepodporovaný projekt.");
        manifest.Beat.Validate();
        long bytes = 0;
        var tracks = new List<ProjectTrack>();
        for (int i = 0; i < manifest.Names.Length; i++)
        {
            var entry = archive.GetEntry($"audio/{i}.wav") ?? throw new InvalidDataException("Chybí zvuková stopa.");
            bytes += entry.Length;
            if (entry.Length > AudioClip.MaximumFrames * 4L + 4096 || bytes > 700_000_000) throw new InvalidDataException("Projekt je příliš velký.");
            using var input = entry.Open();
            using var stream = new MemoryStream();
            input.CopyTo(stream); stream.Position = 0;
            tracks.Add(new(manifest.Names[i], AudioClip.ReadWave(stream)));
        }
        return new(manifest.Beat, tracks);
    }
}
