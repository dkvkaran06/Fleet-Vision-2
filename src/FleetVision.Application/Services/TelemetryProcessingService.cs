using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using FleetVision.Application.Hubs;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Application.Services;

public class TelemetryProcessingService : ITelemetryProcessingService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<VehicleTrackingHub> _hubContext;
    private readonly ILogger<TelemetryProcessingService> _logger;

    // In-memory state tracking to prevent duplicate spam alerts
    private static readonly ConcurrentDictionary<(int VehicleId, int GeofenceId), bool> _geofenceInsideStates = new();
    private static readonly ConcurrentDictionary<(int VehicleId, int GeofenceId, AlertType AlertType), DateTime> _lastGeofenceAlertTimes = new();
    private static readonly ConcurrentDictionary<int, DateTime> _lastOverspeedAlertTimes = new();
    private static readonly ConcurrentDictionary<int, (decimal Lat, decimal Lng)> _lastKnownPositions = new();
    private static readonly ConcurrentDictionary<int, DateTime> _lastSavedLocationTimes = new();

    private static readonly TimeSpan GeofenceAlertDebounce = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan OverspeedAlertCooldown = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LocationPersistInterval = TimeSpan.FromSeconds(20);

    public TelemetryProcessingService(
        IServiceScopeFactory scopeFactory,
        IHubContext<VehicleTrackingHub> hubContext,
        ILogger<TelemetryProcessingService> logger)
    {
        _scopeFactory = scopeFactory;
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task<VehicleTelemetryDto?> ProcessTelemetryAsync(IngestTelemetryDto telemetry, CancellationToken cancellationToken = default)
    {
        if (telemetry.Latitude < -90m || telemetry.Latitude > 90m ||
            telemetry.Longitude < -180m || telemetry.Longitude > 180m ||
            telemetry.Speed < 0m)
        {
            _logger.LogWarning("Invalid GPS coordinates or speed discarded: {Lat}, {Lon}, {Speed}",
                telemetry.Latitude, telemetry.Longitude, telemetry.Speed);
            return null;
        }

        using var scope = _scopeFactory.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IFleetDataStore>();

        var vehicle = await store.GetVehicleByNumberAsync(telemetry.VehicleNumber, cancellationToken);
        if (vehicle == null)
        {
            _logger.LogWarning("Telemetry received for unknown vehicle: {VehicleNumber}", telemetry.VehicleNumber);
            return null;
        }

        var recordedAt = telemetry.Timestamp ?? DateTime.UtcNow;
        var previousStatus = vehicle.Status;
        var previousLat = vehicle.LastLatitude;
        var previousLng = vehicle.LastLongitude;

        vehicle.LastLatitude = telemetry.Latitude;
        vehicle.LastLongitude = telemetry.Longitude;
        vehicle.LastKnownSpeed = telemetry.Speed;
        vehicle.LastHeading = telemetry.Heading;
        vehicle.LastTelemetryAt = recordedAt;

        var newStatus = telemetry.Speed > 3.0m ? VehicleStatus.Moving :
                        telemetry.IgnitionOn ? VehicleStatus.Idle : VehicleStatus.Offline;
        vehicle.Status = newStatus;

        decimal stepDistKm = 0m;
        if (_lastKnownPositions.TryGetValue(vehicle.Id, out var lastPos))
        {
            stepDistKm = (decimal)CalculateHaversineDistance((double)lastPos.Lat, (double)lastPos.Lng, (double)telemetry.Latitude, (double)telemetry.Longitude);
            if (stepDistKm > 0.005m && stepDistKm < 2.0m)
            {
                vehicle.CurrentFuelLevel = Math.Max(0m, vehicle.CurrentFuelLevel - (stepDistKm * 0.08m));
            }
        }
        _lastKnownPositions[vehicle.Id] = (telemetry.Latitude, telemetry.Longitude);

        await store.UpdateVehicleTelemetryAsync(vehicle, cancellationToken);

        // Persist breadcrumb only when vehicle moved meaningfully or interval elapsed
        var shouldPersistLocation = !_lastSavedLocationTimes.TryGetValue(vehicle.Id, out var lastSaved)
                                    || (recordedAt - lastSaved) >= LocationPersistInterval
                                    || stepDistKm >= 0.05m;

        if (shouldPersistLocation)
        {
            _lastSavedLocationTimes[vehicle.Id] = recordedAt;
            var locationRecord = new VehicleLocation
            {
                VehicleId = vehicle.Id,
                Latitude = telemetry.Latitude,
                Longitude = telemetry.Longitude,
                Speed = telemetry.Speed,
                Heading = telemetry.Heading,
                Altitude = telemetry.Altitude,
                Accuracy = telemetry.Accuracy,
                Source = string.IsNullOrEmpty(telemetry.DeviceId) ? "Simulator" : "Device",
                IgnitionOn = telemetry.IgnitionOn,
                RecordedAt = recordedAt
            };
            await store.AddVehicleLocationAsync(locationRecord, cancellationToken);
        }

        // Evaluate Geofences belonging to this vehicle's fleet (and optionally targeted to this specific vehicle)
        var activeGeofences = (await store.GetGeofencesAsync(activeOnly: true, cancellationToken))
            .Where(g => (!g.FleetId.HasValue || !vehicle.FleetId.HasValue || g.FleetId == vehicle.FleetId) &&
                        (!g.VehicleId.HasValue || g.VehicleId == vehicle.Id))
            .ToList();
        var primaryDriver = vehicle.AssignedDrivers.FirstOrDefault();

        foreach (var geofence in activeGeofences)
        {
            bool isInside = CheckIfInsideGeofence(geofence, (double)telemetry.Latitude, (double)telemetry.Longitude);
            var stateKey = (vehicle.Id, geofence.Id);

            if (!_geofenceInsideStates.TryGetValue(stateKey, out var wasInside))
            {
                if (previousLat.HasValue && previousLng.HasValue)
                {
                    wasInside = CheckIfInsideGeofence(geofence, (double)previousLat.Value, (double)previousLng.Value);
                    _geofenceInsideStates[stateKey] = wasInside;
                    if (wasInside == isInside)
                    {
                        continue;
                    }
                }
                else
                {
                    // First observation without prior coordinates establishes baseline without false startup alert
                    _geofenceInsideStates[stateKey] = isInside;
                    continue;
                }
            }

            if (!wasInside && isInside)
            {
                _geofenceInsideStates[stateKey] = true;
                var severity = geofence.GeofenceType == GeofenceType.RestrictedZone
                    ? AlertSeverity.High
                    : AlertSeverity.Medium;
                var title = geofence.GeofenceType == GeofenceType.RestrictedZone
                    ? $"Restricted Zone Entry: {geofence.Name}"
                    : $"Geofence Entry: {geofence.Name}";
                var desc = $"Vehicle {vehicle.VehicleNumber} entered {(geofence.GeofenceType == GeofenceType.RestrictedZone ? "restricted" : "permitted")} zone '{geofence.Name}' at {telemetry.Speed:F1} km/h.";

                await TryCreateGeofenceViolationAsync(store, vehicle, primaryDriver, geofence, "Entry", AlertType.GeofenceEntry, severity,
                    title, desc, telemetry, recordedAt, cancellationToken);
            }
            else if (wasInside && !isInside)
            {
                _geofenceInsideStates[stateKey] = false;
                var severity = geofence.GeofenceType == GeofenceType.PermittedZone
                    ? AlertSeverity.High
                    : AlertSeverity.Low;
                var title = geofence.GeofenceType == GeofenceType.PermittedZone
                    ? $"Permitted Zone Exit Violation: {geofence.Name}"
                    : $"Restricted Zone Exit: {geofence.Name}";
                var desc = $"Vehicle {vehicle.VehicleNumber} exited {(geofence.GeofenceType == GeofenceType.PermittedZone ? "permitted" : "restricted")} zone '{geofence.Name}' at {telemetry.Speed:F1} km/h.";

                await TryCreateGeofenceViolationAsync(store, vehicle, primaryDriver, geofence, "Exit", AlertType.GeofenceExit, severity,
                    title, desc, telemetry, recordedAt, cancellationToken);
            }
        }

        // Overspeeding Detection with 10-minute cooldown & unacknowledged deduplication
        if (telemetry.Speed > vehicle.MaximumSpeed && vehicle.MaximumSpeed > 0)
        {
            var canTrigger = !_lastOverspeedAlertTimes.TryGetValue(vehicle.Id, out var lastAlertTime)
                             || (recordedAt - lastAlertTime) >= OverspeedAlertCooldown;

            if (canTrigger && !await store.HasUnacknowledgedAlertAsync(vehicle.Id, AlertType.Overspeeding, null, cancellationToken))
            {
                _lastOverspeedAlertTimes[vehicle.Id] = recordedAt;
                var alert = new Alert
                {
                    VehicleId = vehicle.Id,
                    FleetId = vehicle.FleetId,
                    DriverId = primaryDriver?.Id,
                    DriverName = primaryDriver?.User?.FullName,
                    AlertType = AlertType.Overspeeding,
                    Severity = AlertSeverity.High,
                    Title = $"Overspeeding Detected ({telemetry.Speed:F1} km/h)",
                    Description = $"Vehicle {vehicle.VehicleNumber} exceeded maximum speed threshold of {vehicle.MaximumSpeed:F0} km/h.",
                    Latitude = telemetry.Latitude,
                    Longitude = telemetry.Longitude,
                    CreatedAt = recordedAt
                };
                await store.CreateAlertAsync(alert, cancellationToken);
                await BroadcastAlertAsync(alert, vehicle, cancellationToken);
            }
        }

        // Manage Active Trip Lifecycle
        var activeTrip = await store.GetActiveTripForVehicleAsync(vehicle.Id, cancellationToken);
        if (telemetry.Speed > 5.0m && activeTrip == null)
        {
            var assignedDriver = vehicle.AssignedDrivers.FirstOrDefault();
            activeTrip = new Trip
            {
                VehicleId = vehicle.Id,
                DriverId = assignedDriver?.Id,
                StartLatitude = telemetry.Latitude,
                StartLongitude = telemetry.Longitude,
                StartedAt = recordedAt,
                TotalDistance = 0m,
                AverageSpeed = telemetry.Speed,
                MaximumSpeed = telemetry.Speed,
                TripStatus = TripStatus.InProgress,
                FuelConsumed = 0m
            };
            await store.CreateTripAsync(activeTrip, cancellationToken);

            var tripPayload = new
            {
                tripId = activeTrip.Id,
                vehicleId = vehicle.Id,
                vehicleNumber = vehicle.VehicleNumber,
                startTime = recordedAt,
                startLatitude = telemetry.Latitude,
                startLongitude = telemetry.Longitude
            };
            await SendToAuthorizedTelemetrySubscribersAsync(vehicle, "TripStarted", tripPayload, cancellationToken);
        }
        else if (activeTrip != null)
        {
            var tripStepDist = (decimal)CalculateHaversineDistance(
                (double)(activeTrip.EndLatitude ?? activeTrip.StartLatitude),
                (double)(activeTrip.EndLongitude ?? activeTrip.StartLongitude),
                (double)telemetry.Latitude,
                (double)telemetry.Longitude);

            if (tripStepDist > 0.005m && tripStepDist < 2.0m)
            {
                activeTrip.TotalDistance += tripStepDist;
                activeTrip.FuelConsumed += tripStepDist * 0.08m;
            }

            activeTrip.EndLatitude = telemetry.Latitude;
            activeTrip.EndLongitude = telemetry.Longitude;
            activeTrip.MaximumSpeed = Math.Max(activeTrip.MaximumSpeed, telemetry.Speed);

            var durationHours = (decimal)(recordedAt - activeTrip.StartedAt).TotalHours;
            if (durationHours > 0.01m)
            {
                activeTrip.AverageSpeed = Math.Round(activeTrip.TotalDistance / durationHours, 1);
            }

            await store.UpdateTripAsync(activeTrip, cancellationToken);
        }

        var assignedDriverName = vehicle.AssignedDrivers.FirstOrDefault()?.User?.FullName ?? "Unassigned";
        var telemetryDto = new VehicleTelemetryDto
        {
            VehicleId = vehicle.Id,
            VehicleNumber = vehicle.VehicleNumber,
            VehicleName = vehicle.VehicleName,
            RegistrationNumber = vehicle.RegistrationNumber,
            FleetId = vehicle.FleetId,
            FleetName = vehicle.Fleet?.Name,
            VehicleType = vehicle.VehicleType,
            Latitude = telemetry.Latitude,
            Longitude = telemetry.Longitude,
            Speed = telemetry.Speed,
            Heading = telemetry.Heading,
            Altitude = telemetry.Altitude,
            Accuracy = telemetry.Accuracy,
            IgnitionOn = telemetry.IgnitionOn,
            Status = newStatus,
            CurrentFuelLevel = vehicle.CurrentFuelLevel,
            FuelCapacity = vehicle.FuelCapacity,
            DriverName = assignedDriverName,
            Timestamp = recordedAt
        };

        await SendToAuthorizedTelemetrySubscribersAsync(vehicle, "VehicleLocationUpdated", telemetryDto, cancellationToken);

        if (previousStatus != newStatus)
        {
            await SendToAuthorizedTelemetrySubscribersAsync(vehicle, "VehicleStatusChanged", new
            {
                vehicleId = vehicle.Id,
                vehicleNumber = vehicle.VehicleNumber,
                oldStatus = previousStatus.ToString(),
                newStatus = newStatus.ToString(),
                timestamp = recordedAt
            }, cancellationToken);
        }

        return telemetryDto;
    }

    public Task<FleetStatsDto> GetFleetStatsAsync(CancellationToken cancellationToken = default)
        => GetFleetStatsAsync(null, null, cancellationToken);

    public async Task<FleetStatsDto> GetFleetStatsAsync(
        IReadOnlyCollection<int>? authorizedVehicleIds,
        IReadOnlyCollection<int>? authorizedFleetIds,
        CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IFleetDataStore>();

        var vehicles = await store.GetVehiclesAsync(includeDeleted: false, cancellationToken);
        if (authorizedVehicleIds != null)
        {
            vehicles = vehicles.Where(v => authorizedVehicleIds.Contains(v.Id)).ToList();
        }
        else if (authorizedFleetIds != null)
        {
            vehicles = vehicles.Where(v => v.FleetId.HasValue && authorizedFleetIds.Contains(v.FleetId.Value)).ToList();
        }

        var vIds = vehicles.Select(v => v.Id).ToHashSet();

        var alerts = await store.GetAlertsAsync(unackOnly: true, limit: 500, ct: cancellationToken);
        var activeAlertsCount = (authorizedVehicleIds != null || authorizedFleetIds != null)
            ? alerts.Count(a => vIds.Contains(a.VehicleId) || (a.FleetId.HasValue && authorizedFleetIds != null && authorizedFleetIds.Contains(a.FleetId.Value)))
            : await store.GetActiveAlertsCountAsync(cancellationToken);

        var today = DateTime.UtcNow.Date;
        var allTrips = await store.GetTripsAsync(limit: 200, ct: cancellationToken);
        var tripsToday = allTrips.Where(t => t.StartedAt >= today && (authorizedVehicleIds == null && authorizedFleetIds == null || vIds.Contains(t.VehicleId))).ToList();

        var totalDist = tripsToday.Sum(t => t.TotalDistance);
        var totalFuel = tripsToday.Sum(t => t.FuelConsumed);
        var avgSpeed = vehicles.Where(v => v.LastKnownSpeed > 0).Select(v => v.LastKnownSpeed!.Value).DefaultIfEmpty(0m).Average();

        return new FleetStatsDto
        {
            TotalVehicles = vehicles.Count,
            MovingVehicles = vehicles.Count(v => v.Status == VehicleStatus.Moving),
            IdleVehicles = vehicles.Count(v => v.Status == VehicleStatus.Idle),
            OfflineVehicles = vehicles.Count(v => v.Status == VehicleStatus.Offline),
            ActiveAlerts = activeAlertsCount,
            TotalDistanceTodayKm = Math.Round(totalDist, 1),
            AverageSpeedKmH = Math.Round(avgSpeed, 1),
            TotalFuelConsumedLiters = Math.Round(totalFuel, 1)
        };
    }

    private async Task TryCreateGeofenceViolationAsync(
        IFleetDataStore store,
        Vehicle vehicle,
        Driver? driver,
        Geofence geofence,
        string eventType,
        AlertType alertType,
        AlertSeverity severity,
        string title,
        string description,
        IngestTelemetryDto telemetry,
        DateTime recordedAt,
        CancellationToken cancellationToken)
    {
        var key = (vehicle.Id, geofence.Id, alertType);
        if (_lastGeofenceAlertTimes.TryGetValue(key, out var lastTime) &&
            (recordedAt - lastTime) < GeofenceAlertDebounce)
        {
            return;
        }

        _lastGeofenceAlertTimes[key] = recordedAt;
        _logger.LogInformation("Geofence {EventType} detected: {Title} ({Vehicle})", eventType, title, vehicle.VehicleNumber);

        var fleetId = vehicle.FleetId ?? geofence.FleetId ?? 0;
        var driverName = driver?.User?.FullName ?? "Unassigned";

        var alert = new Alert
        {
            VehicleId = vehicle.Id,
            FleetId = fleetId > 0 ? fleetId : null,
            DriverId = driver?.Id,
            DriverName = driverName,
            AlertType = alertType,
            Severity = severity,
            Title = title,
            Description = description,
            Latitude = telemetry.Latitude,
            Longitude = telemetry.Longitude,
            CreatedAt = recordedAt
        };
        await store.CreateAlertAsync(alert, cancellationToken);

        var violation = new GeofenceViolation
        {
            FleetId = fleetId,
            GeofenceId = geofence.Id,
            GeofenceName = geofence.Name,
            VehicleId = vehicle.Id,
            VehicleNumber = vehicle.VehicleNumber,
            DriverId = driver?.Id,
            DriverName = driverName,
            EventType = eventType,
            GeofenceType = geofence.GeofenceType,
            Latitude = telemetry.Latitude,
            Longitude = telemetry.Longitude,
            Speed = telemetry.Speed,
            AlertId = alert.Id,
            OccurredAt = recordedAt
        };
        await store.CreateGeofenceViolationAsync(violation, cancellationToken);

        Fleet? fleet = vehicle.Fleet ?? (fleetId > 0 ? await store.GetFleetByIdAsync(fleetId, cancellationToken) : null);
        if (fleet != null && !string.IsNullOrEmpty(fleet.ManagerUserId))
        {
            await store.CreateNotificationAsync(new Notification
            {
                UserId = fleet.ManagerUserId,
                FleetId = fleet.Id,
                VehicleId = vehicle.Id,
                AlertId = alert.Id,
                SenderName = vehicle.VehicleNumber,
                Category = "GeofenceViolation",
                Title = title,
                Message = $"{description} (Driver: {driverName})",
                NotificationType = "Geofence",
                IsRead = false,
                CreatedAt = recordedAt
            }, cancellationToken);
        }

        await BroadcastAlertAsync(alert, vehicle, cancellationToken);

        var violationDto = new GeofenceViolationDto
        {
            Id = violation.Id,
            FleetId = violation.FleetId,
            FleetName = fleet?.Name ?? "",
            GeofenceId = violation.GeofenceId,
            GeofenceName = violation.GeofenceName,
            VehicleId = violation.VehicleId,
            VehicleNumber = violation.VehicleNumber,
            DriverId = violation.DriverId,
            DriverName = violation.DriverName,
            EventType = violation.EventType,
            GeofenceType = violation.GeofenceType,
            Latitude = violation.Latitude,
            Longitude = violation.Longitude,
            Speed = violation.Speed,
            AlertId = violation.AlertId,
            IsAcknowledged = false,
            OccurredAt = violation.OccurredAt
        };
        await SendToAuthorizedTelemetrySubscribersAsync(vehicle, "GeofenceViolationDetected", violationDto, cancellationToken);
    }

    private async Task BroadcastAlertAsync(Alert alert, Vehicle vehicle, CancellationToken cancellationToken)
    {
        var dto = new AlertDto
        {
            Id = alert.Id,
            VehicleId = vehicle.Id,
            VehicleNumber = vehicle.VehicleNumber,
            VehicleName = vehicle.VehicleName,
            FleetId = alert.FleetId ?? vehicle.FleetId,
            FleetName = vehicle.Fleet?.Name,
            DriverId = alert.DriverId,
            DriverName = alert.DriverName,
            EmergencyMessage = alert.EmergencyMessage,
            SosStatus = alert.SosStatus,
            AlertType = alert.AlertType,
            Severity = alert.Severity,
            Title = alert.Title,
            Description = alert.Description,
            Latitude = alert.Latitude,
            Longitude = alert.Longitude,
            CreatedAt = alert.CreatedAt
        };

        await SendToAuthorizedTelemetrySubscribersAsync(vehicle, "NewAlert", dto, cancellationToken);
    }

    private async Task SendToAuthorizedTelemetrySubscribersAsync(Vehicle vehicle, string method, object payload, CancellationToken cancellationToken)
    {
        await _hubContext.Clients.Group($"Vehicle_{vehicle.Id}").SendAsync(method, payload, cancellationToken);
        if (vehicle.FleetId.HasValue)
        {
            await _hubContext.Clients.Group($"FleetManagers_{vehicle.FleetId.Value}").SendAsync(method, payload, cancellationToken);
        }
    }

    private static bool CheckIfInsideGeofence(Geofence geofence, double lat, double lon)
        => GeofenceGeometryHelper.IsInsideGeofence(geofence, lat, lon);

    private static double CalculateHaversineDistance(double lat1, double lon1, double lat2, double lon2)
        => GeofenceGeometryHelper.CalculateHaversineDistanceKm(lat1, lon1, lat2, lon2);
}
