using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Exceptions;

namespace YuiImport.Infrastructure.Storage;

public sealed class LocalImportFileStore : IImportFileStore
{
    private readonly string _root;

    public LocalImportFileStore(IOptions<ImportOptions> options)
    {
        _root = options.Value.StoragePath;
    }

    public async Task<string> SaveAsync(Guid jobId, Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_root);
        var partial = Path.Combine(_root, $"{jobId:N}.csv.partial");
        var finalPath = Path.Combine(_root, $"{jobId:N}.csv");
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                        throw new DomainException("The CSV file exceeds the configured upload limit.");
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                await file.FlushAsync(cancellationToken);
            }

            File.Move(partial, finalPath);
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
        catch
        {
            DeleteIfExists(partial);
            DeleteIfExists(finalPath);
            throw;
        }
    }

    public void Delete(Guid jobId)
    {
        DeleteIfExists(Path.Combine(_root, $"{jobId:N}.csv"));
        DeleteIfExists(Path.Combine(_root, $"{jobId:N}.csv.partial"));
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
