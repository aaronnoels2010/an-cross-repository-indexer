using System.IO.Compression;
using System.Runtime.CompilerServices;
using DepIndex.Core.Sources;

namespace DepIndex.Sources;

/// <summary>
/// Keeps the content of every blob it reads in a folder, as one gzip file per blob SHA (D36). A Git blob never changes
/// for one SHA, so an entry is valid for ever. A new keyword or a parser change then re-reads files from disk and not
/// from the network. The cache is an optimisation: an unreadable or unwritable entry falls back to the inner source.
/// </summary>
public sealed class BlobCachingSource(ISourceConnector inner, string folder, long maxBytes = long.MaxValue) : ISourceConnector
{
    public string Name => inner.Name;

    public IAsyncEnumerable<RepoRef> ListReposAsync(CancellationToken cancellationToken = default) =>
        inner.ListReposAsync(cancellationToken);

    public Task<RepoSnapshot?> GetSnapshotAsync(RepoRef repo, CancellationToken cancellationToken = default) =>
        inner.GetSnapshotAsync(repo, cancellationToken);

    public async Task<byte[]> ReadFileAsync(RepoRef repo, FileEntry file, CancellationToken cancellationToken = default)
    {
        // The SHA comes from a remote system and becomes a file name: accept hexadecimal only.
        var path = IsHex(file.BlobSha) ? PathFor(file.BlobSha) : null;
        if (path is not null && await TryReadAsync(path, cancellationToken) is { } hit)
        {
            return hit;
        }

        var bytes = await inner.ReadFileAsync(repo, file, cancellationToken);
        if (path is not null && bytes.Length <= maxBytes)
        {
            await TryWriteAsync(path, bytes, cancellationToken);
        }

        return bytes;
    }

    private string PathFor(string sha) => Path.Combine(folder, sha[..2], sha + ".gz");

    private static bool IsHex(string sha) => sha.Length >= 4 && sha.All(char.IsAsciiHexDigit);

    private static async Task<byte[]?> TryReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null; // missing, half written or damaged: read it again from the source
        }
    }

    private static async Task TryWriteAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        // Write to a unique temp name and move, so a reader never sees a half written file.
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var stream = new GZipStream(File.Create(temp), CompressionLevel.Fastest))
            {
                await stream.WriteAsync(bytes, cancellationToken);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // A stale temp file is harmless.
            }
        }
    }
}
