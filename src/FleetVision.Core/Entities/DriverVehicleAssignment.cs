namespace FleetVision.Core.Entities;

public class DriverVehicleAssignment
{
    public int Id { get; set; }
    public int DriverId { get; set; }
    public virtual Driver? Driver { get; set; }

    public int VehicleId { get; set; }
    public virtual Vehicle? Vehicle { get; set; }

    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
}
