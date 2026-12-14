using IpmiFanControl.Core.Dtos;
using IpmiFanControl.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace IpmiFanControl.Api.Controllers;

[ApiController]
[Route("api/servers")]
public sealed class ServersController(
    ServerInventoryService inventory,
    ProfileChangeService profileChanges) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FleetServerDto>>> List([FromQuery] string? sort, CancellationToken ct)
        => Ok(await inventory.ListFleetAsync(sort, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ServerDetailDto>> Get(Guid id, CancellationToken ct)
    {
        var server = await inventory.GetServerAsync(id, ct);
        return server is null ? NotFound() : Ok(server);
    }

    [HttpPost]
    public async Task<ActionResult<ServerDetailDto>> Add([FromBody] AddServerRequest request, CancellationToken ct)
    {
        try
        {
            var server = await inventory.AddServerAsync(request, ct);
            return CreatedAtAction(nameof(Get), new { id = server.Id }, server);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id:guid}/discover")]
    public async Task<ActionResult<ServerDetailDto>> Rediscover(Guid id, CancellationToken ct)
    {
        var server = await inventory.RediscoverAsync(id, ct);
        return server is null ? NotFound() : Ok(server);
    }

    [HttpPut("{id:guid}/limits")]
    public async Task<ActionResult<ServerDetailDto>> UpdateLimits(Guid id, [FromBody] UpdateLimitsRequest request, CancellationToken ct)
    {
        var server = await inventory.UpdateLimitsAsync(id, request, ct);
        return server is null ? NotFound() : Ok(server);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => await inventory.DeleteServerAsync(id, ct) ? NoContent() : NotFound();

    [HttpGet("{id:guid}/history")]
    public async Task<ActionResult<HistoryResponseDto>> History(Guid id, CancellationToken ct)
        => Ok(await inventory.GetHistoryAsync(id, ct));

    [HttpPost("{id:guid}/profiles")]
    public async Task<ActionResult> ApplyProfile(Guid id, [FromBody] ApplyProfileRequest request, CancellationToken ct)
    {
        try
        {
            var audit = await profileChanges.ApplyAsync(id, request.ProfileId, ct);
            return Ok(audit);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}
