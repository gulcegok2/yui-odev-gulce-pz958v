using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Exceptions;

namespace YuiImport.Infrastructure.Storage;

public sealed class LocalImportFileStore : IImportFileStore
{
    private const string FinalSuffix = ".csv";
    private const string PartialSuffix = ".csv.partial";
    private readonly string _root;

    public LocalImportFileStore(IOptions<ImportOptions> options)
    {
        _root = options.Value.StoragePath;
    }

    public async Task<string> SaveAsync(Guid jobId, Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_root);
        var partial = PartialPath(jobId);
        var finalPath = FinalPath(jobId);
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
        DeleteFinal(jobId);
        DeletePartial(jobId);
    }

    public void DeleteFinal(Guid jobId) => DeleteIfExists(FinalPath(jobId));

    public void DeletePartial(Guid jobId) => DeleteIfExists(PartialPath(jobId));

    public IEnumerable<Guid> FindStalePartialFileIds(DateTimeOffset modifiedBefore) =>
        FindFileIds(PartialSuffix, modifiedBefore);

    public IEnumerable<Guid> FindOldFinalFileIds(DateTimeOffset modifiedBefore) =>
        FindFileIds(FinalSuffix, modifiedBefore);

    private IEnumerable<Guid> FindFileIds(string suffix, DateTimeOffset modifiedBefore)
    {
        if (!Directory.Exists(_root))
            yield break;

        foreach (var path in Directory.EnumerateFiles(_root, "*" + suffix, SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(path);
            if (!fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                continue;

            var idText = fileName[..^suffix.Length];
            if (!Guid.TryParseExact(idText, "N", out var id))
                continue;

            DateTime lastWriteUtc;
            try
            {
                lastWriteUtc = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception exception) when (
                exception is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
            {
                continue;
            }

            if (lastWriteUtc >= modifiedBefore.UtcDateTime)
                continue;

            yield return id;
        }
    }

    private string FinalPath(Guid jobId) => Path.Combine(_root, $"{jobId:N}{FinalSuffix}");

    private string PartialPath(Guid jobId) => Path.Combine(_root, $"{jobId:N}{PartialSuffix}");

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
