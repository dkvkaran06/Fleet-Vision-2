using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Route("api/vehicles")]
public class VehiclesApiController : ControllerBase
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;
    private readonly IGpsSimulationManager _simulationManager;
    private readonly ILogger<VehiclesApiController> _logger;

    public VehiclesApiController(
        IFleetDataStore store,
        IFleetAuthorizationService authService,
        IGpsSimulationManager simulationManager,
        ILogger<VehiclesApiController> logger)
    {
        _store = store;
        _authService = authService;
        _simulationManager = simulationManager;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<VehicleDto>>> GetVehicles([FromQuery] string? search, [FromQuery] string? status)
    {
        var access = await _authService.GetAccessContextAsync(User);
        var list = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            list = list.Where(v =>
                v.VehicleNumber.ToLowerInvariant().Contains(s) ||
                v.VehicleName.ToLowerInvariant().Contains(s) ||
                v.RegistrationNumber.ToLowerInvariant().Contains(s)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<Core.Enums.VehicleStatus>(status, true, out var st))
        {
            list = list.Where(v => v.Status == st).ToList();
        }

        return Ok(list.Select(ToDto).ToList());
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<VehicleDto>> GetVehicle(int id)
    {
        var v = await _store.GetVehicleByIdAsync(id);
        if (v == null) return NotFound(new { message = $"Vehicle with ID {id} not found." });

        if (!await _authService.CanAccessVehicleAsync(User, id))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to access this vehicle." });

        return Ok(ToDto(v));
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<ActionResult<VehicleDto>> CreateVehicle([FromBody] CreateVehicleDto dto)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var access = await _authService.GetAccessContextAsync(User);
        var fleetId = dto.FleetId ?? access.ManagedFleetIds.FirstOrDefault();
        if (fleetId == 0 || !access.ManagedFleetIds.Contains(fleetId))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to add vehicles to this fleet." });

        if (dto.AssignedDriverId.HasValue)
        {
            var drv = await _store.GetDriverByIdAsync(dto.AssignedDriverId.Value);
            if (drv == null || (drv.FleetId.HasValue && !access.ManagedFleetIds.Contains(drv.FleetId.Value)))
                return StatusCode(403, new { message = "Forbidden: assigned driver does not belong to your managed fleet." });
        }

        var number = dto.VehicleNumber.Trim().ToUpperInvariant();
        var reg = dto.RegistrationNumber.Trim().ToUpperInvariant();

        if (await _store.VehicleExistsAsync(number, reg))
            return Conflict(new { message = $"Vehicle with number {number} or registration {reg} already exists." });

        var vehicle = new Vehicle
        {
            VehicleNumber = number,
            VehicleName = dto.VehicleName.Trim(),
            VehicleType = dto.VehicleType,
            Model = dto.Model?.Trim() ?? "",
            Manufacturer = dto.Manufacturer?.Trim() ?? "",
            RegistrationNumber = reg,
            FuelType = dto.FuelType,
            FuelCapacity = dto.FuelCapacity,
            CurrentFuelLevel = dto.FuelCapacity,
            MaximumSpeed = dto.MaximumSpeed,
            Status = Core.Enums.VehicleStatus.Offline,
            LastLatitude = 30.9010m,
            LastLongitude = 75.8573m,
            FleetId = fleetId
        };

        await _store.CreateVehicleAsync(vehicle, dto.AssignedDriverId, dto.DefaultRouteId);
        await _simulationManager.InitializeFromDatabaseAsync();

        var created = await _store.GetVehicleByIdAsync(vehicle.Id) ?? vehicle;
        return CreatedAtAction(nameof(GetVehicle), new { id = vehicle.Id }, ToDto(created));
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateVehicle(int id, [FromBody] UpdateVehicleDto dto)
    {
        if (id != dto.Id) return BadRequest(new { message = "ID in route does not match body." });

        var vehicle = await _store.GetVehicleByIdAsync(id);
        if (vehicle == null) return NotFound();

        if (!await _authService.CanAccessVehicleAsync(User, id))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to modify this vehicle." });

        vehicle.VehicleName = dto.VehicleName.Trim();
        vehicle.VehicleType = dto.VehicleType;
        vehicle.Model = dto.Model?.Trim() ?? "";
        vehicle.Manufacturer = dto.Manufacturer?.Trim() ?? "";
        vehicle.FuelType = dto.FuelType;
        vehicle.FuelCapacity = dto.FuelCapacity;
        vehicle.CurrentFuelLevel = dto.CurrentFuelLevel;
        vehicle.MaximumSpeed = dto.MaximumSpeed;
        vehicle.HealthStatus = dto.HealthStatus;
        vehicle.MaintenanceDueDate = dto.MaintenanceDueDate;

        await _store.UpdateVehicleAsync(vehicle, dto.AssignedDriverId);
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteVehicle(int id)
    {
        var vehicle = await _store.GetVehicleByIdAsync(id);
        if (vehicle == null) return NotFound();

        if (!await _authService.CanAccessVehicleAsync(User, id))
            return StatusCode(403, new { message = "Forbidden: you are not authorized to delete this vehicle." });

        await _store.SoftDeleteVehicleAsync(id);
        await _simulationManager.InitializeFromDatabaseAsync();
        return NoContent();
    }

    private static VehicleDto ToDto(Vehicle v) => new()
    {
        Id = v.Id,
        VehicleNumber = v.VehicleNumber,
        VehicleName = v.VehicleName,
        VehicleType = v.VehicleType,
        Model = v.Model,
        Manufacturer = v.Manufacturer,
        RegistrationNumber = v.RegistrationNumber,
        FuelType = v.FuelType,
        FuelCapacity = v.FuelCapacity,
        CurrentFuelLevel = v.CurrentFuelLevel,
        MaximumSpeed = v.MaximumSpeed,
        Status = v.Status,
        LastLatitude = v.LastLatitude,
        LastLongitude = v.LastLongitude,
        LastKnownSpeed = v.LastKnownSpeed,
        LastHeading = v.LastHeading,
        LastTelemetryAt = v.LastTelemetryAt,
        HealthStatus = v.HealthStatus,
        MaintenanceDueDate = v.MaintenanceDueDate,
        AssignedDriverName = v.AssignedDrivers.FirstOrDefault()?.User?.FullName,
        AssignedDriverId = v.AssignedDrivers.FirstOrDefault()?.Id,
        FleetId = v.FleetId,
        FleetName = v.Fleet?.Name,
        IsSimulationRunning = v.SimulatorConfig?.IsRunning ?? false
    };
}
