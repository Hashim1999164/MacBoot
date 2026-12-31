using System.Buffers;
using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Packages.Images;
using Microsoft.Win32.SafeHandles;

namespace MacBoot.Downloader;

public enum DownloadStage
{
    /// <summary>What's already in the folder is compared with Apple's checksums.</summary>
    CheckingFile,
    Downloading,
}

public readonly record struct DownloadProgress(DownloadStage Stage, long Done, long Total);

/// <summary>
/// Downloads an installer in pieces of 10 MiB, several at a time. Apple publishes a checksum for each piece, and only a piece
/// that matches is written to the file. The file ends in ".part" until it's complete.
/// To go on after a pause, a crash or a restart, nothing has to be remembered: the pieces in the file are compared with the
/// same checksums, and whatever is missing or wrong is downloaded.
/// </summary>
/// <param name="look">How much space a folder has, and in which format its drive is. Null when nobody knows.</param>
public sealed class InstallerDownload(AppleServer server, Func<string, (long Free, string Format)?> look)
{
    /// <summary>How many pieces are on their way at the same time. In a test, more didn't make it any faster.</summary>
    private const int Connections = 6;
    private const int MaxChecksums = 4 << 20;
    private const int Tries = 3;

    public InstallerDownload(AppleServer server)
        : this(server, Look)
    {
    }

    /// <summary>How much of an installer is in a folder already. Its contents are checked only when somebody wants to have it.</summary>
    public static long Existing(MacInstaller installer, string folder)
    {
        var (whole, part) = (new FileInfo(Path.Combine(folder, installer.FileName)), new FileInfo(Path.Combine(folder, installer.FileName + ".part")));
        return whole.Exists && whole.Length == installer.Size ? installer.Size : part.Exists ? Math.Min(part.Length, installer.Size - 1) : 0;
    }

    /// <summary>Returns the path of the complete file. After an error, or when it's cancelled, it can go on from there later.</summary>
    public async Task<string> RunAsync(MacInstaller installer, string folder, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        try
        {
            var pieces = await ReadChecksumsAsync(installer, cancel);
            return await Task.Run(() => RunAsync(installer, pieces, folder, progress, cancel), cancel);
        }
        catch (InvalidDataException error)
        {
            throw new MacBootException(Problems.AppleAnswerUnknown, error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Everything that can go wrong with the network has its own message by now, so this is about the folder.
            throw new MacBootException(Problems.DownloadNotSaved, error);
        }
    }

    private static (long Free, string Format)? Look(string folder)
    {
        // A folder in the network has no drive that could be asked. Then writing to it shows whether there's room.
        if (Path.GetPathRoot(Path.GetFullPath(folder)) is not { Length: > 0 } root || root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        var drive = new DriveInfo(root);
        return (drive.AvailableFreeSpace, drive.DriveFormat);
    }

    private async Task<string> RunAsync(MacInstaller installer, Piece[] pieces, string folder, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        var path = await ChooseNameAsync(installer, pieces, folder, progress, cancel);
        if (File.Exists(path))
        {
            Log.Write("The installer was downloaded before, and it's correct.");
            return path;
        }

        var part = path + ".part";
        using (var file = File.OpenHandle(part, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous))
        {
            var length = RandomAccess.GetLength(file);
            RequireRoom(folder, installer.Size, installer.Size - length);
            var isThere = await CheckAsync(file, pieces, length, progress, cancel);
            Log.Write($"Downloading {installer.Name} ({installer.Build}). {isThere.Count(there => there)} of {pieces.Length} pieces are there.");
            using var meter = new Meter(progress, DownloadStage.Downloading, pieces.Where((_, i) => isThere[i]).Sum(piece => (long)piece.Size), installer.Size);
            await Parallel.ForEachAsync(pieces.Where((_, i) => !isThere[i]), new ParallelOptions { MaxDegreeOfParallelism = Connections, CancellationToken = cancel },
                async (piece, stop) => await FetchAsync(installer.Package, piece, file, meter, stop));
            RandomAccess.SetLength(file, installer.Size);
            RandomAccess.FlushToDisk(file);
        }

        File.Move(part, path);
        Log.Write("The download is complete.");
        return path;
    }

    private async Task<Piece[]> ReadChecksumsAsync(MacInstaller installer, CancellationToken cancel)
    {
        var list = new Chunklist(await server.ReadAsync(installer.Checksums, MaxChecksums, cancel) ?? throw new MacBootException(Problems.DownloadGone));
        if (list.ImageSize != installer.Size)
        {
            throw new InvalidDataException("The checksums are for a file of another size.");
        }

        var pieces = new Piece[list.Chunks.Count];
        long start = 0;
        for (var i = 0; i < pieces.Length; i++)
        {
            pieces[i] = new Piece(start, list.Chunks[i].Size, list.Chunks[i].Hash);
            start += pieces[i].Size;
        }

        return pieces;
    }

    /// <summary>The path of the finished installer if it's there already, and otherwise one that's free. A file that's something else stays as it is.</summary>
    private static async Task<string> ChooseNameAsync(MacInstaller installer, Piece[] pieces, string folder, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        for (var number = 1; ; number++)
        {
            var path = Path.Combine(folder, number == 1 ? installer.FileName : $"{Path.GetFileNameWithoutExtension(installer.FileName)} {number}.pkg");
            if (!File.Exists(path))
            {
                return path;
            }

            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous);
            if (RandomAccess.GetLength(file) == installer.Size && (await CheckAsync(file, pieces, installer.Size, progress, cancel)).All(isThere => isThere))
            {
                return path;
            }
        }
    }

    private static async Task<bool[]> CheckAsync(SafeFileHandle file, Piece[] pieces, long length, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        var isThere = new bool[pieces.Length];
        using var meter = new Meter(progress, DownloadStage.CheckingFile, 0, length);
        await Parallel.ForEachAsync(Enumerable.Range(0, pieces.Count(piece => piece.Start + piece.Size <= length)), new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount), CancellationToken = cancel },
            async (i, stop) =>
            {
                var piece = pieces[i];
                var buffer = ArrayPool<byte>.Shared.Rent(piece.Size);
                try
                {
                    var filled = 0;
                    for (int count; filled < piece.Size && (count = await RandomAccess.ReadAsync(file, buffer.AsMemory(filled, piece.Size - filled), piece.Start + filled, stop)) > 0;)
                    {
                        filled += count;
                    }

                    isThere[i] = filled == piece.Size && piece.Matches(buffer);
                    meter.Add(piece.Size);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            });
        return isThere;
    }

    private async Task FetchAsync(Uri address, Piece piece, SafeFileHandle file, Meter meter, CancellationToken cancel)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(piece.Size);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                await server.ReadPieceAsync(address, piece.Start, buffer.AsMemory(0, piece.Size), meter.Add, cancel);
                if (piece.Matches(buffer))
                {
                    // It's complete and counted, so it's also saved when somebody stops the download right now.
                    await RandomAccess.WriteAsync(file, buffer.AsMemory(0, piece.Size), piece.Start, CancellationToken.None);
                    return;
                }

                meter.Add(-piece.Size);
                Log.Write("A piece of the download doesn't match Apple's checksum.");
                if (attempt == Tries)
                {
                    throw new MacBootException(Problems.DownloadChanged);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void RequireRoom(string folder, long size, long missing)
    {
        if (look(folder) is not { } drive)
        {
            return;
        }

        // The largest file that FAT32 can hold has 4 GiB minus one byte.
        if (drive.Format.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) && size > uint.MaxValue)
        {
            throw new MacBootException(Problems.FolderCannotHoldFile);
        }

        if (drive.Free < missing)
        {
            throw new MacBootException(Problems.FolderTooSmall(missing, drive.Free));
        }
    }

    private sealed record Piece(long Start, int Size, byte[] Hash)
    {
        public bool Matches(byte[] buffer) => SHA256.HashData(buffer.AsSpan(0, Size)).AsSpan().SequenceEqual(Hash);
    }

    /// <summary>Counts what several pieces add up to, and passes it on ten times a second. The last report is what's true at the end.</summary>
    private sealed class Meter : IDisposable
    {
        private readonly Lock _lock = new();
        private readonly IProgress<DownloadProgress> _progress;
        private readonly DownloadStage _stage;
        private readonly long _total;
        private readonly Timer _timer;
        private long _done;
        private long _reported = -1;

        public Meter(IProgress<DownloadProgress> progress, DownloadStage stage, long done, long total)
        {
            (_progress, _stage, _done, _total) = (progress, stage, done, total);
            Report();
            _timer = new Timer(_ => Report(), null, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100));
        }

        public void Add(int count) => Interlocked.Add(ref _done, count);

        public void Dispose()
        {
            _timer.Dispose();
            Report();
        }

        private void Report()
        {
            lock (_lock)
            {
                var done = Interlocked.Read(ref _done);
                if (done != _reported && _total > 0)
                {
                    _reported = done;
                    _progress.Report(new DownloadProgress(_stage, done, _total));
                }
            }
        }
    }
}
