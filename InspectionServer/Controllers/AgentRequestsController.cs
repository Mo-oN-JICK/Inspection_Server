using System.Text.Json;
using InspectionServer.Data;
using InspectionServer.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InspectionServer.Controllers;

[ApiController]
[Route("api/v1/agent-requests")]
public sealed class AgentRequestsController(InspectionDbContext db) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<AgentRequestResponse>> Create(CreateAgentRequest request)
    {
        var item = new AgentRequest
        {
            MachineId = request.MachineId,
            RequestType = request.RequestType,
            PayloadJson = request.Payload?.GetRawText()
        };
        db.AgentRequests.Add(item);
        await db.SaveChangesAsync();
        return Ok(ToResponse(item));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AgentRequestResponse>>> Poll([FromQuery(Name = "machine_id")] string machineId)
    {
        if (string.IsNullOrWhiteSpace(machineId))
            return BadRequest(new { status = "error", saved = false, message = "machine_id is required." });

        var items = await db.AgentRequests
            .Where(x => x.MachineId == machineId && x.Status == "pending")
            .OrderBy(x => x.CreatedAt)
            .Take(50)
            .ToListAsync();

        foreach (var item in items)
            item.LastPolledAt = DateTimeOffset.UtcNow;
        if (items.Count > 0)
            await db.SaveChangesAsync();

        return Ok(items.Select(ToResponse).ToList());
    }

    [HttpPost("{id:guid}/ack")]
    public async Task<IActionResult> Acknowledge(Guid id, AcknowledgeAgentRequest request)
    {
        var item = await db.AgentRequests.SingleOrDefaultAsync(x => x.Id == id && x.MachineId == request.MachineId);
        if (item is null)
            return NotFound(new { status = "error", saved = false, message = "Agent request not found." });

        item.Status = "acknowledged";
        item.AcknowledgedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new { status = "success", saved = true, received_id = item.Id });
    }

    private static AgentRequestResponse ToResponse(AgentRequest item) => new(
        item.Id,
        item.RequestType,
        item.PayloadJson is null ? null : JsonDocument.Parse(item.PayloadJson).RootElement.Clone(),
        item.CreatedAt);
}
