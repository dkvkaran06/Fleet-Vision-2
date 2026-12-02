using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Web.Controllers;

public class AlertsController : Controller
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;
    private readonly IFleetCommunicationService _commService;

    public AlertsController(
        IFleetDataStore store,
        IFleetAuthorizationService authService,
        IFleetCommunicationService commService)
    {
        _store = store;
        _authService = authService;
        _commService = commService;
    }

    public async Task<IActionResult> Index(string? severity, int? vehicleId, bool? unackOnly)
    {
        var access = await _authService.GetAccessContextAsync(User);
        if (vehicleId.HasValue)
        {
            var v = await _store.GetVehicleByIdAsync(vehicleId.Value);
            if (v == null) return NotFound();
            if (!access.AuthorizedVehicleIds.Contains(vehicleId.Value))
                return Forbid();
        }

        ViewData["Title"] = access.IsManager ? "Smart Alert & SOS Center" : "My Alerts & Notifications";
        ViewData["Subtitle"] = access.IsManager
            ? "Real-time incident response, overspeeding, geofence, and SOS management"
            : "Your assigned vehicle alerts, fleet SOS notices, and emergency beacon";

        if (vehicleId.HasValue) ViewBag.CurrentVehicleId = vehicleId;
        if (!string.IsNullOrWhiteSpace(severity)) ViewBag.CurrentSeverity = severity;
        if (unackOnly == true) ViewBag.UnackOnly = true;

        var alerts = (await _store.GetAlertsAsync(severity, vehicleId, unackOnly == true, limit: 200))
            .Where(a => IsAlertAuthorized(access, a))
            .Take(100)
            .ToList();

        ViewBag.Vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        ViewBag.MyNotifications = await _store.GetNotificationsForUserAsync(access.UserId, limit: 20);

        return View(alerts);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Acknowledge(long id)
    {
        var alert = await _store.GetAlertByIdAsync(id);
        if (alert == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!IsAlertAuthorized(access, alert))
            return Forbid();

        await _store.AcknowledgeAlertAsync(id, User.Identity?.Name ?? "Operator");
        TempData["SuccessMessage"] = $"Alert #{id} marked as acknowledged.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AcknowledgeAll()
    {
        var access = await _authService.GetAccessContextAsync(User);
        var count = await _store.AcknowledgeAlertsForVehiclesAsync(access.AuthorizedVehicleIds, User.Identity?.Name ?? "Operator");
        TempData["SuccessMessage"] = count > 0
            ? $"Marked {count} active alert(s) as acknowledged."
            : "All authorized alerts are already acknowledged.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TriggerSos(int? vehicleId, string? emergencyMessage)
    {
        var (authorized, payload, error) = await _commService.TriggerSosAsync(User, new TriggerSosDto
        {
            VehicleId = vehicleId,
            EmergencyMessage = emergencyMessage
        });

        if (!authorized) return Forbid();
        if (payload == null)
        {
            TempData["ErrorMessage"] = error ?? "Could not trigger SOS alert.";
            return RedirectToAction(nameof(Index));
        }

        if (User.IsInRole("Admin"))
        {
            TempData["SuccessMessage"] = $"SOS alert sent to {payload.DriverName} ({payload.RegistrationNumber}).";
        }
        else
        {
            TempData["ErrorMessage"] = $"CRITICAL SOS ALERT TRIGGERED for {payload.RegistrationNumber} ({payload.FleetName})!";
        }
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSosStatus(long id, string sosStatus)
    {
        var alert = await _store.GetAlertByIdAsync(id);
        if (alert == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!access.AuthorizedVehicleIds.Contains(alert.VehicleId) &&
            !(alert.FleetId.HasValue && access.ManagedFleetIds.Contains(alert.FleetId.Value)))
        {
            return Forbid();
        }

        var normalized = sosStatus is "Resolved" or "Acknowledged" ? sosStatus : "Active";
        await _store.UpdateAlertSosStatusAsync(id, normalized, User.Identity?.Name ?? "Administrator");
        TempData["SuccessMessage"] = $"SOS Alert #{id} status updated to {normalized}.";
        return RedirectToAction(nameof(Index));
    }

    private static bool IsAlertAuthorized(FleetAccessContext access, Alert a)
    {
        if (access.IsManager)
        {
            return access.AuthorizedVehicleIds.Contains(a.VehicleId) ||
                   (a.FleetId.HasValue && access.ManagedFleetIds.Contains(a.FleetId.Value));
        }

        return access.AuthorizedVehicleIds.Contains(a.VehicleId) ||
               (access.DriverId.HasValue && a.DriverId == access.DriverId.Value);
    }
}
