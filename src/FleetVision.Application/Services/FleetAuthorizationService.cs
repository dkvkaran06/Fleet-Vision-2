using System.Security.Claims;
using FleetVision.Application.Interfaces;

namespace FleetVision.Application.Services;

public class FleetAuthorizationService : IFleetAuthorizationService
{
    private readonly IFleetDataStore _store;

    public FleetAuthorizationService(IFleetDataStore store)
    {
        _store = store;
    }

    public async Task<FleetAccessContext> GetAccessContextAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var email = user.FindFirstValue(ClaimTypes.Email) ?? user.Identity?.Name ?? string.Empty;
        var isManager = user.IsInRole("Admin");
        var isDriver = user.IsInRole("Driver") && !isManager;

        if (string.IsNullOrEmpty(userId))
        {
            return new FleetAccessContext();
        }

        if (isManager)
        {
            var fleets = await _store.GetFleetsByManagerAsync(userId, ct);
            var fleetIds = fleets.Select(f => f.Id).ToHashSet();

            var allVehicles = await _store.GetVehiclesAsync(includeDeleted: false, ct);
            var vehicleIds = allVehicles
                .Where(v => v.FleetId.HasValue && fleetIds.Contains(v.FleetId.Value))
                .Select(v => v.Id)
                .ToHashSet();

            var allDrivers = await _store.GetDriversAsync(ct);
            var driverIds = allDrivers
                .Where(d => d.FleetId.HasValue && fleetIds.Contains(d.FleetId.Value))
                .Select(d => d.Id)
                .ToHashSet();

            return new FleetAccessContext
            {
                UserId = userId,
                UserEmail = email,
                IsManager = true,
                IsDriver = false,
                ManagedFleetIds = fleetIds,
                AuthorizedFleetIds = fleetIds,
                AuthorizedVehicleIds = vehicleIds,
                AuthorizedDriverIds = driverIds
            };
        }

        if (isDriver)
        {
            var driver = await _store.GetDriverByUserIdAsync(userId, ct);
            if (driver == null)
            {
                return new FleetAccessContext
                {
                    UserId = userId,
                    UserEmail = email,
                    IsManager = false,
                    IsDriver = true
                };
            }

            var assignedIds = await _store.GetAssignedVehicleIdsForDriverAsync(driver.Id, ct);
            var fleetIds = new HashSet<int>();
            if (driver.FleetId.HasValue)
            {
                fleetIds.Add(driver.FleetId.Value);
            }
            else if (assignedIds.Count > 0)
            {
                var veh = await _store.GetVehicleByIdAsync(assignedIds[0], includeDetails: false, ct);
                if (veh?.FleetId != null) fleetIds.Add(veh.FleetId.Value);
            }

            return new FleetAccessContext
            {
                UserId = userId,
                UserEmail = email,
                IsManager = false,
                IsDriver = true,
                DriverId = driver.Id,
                DriverFleetId = driver.FleetId ?? fleetIds.FirstOrDefault(),
                AuthorizedFleetIds = fleetIds,
                AuthorizedVehicleIds = assignedIds.ToHashSet(),
                AuthorizedDriverIds = new HashSet<int> { driver.Id }
            };
        }

        return new FleetAccessContext { UserId = userId, UserEmail = email };
    }

    public async Task<bool> CanAccessVehicleAsync(ClaimsPrincipal user, int vehicleId, CancellationToken ct = default)
    {
        var ctx = await GetAccessContextAsync(user, ct);
        return ctx.AuthorizedVehicleIds.Contains(vehicleId);
    }

    public async Task<bool> CanAccessFleetAsync(ClaimsPrincipal user, int fleetId, CancellationToken ct = default)
    {
        var ctx = await GetAccessContextAsync(user, ct);
        return ctx.AuthorizedFleetIds.Contains(fleetId);
    }

    public async Task<bool> CanAccessDriverAsync(ClaimsPrincipal user, int driverId, CancellationToken ct = default)
    {
        var ctx = await GetAccessContextAsync(user, ct);
        return ctx.AuthorizedDriverIds.Contains(driverId);
    }
}
