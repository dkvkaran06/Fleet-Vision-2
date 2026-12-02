using System.ComponentModel.DataAnnotations;
using FleetVision.Core.Enums;

namespace FleetVision.Core.Entities;

public class GeofenceViolation
{
    public long Id { get; set; }

    public int FleetId { get; set; }
    public int GeofenceId { get; set; }

    [MaxLength(120)]
    public string GeofenceName { get; set; } = string.Empty;

    public int VehicleId { get; set; }

    [MaxLength(50)]
    public string VehicleNumber { get; set; } = string.Empty;

    public int? DriverId { get; set; }

    [MaxLength(120)]
    public string? DriverName { get; set; }

    [MaxLength(20)]
    public string EventType { get; set; } = "Entry"; // Entry, Exit

    public GeofenceType GeofenceType { get; set; }

    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public decimal Speed { get; set; }

    public long? AlertId { get; set; }
    public bool IsAcknowledged { get; set; } = false;

    [MaxLength(100)]
    public string? AcknowledgedBy { get; set; }

    public DateTime? AcknowledgedAt { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
}
