using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using YuiImport.Application.Common;
using YuiImport.Application.Customers;
using YuiImport.Application.DTOs;

namespace YuiImport.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Reader")]
[Route("api/customers")]
public sealed class CustomersController : ControllerBase
{
    private readonly CustomerQueryService _customers;

    public CustomersController(CustomerQueryService customers)
    {
        _customers = customers;
    }

    [HttpGet]
    public async Task<ActionResult<PageDto<CustomerDto>>> List(
        [FromQuery] Guid? importJobId,
        [FromQuery] string? customerId,
        [FromQuery] string? nationalId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var request = new PageRequest { Page = page, PageSize = pageSize };
        var result = await _customers.ListAsync(importJobId, customerId, nationalId, request, cancellationToken);
        return Ok(new PageDto<CustomerDto>(result.Items, result.Total, request.NormalizedPage, request.NormalizedPageSize));
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<CustomerDto>> Get(long id, CancellationToken cancellationToken)
    {
        var customer = await _customers.FindAsync(id, cancellationToken);
        return customer is null ? NotFound() : Ok(customer);
    }
}
