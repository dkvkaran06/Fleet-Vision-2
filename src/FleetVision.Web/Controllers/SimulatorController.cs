using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;

namespace FleetVision.Web.Controllers;

[Authorize(Roles = "Admin")]
public class SimulatorController : Controller
{
    private readonly IGpsSimulationManager _simulationManager;
    private readonly IFleetAuthorizationService _authService;
    private readonly IFleetDataStore _store;

    public SimulatorController(
        IGpsSimulationManager simulationManager,
        IFleetAuthorizationService authService,
        IFleetDataStore store)
    {
        _simulationManager = simulationManager;
        _authService = authService;
        _store = store;
    }

    public async Task<IActionResult> Index()
    {
        var access = await _authService.GetAccessContextAsync(User);
        ViewData["Title"] = "GPS Telemetry Simulation Console";
        ViewData["Subtitle"] = "Backend-driven road route simulation along OpenStreetMap corridors";

        var status = await _simulationManager.GetStatusAsync();
        var filtered = status.Vehicles.Where(v => access.AuthorizedVehicleIds.Contains(v.VehicleId)).ToList();
        var scopedStatus = new SimulatorStatusDto
        {
            AnyRunning = filtered.Any(v => v.IsRunning),
            ActiveCount = filtered.Count(v => v.IsRunning),
            TotalSimulatedVehicles = filtered.Count,
            Vehicles = filtered
        };

        ViewBag.SavedRoutes = await _store.GetSavedRoutesAsync();
        return View(scopedStatus);
    }
}
