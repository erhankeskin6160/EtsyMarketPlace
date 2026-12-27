namespace EtsyMarketPlace.Infrastructure.Mcp;

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Mcp.Media;

public sealed class FileSystemMcpMediaStorage : IMcpMediaStorage
{
    private readonly string _rootDirectory;

    public FileSystemMcpMediaStorage(McpMediaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _rootDirectory = Path.GetFullPath(options.StorageDirectory);
        Directory.CreateDirectory(_rootDirectory);
    }

    public async Task SaveAsync(string fileName, byte[] data, CancellationToken cancellationToken = default)
    {
        var safePath = ResolveSafePath(fileName)
            ?? throw new ArgumentException("Geçersiz medya dosya adı.", nameof(fileName));

        Directory.CreateDirectory(_rootDirectory);
        await File.WriteAllBytesAsync(safePath, data, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string fileName, CancellationToken cancellationToken = default)
    {
        var safePath = ResolveSafePath(fileName);
        if (safePath is null || !File.Exists(safePath))
            return Task.FromResult<Stream?>(null);

        Stream stream = new FileStream(safePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Task.FromResult<Stream?>(stream);
    }

    public Task<int> PruneExpiredAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_rootDirectory))
            return Task.FromResult(0);

        var cutoff = DateTime.UtcNow.Subtract(maxAge);
        var removed = 0;

        foreach (var filePath in Directory.EnumerateFiles(_rootDirectory))
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            try
            {
                var info = new FileInfo(filePath);
                if (info.LastWriteTimeUtc < cutoff)
                {
                    info.Delete();
                    removed++;
                }
            }
            catch
            {
                // Silinemeyen dosya bir sonraki temizlikte yeniden denenir.
            }
        }

        return Task.FromResult(removed);
    }

    private string? ResolveSafePath(string fileName)
    {
        if (!McpMediaStagingService.IsValidStoredFileName(fileName))
            return null;

        var combined = Path.GetFullPath(Path.Combine(_rootDirectory, fileName.Trim().ToLowerInvariant()));
        var rootWithSep = _rootDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _rootDirectory
            : _rootDirectory + Path.DirectorySeparatorChar;

        return combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
            ? combined
            : null;
    }
}
