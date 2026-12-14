using IpmiFanControl.Core.Dtos;
using IpmiFanControl.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace IpmiFanControl.Api.Controllers;

[ApiController]
[Route("api/setup")]
public sealed class SetupController(ServerInventoryService inventory) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SetupStatusDto>> Get(CancellationToken ct)
        => Ok(await inventory.GetSetupStatusAsync(ct));

    [HttpPut("ipmitool")]
    public async Task<ActionResult<SetupStatusDto>> SetIpmitool([FromBody] SetupIpmitoolRequest request, CancellationToken ct)
    {
        await inventory.ConfigureIpmitoolAsync(request, ct);
        return Ok(await inventory.GetSetupStatusAsync(ct));
    }
}
