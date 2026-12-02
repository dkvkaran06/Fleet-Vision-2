using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Route("api/geofences")]
public class GeofencesApiController : ControllerBase
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;

    public GeofencesApiController(IFleetDataStore store, IFleetAuthorizationService authService)
    {
        _store = store;
        _authService = authService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<GeofenceDto>>> GetGeofences()
    {
        var access = await _authService.GetAccessContextAsync(User);
        var list = (await _store.GetGeofencesAsync())
            .Where(g => g.FleetId.HasValue && access.AuthorizedFleetIds.Contains(g.FleetId.Value) &&
                        (access.IsManager || !g.VehicleId.HasValue || access.AuthorizedVehicleIds.Contains(g.VehicleId.Value)))
            .OrderBy(g => g.Name)
            .Select(g => new GeofenceDto
            {
                Id = g.Id,
                Name = g.Name,
                Description = g.Description,
                ShapeType = g.ShapeType,
                GeofenceType = g.GeofenceType,
                CenterLatitude = g.CenterLatitude,
                CenterLongitude = g.CenterLongitude,
                Radius = g.Radius,
                PolygonCoordinates = g.PolygonCoordinates,
                FleetId = g.FleetId,
                FleetName = g.Fleet?.Name,
                VehicleId = g.VehicleId,
                VehicleNumber = g.Vehicle?.VehicleNumber,
                EnforceBoundaryLock = g.EnforceBoundaryLock,
                IsActive = g.IsActive,
                CreatedAt = g.CreatedAt
            })
            .ToList();

        return Ok(list);
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("violations")]
    public async Task<ActionResult<IEnumerable<GeofenceViolationDto>>> GetViolations([FromQuery] int? vehicleId, [FromQuery] int limit = 100)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (vehicleId.HasValue && !access.AuthorizedVehicleIds.Contains(vehicleId.Value))
            return StatusCode(403, new { message = "Forbidden: vehicle does not belong to your managed fleet." });

        var fleets = (await _store.GetFleetsByManagerAsync(access.UserId)).ToDictionary(f => f.Id, f => f.Name);
        var violations = await _store.GetGeofenceViolationsAsync(access.ManagedFleetIds, vehicleId, limit);

        return Ok(violations.Select(v => new GeofenceViolationDto
        {
            Id = v.Id,
            FleetId = v.FleetId,
            FleetName = fleets.GetValueOrDefault(v.FleetId, ""),
            GeofenceId = v.GeofenceId,
            GeofenceName = v.GeofenceName,
            VehicleId = v.VehicleId,
            VehicleNumber = v.VehicleNumber,
            DriverId = v.DriverId,
            DriverName = v.DriverName,
            EventType = v.EventType,
            GeofenceType = v.GeofenceType,
            Latitude = v.Latitude,
            Longitude = v.Longitude,
            Speed = v.Speed,
            AlertId = v.AlertId,
            IsAcknowledged = v.IsAcknowledged,
            AcknowledgedBy = v.AcknowledgedBy,
            AcknowledgedAt = v.AcknowledgedAt,
            OccurredAt = v.OccurredAt
        }).ToList());
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("violations/{id}/acknowledge")]
    public async Task<IActionResult> AcknowledgeViolation(long id)
    {
        var violation = await _store.GetGeofenceViolationByIdAsync(id);
        if (violation == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!access.ManagedFleetIds.Contains(violation.FleetId))
            return StatusCode(403, new { message = "Forbidden: violation belongs to another fleet." });

        await _store.AcknowledgeGeofenceViolationAsync(id, User.Identity?.Name ?? "Administrator");
        return Ok(new { success = true });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<ActionResult<GeofenceDto>> CreateGeofence([FromBody] GeofenceDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name)) return BadRequest(new { message = "Name is required." });

        var access = await _authService.GetAccessContextAsync(User);
        var fleetId = dto.FleetId ?? access.ManagedFleetIds.FirstOrDefault();
        if (fleetId == 0 || !access.ManagedFleetIds.Contains(fleetId))
            return StatusCode(403, new { message = "Forbidden: you cannot create geofences for this fleet." });

        if (dto.VehicleId.HasValue && !access.AuthorizedVehicleIds.Contains(dto.VehicleId.Value))
            return StatusCode(403, new { message = "Forbidden: target vehicle does not belong to your managed fleet." });

        var geofence = new Geofence
        {
            Name = dto.Name.Trim(),
            Description = dto.Description,
            ShapeType = dto.ShapeType,
            GeofenceType = dto.GeofenceType,
            CenterLatitude = dto.CenterLatitude,
            CenterLongitude = dto.CenterLongitude,
            Radius = dto.Radius,
            PolygonCoordinates = dto.PolygonCoordinates,
            FleetId = fleetId,
            VehicleId = dto.VehicleId,
            EnforceBoundaryLock = dto.EnforceBoundaryLock,
            IsActive = dto.IsActive,
            CreatedAt = DateTime.UtcNow
        };

        await _store.CreateGeofenceAsync(geofence);

        dto.Id = geofence.Id;
        dto.FleetId = fleetId;
        dto.CreatedAt = geofence.CreatedAt;
        return CreatedAtAction(nameof(GetGeofences), new { id = geofence.Id }, dto);
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateGeofence(int id, [FromBody] GeofenceDto dto)
    {
        var geofence = await _store.GetGeofenceByIdAsync(id);
        if (geofence == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!geofence.FleetId.HasValue || !access.ManagedFleetIds.Contains(geofence.FleetId.Value))
            return StatusCode(403, new { message = "Forbidden: geofence belongs to another fleet." });

        geofence.Name = dto.Name;
        geofence.Description = dto.Description;
        geofence.ShapeType = dto.ShapeType;
        geofence.GeofenceType = dto.GeofenceType;
        geofence.CenterLatitude = dto.CenterLatitude;
        geofence.CenterLongitude = dto.CenterLongitude;
        geofence.Radius = dto.Radius;
        geofence.PolygonCoordinates = dto.PolygonCoordinates;
        geofence.IsActive = dto.IsActive;

        await _store.UpdateGeofenceAsync(geofence);
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteGeofence(int id)
    {
        var geofence = await _store.GetGeofenceByIdAsync(id);
        if (geofence == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!geofence.FleetId.HasValue || !access.ManagedFleetIds.Contains(geofence.FleetId.Value))
            return StatusCode(403, new { message = "Forbidden: geofence belongs to another fleet." });

        await _store.DeleteGeofenceAsync(id);
        return NoContent();
    }
}
