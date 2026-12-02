using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Route("api/trips")]
public class TripsApiController : ControllerBase
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;

    public TripsApiController(IFleetDataStore store, IFleetAuthorizationService authService)
    {
        _store = store;
        _authService = authService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<TripDto>>> GetTrips([FromQuery] int? vehicleId, [FromQuery] int limit = 50)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (vehicleId.HasValue)
        {
            var v = await _store.GetVehicleByIdAsync(vehicleId.Value);
            if (v == null) return NotFound();
            if (!access.AuthorizedVehicleIds.Contains(vehicleId.Value))
                return StatusCode(403, new { message = "Forbidden: you are not authorized to access trips for this vehicle." });
        }

        var list = (await _store.GetTripsAsync(vehicleId, limit))
            .Where(t => access.AuthorizedVehicleIds.Contains(t.VehicleId))
            .ToList();
        return Ok(list.Select(ToDto).ToList());
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<TripDto>> GetTrip(long id)
    {
        var t = await _store.GetTripByIdAsync(id);
        if (t == null) return NotFound();

        if (!await _authService.CanAccessVehicleAsync(User, t.VehicleId))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to access this trip." });

        return Ok(ToDto(t));
    }

    [HttpGet("vehicle/{vehicleId}")]
    public async Task<ActionResult<IEnumerable<TripDto>>> GetTripsByVehicle(int vehicleId)
    {
        return await GetTrips(vehicleId);
    }

    private static TripDto ToDto(Trip t) => new()
    {
        Id = t.Id,
        VehicleId = t.VehicleId,
        VehicleNumber = t.Vehicle?.VehicleNumber ?? "",
        VehicleName = t.Vehicle?.VehicleName ?? "",
        DriverId = t.DriverId,
        DriverName = t.Driver?.User?.FullName ?? "Unassigned",
        StartLatitude = t.StartLatitude,
        StartLongitude = t.StartLongitude,
        EndLatitude = t.EndLatitude,
        EndLongitude = t.EndLongitude,
        StartedAt = t.StartedAt,
        EndedAt = t.EndedAt,
        TotalDistance = t.TotalDistance,
        AverageSpeed = t.AverageSpeed,
        MaximumSpeed = t.MaximumSpeed,
        TripStatus = t.TripStatus,
        FuelConsumed = t.FuelConsumed
    };
}
