using YuiImport.Domain.Entities;

namespace YuiImport.Application.Interfaces;

public interface ICustomerRepository
{
    Task<(IReadOnlyList<Customer> Items, int Total)> ListAsync(
        Guid? importJobId,
        string? customerId,
        string? nationalId,
        int skip,
        int take,
        CancellationToken cancellationToken);
    Task<Customer?> FindAsync(long id, CancellationToken cancellationToken);
}
