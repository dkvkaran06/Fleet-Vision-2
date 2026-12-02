using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;

namespace FleetVision.Web.Controllers;

public class TrackingController : Controller
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;

    public TrackingController(IFleetDataStore store, IFleetAuthorizationService authService)
    {
        _store = store;
        _authService = authService;
    }

    public async Task<IActionResult> Index([FromQuery] int? vehicleId)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (vehicleId.HasValue)
        {
            var vehicle = await _store.GetVehicleByIdAsync(vehicleId.Value);
            if (vehicle == null) return NotFound();
            if (!access.AuthorizedVehicleIds.Contains(vehicleId.Value))
                return Forbid();
        }

        ViewData["Title"] = access.IsManager ? "Real-Time Fleet Tracking" : "My Live Vehicle Tracking";
        ViewData["Subtitle"] = "Interactive GPS telemetry monitoring with live SignalR stream";
        ViewBag.InitialVehicleId = vehicleId;
        ViewBag.AuthorizedVehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        return View();
    }
}
