using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Z18.Studio;

public static class LocalEngine
{
    const string Magic = "Z18ENGN1";
    const int TrailerSize = 32 + 8 + 8;
    static readonly SemaphoreSlim Gate = new(1, 1);
    static string? directory;
    public static Func<Task<bool>>? Consent { get; set; }
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Z18.Studio", "engine");
    public static void Forget() => directory = null;

    public static async Task<string> Ensure(Action<string>? progress = null, CancellationToken token = default)
    {
        await Gate.WaitAsync(token);
        try
        {
            if (directory != null) return directory;
            string? manual = ManualDirectory();
            if (manual != null)
            {
                Validate(manual);
                return directory = manual;
            }
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Nelze zjistit cestu k aplikaci.");
            var (hash, offset, length) = ReadTrailer(exe);
            string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Z18.Studio", "engine", hash);
            if (File.Exists(Path.Combine(cache, ".ready")))
            {
                Validate(cache);
                return directory = cache;
            }
            if (Consent != null && !await Consent()) throw new OperationCanceledException("Rozbalení nástrojů nebylo povoleno.");
            progress?.Invoke("Připravuji lokální nástroje a AI model. Poprvé to může trvat několik minut…");
            string staging = cache + "-" + Guid.NewGuid().ToString("N");
            try
            {
                await Task.Run(() => Extract(exe, hash, offset, length, staging, cache, progress, token), token);
                return directory = cache;
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }
        finally { Gate.Release(); }
    }

    static string? ManualDirectory()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--engine-dir");
        if (index >= 0 && index + 1 < args.Length) return Path.GetFullPath(args[index + 1]);
        string? variable = Environment.GetEnvironmentVariable("Z18_ENGINE_DIR");
        return string.IsNullOrWhiteSpace(variable) ? null : Path.GetFullPath(variable);
    }

    static (string Hash, long Offset, long Length) ReadTrailer(string exe)
    {
        using var stream = File.OpenRead(exe);
        if (stream.Length < TrailerSize) throw Missing();
        stream.Seek(-TrailerSize, SeekOrigin.End);
        var trailer = new byte[TrailerSize];
        stream.ReadExactly(trailer);
        if (Encoding.ASCII.GetString(trailer, 40, 8) != Magic) throw Missing();
        long length = BitConverter.ToInt64(trailer, 32);
        long offset = stream.Length - TrailerSize - length;
        if (length <= 0 || offset <= 0) throw new InvalidDataException("Audio balíček v aplikaci je poškozený.");
        return (Convert.ToHexString(trailer, 0, 32).ToLowerInvariant(), offset, length);
    }

    static InvalidOperationException Missing() =>
        new("Toto sestavení neobsahuje lokální audio balíček. Použijte plné vydání aplikace (EXE z GitHub Releases) nebo spusťte run.cmd.");

    static void Extract(string exe, string hash, long offset, long length, string staging, string cache, Action<string>? progress, CancellationToken token)
    {
        using var file = File.OpenRead(exe);
        using (var sha = SHA256.Create())
        {
            file.Position = offset;
            var buffer = new byte[1 << 20];
            long left = length;
            while (left > 0)
            {
                token.ThrowIfCancellationRequested();
                int read = file.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (read == 0) throw new InvalidDataException("Audio balíček je neúplný.");
                sha.TransformBlock(buffer, 0, read, null, 0);
                left -= read;
            }
            sha.TransformFinalBlock([], 0, 0);
            if (Convert.ToHexString(sha.Hash!).ToLowerInvariant() != hash) throw new InvalidDataException("Audio balíček je poškozený. Stáhněte aplikaci znovu.");
        }
        using var archive = new ZipArchive(new SubStream(file, offset, length), ZipArchiveMode.Read);
        Directory.CreateDirectory(staging);
        string prefix = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        for (int i = 0; i < archive.Entries.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = archive.Entries[i];
            string path = Path.GetFullPath(Path.Combine(staging, entry.FullName));
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Neplatná cesta v balíčku.");
            if (entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
            if (i % 80 == 0) progress?.Invoke($"Příprava lokálních nástrojů: {i * 100 / archive.Entries.Count} %");
        }
        Validate(staging);
        File.WriteAllText(Path.Combine(staging, ".ready"), hash);
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        try { Directory.Move(staging, cache); }
        catch (IOException) when (File.Exists(Path.Combine(cache, ".ready"))) { Validate(cache); }
    }

    static void Validate(string path)
    {
        foreach (string file in new[] { "ffmpeg.exe", "separate.py", Path.Combine("python", "python.exe") })
            if (!File.Exists(Path.Combine(path, file))) throw new InvalidDataException($"V lokálním balíčku chybí {file}.");
    }

    sealed class SubStream(Stream inner, long start, long length) : Stream
    {
        long position;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => position; set => position = Math.Clamp(value, 0, length); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            long left = length - position;
            if (left <= 0) return 0;
            inner.Position = start + position;
            int read = inner.Read(buffer, offset, (int)Math.Min(count, left));
            position += read;
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => position + offset,
            _ => length + offset
        };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
