using System.ComponentModel.DataAnnotations;

namespace FleetVision.Core.Entities;

public class Fleet
{
    public int Id { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(255)]
    public string Description { get; set; } = string.Empty;

    [Required]
    public string ManagerUserId { get; set; } = string.Empty;
    public virtual ApplicationUser? ManagerUser { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public virtual ICollection<Vehicle> Vehicles { get; set; } = new List<Vehicle>();
    public virtual ICollection<Driver> Drivers { get; set; } = new List<Driver>();
    public virtual ICollection<Geofence> Geofences { get; set; } = new List<Geofence>();
}
