using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using FleetVision.Application.Interfaces;

namespace FleetVision.Application.Hubs;

[Authorize]
public class VehicleTrackingHub : Hub
{
    private readonly IFleetAuthorizationService _authService;
    private readonly ILogger<VehicleTrackingHub> _logger;

    public VehicleTrackingHub(
        IFleetAuthorizationService authService,
        ILogger<VehicleTrackingHub> logger)
    {
        _authService = authService;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        if (Context.User != null)
        {
            var access = await _authService.GetAccessContextAsync(Context.User);
            if (!string.IsNullOrEmpty(access.UserId))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"User_{access.UserId}");
            }

            if (access.IsManager)
            {
                foreach (var fleetId in access.ManagedFleetIds)
                {
                    await Groups.AddToGroupAsync(Context.ConnectionId, $"Fleet_{fleetId}");
                    await Groups.AddToGroupAsync(Context.ConnectionId, $"FleetManagers_{fleetId}");
                }
            }
            else if (access.IsDriver)
            {
                if (access.DriverFleetId.HasValue && access.DriverFleetId.Value > 0)
                {
                    await Groups.AddToGroupAsync(Context.ConnectionId, $"Fleet_{access.DriverFleetId.Value}");
                    await Groups.AddToGroupAsync(Context.ConnectionId, $"FleetDrivers_{access.DriverFleetId.Value}");
                }

                foreach (var vehicleId in access.AuthorizedVehicleIds)
                {
                    await Groups.AddToGroupAsync(Context.ConnectionId, $"Vehicle_{vehicleId}");
                }
            }
        }

        _logger.LogInformation("SignalR Client connected: {ConnectionId}", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogInformation("SignalR Client disconnected: {ConnectionId}", Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinVehicleGroup(string vehicleId)
    {
        if (!int.TryParse(vehicleId, out var vid) || Context.User == null)
        {
            throw new HubException("Invalid vehicle identifier.");
        }

        if (!await _authService.CanAccessVehicleAsync(Context.User, vid))
        {
            throw new HubException("Forbidden: you are not authorized to access this vehicle.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"Vehicle_{vid}");
    }

    public async Task LeaveVehicleGroup(string vehicleId)
    {
        if (int.TryParse(vehicleId, out var vid))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Vehicle_{vid}");
        }
    }
}
