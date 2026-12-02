using System.ComponentModel.DataAnnotations;
using FleetVision.Core.Enums;

namespace FleetVision.Core.DTOs;

public class TriggerSosDto
{
    public int? VehicleId { get; set; }

    [MaxLength(500)]
    public string? EmergencyMessage { get; set; }
}

public class SosAlertPayloadDto
{
    public long AlertId { get; set; }
    public string DriverName { get; set; } = string.Empty;
    public int? DriverId { get; set; }
    public int VehicleId { get; set; }
    public string VehicleNumber { get; set; } = string.Empty;
    public string RegistrationNumber { get; set; } = string.Empty;
    public int? FleetId { get; set; }
    public string FleetName { get; set; } = string.Empty;
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public DateTime Timestamp { get; set; }
    public string EmergencyMessage { get; set; } = string.Empty;
    public string SosStatus { get; set; } = "Active";
}

public class SendFleetMessageDto
{
    [Required]
    public string TargetMode { get; set; } = "Driver"; // Driver, Vehicle, MultiVehicle, FleetBroadcast

    public int? DriverId { get; set; }
    public List<int> VehicleIds { get; set; } = new();
    public int? FleetId { get; set; }
    public MessageCategory Category { get; set; } = MessageCategory.General;

    [MaxLength(150)]
    public string Subject { get; set; } = string.Empty;

    [Required]
    [MaxLength(1000)]
    public string Body { get; set; } = string.Empty;

    public bool TriggerSos { get; set; } = false;
    public long? RelatedAlertId { get; set; }
}

public class FleetMessageDto
{
    public long Id { get; set; }
    public int FleetId { get; set; }
    public string FleetName { get; set; } = string.Empty;
    public string SenderUserId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string? RecipientUserId { get; set; }
    public int? RecipientDriverId { get; set; }
    public int? RecipientVehicleId { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public string TargetScope { get; set; } = string.Empty;
    public MessageCategory Category { get; set; }
    public string CategoryName => Category.ToString();
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string DeliveryStatus { get; set; } = "Delivered";
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? RelatedAlertId { get; set; }
}

public class GeofenceViolationDto
{
    public long Id { get; set; }
    public int FleetId { get; set; }
    public string FleetName { get; set; } = string.Empty;
    public int GeofenceId { get; set; }
    public string GeofenceName { get; set; } = string.Empty;
    public int VehicleId { get; set; }
    public string VehicleNumber { get; set; } = string.Empty;
    public int? DriverId { get; set; }
    public string? DriverName { get; set; }
    public string EventType { get; set; } = string.Empty;
    public GeofenceType GeofenceType { get; set; }
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public decimal Speed { get; set; }
    public long? AlertId { get; set; }
    public bool IsAcknowledged { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTime? AcknowledgedAt { get; set; }
    public DateTime OccurredAt { get; set; }
}

public class NotificationDto
{
    public long Id { get; set; }
    public string? UserId { get; set; }
    public int? FleetId { get; set; }
    public int? VehicleId { get; set; }
    public long? AlertId { get; set; }
    public string? SenderName { get; set; }
    public string Category { get; set; } = "General";
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string NotificationType { get; set; } = "General";
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}
