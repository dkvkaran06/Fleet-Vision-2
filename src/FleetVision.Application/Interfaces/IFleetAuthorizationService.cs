using System.Security.Claims;

namespace FleetVision.Application.Interfaces;

public sealed class FleetAccessContext
{
    public string UserId { get; init; } = string.Empty;
    public string UserEmail { get; init; } = string.Empty;
    public bool IsManager { get; init; }
    public bool IsDriver { get; init; }
    public int? DriverId { get; init; }
    public int? DriverFleetId { get; init; }
    public HashSet<int> ManagedFleetIds { get; init; } = new();
    public HashSet<int> AuthorizedFleetIds { get; init; } = new();
    public HashSet<int> AuthorizedVehicleIds { get; init; } = new();
    public HashSet<int> AuthorizedDriverIds { get; init; } = new();
}

public interface IFleetAuthorizationService
{
    Task<FleetAccessContext> GetAccessContextAsync(ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> CanAccessVehicleAsync(ClaimsPrincipal user, int vehicleId, CancellationToken ct = default);
    Task<bool> CanAccessFleetAsync(ClaimsPrincipal user, int fleetId, CancellationToken ct = default);
    Task<bool> CanAccessDriverAsync(ClaimsPrincipal user, int driverId, CancellationToken ct = default);
}
