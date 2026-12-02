using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using FleetVision.Application.Interfaces;
using FleetVision.Core.Entities;

namespace FleetVision.Infrastructure.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>, IApplicationDbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Fleet> Fleets => Set<Fleet>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<DriverVehicleAssignment> DriverVehicleAssignments => Set<DriverVehicleAssignment>();
    public DbSet<VehicleLocation> VehicleLocations => Set<VehicleLocation>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<Geofence> Geofences => Set<Geofence>();
    public DbSet<GeofenceViolation> GeofenceViolations => Set<GeofenceViolation>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<FleetMessage> FleetMessages => Set<FleetMessage>();
    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();
    public DbSet<SimulatorConfiguration> SimulatorConfigurations => Set<SimulatorConfiguration>();
    public DbSet<SavedRoute> SavedRoutes => Set<SavedRoute>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Fleet Configuration
        builder.Entity<Fleet>(b =>
        {
            b.HasKey(f => f.Id);
            b.HasIndex(f => f.ManagerUserId);

            b.HasOne(f => f.ManagerUser)
             .WithMany()
             .HasForeignKey(f => f.ManagerUserId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // Vehicle Configuration
        builder.Entity<Vehicle>(b =>
        {
            b.HasKey(v => v.Id);
            b.HasIndex(v => v.VehicleNumber).IsUnique();
            b.HasIndex(v => v.RegistrationNumber).IsUnique();
            b.HasIndex(v => v.FleetId);

            b.Property(v => v.LastLatitude).HasPrecision(18, 6);
            b.Property(v => v.LastLongitude).HasPrecision(18, 6);
            b.Property(v => v.LastKnownSpeed).HasPrecision(10, 2);
            b.Property(v => v.LastHeading).HasPrecision(10, 2);
            b.Property(v => v.FuelCapacity).HasPrecision(10, 2);
            b.Property(v => v.CurrentFuelLevel).HasPrecision(10, 2);
            b.Property(v => v.MaximumSpeed).HasPrecision(10, 2);

            b.HasOne(v => v.Fleet)
             .WithMany(f => f.Vehicles)
             .HasForeignKey(v => v.FleetId)
             .OnDelete(DeleteBehavior.SetNull);

            b.HasOne(v => v.SimulatorConfig)
             .WithOne(s => s.Vehicle)
             .HasForeignKey<SimulatorConfiguration>(s => s.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // Driver Configuration
        builder.Entity<Driver>(b =>
        {
            b.HasKey(d => d.Id);
            b.HasIndex(d => d.LicenseNumber).IsUnique();
            b.HasIndex(d => d.UserId);
            b.HasIndex(d => d.FleetId);

            b.HasOne(d => d.User)
             .WithOne(u => u.DriverProfile)
             .HasForeignKey<Driver>(d => d.UserId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(d => d.AssignedVehicle)
             .WithMany(v => v.AssignedDrivers)
             .HasForeignKey(d => d.AssignedVehicleId)
             .OnDelete(DeleteBehavior.SetNull);

            b.HasOne(d => d.Fleet)
             .WithMany(f => f.Drivers)
             .HasForeignKey(d => d.FleetId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        // DriverVehicleAssignment Configuration
        builder.Entity<DriverVehicleAssignment>(b =>
        {
            b.HasKey(a => a.Id);
            b.HasIndex(a => new { a.DriverId, a.VehicleId }).IsUnique();

            b.HasOne(a => a.Driver)
             .WithMany(d => d.VehicleAssignments)
             .HasForeignKey(a => a.DriverId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(a => a.Vehicle)
             .WithMany(v => v.DriverAssignments)
             .HasForeignKey(a => a.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // VehicleLocation Configuration
        builder.Entity<VehicleLocation>(b =>
        {
            b.HasKey(l => l.Id);
            b.HasIndex(l => new { l.VehicleId, l.RecordedAt });

            b.Property(l => l.Latitude).HasPrecision(18, 6);
            b.Property(l => l.Longitude).HasPrecision(18, 6);
            b.Property(l => l.Speed).HasPrecision(10, 2);
            b.Property(l => l.Heading).HasPrecision(10, 2);
            b.Property(l => l.Altitude).HasPrecision(10, 2);
            b.Property(l => l.Accuracy).HasPrecision(10, 2);

            b.HasOne(l => l.Vehicle)
             .WithMany(v => v.Locations)
             .HasForeignKey(l => l.VehicleId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // Trip Configuration
        builder.Entity<Trip>(b =>
        {
            b.HasKey(t => t.Id);
            b.HasIndex(t => new { t.VehicleId, t.StartedAt });

            b.Property(t => t.StartLatitude).HasPrecision(18, 6);
            b.Property(t => t.StartLongitude).HasPrecision(18, 6);
            b.Property(t => t.EndLatitude).HasPrecision(18, 6);
            b.Property(t => t.EndLongitude).HasPrecision(18, 6);
            b.Property(t => t.TotalDistance).HasPrecision(10, 2);
            b.Property(t => t.AverageSpeed).HasPrecision(10, 2);
            b.Property(t => t.MaximumSpeed).HasPrecision(10, 2);
            b.Property(t => t.FuelConsumed).HasPrecision(10, 2);

            b.HasOne(t => t.Vehicle)
             .WithMany(v => v.Trips)
             .HasForeignKey(t => t.VehicleId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(t => t.Driver)
             .WithMany(d => d.Trips)
             .HasForeignKey(t => t.DriverId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        // Geofence Configuration
        builder.Entity<Geofence>(b =>
        {
            b.HasKey(g => g.Id);
            b.HasIndex(g => g.FleetId);
            b.HasIndex(g => g.VehicleId);
            b.Property(g => g.CenterLatitude).HasPrecision(18, 6);
            b.Property(g => g.CenterLongitude).HasPrecision(18, 6);
            b.Property(g => g.Radius).HasPrecision(10, 2);

            b.HasOne(g => g.Fleet)
             .WithMany(f => f.Geofences)
             .HasForeignKey(g => g.FleetId)
             .OnDelete(DeleteBehavior.SetNull);

            b.HasOne(g => g.Vehicle)
             .WithMany()
             .HasForeignKey(g => g.VehicleId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        // GeofenceViolation Configuration
        builder.Entity<GeofenceViolation>(b =>
        {
            b.HasKey(v => v.Id);
            b.HasIndex(v => new { v.FleetId, v.OccurredAt });
            b.HasIndex(v => new { v.VehicleId, v.OccurredAt });
            b.Property(v => v.Latitude).HasPrecision(18, 6);
            b.Property(v => v.Longitude).HasPrecision(18, 6);
            b.Property(v => v.Speed).HasPrecision(10, 2);
        });

        // FleetMessage Configuration
        builder.Entity<FleetMessage>(b =>
        {
            b.HasKey(m => m.Id);
            b.HasIndex(m => new { m.FleetId, m.CreatedAt });
            b.HasIndex(m => new { m.RecipientUserId, m.CreatedAt });
        });

        // Alert Configuration
        builder.Entity<Alert>(b =>
        {
            b.HasKey(a => a.Id);
            b.HasIndex(a => new { a.VehicleId, a.CreatedAt });
            b.HasIndex(a => a.FleetId);
            b.HasIndex(a => a.IsAcknowledged);

            b.Property(a => a.Latitude).HasPrecision(18, 6);
            b.Property(a => a.Longitude).HasPrecision(18, 6);

            b.HasOne(a => a.Vehicle)
             .WithMany(v => v.Alerts)
             .HasForeignKey(a => a.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(a => a.Fleet)
             .WithMany()
             .HasForeignKey(a => a.FleetId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        // Maintenance Record Configuration
        builder.Entity<MaintenanceRecord>(b =>
        {
            b.HasKey(m => m.Id);
            b.Property(m => m.Cost).HasPrecision(10, 2);
            b.Property(m => m.OdometerReading).HasPrecision(10, 2);

            b.HasOne(m => m.Vehicle)
             .WithMany(v => v.MaintenanceRecords)
             .HasForeignKey(m => m.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // Saved Route Configuration
        builder.Entity<SavedRoute>(b =>
        {
            b.HasKey(r => r.Id);
            b.Property(r => r.TotalDistance).HasPrecision(10, 2);
            b.Property(r => r.EstimatedDuration).HasPrecision(10, 2);
        });

        // Simulator Configuration
        builder.Entity<SimulatorConfiguration>(b =>
        {
            b.HasKey(s => s.Id);
            b.Property(s => s.SimulationSpeedMultiplier).HasPrecision(10, 2);
            b.Property(s => s.UpdateIntervalSeconds).HasPrecision(10, 2);

            b.HasOne(s => s.Route)
             .WithMany(r => r.SimulatorConfigurations)
             .HasForeignKey(s => s.RouteId)
             .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
