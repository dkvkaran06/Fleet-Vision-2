using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Enums;

namespace FleetVision.Web.Controllers;

public class MessagesController : Controller
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;
    private readonly IFleetCommunicationService _commService;

    public MessagesController(
        IFleetDataStore store,
        IFleetAuthorizationService authService,
        IFleetCommunicationService commService)
    {
        _store = store;
        _authService = authService;
        _commService = commService;
    }

    public async Task<IActionResult> Index(
        string? targetMode = null,
        int? driverId = null,
        int? vehicleId = null,
        MessageCategory? category = null,
        long? alertId = null)
    {
        var access = await _authService.GetAccessContextAsync(User);
        ViewBag.IsManager = access.IsManager;

        var fleets = (await _store.GetFleetsAsync()).ToDictionary(f => f.Id, f => f.Name);
        ViewBag.FleetsMap = fleets;

        if (access.IsManager)
        {
            ViewData["Title"] = "Fleet Communication & Warnings";
            ViewData["Subtitle"] = "Send direct messages, geofence warnings, emergency instructions, and fleet-wide SOS alerts";

            ViewBag.ManagedFleets = await _store.GetFleetsByManagerAsync(access.UserId);
            ViewBag.AuthorizedDrivers = (await _store.GetDriversAsync())
                .Where(d => d.FleetId.HasValue && access.ManagedFleetIds.Contains(d.FleetId.Value))
                .ToList();
            ViewBag.AuthorizedVehicles = (await _store.GetVehiclesAsync())
                .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
                .ToList();

            ViewBag.PrefillTargetMode = targetMode ?? (vehicleId.HasValue ? "Vehicle" : "Driver");
            ViewBag.PrefillDriverId = driverId;
            ViewBag.PrefillVehicleId = vehicleId;
            ViewBag.PrefillCategory = category ?? MessageCategory.General;
            ViewBag.PrefillAlertId = alertId;

            var sent = await _store.GetSentMessagesForFleetsAsync(access.ManagedFleetIds, limit: 100);
            return View(sent);
        }
        else
        {
            ViewData["Title"] = "My Messages & Fleet Alerts";
            ViewData["Subtitle"] = "Incoming dispatch instructions, warnings, and authorized fleet notifications";

            var inbox = await _store.GetMessagesForUserAsync(
                access.UserId,
                access.DriverId,
                access.AuthorizedVehicleIds,
                access.DriverFleetId,
                limit: 100);
            ViewBag.Notifications = await _store.GetNotificationsForUserAsync(access.UserId, limit: 50);
            return View(inbox);
        }
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(SendFleetMessageDto dto)
    {
        var (authorized, messages, error) = await _commService.SendMessageAsync(User, dto);
        if (!authorized) return Forbid();

        if (error != null)
        {
            TempData["ErrorMessage"] = error;
            return RedirectToAction(nameof(Index));
        }

        TempData["SuccessMessage"] = $"Dispatched {messages.Count} message(s) successfully ({dto.Category}).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRead(long id)
    {
        var msg = await _store.GetFleetMessageByIdAsync(id);
        if (msg == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        bool isRecipient =
            msg.RecipientUserId == access.UserId ||
            (access.DriverId.HasValue && msg.RecipientDriverId == access.DriverId.Value) ||
            (msg.RecipientVehicleId.HasValue && access.AuthorizedVehicleIds.Contains(msg.RecipientVehicleId.Value)) ||
            (access.DriverFleetId.HasValue && msg.FleetId == access.DriverFleetId.Value && msg.TargetScope == "FleetBroadcast") ||
            (access.IsManager && access.ManagedFleetIds.Contains(msg.FleetId));

        if (!isRecipient) return Forbid();

        await _store.MarkFleetMessageReadAsync(id);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllNotificationsRead()
    {
        var access = await _authService.GetAccessContextAsync(User);
        await _store.MarkAllNotificationsReadAsync(access.UserId);
        TempData["SuccessMessage"] = "All notifications marked as read.";
        return RedirectToAction(nameof(Index));
    }
}
