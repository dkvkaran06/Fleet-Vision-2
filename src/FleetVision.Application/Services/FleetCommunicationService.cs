using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using FleetVision.Application.Hubs;
using FleetVision.Application.Interfaces;
using FleetVision.Core.DTOs;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Application.Services;

public class FleetCommunicationService : IFleetCommunicationService
{
    private readonly IFleetDataStore _store;
    private readonly IFleetAuthorizationService _authService;
    private readonly IHubContext<VehicleTrackingHub> _hubContext;

    public FleetCommunicationService(
        IFleetDataStore store,
        IFleetAuthorizationService authService,
        IHubContext<VehicleTrackingHub> hubContext)
    {
        _store = store;
        _authService = authService;
        _hubContext = hubContext;
    }

    public Task<(bool Authorized, SosAlertPayloadDto? Payload, string? Error)> TriggerSosAsync(
        ClaimsPrincipal actor,
        TriggerSosDto dto,
        CancellationToken ct = default)
        => TriggerSosInternalAsync(actor, dto, createFleetMessageForManagerSos: true, ct);

    private async Task<(bool Authorized, SosAlertPayloadDto? Payload, string? Error)> TriggerSosInternalAsync(
        ClaimsPrincipal actor,
        TriggerSosDto dto,
        bool createFleetMessageForManagerSos,
        CancellationToken ct = default)
    {
        var access = await _authService.GetAccessContextAsync(actor, ct);
        if (string.IsNullOrEmpty(access.UserId))
            return (false, null, "Authentication required.");

        int? targetVehicleId = dto.VehicleId;
        if (!targetVehicleId.HasValue && access.IsDriver && access.AuthorizedVehicleIds.Count > 0)
        {
            targetVehicleId = access.AuthorizedVehicleIds.First();
        }

        if (!targetVehicleId.HasValue)
            return (true, null, "No vehicle selected or assigned for SOS alert.");

        var vehicle = await _store.GetVehicleByIdAsync(targetVehicleId.Value, includeDetails: false, ct);
        if (vehicle == null)
            return (true, null, "Vehicle not found.");

        if (!access.AuthorizedVehicleIds.Contains(vehicle.Id))
            return (false, null, "Forbidden: you are not authorized to trigger SOS for this vehicle.");

        if (access.IsDriver && access.DriverFleetId.HasValue && vehicle.FleetId.HasValue &&
            vehicle.FleetId.Value != access.DriverFleetId.Value)
        {
            return (false, null, "Forbidden: vehicle belongs to an unrelated fleet.");
        }

        var fleet = vehicle.FleetId.HasValue
            ? await _store.GetFleetByIdAsync(vehicle.FleetId.Value, ct)
            : null;

        Driver? driver = null;
        if (access.IsDriver && access.DriverId.HasValue)
        {
            driver = await _store.GetDriverByIdAsync(access.DriverId.Value, ct);
        }
        driver ??= vehicle.AssignedDrivers.FirstOrDefault();

        var driverName = driver?.User?.FullName ?? actor.Identity?.Name ?? "Fleet Operator";
        var now = DateTime.UtcNow;
        var emergencyMsg = string.IsNullOrWhiteSpace(dto.EmergencyMessage)
            ? (access.IsManager
                ? "Fleet Manager initiated an immediate SOS emergency alert for your vehicle."
                : "Driver initiated immediate SOS emergency beacon. Urgent assistance required.")
            : dto.EmergencyMessage.Trim();

        var alert = new Alert
        {
            VehicleId = vehicle.Id,
            FleetId = vehicle.FleetId,
            DriverId = driver?.Id,
            DriverName = driverName,
            EmergencyMessage = emergencyMsg,
            SosStatus = "Active",
            IsManagerInitiated = access.IsManager,
            AlertType = AlertType.SosEmergency,
            Severity = AlertSeverity.Critical,
            Title = access.IsManager
                ? $"MANAGER SOS ALERT: {vehicle.VehicleNumber}"
                : $"SOS EMERGENCY BEACON: {vehicle.VehicleNumber}",
            Description = $"{driverName} ({vehicle.RegistrationNumber}): {emergencyMsg}",
            Latitude = vehicle.LastLatitude ?? 30.9010m,
            Longitude = vehicle.LastLongitude ?? 75.8573m,
            CreatedAt = now,
            IsAcknowledged = false
        };

        await _store.CreateAlertAsync(alert, ct);

        var payload = new SosAlertPayloadDto
        {
            AlertId = alert.Id,
            DriverName = driverName,
            DriverId = driver?.Id,
            VehicleId = vehicle.Id,
            VehicleNumber = vehicle.VehicleNumber,
            RegistrationNumber = vehicle.RegistrationNumber,
            FleetId = vehicle.FleetId,
            FleetName = fleet?.Name ?? "Unassigned Fleet",
            Latitude = alert.Latitude,
            Longitude = alert.Longitude,
            Timestamp = now,
            EmergencyMessage = emergencyMsg,
            SosStatus = "Active"
        };

        var alertDto = new AlertDto
        {
            Id = alert.Id,
            VehicleId = vehicle.Id,
            VehicleNumber = vehicle.VehicleNumber,
            VehicleName = vehicle.VehicleName,
            FleetId = alert.FleetId,
            FleetName = fleet?.Name,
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

        if (access.IsManager)
        {
            // Manager-initiated SOS targets the assigned driver(s) of that vehicle directly (not the manager themselves)
            var senderName = actor.Identity?.Name ?? "Fleet Manager";
            var targetDrivers = vehicle.AssignedDrivers.ToList();
            if (targetDrivers.Count == 0 && driver != null)
            {
                targetDrivers.Add(driver);
            }

            foreach (var targetDriver in targetDrivers.Where(d => !string.IsNullOrEmpty(d.UserId)))
            {
                await _store.CreateNotificationAsync(new Notification
                {
                    UserId = targetDriver.UserId,
                    FleetId = vehicle.FleetId,
                    VehicleId = vehicle.Id,
                    AlertId = alert.Id,
                    SenderName = senderName,
                    Category = "SOS",
                    Title = $"SOS EMERGENCY FROM MANAGER: {vehicle.RegistrationNumber}",
                    Message = emergencyMsg,
                    NotificationType = "SOS",
                    IsRead = false,
                    CreatedAt = now
                }, ct);

                if (createFleetMessageForManagerSos)
                {
                    var sosMessage = new FleetMessage
                    {
                        FleetId = vehicle.FleetId ?? 0,
                        SenderUserId = access.UserId,
                        SenderName = senderName,
                        RecipientUserId = targetDriver.UserId,
                        RecipientDriverId = targetDriver.Id,
                        RecipientVehicleId = vehicle.Id,
                        RecipientName = $"{targetDriver.User?.FullName ?? driverName} ({vehicle.VehicleNumber})",
                        TargetScope = "Vehicle",
                        Category = MessageCategory.SosEmergency,
                        Subject = $"SOS EMERGENCY: {vehicle.RegistrationNumber}",
                        Body = emergencyMsg,
                        DeliveryStatus = "Delivered",
                        IsRead = false,
                        DeliveredAt = now,
                        CreatedAt = now,
                        RelatedAlertId = alert.Id
                    };
                    await _store.CreateFleetMessageAsync(sosMessage, ct);

                    await _hubContext.Clients.Group($"User_{targetDriver.UserId}")
                        .SendAsync("FleetMessageReceived", ToDto(sosMessage, fleet?.Name ?? ""), ct);
                }
            }

            await _hubContext.Clients.Group($"Vehicle_{vehicle.Id}").SendAsync("SosAlertReceived", payload, ct);
            await _hubContext.Clients.Group($"Vehicle_{vehicle.Id}").SendAsync("NewAlert", alertDto, ct);
        }
        else
        {
            // Driver-initiated SOS notifies the responsible Fleet Manager AND all drivers in the same fleet
            var notifiedUserIds = new HashSet<string>();
            if (fleet != null && !string.IsNullOrEmpty(fleet.ManagerUserId))
            {
                notifiedUserIds.Add(fleet.ManagerUserId);
                await _store.CreateNotificationAsync(new Notification
                {
                    UserId = fleet.ManagerUserId,
                    FleetId = fleet.Id,
                    VehicleId = vehicle.Id,
                    AlertId = alert.Id,
                    SenderName = driverName,
                    Category = "SOS",
                    Title = $"SOS EMERGENCY: {vehicle.RegistrationNumber}",
                    Message = $"{driverName} triggered SOS in {fleet.Name} at ({alert.Latitude:F4}, {alert.Longitude:F4}). {emergencyMsg}",
                    NotificationType = "SOS",
                    IsRead = false,
                    CreatedAt = now
                }, ct);
            }

            if (vehicle.FleetId.HasValue)
            {
                var fleetDrivers = (await _store.GetDriversAsync(ct))
                    .Where(d => d.FleetId == vehicle.FleetId.Value && !string.IsNullOrEmpty(d.UserId));
                foreach (var fd in fleetDrivers)
                {
                    if (!notifiedUserIds.Add(fd.UserId)) continue;
                    await _store.CreateNotificationAsync(new Notification
                    {
                        UserId = fd.UserId,
                        FleetId = vehicle.FleetId,
                        VehicleId = vehicle.Id,
                        AlertId = alert.Id,
                        SenderName = driverName,
                        Category = "SOS",
                        Title = $"Fleet SOS Alert: {vehicle.RegistrationNumber}",
                        Message = $"Driver {driverName} in your fleet ({fleet?.Name}) triggered an SOS alert at ({alert.Latitude:F4}, {alert.Longitude:F4}). {emergencyMsg}",
                        NotificationType = "SOS",
                        IsRead = false,
                        CreatedAt = now
                    }, ct);
                }
            }

            if (vehicle.FleetId.HasValue)
            {
                var group = $"Fleet_{vehicle.FleetId.Value}";
                await _hubContext.Clients.Group(group).SendAsync("SosAlertReceived", payload, ct);
                await _hubContext.Clients.Group(group).SendAsync("NewAlert", alertDto, ct);
            }
            else
            {
                await _hubContext.Clients.Group($"Vehicle_{vehicle.Id}").SendAsync("SosAlertReceived", payload, ct);
                await _hubContext.Clients.Group($"Vehicle_{vehicle.Id}").SendAsync("NewAlert", alertDto, ct);
            }
        }

        return (true, payload, null);
    }

    public async Task<(bool Authorized, List<FleetMessageDto> Messages, string? Error)> SendMessageAsync(
        ClaimsPrincipal actor,
        SendFleetMessageDto dto,
        CancellationToken ct = default)
    {
        var access = await _authService.GetAccessContextAsync(actor, ct);
        if (!access.IsManager)
            return (false, new List<FleetMessageDto>(), "Forbidden: only Fleet Managers can send fleet messages.");

        var senderName = actor.Identity?.Name ?? "Fleet Manager";
        var allFleets = (await _store.GetFleetsByManagerAsync(access.UserId, ct)).ToDictionary(f => f.Id);
        var allVehicles = (await _store.GetVehiclesAsync(includeDeleted: false, ct))
            .Where(v => v.FleetId.HasValue && access.ManagedFleetIds.Contains(v.FleetId.Value))
            .ToDictionary(v => v.Id);
        var allDrivers = (await _store.GetDriversAsync(ct))
            .Where(d => d.FleetId.HasValue && access.ManagedFleetIds.Contains(d.FleetId.Value))
            .ToDictionary(d => d.Id);

        var now = DateTime.UtcNow;
        var subject = string.IsNullOrWhiteSpace(dto.Subject)
            ? dto.Category switch
            {
                MessageCategory.EmergencyInstruction => "Emergency Instruction",
                MessageCategory.GeofenceWarning => "Geofence Violation Warning",
                MessageCategory.SosEmergency => "SOS Emergency Notification",
                MessageCategory.Instruction => "Dispatch Instruction",
                _ => "Fleet Manager Message"
            }
            : dto.Subject.Trim();

        var createdMessages = new List<FleetMessage>();
        var targetMode = (dto.TargetMode ?? "Driver").Trim();

        if (targetMode.Equals("Driver", StringComparison.OrdinalIgnoreCase))
        {
            if (!dto.DriverId.HasValue)
                return (true, new List<FleetMessageDto>(), "Target driver is required.");

            var targetDriver = await _store.GetDriverByIdAsync(dto.DriverId.Value, ct);
            if (targetDriver == null)
                return (true, new List<FleetMessageDto>(), "Driver not found.");

            if (!targetDriver.FleetId.HasValue || !access.ManagedFleetIds.Contains(targetDriver.FleetId.Value))
                return (false, new List<FleetMessageDto>(), "Forbidden: driver does not belong to your managed fleet.");

            var msg = await PersistMessageAndNotifyAsync(
                fleetId: targetDriver.FleetId.Value,
                senderUserId: access.UserId,
                senderName: senderName,
                recipientUserId: targetDriver.UserId,
                recipientDriverId: targetDriver.Id,
                recipientVehicleId: targetDriver.AssignedVehicleId,
                recipientName: targetDriver.User?.FullName ?? $"Driver #{targetDriver.Id}",
                targetScope: "Driver",
                dto: dto,
                subject: subject,
                now: now,
                ct: ct);
            createdMessages.Add(msg);

            if ((dto.TriggerSos || dto.Category == MessageCategory.SosEmergency) && targetDriver.AssignedVehicleId.HasValue)
            {
                await TriggerSosInternalAsync(actor, new TriggerSosDto
                {
                    VehicleId = targetDriver.AssignedVehicleId.Value,
                    EmergencyMessage = dto.Body
                }, createFleetMessageForManagerSos: false, ct);
            }
        }
        else if (targetMode.Equals("Vehicle", StringComparison.OrdinalIgnoreCase) ||
                 targetMode.Equals("MultiVehicle", StringComparison.OrdinalIgnoreCase))
        {
            var vIds = dto.VehicleIds.Distinct().ToList();
            if (vIds.Count == 0)
                return (true, new List<FleetMessageDto>(), "At least one target vehicle must be selected.");

            foreach (var vid in vIds)
            {
                var vehicle = await _store.GetVehicleByIdAsync(vid, includeDetails: false, ct);
                if (vehicle == null)
                    return (true, new List<FleetMessageDto>(), $"Vehicle #{vid} not found.");

                if (!vehicle.FleetId.HasValue || !access.ManagedFleetIds.Contains(vehicle.FleetId.Value))
                    return (false, new List<FleetMessageDto>(), $"Forbidden: vehicle {vehicle.VehicleNumber} does not belong to your managed fleet.");

                var assignedDriver = vehicle.AssignedDrivers.FirstOrDefault();
                var recipientLabel = assignedDriver != null
                    ? $"{assignedDriver.User?.FullName} ({vehicle.VehicleNumber})"
                    : vehicle.VehicleNumber;

                var msg = await PersistMessageAndNotifyAsync(
                    fleetId: vehicle.FleetId.Value,
                    senderUserId: access.UserId,
                    senderName: senderName,
                    recipientUserId: assignedDriver?.UserId,
                    recipientDriverId: assignedDriver?.Id,
                    recipientVehicleId: vehicle.Id,
                    recipientName: recipientLabel,
                    targetScope: vIds.Count > 1 ? "MultiVehicle" : "Vehicle",
                    dto: dto,
                    subject: subject,
                    now: now,
                    ct: ct);
                createdMessages.Add(msg);

                if (dto.TriggerSos || dto.Category == MessageCategory.SosEmergency)
                {
                    await TriggerSosInternalAsync(actor, new TriggerSosDto
                    {
                        VehicleId = vehicle.Id,
                        EmergencyMessage = dto.Body
                    }, createFleetMessageForManagerSos: false, ct);
                }
            }
        }
        else if (targetMode.Equals("FleetBroadcast", StringComparison.OrdinalIgnoreCase))
        {
            var targetFleetIds = new List<int>();
            if (dto.FleetId.HasValue)
            {
                if (!access.ManagedFleetIds.Contains(dto.FleetId.Value))
                    return (false, new List<FleetMessageDto>(), "Forbidden: you do not manage the selected fleet.");
                targetFleetIds.Add(dto.FleetId.Value);
            }
            else
            {
                targetFleetIds.AddRange(access.ManagedFleetIds);
            }

            if (targetFleetIds.Count == 0)
                return (true, new List<FleetMessageDto>(), "No authorized fleets found to broadcast to.");

            foreach (var fid in targetFleetIds)
            {
                var fleet = allFleets.GetValueOrDefault(fid);
                var fleetVehicles = allVehicles.Values.Where(v => v.FleetId == fid).ToList();
                var fleetDrivers = allDrivers.Values.Where(d => d.FleetId == fid).ToList();

                var broadcastMsg = await PersistMessageAndNotifyAsync(
                    fleetId: fid,
                    senderUserId: access.UserId,
                    senderName: senderName,
                    recipientUserId: null,
                    recipientDriverId: null,
                    recipientVehicleId: null,
                    recipientName: $"All Vehicles in {fleet?.Name ?? $"Fleet #{fid}"}",
                    targetScope: "FleetBroadcast",
                    dto: dto,
                    subject: subject,
                    now: now,
                    ct: ct);
                createdMessages.Add(broadcastMsg);

                // Create per-driver notifications so each driver sees the broadcast in their inbox/topbar
                foreach (var fd in fleetDrivers)
                {
                    await _store.CreateNotificationAsync(new Notification
                    {
                        UserId = fd.UserId,
                        FleetId = fid,
                        VehicleId = fd.AssignedVehicleId,
                        AlertId = dto.RelatedAlertId,
                        SenderName = senderName,
                        Category = dto.Category.ToString(),
                        Title = subject,
                        Message = dto.Body.Trim(),
                        NotificationType = dto.Category == MessageCategory.SosEmergency ? "SOS" : "Message",
                        IsRead = false,
                        CreatedAt = now
                    }, ct);
                }

                if (dto.TriggerSos || dto.Category == MessageCategory.SosEmergency)
                {
                    foreach (var fv in fleetVehicles)
                    {
                        await TriggerSosInternalAsync(actor, new TriggerSosDto
                        {
                            VehicleId = fv.Id,
                            EmergencyMessage = dto.Body
                        }, createFleetMessageForManagerSos: false, ct);
                    }
                }
            }
        }
        else
        {
            return (true, new List<FleetMessageDto>(), $"Unsupported target mode: {dto.TargetMode}");
        }

        var dtos = createdMessages.Select(m => ToDto(m, allFleets.GetValueOrDefault(m.FleetId)?.Name ?? "")).ToList();
        return (true, dtos, null);
    }

    private async Task<FleetMessage> PersistMessageAndNotifyAsync(
        int fleetId,
        string senderUserId,
        string senderName,
        string? recipientUserId,
        int? recipientDriverId,
        int? recipientVehicleId,
        string recipientName,
        string targetScope,
        SendFleetMessageDto dto,
        string subject,
        DateTime now,
        CancellationToken ct)
    {
        var message = new FleetMessage
        {
            FleetId = fleetId,
            SenderUserId = senderUserId,
            SenderName = senderName,
            RecipientUserId = recipientUserId,
            RecipientDriverId = recipientDriverId,
            RecipientVehicleId = recipientVehicleId,
            RecipientName = recipientName,
            TargetScope = targetScope,
            Category = dto.Category,
            Subject = subject,
            Body = dto.Body.Trim(),
            DeliveryStatus = "Delivered",
            IsRead = false,
            DeliveredAt = now,
            CreatedAt = now,
            RelatedAlertId = dto.RelatedAlertId
        };

        await _store.CreateFleetMessageAsync(message, ct);

        if (!string.IsNullOrEmpty(recipientUserId))
        {
            await _store.CreateNotificationAsync(new Notification
            {
                UserId = recipientUserId,
                FleetId = fleetId,
                VehicleId = recipientVehicleId,
                AlertId = dto.RelatedAlertId,
                SenderName = senderName,
                Category = dto.Category.ToString(),
                Title = subject,
                Message = dto.Body.Trim(),
                NotificationType = dto.Category == MessageCategory.SosEmergency ? "SOS" : "Message",
                IsRead = false,
                CreatedAt = now
            }, ct);
        }

        var payload = ToDto(message, "");
        if (!string.IsNullOrEmpty(recipientUserId))
        {
            await _hubContext.Clients.Group($"User_{recipientUserId}").SendAsync("FleetMessageReceived", payload, ct);
        }
        else if (recipientVehicleId.HasValue)
        {
            await _hubContext.Clients.Group($"Vehicle_{recipientVehicleId.Value}").SendAsync("FleetMessageReceived", payload, ct);
        }
        else if (targetScope == "FleetBroadcast")
        {
            await _hubContext.Clients.Group($"Fleet_{fleetId}").SendAsync("FleetMessageReceived", payload, ct);
        }

        return message;
    }

    public static FleetMessageDto ToDto(FleetMessage m, string fleetName) => new()
    {
        Id = m.Id,
        FleetId = m.FleetId,
        FleetName = fleetName,
        SenderUserId = m.SenderUserId,
        SenderName = m.SenderName,
        RecipientUserId = m.RecipientUserId,
        RecipientDriverId = m.RecipientDriverId,
        RecipientVehicleId = m.RecipientVehicleId,
        RecipientName = m.RecipientName,
        TargetScope = m.TargetScope,
        Category = m.Category,
        Subject = m.Subject,
        Body = m.Body,
        DeliveryStatus = m.DeliveryStatus,
        IsRead = m.IsRead,
        ReadAt = m.ReadAt,
        DeliveredAt = m.DeliveredAt,
        CreatedAt = m.CreatedAt,
        RelatedAlertId = m.RelatedAlertId
    };
}
