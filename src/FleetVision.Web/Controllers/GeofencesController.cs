using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using FleetVision.Application.Interfaces;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Web.Controllers;

[Authorize(Roles = "Admin")]
public class GeofencesController : Controller
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;

    public GeofencesController(IFleetDataStore store, IFleetAuthorizationService authService)
    {
        _store = store;
        _authService = authService;
    }

    public async Task<IActionResult> Index()
    {
        var access = await _authService.GetAccessContextAsync(User);
        ViewData["Title"] = "Geofencing & Boundary Control";
        ViewData["Subtitle"] = "Define virtual perimeters, restricted zones, and logistics hubs";

        var geofences = (await _store.GetGeofencesAsync())
            .Where(g => g.FleetId.HasValue && access.ManagedFleetIds.Contains(g.FleetId.Value))
            .ToList();
        ViewBag.Fleets = new SelectList(await _store.GetFleetsByManagerAsync(access.UserId), "Id", "Name");
        ViewBag.Vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        return View(geofences);
    }

    public async Task<IActionResult> Violations(int? vehicleId)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (vehicleId.HasValue && !access.AuthorizedVehicleIds.Contains(vehicleId.Value))
            return Forbid();

        ViewData["Title"] = "Geofence Violations & Boundary Events";
        ViewData["Subtitle"] = "Monitor entry/exit violations, send warnings to drivers, or initiate SOS";

        var violations = await _store.GetGeofenceViolationsAsync(access.ManagedFleetIds, vehicleId, limit: 150);
        ViewBag.Vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        ViewBag.CurrentVehicleId = vehicleId;
        return View(violations);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AcknowledgeViolation(long id)
    {
        var violation = await _store.GetGeofenceViolationByIdAsync(id);
        if (violation == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!access.ManagedFleetIds.Contains(violation.FleetId))
            return Forbid();

        await _store.AcknowledgeGeofenceViolationAsync(id, User.Identity?.Name ?? "Administrator");
        TempData["SuccessMessage"] = $"Geofence violation #{id} acknowledged.";
        return RedirectToAction(nameof(Violations));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string description, GeofenceShapeType shapeType, GeofenceType geofenceType, decimal centerLatitude, decimal centerLongitude, decimal radius, string? polygonCoordinates, int? fleetId, int? vehicleId, bool enforceBoundaryLock = false)
    {
        var access = await _authService.GetAccessContextAsync(User);
        var resolvedFleetId = fleetId ?? access.ManagedFleetIds.FirstOrDefault();
        if (resolvedFleetId == 0 || !access.ManagedFleetIds.Contains(resolvedFleetId))
            return Forbid();

        if (vehicleId.HasValue)
        {
            var veh = await _store.GetVehicleByIdAsync(vehicleId.Value);
            if (veh == null || !access.AuthorizedVehicleIds.Contains(vehicleId.Value))
                return Forbid();
            if (veh.FleetId.HasValue)
                resolvedFleetId = veh.FleetId.Value;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            TempData["ErrorMessage"] = "Geofence name is required.";
            return RedirectToAction(nameof(Index));
        }

        var geofence = new Geofence
        {
            Name = name.Trim(),
            Description = description?.Trim() ?? "",
            ShapeType = shapeType,
            GeofenceType = geofenceType,
            CenterLatitude = centerLatitude,
            CenterLongitude = centerLongitude,
            Radius = radius > 0 ? radius : 500m,
            PolygonCoordinates = polygonCoordinates,
            FleetId = resolvedFleetId,
            VehicleId = vehicleId,
            EnforceBoundaryLock = enforceBoundaryLock,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        await _store.CreateGeofenceAsync(geofence);
        TempData["SuccessMessage"] = $"Geofence '{geofence.Name}' created successfully.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(int id)
    {
        var geofence = await _store.GetGeofenceByIdAsync(id);
        if (geofence == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!geofence.FleetId.HasValue || !access.ManagedFleetIds.Contains(geofence.FleetId.Value))
            return Forbid();

        geofence.IsActive = !geofence.IsActive;
        await _store.UpdateGeofenceAsync(geofence);

        TempData["InfoMessage"] = $"Geofence '{geofence.Name}' is now {(geofence.IsActive ? "active" : "inactive")}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var geofence = await _store.GetGeofenceByIdAsync(id);
        if (geofence == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!geofence.FleetId.HasValue || !access.ManagedFleetIds.Contains(geofence.FleetId.Value))
            return Forbid();

        await _store.DeleteGeofenceAsync(id);
        TempData["SuccessMessage"] = $"Geofence '{geofence.Name}' deleted.";
        return RedirectToAction(nameof(Index));
    }
}
