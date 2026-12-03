using Microsoft.EntityFrameworkCore;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Infrastructure.Repositories;

public sealed class EfCustomerRepository : ICustomerRepository
{
    private readonly ImportDbContext _db;

    public EfCustomerRepository(ImportDbContext db)
    {
        _db = db;
    }

    public async Task<(IReadOnlyList<Customer> Items, int Total)> ListAsync(
        Guid? importJobId,
        string? customerId,
        string? nationalId,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.Customers.AsNoTracking();
        if (importJobId is not null)
            query = query.Where(customer => customer.ImportJobId == importJobId);
        if (!string.IsNullOrWhiteSpace(customerId))
            query = query.Where(customer => customer.CustomerId == customerId);
        if (!string.IsNullOrWhiteSpace(nationalId))
            query = query.Where(customer => customer.NationalId == nationalId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(customer => customer.Id).Skip(skip).Take(take).ToListAsync(cancellationToken);
        return (items, total);
    }

    public Task<Customer?> FindAsync(long id, CancellationToken cancellationToken) =>
        _db.Customers.AsNoTracking().FirstOrDefaultAsync(customer => customer.Id == id, cancellationToken);
}
