using YuiImport.Domain.Entities;

namespace YuiImport.Application.Interfaces;

public interface ICustomerBulkWriter
{
    /// <summary>
    /// Inserts customers in bulk and returns source record numbers skipped because
    /// CustomerId or NationalId already exists.
    /// </summary>
    Task<IReadOnlyList<int>> InsertAsync(
        IReadOnlyCollection<Customer> customers,
        CancellationToken cancellationToken);
}
