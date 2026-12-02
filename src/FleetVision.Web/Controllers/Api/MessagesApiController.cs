using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Application.Services;
using FleetVision.Core.DTOs;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Route("api/messages")]
public class MessagesApiController : ControllerBase
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;
    private readonly IFleetCommunicationService _commService;

    public MessagesApiController(
        IFleetDataStore store,
        IFleetAuthorizationService authService,
        IFleetCommunicationService commService)
    {
        _store = store;
        _authService = authService;
        _commService = commService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<FleetMessageDto>>> GetMessages([FromQuery] int limit = 100)
    {
        var access = await _authService.GetAccessContextAsync(User);
        var fleets = (await _store.GetFleetsAsync()).ToDictionary(f => f.Id, f => f.Name);

        var messages = access.IsManager
            ? await _store.GetSentMessagesForFleetsAsync(access.ManagedFleetIds, limit)
            : await _store.GetMessagesForUserAsync(access.UserId, access.DriverId, access.AuthorizedVehicleIds, access.DriverFleetId, limit);

        return Ok(messages.Select(m => FleetCommunicationService.ToDto(m, fleets.GetValueOrDefault(m.FleetId, ""))).ToList());
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("send")]
    public async Task<IActionResult> SendMessage([FromBody] SendFleetMessageDto dto)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var (authorized, messages, error) = await _commService.SendMessageAsync(User, dto);
        if (!authorized)
            return StatusCode(403, new { message = error ?? "Forbidden." });

        if (error != null)
            return BadRequest(new { message = error });

        return Ok(new { success = true, count = messages.Count, messages });
    }

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkAsRead(long id)
    {
        var msg = await _store.GetFleetMessageByIdAsync(id);
        if (msg == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        bool isRecipient =
            msg.RecipientUserId == access.UserId ||
            (access.DriverId.HasValue && msg.RecipientDriverId == access.DriverId.Value) ||
            (msg.RecipientVehicleId.HasValue && access.AuthorizedVehicleIds.Contains(msg.RecipientVehicleId.Value)) ||
            (access.DriverFleetId.HasValue && msg.FleetId == access.DriverFleetId.Value && msg.TargetScope == "FleetBroadcast") ||
            (access.IsManager && access.ManagedFleetIds.Contains(msg.FleetId));

        if (!isRecipient)
            return StatusCode(403, new { message = "Forbidden: you are not an authorized recipient of this message." });

        await _store.MarkFleetMessageReadAsync(id);
        return Ok(new { success = true });
    }
}
