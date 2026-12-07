using System.IO.Compression;

namespace Cis.Abstractions;

public static class CisArchiveSafety
{
    public static void ExtractZip(
        string archivePath,
        string destination,
        int maximumEntries,
        long maximumExpandedBytes)
    {
        if (maximumEntries <= 0) throw new ArgumentOutOfRangeException(nameof(maximumEntries));
        if (maximumExpandedBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumExpandedBytes));

        Directory.CreateDirectory(destination);
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > maximumEntries)
            throw new InvalidDataException($"Archive exceeds the {maximumEntries} entry limit.");

        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = maximumExpandedBytes;
        foreach (var entry in archive.Entries)
        {
            var relative = entry.FullName.Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrWhiteSpace(relative)) continue;
            if (!identities.Add(relative))
                throw new InvalidDataException($"Archive contains a duplicate path: {entry.FullName}");
            if (IsSymbolicLink(entry))
                throw new InvalidDataException($"Archive contains a symbolic-link entry: {entry.FullName}");
            if (!CisPathSafety.TryResolveUnderRoot(destination, relative, out var target))
                throw new InvalidDataException($"Archive contains an escaping or invalid path: {entry.FullName}");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            if (entry.Length < 0 || entry.Length > remaining)
                throw new InvalidDataException($"Archive exceeds the {maximumExpandedBytes} byte expanded-size limit.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var limitedOutput = new LimitedArchiveOutput(output, remaining);
            input.CopyTo(limitedOutput);
            remaining = limitedOutput.Remaining;
        }
    }

    private sealed class LimitedArchiveOutput(Stream output, long remaining) : Stream
    {
        public long Remaining { get; private set; } = remaining;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => output.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > Remaining)
                throw new InvalidDataException("Archive expanded-size limit was exceeded while extracting an entry.");
            output.Write(buffer);
            Remaining -= buffer.Length;
        }
    }

    private static bool IsSymbolicLink(ZipArchiveEntry entry)
    {
        // The ZIP external attributes store the Unix type in the upper word.
        const int UnixFileTypeMask = unchecked((int)0xF0000000);
        const int UnixSymbolicLink = unchecked((int)0xA0000000);
        var attributes = entry.ExternalAttributes;
        var unixMode = attributes & UnixFileTypeMask;
        var windowsAttributes = (FileAttributes)(attributes & 0xFFFF);
        return unixMode == UnixSymbolicLink || windowsAttributes.HasFlag(FileAttributes.ReparsePoint);
    }
}
