using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;

namespace FleetVision.Web.Controllers;

public class TripsController : Controller
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;

    public TripsController(IFleetDataStore store, IFleetAuthorizationService authService)
    {
        _store = store;
        _authService = authService;
    }

    public async Task<IActionResult> Index(int? vehicleId, int page = 1)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (vehicleId.HasValue)
        {
            var vehicle = await _store.GetVehicleByIdAsync(vehicleId.Value);
            if (vehicle == null) return NotFound();
            if (!access.AuthorizedVehicleIds.Contains(vehicleId.Value))
                return Forbid();
        }

        ViewData["Title"] = access.IsManager ? "Trip History & Diagnostics" : "My Trip History";
        ViewData["Subtitle"] = "Review completed journeys, mileage, speed, and fuel consumption";

        if (vehicleId.HasValue)
            ViewBag.CurrentVehicleId = vehicleId;

        var allTrips = (await _store.GetTripsAsync(vehicleId, limit: 200))
            .Where(t => access.AuthorizedVehicleIds.Contains(t.VehicleId))
            .ToList();

        int pageSize = 15;
        var total = allTrips.Count;
        var trips = allTrips.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        ViewBag.Vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();

        return View(trips);
    }

    public async Task<IActionResult> Playback(long id)
    {
        var trip = await _store.GetTripByIdAsync(id);
        if (trip == null) return NotFound();

        if (!await _authService.CanAccessVehicleAsync(User, trip.VehicleId))
            return Forbid();

        ViewData["Title"] = $"Trip Replay #{trip.Id} – {trip.Vehicle?.VehicleNumber}";
        ViewData["Subtitle"] = "Interactive historical journey playback and speed diagnostics";

        var endTime = trip.EndedAt ?? DateTime.UtcNow;
        var locations = await _store.GetVehicleLocationsAsync(trip.VehicleId, trip.StartedAt, endTime, limit: 150);

        if (!locations.Any())
        {
            locations = await _store.GetVehicleLocationsAsync(trip.VehicleId, limit: 50);
        }

        ViewBag.Trip = trip;
        return View(locations);
    }
}
