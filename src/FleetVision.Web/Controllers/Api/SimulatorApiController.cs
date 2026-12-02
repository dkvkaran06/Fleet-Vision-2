using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using FleetVision.Application.Hubs;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;

namespace FleetVision.Web.Controllers.Api;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/simulator")]
public class SimulatorApiController : ControllerBase
{
    private readonly IGpsSimulationManager _simulationManager;
    private readonly IFleetAuthorizationService _authService;
    private readonly IFleetDataStore _store;
    private readonly IHubContext<VehicleTrackingHub> _hubContext;

    public SimulatorApiController(
        IGpsSimulationManager simulationManager,
        IFleetAuthorizationService authService,
        IFleetDataStore store,
        IHubContext<VehicleTrackingHub> hubContext)
    {
        _simulationManager = simulationManager;
        _authService = authService;
        _store = store;
        _hubContext = hubContext;
    }

    [HttpGet("status")]
    public async Task<ActionResult<SimulatorStatusDto>> GetStatus()
    {
        var access = await _authService.GetAccessContextAsync(User);
        var status = await _simulationManager.GetStatusAsync();
        var filtered = status.Vehicles.Where(v => access.AuthorizedVehicleIds.Contains(v.VehicleId)).ToList();

        return Ok(new SimulatorStatusDto
        {
            AnyRunning = filtered.Any(v => v.IsRunning),
            ActiveCount = filtered.Count(v => v.IsRunning),
            TotalSimulatedVehicles = filtered.Count,
            Vehicles = filtered
        });
    }

    [HttpPost("start/{vehicleId}")]
    public async Task<IActionResult> StartVehicle(int vehicleId)
    {
        var vehicle = await _store.GetVehicleByIdAsync(vehicleId);
        if (vehicle == null) return NotFound(new { message = $"Vehicle {vehicleId} not found." });
        if (!await _authService.CanAccessVehicleAsync(User, vehicleId))
            return StatusCode(403, new { message = "Forbidden: vehicle belongs to another fleet." });

        var success = await _simulationManager.StartVehicleSimulationAsync(vehicleId);
        if (!success) return NotFound(new { message = $"Vehicle {vehicleId} simulator configuration not found." });

        if (vehicle.FleetId.HasValue)
            await _hubContext.Clients.Group($"FleetManagers_{vehicle.FleetId.Value}").SendAsync("SimulatorStatusChanged", new { vehicleId, isRunning = true });
        return Ok(new { success = true, message = $"Vehicle {vehicleId} simulation started." });
    }

    [HttpPost("pause/{vehicleId}")]
    public async Task<IActionResult> PauseVehicle(int vehicleId)
    {
        var vehicle = await _store.GetVehicleByIdAsync(vehicleId);
        if (vehicle == null) return NotFound();
        if (!await _authService.CanAccessVehicleAsync(User, vehicleId))
            return StatusCode(403, new { message = "Forbidden: vehicle belongs to another fleet." });

        var success = await _simulationManager.PauseVehicleSimulationAsync(vehicleId);
        if (!success) return NotFound();

        if (vehicle.FleetId.HasValue)
            await _hubContext.Clients.Group($"FleetManagers_{vehicle.FleetId.Value}").SendAsync("SimulatorStatusChanged", new { vehicleId, isRunning = false });
        return Ok(new { success = true, message = $"Vehicle {vehicleId} simulation paused." });
    }

    [HttpPost("resume/{vehicleId}")]
    public async Task<IActionResult> ResumeVehicle(int vehicleId)
    {
        var vehicle = await _store.GetVehicleByIdAsync(vehicleId);
        if (vehicle == null) return NotFound();
        if (!await _authService.CanAccessVehicleAsync(User, vehicleId))
            return StatusCode(403, new { message = "Forbidden: vehicle belongs to another fleet." });

        var success = await _simulationManager.ResumeVehicleSimulationAsync(vehicleId);
        if (!success) return NotFound();

        if (vehicle.FleetId.HasValue)
            await _hubContext.Clients.Group($"FleetManagers_{vehicle.FleetId.Value}").SendAsync("SimulatorStatusChanged", new { vehicleId, isRunning = true });
        return Ok(new { success = true, message = $"Vehicle {vehicleId} simulation resumed." });
    }

    [HttpPost("stop/{vehicleId}")]
    public async Task<IActionResult> StopVehicle(int vehicleId)
    {
        var vehicle = await _store.GetVehicleByIdAsync(vehicleId);
        if (vehicle == null) return NotFound();
        if (!await _authService.CanAccessVehicleAsync(User, vehicleId))
            return StatusCode(403, new { message = "Forbidden: vehicle belongs to another fleet." });

        var success = await _simulationManager.StopVehicleSimulationAsync(vehicleId);
        if (!success) return NotFound();

        if (vehicle.FleetId.HasValue)
            await _hubContext.Clients.Group($"FleetManagers_{vehicle.FleetId.Value}").SendAsync("SimulatorStatusChanged", new { vehicleId, isRunning = false, stopped = true });
        return Ok(new { success = true, message = $"Vehicle {vehicleId} simulation stopped." });
    }

    [HttpPost("start-all")]
    public async Task<IActionResult> StartAll()
    {
        var access = await _authService.GetAccessContextAsync(User);
        foreach (var vid in access.AuthorizedVehicleIds)
        {
            await _simulationManager.StartVehicleSimulationAsync(vid);
        }
        foreach (var fid in access.ManagedFleetIds)
        {
            await _hubContext.Clients.Group($"FleetManagers_{fid}").SendAsync("SimulatorStatusChanged", new { allRunning = true });
        }
        return Ok(new { success = true, message = "All authorized fleet vehicle simulations started." });
    }

    [HttpPost("stop-all")]
    public async Task<IActionResult> StopAll()
    {
        var access = await _authService.GetAccessContextAsync(User);
        foreach (var vid in access.AuthorizedVehicleIds)
        {
            await _simulationManager.StopVehicleSimulationAsync(vid);
        }
        foreach (var fid in access.ManagedFleetIds)
        {
            await _hubContext.Clients.Group($"FleetManagers_{fid}").SendAsync("SimulatorStatusChanged", new { allRunning = false });
        }
        return Ok(new { success = true, message = "All authorized fleet vehicle simulations stopped." });
    }

    [HttpPut("configure")]
    public async Task<IActionResult> Configure([FromBody] SimulatorControlDto control)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (control.VehicleId.HasValue)
        {
            var vehicle = await _store.GetVehicleByIdAsync(control.VehicleId.Value);
            if (vehicle == null) return NotFound();
            if (!access.AuthorizedVehicleIds.Contains(control.VehicleId.Value))
                return StatusCode(403, new { message = "Forbidden: vehicle belongs to another fleet." });
        }

        if (control.SpeedMultiplier.HasValue)
        {
            if (control.VehicleId.HasValue)
            {
                await _simulationManager.SetSpeedMultiplierAsync(control.VehicleId.Value, control.SpeedMultiplier.Value);
            }
            else
            {
                foreach (var vid in access.AuthorizedVehicleIds)
                {
                    await _simulationManager.SetSpeedMultiplierAsync(vid, control.SpeedMultiplier.Value);
                }
            }
        }

        return Ok(new { success = true, message = "Simulation configured." });
    }
}
