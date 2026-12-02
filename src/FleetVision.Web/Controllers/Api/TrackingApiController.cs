using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Route("api/tracking")]
public class TrackingApiController : ControllerBase
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;

    public TrackingApiController(IFleetDataStore store, IFleetAuthorizationService authService)
    {
        _store = store;
        _authService = authService;
    }

    [HttpGet("live")]
    public async Task<ActionResult<IEnumerable<VehicleTelemetryDto>>> GetLiveVehicles()
    {
        var access = await _authService.GetAccessContextAsync(User);
        var vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        return Ok(vehicles.Select(ToTelemetryDto).ToList());
    }

    [HttpGet("vehicle/{id}")]
    public async Task<ActionResult<VehicleTelemetryDto>> GetVehicleLive(int id)
    {
        var v = await _store.GetVehicleByIdAsync(id);
        if (v == null) return NotFound();

        if (!await _authService.CanAccessVehicleAsync(User, id))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to track this vehicle." });

        return Ok(ToTelemetryDto(v));
    }

    [HttpGet("history/{id}")]
    public async Task<ActionResult<IEnumerable<object>>> GetVehicleHistory(int id, [FromQuery] int limit = 100)
    {
        var v = await _store.GetVehicleByIdAsync(id);
        if (v == null) return NotFound();

        if (!await _authService.CanAccessVehicleAsync(User, id))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to access tracking history for this vehicle." });

        var history = await _store.GetVehicleLocationsAsync(id, limit: limit);
        var result = history.Select(l => new
        {
            latitude = l.Latitude,
            longitude = l.Longitude,
            speed = l.Speed,
            heading = l.Heading,
            recordedAt = l.RecordedAt
        }).ToList();

        return Ok(result);
    }

    private static VehicleTelemetryDto ToTelemetryDto(Vehicle v) => new()
    {
        VehicleId = v.Id,
        VehicleNumber = v.VehicleNumber,
        VehicleName = v.VehicleName,
        RegistrationNumber = v.RegistrationNumber,
        FleetId = v.FleetId,
        FleetName = v.Fleet?.Name,
        VehicleType = v.VehicleType,
        Latitude = v.LastLatitude ?? 30.9010m,
        Longitude = v.LastLongitude ?? 75.8573m,
        Speed = v.LastKnownSpeed ?? 0m,
        Heading = v.LastHeading ?? 0m,
        Altitude = 245m,
        Accuracy = 4.5m,
        IgnitionOn = v.Status != Core.Enums.VehicleStatus.Offline,
        Status = v.Status,
        CurrentFuelLevel = v.CurrentFuelLevel,
        FuelCapacity = v.FuelCapacity,
        DriverName = v.AssignedDrivers.FirstOrDefault()?.User?.FullName ?? "Unassigned",
        Timestamp = v.LastTelemetryAt ?? DateTime.UtcNow
    };
}
