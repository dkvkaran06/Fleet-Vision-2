using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Route("api/alerts")]
public class AlertsApiController : ControllerBase
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;
    private readonly IFleetCommunicationService _commService;

    public AlertsApiController(
        IFleetDataStore store,
        IFleetAuthorizationService authService,
        IFleetCommunicationService commService)
    {
        _store = store;
        _authService = authService;
        _commService = commService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<AlertDto>>> GetAlerts([FromQuery] string? severity, [FromQuery] int? vehicleId, [FromQuery] int limit = 50)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (vehicleId.HasValue)
        {
            var v = await _store.GetVehicleByIdAsync(vehicleId.Value);
            if (v == null) return NotFound();
            if (!access.AuthorizedVehicleIds.Contains(vehicleId.Value))
                return StatusCode(403, new { message = "Forbidden: you are not authorized to view alerts for this vehicle." });
        }

        var list = (await _store.GetAlertsAsync(severity, vehicleId, unackOnly: false, limit: Math.Max(limit, 100)))
            .Where(a => IsAlertAuthorized(access, a))
            .Take(limit)
            .ToList();

        return Ok(list.Select(ToDto).ToList());
    }

    [HttpGet("active")]
    public async Task<ActionResult<object>> GetActiveAlerts()
    {
        var access = await _authService.GetAccessContextAsync(User);
        var authorized = (await _store.GetAlertsAsync(unackOnly: true, limit: 200))
            .Where(a => IsAlertAuthorized(access, a))
            .ToList();

        return Ok(new
        {
            count = authorized.Count,
            alerts = authorized.Take(8).Select(ToDto).ToList()
        });
    }

    [HttpPost("sos")]
    public async Task<IActionResult> TriggerSos([FromBody] TriggerSosDto dto)
    {
        var (authorized, payload, error) = await _commService.TriggerSosAsync(User, dto ?? new TriggerSosDto());
        if (!authorized)
            return StatusCode(403, new { message = error ?? "Forbidden." });

        if (payload == null)
            return BadRequest(new { message = error ?? "Unable to trigger SOS alert." });

        return Ok(new { success = true, sos = payload });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("sos/{id}/status")]
    public async Task<IActionResult> UpdateSosStatus(long id, [FromBody] string status)
    {
        var alert = await _store.GetAlertByIdAsync(id);
        if (alert == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!IsManagerAlertAuthorized(access, alert))
            return StatusCode(403, new { message = "Forbidden: SOS alert belongs to another fleet." });

        var normalized = status?.Trim() switch
        {
            "Resolved" => "Resolved",
            "Acknowledged" => "Acknowledged",
            _ => "Active"
        };

        await _store.UpdateAlertSosStatusAsync(id, normalized, User.Identity?.Name ?? "Administrator");
        return Ok(new { success = true, sosStatus = normalized });
    }

    [HttpPut("{id}/acknowledge")]
    public async Task<IActionResult> AcknowledgeAlert(long id)
    {
        var alert = await _store.GetAlertByIdAsync(id);
        if (alert == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!IsAlertAuthorized(access, alert))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to acknowledge this alert." });

        var ok = await _store.AcknowledgeAlertAsync(id, User.Identity?.Name ?? "Operator");
        if (!ok) return NotFound();
        return Ok(new { success = true, message = "Alert acknowledged." });
    }

    [HttpPut("acknowledge-all")]
    public async Task<IActionResult> AcknowledgeAll()
    {
        var access = await _authService.GetAccessContextAsync(User);
        var count = await _store.AcknowledgeAlertsForVehiclesAsync(access.AuthorizedVehicleIds, User.Identity?.Name ?? "Operator");
        return Ok(new { success = true, acknowledgedCount = count });
    }

    private static bool IsManagerAlertAuthorized(FleetAccessContext access, Alert a)
        => access.AuthorizedVehicleIds.Contains(a.VehicleId) ||
           (a.FleetId.HasValue && access.ManagedFleetIds.Contains(a.FleetId.Value));

    private static bool IsAlertAuthorized(FleetAccessContext access, Alert a)
    {
        if (access.IsManager)
            return IsManagerAlertAuthorized(access, a);

        return access.AuthorizedVehicleIds.Contains(a.VehicleId) ||
               (access.DriverId.HasValue && a.DriverId == access.DriverId.Value);
    }

    private static AlertDto ToDto(Alert a) => new()
    {
        Id = a.Id,
        VehicleId = a.VehicleId,
        VehicleNumber = a.Vehicle != null ? a.Vehicle.VehicleNumber : "",
        VehicleName = a.Vehicle != null ? a.Vehicle.VehicleName : "",
        FleetId = a.FleetId ?? a.Vehicle?.FleetId,
        FleetName = a.Fleet?.Name ?? a.Vehicle?.Fleet?.Name,
        DriverId = a.DriverId,
        DriverName = a.DriverName,
        EmergencyMessage = a.EmergencyMessage,
        SosStatus = a.SosStatus,
        AlertType = a.AlertType,
        Severity = a.Severity,
        Title = a.Title,
        Description = a.Description,
        Latitude = a.Latitude,
        Longitude = a.Longitude,
        CreatedAt = a.CreatedAt,
        IsAcknowledged = a.IsAcknowledged,
        AcknowledgedBy = a.AcknowledgedBy,
        AcknowledgedAt = a.AcknowledgedAt
    };
}
