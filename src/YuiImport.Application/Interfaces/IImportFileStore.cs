namespace YuiImport.Application.Interfaces;

public interface IImportFileStore
{
    Task<string> SaveAsync(Guid jobId, Stream content, long maxBytes, CancellationToken cancellationToken);
    void Delete(Guid jobId);
}
