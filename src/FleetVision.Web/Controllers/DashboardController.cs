using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.Enums;

namespace FleetVision.Web.Controllers;

public class DashboardController : Controller
{
    private readonly IFleetDataStore _store;
    private readonly ITelemetryProcessingService _telemetryService;
    private readonly IFleetAuthorizationService _authService;

    public DashboardController(
        IFleetDataStore store,
        ITelemetryProcessingService telemetryService,
        IFleetAuthorizationService authService)
    {
        _store = store;
        _telemetryService = telemetryService;
        _authService = authService;
    }

    public async Task<IActionResult> Index()
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (access.IsManager)
        {
            ViewData["Title"] = "Fleet Command Dashboard";
            ViewData["Subtitle"] = "Real-time telemetry, vehicle status, SOS alerts, and fleet KPIs";
        }
        else
        {
            ViewData["Title"] = "My Driver Dashboard";
            ViewData["Subtitle"] = "Assigned vehicle telemetry, trips, messages, and emergency SOS";
        }

        var stats = await _telemetryService.GetFleetStatsAsync(
            access.AuthorizedVehicleIds,
            access.IsManager ? access.AuthorizedFleetIds : null);
        ViewBag.Stats = stats;
        ViewBag.IsManager = access.IsManager;

        var allAlerts = await _store.GetAlertsAsync(unackOnly: true, limit: 100);
        var scopedAlerts = allAlerts.Where(a =>
            access.AuthorizedVehicleIds.Contains(a.VehicleId) ||
            (access.IsManager && a.FleetId.HasValue && access.ManagedFleetIds.Contains(a.FleetId.Value)) ||
            (access.IsDriver && access.DriverId.HasValue && a.DriverId == access.DriverId.Value))
            .Take(5)
            .ToList();
        ViewBag.RecentAlerts = scopedAlerts;

        var allTrips = await _store.GetTripsAsync(limit: 100);
        ViewBag.RecentTrips = allTrips.Where(t => access.AuthorizedVehicleIds.Contains(t.VehicleId)).Take(5).ToList();

        var vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        ViewBag.AuthorizedVehicles = vehicles;

        if (access.IsManager)
        {
            ViewBag.ActiveSosAlerts = allAlerts
                .Where(a => a.AlertType == AlertType.SosEmergency && !a.IsAcknowledged && !a.IsManagerInitiated &&
                            (access.AuthorizedVehicleIds.Contains(a.VehicleId) || (a.FleetId.HasValue && access.ManagedFleetIds.Contains(a.FleetId.Value))))
                .ToList();
            ViewBag.RecentViolations = await _store.GetGeofenceViolationsAsync(access.ManagedFleetIds, limit: 5);
            ViewBag.ManagedFleets = await _store.GetFleetsByManagerAsync(access.UserId);
        }
        else
        {
            ViewBag.ActiveSosAlerts = allAlerts
                .Where(a => a.AlertType == AlertType.SosEmergency && !a.IsAcknowledged && a.IsManagerInitiated &&
                            (access.AuthorizedVehicleIds.Contains(a.VehicleId) || (access.DriverId.HasValue && a.DriverId == access.DriverId.Value)))
                .ToList();
            var myMessages = await _store.GetMessagesForUserAsync(access.UserId, access.DriverId, access.AuthorizedVehicleIds, access.DriverFleetId, limit: 5);
            ViewBag.RecentMessages = myMessages;
            ViewBag.MyNotifications = await _store.GetNotificationsForUserAsync(access.UserId, limit: 5);
        }

        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View();
    }
}
