using System.ComponentModel.DataAnnotations;
using FleetVision.Core.Enums;

namespace FleetVision.Core.Entities;

public class FleetMessage
{
    public long Id { get; set; }

    public int FleetId { get; set; }

    [Required]
    public string SenderUserId { get; set; } = string.Empty;

    [MaxLength(120)]
    public string SenderName { get; set; } = string.Empty;

    public string? RecipientUserId { get; set; }
    public int? RecipientDriverId { get; set; }
    public int? RecipientVehicleId { get; set; }

    [MaxLength(150)]
    public string RecipientName { get; set; } = string.Empty;

    [MaxLength(50)]
    public string TargetScope { get; set; } = "Driver"; // Driver, Vehicle, MultiVehicle, FleetBroadcast

    public MessageCategory Category { get; set; } = MessageCategory.General;

    [Required]
    [MaxLength(150)]
    public string Subject { get; set; } = string.Empty;

    [Required]
    [MaxLength(1000)]
    public string Body { get; set; } = string.Empty;

    [MaxLength(40)]
    public string DeliveryStatus { get; set; } = "Delivered"; // Sent, Delivered

    public bool IsRead { get; set; } = false;
    public DateTime? ReadAt { get; set; }
    public DateTime? DeliveredAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public long? RelatedAlertId { get; set; }
}
