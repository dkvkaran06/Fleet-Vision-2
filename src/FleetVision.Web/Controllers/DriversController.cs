using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using FleetVision.Application.Interfaces;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Web.Controllers;

[Authorize(Roles = "Admin")]
public class DriversController : Controller
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;

    public DriversController(
        IFleetDataStore store,
        IFleetAuthorizationService authService,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager)
    {
        _store = store;
        _authService = authService;
        _userManager = userManager;
        _roleManager = roleManager;
    }

    public async Task<IActionResult> Index(string? search, string? status)
    {
        var access = await _authService.GetAccessContextAsync(User);
        ViewData["Title"] = "Driver Management";
        ViewData["Subtitle"] = "Manage fleet operators, assignments, and driving compliance";

        var drivers = (await _store.GetDriversAsync())
            .Where(d => d.FleetId.HasValue && access.ManagedFleetIds.Contains(d.FleetId.Value))
            .ToList();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            drivers = drivers.Where(d =>
                (d.User != null && d.User.FullName.ToLowerInvariant().Contains(s)) ||
                d.LicenseNumber.ToLowerInvariant().Contains(s) ||
                d.PhoneNumber.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
            ViewBag.CurrentSearch = search;
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<EmploymentStatus>(status, true, out var st))
        {
            drivers = drivers.Where(d => d.EmploymentStatus == st).ToList();
            ViewBag.CurrentStatus = status;
        }

        return View(drivers);
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var access = await _authService.GetAccessContextAsync(User);
        ViewData["Title"] = "Register Driver";
        ViewData["Subtitle"] = "Add a new driver and create their fleet account";

        var vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        ViewBag.Vehicles = new SelectList(vehicles, "Id", "VehicleNumber");
        ViewBag.Fleets = new SelectList(await _store.GetFleetsByManagerAsync(access.UserId), "Id", "Name");
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string fullName, string email, string? password, string licenseNumber, string phoneNumber, int? assignedVehicleId, int? fleetId, List<int>? assignedVehicleIds)
    {
        var access = await _authService.GetAccessContextAsync(User);
        var resolvedFleetId = fleetId ?? access.ManagedFleetIds.FirstOrDefault();
        if (resolvedFleetId == 0 || !access.ManagedFleetIds.Contains(resolvedFleetId))
            return Forbid();

        var vehicleIdSet = new List<int>();
        if (assignedVehicleId.HasValue) vehicleIdSet.Add(assignedVehicleId.Value);
        if (assignedVehicleIds != null) vehicleIdSet.AddRange(assignedVehicleIds);
        vehicleIdSet = vehicleIdSet.Distinct().ToList();

        if (vehicleIdSet.Any(vid => !access.AuthorizedVehicleIds.Contains(vid)))
            return Forbid();

        fullName = fullName?.Trim() ?? string.Empty;
        email = email?.Trim() ?? string.Empty;
        licenseNumber = licenseNumber?.Trim().ToUpperInvariant() ?? string.Empty;
        phoneNumber = phoneNumber?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(licenseNumber))
        {
            ModelState.AddModelError("", "Name, Email, and License Number are required.");
        }

        if (!string.IsNullOrWhiteSpace(email) && await _userManager.FindByEmailAsync(email) != null)
        {
            ModelState.AddModelError("", "An account with this email address already exists.");
        }

        if (!string.IsNullOrWhiteSpace(licenseNumber) && await _store.DriverLicenseExistsAsync(licenseNumber))
        {
            ModelState.AddModelError("", $"A driver with license number {licenseNumber} is already registered.");
        }

        if (!ModelState.IsValid)
        {
            var vehicles = (await _store.GetVehiclesAsync()).Where(v => access.AuthorizedVehicleIds.Contains(v.Id)).ToList();
            ViewBag.Vehicles = new SelectList(vehicles, "Id", "VehicleNumber", assignedVehicleId);
            ViewBag.Fleets = new SelectList(await _store.GetFleetsByManagerAsync(access.UserId), "Id", "Name", resolvedFleetId);
            return View();
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = fullName,
            PhoneNumber = phoneNumber,
            EmailConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        var result = await _userManager.CreateAsync(user, string.IsNullOrWhiteSpace(password) ? "Driver@123456" : password);
        if (result.Succeeded)
        {
            if (!await _roleManager.RoleExistsAsync("Driver"))
            {
                await _roleManager.CreateAsync(new IdentityRole("Driver"));
            }
            await _userManager.AddToRoleAsync(user, "Driver");

            var driver = new Driver
            {
                UserId = user.Id,
                LicenseNumber = licenseNumber,
                LicenseExpiry = DateTime.UtcNow.AddYears(3),
                PhoneNumber = phoneNumber,
                EmploymentStatus = EmploymentStatus.Active,
                AssignedVehicleId = vehicleIdSet.FirstOrDefault() == 0 ? null : vehicleIdSet.FirstOrDefault(),
                FleetId = resolvedFleetId,
                CreatedAt = DateTime.UtcNow
            };
            await _store.CreateDriverAsync(driver);
            if (vehicleIdSet.Count > 0)
                await _store.SetDriverVehiclesAsync(driver.Id, vehicleIdSet);

            TempData["SuccessMessage"] = $"Driver {fullName} registered successfully.";
            return RedirectToAction(nameof(Index));
        }

        foreach (var err in result.Errors)
        {
            ModelState.AddModelError("", err.Description);
        }

        var vehList = (await _store.GetVehiclesAsync()).Where(v => access.AuthorizedVehicleIds.Contains(v.Id)).ToList();
        ViewBag.Vehicles = new SelectList(vehList, "Id", "VehicleNumber", assignedVehicleId);
        ViewBag.Fleets = new SelectList(await _store.GetFleetsByManagerAsync(access.UserId), "Id", "Name", resolvedFleetId);
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var driver = await _store.GetDriverByIdAsync(id);
        if (driver == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!driver.FleetId.HasValue || !access.ManagedFleetIds.Contains(driver.FleetId.Value))
            return Forbid();

        ViewData["Title"] = $"Edit Driver {driver.User?.FullName}";
        ViewData["Subtitle"] = "Update driver license, contact info, and vehicle assignment";

        var vehicles = (await _store.GetVehiclesAsync())
            .Where(v => access.AuthorizedVehicleIds.Contains(v.Id))
            .ToList();
        ViewBag.Vehicles = new SelectList(vehicles, "Id", "VehicleNumber", driver.AssignedVehicleId);
        ViewBag.AllAuthorizedVehicles = vehicles;
        ViewBag.AssignedVehicleIds = await _store.GetAssignedVehicleIdsForDriverAsync(id);
        return View(driver);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string fullName, string phoneNumber, string licenseNumber, DateTime licenseExpiry, EmploymentStatus employmentStatus, int? assignedVehicleId, List<int>? assignedVehicleIds)
    {
        var driver = await _store.GetDriverByIdAsync(id);
        if (driver == null) return NotFound();

        var access = await _authService.GetAccessContextAsync(User);
        if (!driver.FleetId.HasValue || !access.ManagedFleetIds.Contains(driver.FleetId.Value))
            return Forbid();

        var vehicleIdSet = new List<int>();
        if (assignedVehicleId.HasValue) vehicleIdSet.Add(assignedVehicleId.Value);
        if (assignedVehicleIds != null) vehicleIdSet.AddRange(assignedVehicleIds);
        vehicleIdSet = vehicleIdSet.Distinct().ToList();

        if (vehicleIdSet.Any(vid => !access.AuthorizedVehicleIds.Contains(vid)))
            return Forbid();

        licenseNumber = licenseNumber?.Trim().ToUpperInvariant() ?? driver.LicenseNumber;
        if (await _store.DriverLicenseExistsAsync(licenseNumber, id))
        {
            TempData["ErrorMessage"] = $"License number {licenseNumber} is already assigned to another driver.";
            return RedirectToAction(nameof(Edit), new { id });
        }

        if (driver.User != null)
        {
            driver.User.FullName = fullName.Trim();
            driver.User.PhoneNumber = phoneNumber.Trim();
            await _userManager.UpdateAsync(driver.User);
        }

        driver.PhoneNumber = phoneNumber.Trim();
        driver.LicenseNumber = licenseNumber;
        driver.LicenseExpiry = licenseExpiry;
        driver.EmploymentStatus = employmentStatus;
        driver.AssignedVehicleId = vehicleIdSet.Count > 0 ? vehicleIdSet[0] : null;

        await _store.UpdateDriverAsync(driver);
        await _store.SetDriverVehiclesAsync(driver.Id, vehicleIdSet);
        TempData["SuccessMessage"] = "Driver profile updated successfully.";
        return RedirectToAction(nameof(Index));
    }
}
