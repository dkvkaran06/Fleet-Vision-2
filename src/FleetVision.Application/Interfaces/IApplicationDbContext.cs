using Microsoft.EntityFrameworkCore;
using FleetVision.Core.Entities;

namespace FleetVision.Application.Interfaces;

public interface IApplicationDbContext
{
    DbSet<Fleet> Fleets { get; }
    DbSet<Vehicle> Vehicles { get; }
    DbSet<Driver> Drivers { get; }
    DbSet<DriverVehicleAssignment> DriverVehicleAssignments { get; }
    DbSet<VehicleLocation> VehicleLocations { get; }
    DbSet<Trip> Trips { get; }
    DbSet<Geofence> Geofences { get; }
    DbSet<GeofenceViolation> GeofenceViolations { get; }
    DbSet<Alert> Alerts { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<FleetMessage> FleetMessages { get; }
    DbSet<MaintenanceRecord> MaintenanceRecords { get; }
    DbSet<SimulatorConfiguration> SimulatorConfigurations { get; }
    DbSet<SavedRoute> SavedRoutes { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
