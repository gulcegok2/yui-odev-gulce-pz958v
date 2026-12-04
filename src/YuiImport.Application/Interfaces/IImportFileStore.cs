namespace YuiImport.Application.Interfaces;

public interface IImportFileStore
{
    Task<string> SaveAsync(Guid jobId, Stream content, long maxBytes, CancellationToken cancellationToken);
    void Delete(Guid jobId);
    void DeleteFinal(Guid jobId);
    void DeletePartial(Guid jobId);
    IEnumerable<Guid> FindStalePartialFileIds(DateTimeOffset modifiedBefore);
    IEnumerable<Guid> FindOldFinalFileIds(DateTimeOffset modifiedBefore);
}
