using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Route("api/notifications")]
public class NotificationsApiController : ControllerBase
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;

    public NotificationsApiController(IFleetDataStore store, IFleetAuthorizationService authService)
    {
        _store = store;
        _authService = authService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<NotificationDto>>> GetMyNotifications([FromQuery] int limit = 50)
    {
        var access = await _authService.GetAccessContextAsync(User);
        var list = await _store.GetNotificationsForUserAsync(access.UserId, limit);

        return Ok(list.Select(n => new NotificationDto
        {
            Id = n.Id,
            UserId = n.UserId,
            FleetId = n.FleetId,
            VehicleId = n.VehicleId,
            AlertId = n.AlertId,
            SenderName = n.SenderName,
            Category = n.Category,
            Title = n.Title,
            Message = n.Message,
            NotificationType = n.NotificationType,
            IsRead = n.IsRead,
            CreatedAt = n.CreatedAt
        }).ToList());
    }

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkRead(long id)
    {
        var notif = await _store.GetNotificationByIdAsync(id);
        if (notif == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (notif.UserId != access.UserId)
            return StatusCode(403, new { message = "Forbidden: you cannot access another user's notification." });

        await _store.MarkNotificationReadAsync(id);
        return Ok(new { success = true });
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        var access = await _authService.GetAccessContextAsync(User);
        var count = await _store.MarkAllNotificationsReadAsync(access.UserId);
        return Ok(new { success = true, count });
    }
}
