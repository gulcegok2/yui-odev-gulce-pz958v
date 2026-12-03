using YuiImport.Application.Common;
using YuiImport.Application.DTOs;
using YuiImport.Application.Imports;
using YuiImport.Application.Interfaces;

namespace YuiImport.Application.Customers;

public sealed class CustomerQueryService
{
    private readonly ICustomerRepository _customers;

    public CustomerQueryService(ICustomerRepository customers)
    {
        _customers = customers;
    }

    public async Task<(IReadOnlyList<CustomerDto> Items, int Total)> ListAsync(
        Guid? importJobId,
        string? customerId,
        string? nationalId,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        var result = await _customers.ListAsync(
            importJobId,
            customerId,
            nationalId,
            page.Skip,
            page.NormalizedPageSize,
            cancellationToken);
        return (result.Items.Select(ImportJobMapper.ToDto).ToArray(), result.Total);
    }

    public async Task<CustomerDto?> FindAsync(long id, CancellationToken cancellationToken)
    {
        var customer = await _customers.FindAsync(id, cancellationToken);
        return customer is null ? null : ImportJobMapper.ToDto(customer);
    }
}
