using MongoDB.Driver;
using FleetVision.Application.Interfaces;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Infrastructure.Mongo;

public class MongoFleetDataStore : IFleetDataStore
{
    private readonly MongoDbContext _mongo;

    public MongoFleetDataStore(MongoDbContext mongo)
    {
        _mongo = mongo;
    }

    // ==================== FLEETS ====================

    public async Task<List<Fleet>> GetFleetsAsync(CancellationToken ct = default)
    {
        var fleets = await _mongo.Fleets.Find(_ => true).SortBy(f => f.Id).ToListAsync(ct);
        var mgrIds = fleets.Select(f => f.ManagerUserId).Distinct().ToList();
        if (mgrIds.Count > 0)
        {
            var users = (await _mongo.Users.Find(Builders<MongoUserDocument>.Filter.In(u => u.Id, mgrIds)).ToListAsync(ct))
                .ToDictionary(u => u.Id, MongoUserStore.ToEntity);
            foreach (var f in fleets)
            {
                if (users.TryGetValue(f.ManagerUserId, out var u))
                    f.ManagerUser = u;
            }
        }
        return fleets;
    }

    public async Task<List<Fleet>> GetFleetsByManagerAsync(string managerUserId, CancellationToken ct = default)
    {
        var fleets = await _mongo.Fleets.Find(f => f.ManagerUserId == managerUserId && f.IsActive).SortBy(f => f.Id).ToListAsync(ct);
        var user = await _mongo.Users.Find(u => u.Id == managerUserId).FirstOrDefaultAsync(ct);
        if (user != null)
        {
            var entity = MongoUserStore.ToEntity(user);
            foreach (var f in fleets) f.ManagerUser = entity;
        }
        return fleets;
    }

    public async Task<Fleet?> GetFleetByIdAsync(int id, CancellationToken ct = default)
    {
        var fleet = await _mongo.Fleets.Find(f => f.Id == id).FirstOrDefaultAsync(ct);
        if (fleet == null) return null;
        var user = await _mongo.Users.Find(u => u.Id == fleet.ManagerUserId).FirstOrDefaultAsync(ct);
        if (user != null) fleet.ManagerUser = MongoUserStore.ToEntity(user);
        return fleet;
    }

    public async Task<Fleet> CreateFleetAsync(Fleet fleet, CancellationToken ct = default)
    {
        if (fleet.Id == 0) fleet.Id = await _mongo.GetNextIntIdAsync("fleets", ct);
        fleet.CreatedAt = DateTime.UtcNow;
        await _mongo.Fleets.InsertOneAsync(fleet, cancellationToken: ct);
        return fleet;
    }

    public async Task<bool> AnyFleetsAsync(CancellationToken ct = default)
        => await _mongo.Fleets.Find(_ => true).AnyAsync(ct);

    public async Task SeedFleetsAsync(IEnumerable<Fleet> fleets, CancellationToken ct = default)
    {
        var list = fleets.ToList();
        foreach (var f in list)
        {
            if (f.Id == 0) f.Id = await _mongo.GetNextIntIdAsync("fleets", ct);
        }
        if (list.Count > 0) await _mongo.Fleets.InsertManyAsync(list, cancellationToken: ct);
    }

    // ==================== VEHICLES ====================

    public async Task<List<Vehicle>> GetVehiclesAsync(bool includeDeleted = false, CancellationToken ct = default)
    {
        var filter = includeDeleted
            ? Builders<Vehicle>.Filter.Empty
            : Builders<Vehicle>.Filter.Eq(v => v.IsDeleted, false);

        var vehicles = await _mongo.Vehicles.Find(filter).SortBy(v => v.VehicleNumber).ToListAsync(ct);
        await HydrateVehiclesAsync(vehicles, includeDetails: false, ct);
        return vehicles;
    }

    public async Task<Vehicle?> GetVehicleByIdAsync(int id, bool includeDetails = false, CancellationToken ct = default)
    {
        var vehicle = await _mongo.Vehicles.Find(v => v.Id == id && !v.IsDeleted).FirstOrDefaultAsync(ct);
        if (vehicle == null) return null;

        await HydrateVehiclesAsync(new[] { vehicle }, includeDetails, ct);
        return vehicle;
    }

    public async Task<Vehicle?> GetVehicleByNumberAsync(string vehicleNumber, CancellationToken ct = default)
    {
        var vehicle = await _mongo.Vehicles.Find(v => v.VehicleNumber == vehicleNumber && !v.IsDeleted).FirstOrDefaultAsync(ct);
        if (vehicle == null) return null;

        await HydrateVehiclesAsync(new[] { vehicle }, includeDetails: false, ct);
        return vehicle;
    }

    public async Task<bool> VehicleExistsAsync(string vehicleNumber, string? registrationNumber = null, int? excludeVehicleId = null, CancellationToken ct = default)
    {
        var numberFilter = Builders<Vehicle>.Filter.Eq(v => v.VehicleNumber, vehicleNumber);
        var filter = !string.IsNullOrWhiteSpace(registrationNumber)
            ? Builders<Vehicle>.Filter.Or(numberFilter, Builders<Vehicle>.Filter.Eq(v => v.RegistrationNumber, registrationNumber))
            : numberFilter;

        if (excludeVehicleId.HasValue)
        {
            filter = Builders<Vehicle>.Filter.And(filter, Builders<Vehicle>.Filter.Ne(v => v.Id, excludeVehicleId.Value));
        }

        return await _mongo.Vehicles.Find(filter).AnyAsync(ct);
    }

    public async Task<Vehicle> CreateVehicleAsync(Vehicle vehicle, int? assignedDriverId = null, int? defaultRouteId = null, CancellationToken ct = default)
    {
        await _mongo.EnsureIndexesAsync(ct);
        if (vehicle.Id == 0)
            vehicle.Id = await _mongo.GetNextIntIdAsync("vehicles", ct);

        vehicle.CreatedAt = DateTime.UtcNow;
        await _mongo.Vehicles.InsertOneAsync(vehicle, cancellationToken: ct);

        if (assignedDriverId.HasValue)
        {
            var drv = await _mongo.Drivers.Find(d => d.Id == assignedDriverId.Value).FirstOrDefaultAsync(ct);
            var updateDef = Builders<Driver>.Update.Set(d => d.AssignedVehicleId, vehicle.Id);
            if (vehicle.FleetId.HasValue && drv != null && !drv.FleetId.HasValue)
                updateDef = updateDef.Set(d => d.FleetId, vehicle.FleetId);

            await _mongo.Drivers.UpdateOneAsync(d => d.Id == assignedDriverId.Value, updateDef, cancellationToken: ct);

            var hasAssign = await _mongo.DriverVehicleAssignments
                .Find(a => a.DriverId == assignedDriverId.Value && a.VehicleId == vehicle.Id).AnyAsync(ct);
            if (!hasAssign)
            {
                await _mongo.DriverVehicleAssignments.InsertOneAsync(new DriverVehicleAssignment
                {
                    Id = await _mongo.GetNextIntIdAsync("driver_vehicle_assignments", ct),
                    DriverId = assignedDriverId.Value,
                    VehicleId = vehicle.Id,
                    AssignedAt = DateTime.UtcNow
                }, cancellationToken: ct);
            }
        }

        var routes = await _mongo.SavedRoutes.Find(_ => true).Limit(1).ToListAsync(ct);
        var resolvedRouteId = defaultRouteId ?? routes.FirstOrDefault()?.Id;

        var simConfig = new SimulatorConfiguration
        {
            Id = await _mongo.GetNextIntIdAsync("simulator_configurations", ct),
            VehicleId = vehicle.Id,
            IsEnabled = true,
            IsRunning = false,
            RouteId = resolvedRouteId,
            SimulationSpeedMultiplier = 1.0m,
            UpdateIntervalSeconds = 2.0m,
            LoopRoute = true,
            CreatedAt = DateTime.UtcNow
        };
        await _mongo.SimulatorConfigurations.InsertOneAsync(simConfig, cancellationToken: ct);

        return vehicle;
    }

    public async Task<bool> UpdateVehicleAsync(Vehicle vehicle, int? assignedDriverId = null, CancellationToken ct = default)
    {
        vehicle.UpdatedAt = DateTime.UtcNow;
        var res = await _mongo.Vehicles.ReplaceOneAsync(v => v.Id == vehicle.Id && !v.IsDeleted, vehicle, cancellationToken: ct);
        if (res.MatchedCount == 0) return false;

        // Clear any existing drivers assigned to this vehicle if reassigning
        await _mongo.Drivers.UpdateManyAsync(
            d => d.AssignedVehicleId == vehicle.Id && (!assignedDriverId.HasValue || d.Id != assignedDriverId.Value),
            Builders<Driver>.Update.Set(d => d.AssignedVehicleId, (int?)null),
            cancellationToken: ct);

        if (assignedDriverId.HasValue)
        {
            var drv = await _mongo.Drivers.Find(d => d.Id == assignedDriverId.Value).FirstOrDefaultAsync(ct);
            var updateDef = Builders<Driver>.Update.Set(d => d.AssignedVehicleId, vehicle.Id);
            if (vehicle.FleetId.HasValue && drv != null && !drv.FleetId.HasValue)
                updateDef = updateDef.Set(d => d.FleetId, vehicle.FleetId);

            await _mongo.Drivers.UpdateOneAsync(d => d.Id == assignedDriverId.Value, updateDef, cancellationToken: ct);

            var hasAssign = await _mongo.DriverVehicleAssignments
                .Find(a => a.DriverId == assignedDriverId.Value && a.VehicleId == vehicle.Id).AnyAsync(ct);
            if (!hasAssign)
            {
                await _mongo.DriverVehicleAssignments.InsertOneAsync(new DriverVehicleAssignment
                {
                    Id = await _mongo.GetNextIntIdAsync("driver_vehicle_assignments", ct),
                    DriverId = assignedDriverId.Value,
                    VehicleId = vehicle.Id,
                    AssignedAt = DateTime.UtcNow
                }, cancellationToken: ct);
            }
        }

        return true;
    }

    public async Task<bool> AssignVehicleFleetAsync(int vehicleId, int fleetId, CancellationToken ct = default)
    {
        var res = await _mongo.Vehicles.UpdateOneAsync(
            v => v.Id == vehicleId && !v.IsDeleted,
            Builders<Vehicle>.Update.Set(v => v.FleetId, (int?)fleetId).Set(v => v.UpdatedAt, DateTime.UtcNow),
            cancellationToken: ct);
        return res.MatchedCount > 0;
    }

    public async Task<bool> SoftDeleteVehicleAsync(int id, CancellationToken ct = default)
    {
        var update = Builders<Vehicle>.Update
            .Set(v => v.IsDeleted, true)
            .Set(v => v.Status, VehicleStatus.Offline)
            .Set(v => v.UpdatedAt, DateTime.UtcNow);

        var res = await _mongo.Vehicles.UpdateOneAsync(v => v.Id == id && !v.IsDeleted, update, cancellationToken: ct);
        if (res.MatchedCount == 0) return false;

        await _mongo.SimulatorConfigurations.UpdateManyAsync(
            s => s.VehicleId == id,
            Builders<SimulatorConfiguration>.Update.Set(s => s.IsRunning, false),
            cancellationToken: ct);

        await _mongo.Drivers.UpdateManyAsync(
            d => d.AssignedVehicleId == id,
            Builders<Driver>.Update.Set(d => d.AssignedVehicleId, (int?)null),
            cancellationToken: ct);

        return true;
    }

    public async Task UpdateVehicleTelemetryAsync(Vehicle vehicle, CancellationToken ct = default)
    {
        var update = Builders<Vehicle>.Update
            .Set(v => v.LastLatitude, vehicle.LastLatitude)
            .Set(v => v.LastLongitude, vehicle.LastLongitude)
            .Set(v => v.LastKnownSpeed, vehicle.LastKnownSpeed)
            .Set(v => v.LastHeading, vehicle.LastHeading)
            .Set(v => v.LastTelemetryAt, vehicle.LastTelemetryAt)
            .Set(v => v.Status, vehicle.Status)
            .Set(v => v.CurrentFuelLevel, vehicle.CurrentFuelLevel);

        await _mongo.Vehicles.UpdateOneAsync(v => v.Id == vehicle.Id, update, cancellationToken: ct);
    }

    // ==================== DRIVERS ====================

    public async Task<List<Driver>> GetDriversAsync(CancellationToken ct = default)
    {
        var drivers = await _mongo.Drivers.Find(_ => true).ToListAsync(ct);
        await HydrateDriversAsync(drivers, ct);
        return drivers.OrderBy(d => d.User?.FullName ?? string.Empty).ToList();
    }

    public async Task<Driver?> GetDriverByIdAsync(int id, CancellationToken ct = default)
    {
        var driver = await _mongo.Drivers.Find(d => d.Id == id).FirstOrDefaultAsync(ct);
        if (driver == null) return null;

        await HydrateDriversAsync(new[] { driver }, ct);
        return driver;
    }

    public async Task<Driver?> GetDriverByUserIdAsync(string userId, CancellationToken ct = default)
    {
        var driver = await _mongo.Drivers.Find(d => d.UserId == userId).FirstOrDefaultAsync(ct);
        if (driver == null) return null;

        await HydrateDriversAsync(new[] { driver }, ct);
        return driver;
    }

    public async Task<List<int>> GetAssignedVehicleIdsForDriverAsync(int driverId, CancellationToken ct = default)
    {
        var driver = await _mongo.Drivers.Find(d => d.Id == driverId).FirstOrDefaultAsync(ct);
        var assigns = await _mongo.DriverVehicleAssignments.Find(a => a.DriverId == driverId).ToListAsync(ct);

        var ids = new HashSet<int>(assigns.Select(a => a.VehicleId));
        if (driver?.AssignedVehicleId != null)
            ids.Add(driver.AssignedVehicleId.Value);

        if (ids.Count == 0) return new List<int>();

        var activeVehicles = await _mongo.Vehicles
            .Find(Builders<Vehicle>.Filter.And(
                Builders<Vehicle>.Filter.Eq(v => v.IsDeleted, false),
                Builders<Vehicle>.Filter.In(v => v.Id, ids)))
            .ToListAsync(ct);

        return activeVehicles.Select(v => v.Id).ToList();
    }

    public async Task SetDriverVehiclesAsync(int driverId, IEnumerable<int> vehicleIds, CancellationToken ct = default)
    {
        var targetIds = vehicleIds.Distinct().ToList();
        await _mongo.DriverVehicleAssignments.DeleteManyAsync(a => a.DriverId == driverId, ct);
        foreach (var vid in targetIds)
        {
            await _mongo.DriverVehicleAssignments.InsertOneAsync(new DriverVehicleAssignment
            {
                Id = await _mongo.GetNextIntIdAsync("driver_vehicle_assignments", ct),
                DriverId = driverId,
                VehicleId = vid,
                AssignedAt = DateTime.UtcNow
            }, cancellationToken: ct);
        }

        await _mongo.Drivers.UpdateOneAsync(
            d => d.Id == driverId,
            Builders<Driver>.Update.Set(d => d.AssignedVehicleId, targetIds.Count > 0 ? targetIds[0] : (int?)null),
            cancellationToken: ct);
    }

    public async Task<List<Driver>> GetUnassignedOrAssignedDriversAsync(int? vehicleId = null, CancellationToken ct = default)
    {
        var filter = vehicleId.HasValue
            ? Builders<Driver>.Filter.Or(
                Builders<Driver>.Filter.Eq(d => d.AssignedVehicleId, null),
                Builders<Driver>.Filter.Eq(d => d.AssignedVehicleId, vehicleId.Value))
            : Builders<Driver>.Filter.Eq(d => d.AssignedVehicleId, null);

        var drivers = await _mongo.Drivers.Find(filter).ToListAsync(ct);
        await HydrateDriversAsync(drivers, ct);
        return drivers.OrderBy(d => d.User?.FullName ?? string.Empty).ToList();
    }

    public async Task<bool> DriverLicenseExistsAsync(string licenseNumber, int? excludeDriverId = null, CancellationToken ct = default)
    {
        var filter = Builders<Driver>.Filter.Eq(d => d.LicenseNumber, licenseNumber);
        if (excludeDriverId.HasValue)
        {
            filter = Builders<Driver>.Filter.And(filter, Builders<Driver>.Filter.Ne(d => d.Id, excludeDriverId.Value));
        }
        return await _mongo.Drivers.Find(filter).AnyAsync(ct);
    }

    public async Task<Driver> CreateDriverAsync(Driver driver, CancellationToken ct = default)
    {
        await _mongo.EnsureIndexesAsync(ct);
        if (driver.Id == 0)
            driver.Id = await _mongo.GetNextIntIdAsync("drivers", ct);

        driver.CreatedAt = DateTime.UtcNow;
        await _mongo.Drivers.InsertOneAsync(driver, cancellationToken: ct);

        if (driver.AssignedVehicleId.HasValue)
        {
            await _mongo.DriverVehicleAssignments.InsertOneAsync(new DriverVehicleAssignment
            {
                Id = await _mongo.GetNextIntIdAsync("driver_vehicle_assignments", ct),
                DriverId = driver.Id,
                VehicleId = driver.AssignedVehicleId.Value,
                AssignedAt = DateTime.UtcNow
            }, cancellationToken: ct);
        }
        return driver;
    }

    public async Task<bool> UpdateDriverAsync(Driver driver, CancellationToken ct = default)
    {
        var res = await _mongo.Drivers.ReplaceOneAsync(d => d.Id == driver.Id, driver, cancellationToken: ct);
        if (res.MatchedCount > 0 && driver.AssignedVehicleId.HasValue)
        {
            var hasAssign = await _mongo.DriverVehicleAssignments
                .Find(a => a.DriverId == driver.Id && a.VehicleId == driver.AssignedVehicleId.Value).AnyAsync(ct);
            if (!hasAssign)
            {
                await _mongo.DriverVehicleAssignments.InsertOneAsync(new DriverVehicleAssignment
                {
                    Id = await _mongo.GetNextIntIdAsync("driver_vehicle_assignments", ct),
                    DriverId = driver.Id,
                    VehicleId = driver.AssignedVehicleId.Value,
                    AssignedAt = DateTime.UtcNow
                }, cancellationToken: ct);
            }
        }
        return res.MatchedCount > 0;
    }

    public async Task<bool> DeleteDriverAsync(int id, CancellationToken ct = default)
    {
        var res = await _mongo.Drivers.DeleteOneAsync(d => d.Id == id, ct);
        return res.DeletedCount > 0;
    }

    // ==================== ROUTES & SIMULATOR ====================

    public async Task<List<SavedRoute>> GetSavedRoutesAsync(CancellationToken ct = default)
    {
        return await _mongo.SavedRoutes.Find(_ => true).SortBy(r => r.Id).ToListAsync(ct);
    }

    public async Task<List<SimulatorConfiguration>> GetSimulatorConfigsAsync(CancellationToken ct = default)
    {
        var configs = await _mongo.SimulatorConfigurations.Find(_ => true).ToListAsync(ct);
        var vehicles = (await _mongo.Vehicles.Find(v => !v.IsDeleted).ToListAsync(ct)).ToDictionary(v => v.Id);
        var routes = (await _mongo.SavedRoutes.Find(_ => true).ToListAsync(ct)).ToDictionary(r => r.Id);

        var result = new List<SimulatorConfiguration>();
        foreach (var cfg in configs)
        {
            if (!vehicles.TryGetValue(cfg.VehicleId, out var vehicle)) continue;
            cfg.Vehicle = vehicle;
            if (cfg.RouteId.HasValue && routes.TryGetValue(cfg.RouteId.Value, out var route))
                cfg.Route = route;
            result.Add(cfg);
        }
        return result;
    }

    public async Task UpdateSimulatorRunningAsync(int? vehicleId, bool isRunning, CancellationToken ct = default)
    {
        var filter = vehicleId.HasValue
            ? Builders<SimulatorConfiguration>.Filter.Eq(s => s.VehicleId, vehicleId.Value)
            : Builders<SimulatorConfiguration>.Filter.Empty;

        await _mongo.SimulatorConfigurations.UpdateManyAsync(
            filter,
            Builders<SimulatorConfiguration>.Update.Set(s => s.IsRunning, isRunning),
            cancellationToken: ct);
    }

    public async Task UpdateSimulatorCoordinateIndexAsync(int vehicleId, int coordinateIndex, CancellationToken ct = default)
    {
        await _mongo.SimulatorConfigurations.UpdateOneAsync(
            s => s.VehicleId == vehicleId,
            Builders<SimulatorConfiguration>.Update.Set(s => s.CurrentCoordinateIndex, coordinateIndex),
            cancellationToken: ct);
    }

    // ==================== GEOFENCES ====================

    public async Task<List<Geofence>> GetGeofencesAsync(bool activeOnly = false, CancellationToken ct = default)
    {
        var filter = activeOnly
            ? Builders<Geofence>.Filter.Eq(g => g.IsActive, true)
            : Builders<Geofence>.Filter.Empty;

        var list = await _mongo.Geofences.Find(filter).SortByDescending(g => g.CreatedAt).ToListAsync(ct);
        var fleets = (await _mongo.Fleets.Find(_ => true).ToListAsync(ct)).ToDictionary(f => f.Id);
        var vehicles = (await _mongo.Vehicles.Find(v => !v.IsDeleted).ToListAsync(ct)).ToDictionary(v => v.Id);
        foreach (var g in list)
        {
            if (g.FleetId.HasValue && fleets.TryGetValue(g.FleetId.Value, out var f)) g.Fleet = f;
            if (g.VehicleId.HasValue && vehicles.TryGetValue(g.VehicleId.Value, out var v)) g.Vehicle = v;
        }
        return list;
    }

    public async Task<Geofence?> GetGeofenceByIdAsync(int id, CancellationToken ct = default)
    {
        var g = await _mongo.Geofences.Find(x => x.Id == id).FirstOrDefaultAsync(ct);
        if (g?.FleetId != null) g.Fleet = await _mongo.Fleets.Find(f => f.Id == g.FleetId.Value).FirstOrDefaultAsync(ct);
        if (g?.VehicleId != null) g.Vehicle = await _mongo.Vehicles.Find(v => v.Id == g.VehicleId.Value).FirstOrDefaultAsync(ct);
        return g;
    }

    public async Task<Geofence> CreateGeofenceAsync(Geofence geofence, CancellationToken ct = default)
    {
        if (geofence.Id == 0)
            geofence.Id = await _mongo.GetNextIntIdAsync("geofences", ct);

        geofence.CreatedAt = DateTime.UtcNow;
        await _mongo.Geofences.InsertOneAsync(geofence, cancellationToken: ct);
        return geofence;
    }

    public async Task<bool> UpdateGeofenceAsync(Geofence geofence, CancellationToken ct = default)
    {
        var res = await _mongo.Geofences.ReplaceOneAsync(g => g.Id == geofence.Id, geofence, cancellationToken: ct);
        return res.MatchedCount > 0;
    }

    public async Task<bool> DeleteGeofenceAsync(int id, CancellationToken ct = default)
    {
        var res = await _mongo.Geofences.DeleteOneAsync(g => g.Id == id, ct);
        return res.DeletedCount > 0;
    }

    public async Task<GeofenceViolation> CreateGeofenceViolationAsync(GeofenceViolation violation, CancellationToken ct = default)
    {
        if (violation.Id == 0)
            violation.Id = await _mongo.GetNextLongIdAsync("geofence_violations", ct);
        await _mongo.GeofenceViolations.InsertOneAsync(violation, cancellationToken: ct);
        return violation;
    }

    public async Task<List<GeofenceViolation>> GetGeofenceViolationsAsync(IEnumerable<int>? fleetIds = null, int? vehicleId = null, int limit = 100, CancellationToken ct = default)
    {
        var filters = new List<FilterDefinition<GeofenceViolation>>();
        if (fleetIds != null)
            filters.Add(Builders<GeofenceViolation>.Filter.In(v => v.FleetId, fleetIds.ToList()));
        if (vehicleId.HasValue)
            filters.Add(Builders<GeofenceViolation>.Filter.Eq(v => v.VehicleId, vehicleId.Value));

        var combined = filters.Count > 0 ? Builders<GeofenceViolation>.Filter.And(filters) : Builders<GeofenceViolation>.Filter.Empty;
        return await _mongo.GeofenceViolations.Find(combined).SortByDescending(v => v.OccurredAt).Limit(limit).ToListAsync(ct);
    }

    public async Task<GeofenceViolation?> GetGeofenceViolationByIdAsync(long id, CancellationToken ct = default)
        => await _mongo.GeofenceViolations.Find(v => v.Id == id).FirstOrDefaultAsync(ct);

    public async Task<bool> AcknowledgeGeofenceViolationAsync(long id, string acknowledgedBy, CancellationToken ct = default)
    {
        var update = Builders<GeofenceViolation>.Update
            .Set(v => v.IsAcknowledged, true)
            .Set(v => v.AcknowledgedBy, acknowledgedBy)
            .Set(v => v.AcknowledgedAt, DateTime.UtcNow);
        var res = await _mongo.GeofenceViolations.UpdateOneAsync(v => v.Id == id, update, cancellationToken: ct);
        return res.MatchedCount > 0;
    }

    // ==================== ALERTS ====================

    public async Task<List<Alert>> GetAlertsAsync(string? severity = null, int? vehicleId = null, bool unackOnly = false, int limit = 100, CancellationToken ct = default)
    {
        var filters = new List<FilterDefinition<Alert>>();

        if (vehicleId.HasValue)
            filters.Add(Builders<Alert>.Filter.Eq(a => a.VehicleId, vehicleId.Value));

        if (!string.IsNullOrWhiteSpace(severity) && Enum.TryParse<AlertSeverity>(severity, true, out var sev))
            filters.Add(Builders<Alert>.Filter.Eq(a => a.Severity, sev));

        if (unackOnly)
            filters.Add(Builders<Alert>.Filter.Eq(a => a.IsAcknowledged, false));

        var combined = filters.Count > 0
            ? Builders<Alert>.Filter.And(filters)
            : Builders<Alert>.Filter.Empty;

        var alerts = await _mongo.Alerts.Find(combined)
            .SortByDescending(a => a.CreatedAt)
            .Limit(limit)
            .ToListAsync(ct);

        var vehicleIds = alerts.Select(a => a.VehicleId).Distinct().ToList();
        var vehicles = (await _mongo.Vehicles.Find(Builders<Vehicle>.Filter.In(v => v.Id, vehicleIds)).ToListAsync(ct))
            .ToDictionary(v => v.Id);
        var fleets = (await _mongo.Fleets.Find(_ => true).ToListAsync(ct)).ToDictionary(f => f.Id);

        foreach (var a in alerts)
        {
            if (vehicles.TryGetValue(a.VehicleId, out var v))
                a.Vehicle = v;
            if (a.FleetId.HasValue && fleets.TryGetValue(a.FleetId.Value, out var f))
                a.Fleet = f;
        }

        return alerts;
    }

    public async Task<Alert?> GetAlertByIdAsync(long id, CancellationToken ct = default)
    {
        var alert = await _mongo.Alerts.Find(a => a.Id == id).FirstOrDefaultAsync(ct);
        if (alert == null) return null;
        alert.Vehicle = await _mongo.Vehicles.Find(v => v.Id == alert.VehicleId).FirstOrDefaultAsync(ct);
        if (alert.FleetId.HasValue) alert.Fleet = await _mongo.Fleets.Find(f => f.Id == alert.FleetId.Value).FirstOrDefaultAsync(ct);
        return alert;
    }

    public async Task<int> GetActiveAlertsCountAsync(CancellationToken ct = default)
    {
        return (int)await _mongo.Alerts.CountDocumentsAsync(a => !a.IsAcknowledged, cancellationToken: ct);
    }

    public async Task<bool> HasUnacknowledgedAlertAsync(int vehicleId, AlertType alertType, string? titlePrefix = null, CancellationToken ct = default)
    {
        var filter = Builders<Alert>.Filter.And(
            Builders<Alert>.Filter.Eq(a => a.VehicleId, vehicleId),
            Builders<Alert>.Filter.Eq(a => a.AlertType, alertType),
            Builders<Alert>.Filter.Eq(a => a.IsAcknowledged, false));

        var existing = await _mongo.Alerts.Find(filter).ToListAsync(ct);
        if (string.IsNullOrWhiteSpace(titlePrefix))
            return existing.Count > 0;

        return existing.Any(a => a.Title.StartsWith(titlePrefix, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<Alert> CreateAlertAsync(Alert alert, CancellationToken ct = default)
    {
        if (alert.Id == 0)
            alert.Id = await _mongo.GetNextLongIdAsync("alerts", ct);

        await _mongo.Alerts.InsertOneAsync(alert, cancellationToken: ct);
        return alert;
    }

    public async Task<bool> AcknowledgeAlertAsync(long id, string acknowledgedBy, CancellationToken ct = default)
    {
        var existing = await _mongo.Alerts.Find(a => a.Id == id).FirstOrDefaultAsync(ct);
        if (existing == null) return false;

        var update = Builders<Alert>.Update
            .Set(a => a.IsAcknowledged, true)
            .Set(a => a.AcknowledgedBy, acknowledgedBy)
            .Set(a => a.AcknowledgedAt, DateTime.UtcNow);

        if (existing.AlertType == AlertType.SosEmergency && string.Equals(existing.SosStatus, "Active", StringComparison.OrdinalIgnoreCase))
            update = update.Set(a => a.SosStatus, "Acknowledged");

        var res = await _mongo.Alerts.UpdateOneAsync(a => a.Id == id, update, cancellationToken: ct);
        return res.MatchedCount > 0;
    }

    public async Task<bool> UpdateAlertSosStatusAsync(long id, string sosStatus, string updatedBy, CancellationToken ct = default)
    {
        var update = Builders<Alert>.Update.Set(a => a.SosStatus, sosStatus);
        if (sosStatus is "Acknowledged" or "Resolved")
        {
            update = update
                .Set(a => a.IsAcknowledged, true)
                .Set(a => a.AcknowledgedBy, updatedBy)
                .Set(a => a.AcknowledgedAt, DateTime.UtcNow);
        }
        var res = await _mongo.Alerts.UpdateOneAsync(a => a.Id == id, update, cancellationToken: ct);
        return res.MatchedCount > 0;
    }

    public async Task<int> AcknowledgeAllAlertsAsync(string acknowledgedBy, CancellationToken ct = default)
    {
        var update = Builders<Alert>.Update
            .Set(a => a.IsAcknowledged, true)
            .Set(a => a.AcknowledgedBy, acknowledgedBy)
            .Set(a => a.AcknowledgedAt, DateTime.UtcNow);

        var res = await _mongo.Alerts.UpdateManyAsync(a => !a.IsAcknowledged, update, cancellationToken: ct);
        return (int)res.ModifiedCount;
    }

    public async Task<int> AcknowledgeAlertsForVehiclesAsync(IEnumerable<int> vehicleIds, string acknowledgedBy, CancellationToken ct = default)
    {
        var ids = vehicleIds.ToList();
        if (ids.Count == 0) return 0;

        var filter = Builders<Alert>.Filter.And(
            Builders<Alert>.Filter.Eq(a => a.IsAcknowledged, false),
            Builders<Alert>.Filter.In(a => a.VehicleId, ids));

        var update = Builders<Alert>.Update
            .Set(a => a.IsAcknowledged, true)
            .Set(a => a.AcknowledgedBy, acknowledgedBy)
            .Set(a => a.AcknowledgedAt, DateTime.UtcNow);

        var res = await _mongo.Alerts.UpdateManyAsync(filter, update, cancellationToken: ct);
        return (int)res.ModifiedCount;
    }

    // ==================== FLEET MESSAGES & NOTIFICATIONS ====================

    public async Task<FleetMessage> CreateFleetMessageAsync(FleetMessage message, CancellationToken ct = default)
    {
        if (message.Id == 0)
            message.Id = await _mongo.GetNextLongIdAsync("fleet_messages", ct);
        await _mongo.FleetMessages.InsertOneAsync(message, cancellationToken: ct);
        return message;
    }

    public async Task<List<FleetMessage>> GetMessagesForUserAsync(string userId, int? driverId, IEnumerable<int> vehicleIds, int? driverFleetId, int limit = 100, CancellationToken ct = default)
    {
        var vIds = vehicleIds.ToList();
        var ors = new List<FilterDefinition<FleetMessage>>
        {
            Builders<FleetMessage>.Filter.Eq(m => m.RecipientUserId, userId)
        };
        if (driverId.HasValue)
            ors.Add(Builders<FleetMessage>.Filter.Eq(m => m.RecipientDriverId, driverId.Value));
        if (vIds.Count > 0)
            ors.Add(Builders<FleetMessage>.Filter.In(m => m.RecipientVehicleId, vIds.Select(x => (int?)x)));
        if (driverFleetId.HasValue)
        {
            ors.Add(Builders<FleetMessage>.Filter.And(
                Builders<FleetMessage>.Filter.Eq(m => m.FleetId, driverFleetId.Value),
                Builders<FleetMessage>.Filter.Eq(m => m.TargetScope, "FleetBroadcast")));
        }

        return await _mongo.FleetMessages.Find(Builders<FleetMessage>.Filter.Or(ors))
            .SortByDescending(m => m.CreatedAt)
            .Limit(limit)
            .ToListAsync(ct);
    }

    public async Task<List<FleetMessage>> GetSentMessagesForFleetsAsync(IEnumerable<int> fleetIds, int limit = 100, CancellationToken ct = default)
    {
        var fIds = fleetIds.ToList();
        if (fIds.Count == 0) return new List<FleetMessage>();
        return await _mongo.FleetMessages.Find(Builders<FleetMessage>.Filter.In(m => m.FleetId, fIds))
            .SortByDescending(m => m.CreatedAt)
            .Limit(limit)
            .ToListAsync(ct);
    }

    public async Task<FleetMessage?> GetFleetMessageByIdAsync(long id, CancellationToken ct = default)
        => await _mongo.FleetMessages.Find(m => m.Id == id).FirstOrDefaultAsync(ct);

    public async Task<bool> MarkFleetMessageReadAsync(long id, CancellationToken ct = default)
    {
        var update = Builders<FleetMessage>.Update
            .Set(m => m.IsRead, true)
            .Set(m => m.ReadAt, DateTime.UtcNow);
        var res = await _mongo.FleetMessages.UpdateOneAsync(m => m.Id == id, update, cancellationToken: ct);
        return res.MatchedCount > 0;
    }

    public async Task<Notification> CreateNotificationAsync(Notification notification, CancellationToken ct = default)
    {
        if (notification.Id == 0)
            notification.Id = await _mongo.GetNextLongIdAsync("notifications", ct);
        await _mongo.Notifications.InsertOneAsync(notification, cancellationToken: ct);
        return notification;
    }

    public async Task<List<Notification>> GetNotificationsForUserAsync(string userId, int limit = 50, CancellationToken ct = default)
        => await _mongo.Notifications.Find(n => n.UserId == userId).SortByDescending(n => n.CreatedAt).Limit(limit).ToListAsync(ct);

    public async Task<Notification?> GetNotificationByIdAsync(long id, CancellationToken ct = default)
        => await _mongo.Notifications.Find(n => n.Id == id).FirstOrDefaultAsync(ct);

    public async Task<bool> MarkNotificationReadAsync(long id, CancellationToken ct = default)
    {
        var res = await _mongo.Notifications.UpdateOneAsync(
            n => n.Id == id,
            Builders<Notification>.Update.Set(n => n.IsRead, true),
            cancellationToken: ct);
        return res.MatchedCount > 0;
    }

    public async Task<int> MarkAllNotificationsReadAsync(string userId, CancellationToken ct = default)
    {
        var res = await _mongo.Notifications.UpdateManyAsync(
            n => n.UserId == userId && !n.IsRead,
            Builders<Notification>.Update.Set(n => n.IsRead, true),
            cancellationToken: ct);
        return (int)res.ModifiedCount;
    }

    // ==================== TRIPS & LOCATIONS ====================

    public async Task<List<Trip>> GetTripsAsync(int? vehicleId = null, int limit = 100, CancellationToken ct = default)
    {
        var filter = vehicleId.HasValue
            ? Builders<Trip>.Filter.Eq(t => t.VehicleId, vehicleId.Value)
            : Builders<Trip>.Filter.Empty;

        var trips = await _mongo.Trips.Find(filter)
            .SortByDescending(t => t.StartedAt)
            .Limit(limit)
            .ToListAsync(ct);

        await HydrateTripsAsync(trips, ct);
        return trips;
    }

    public async Task<Trip?> GetTripByIdAsync(long id, CancellationToken ct = default)
    {
        var trip = await _mongo.Trips.Find(t => t.Id == id).FirstOrDefaultAsync(ct);
        if (trip == null) return null;

        await HydrateTripsAsync(new[] { trip }, ct);
        return trip;
    }

    public async Task<Trip?> GetActiveTripForVehicleAsync(int vehicleId, CancellationToken ct = default)
    {
        return await _mongo.Trips.Find(t => t.VehicleId == vehicleId && t.TripStatus == TripStatus.InProgress)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<Trip> CreateTripAsync(Trip trip, CancellationToken ct = default)
    {
        if (trip.Id == 0)
            trip.Id = await _mongo.GetNextLongIdAsync("trips", ct);

        await _mongo.Trips.InsertOneAsync(trip, cancellationToken: ct);
        return trip;
    }

    public async Task UpdateTripAsync(Trip trip, CancellationToken ct = default)
    {
        await _mongo.Trips.ReplaceOneAsync(t => t.Id == trip.Id, trip, cancellationToken: ct);
    }

    public async Task AddVehicleLocationAsync(VehicleLocation location, CancellationToken ct = default)
    {
        if (location.Id == 0)
            location.Id = await _mongo.GetNextLongIdAsync("vehicle_locations", ct);

        await _mongo.VehicleLocations.InsertOneAsync(location, cancellationToken: ct);
    }

    public async Task<List<VehicleLocation>> GetVehicleLocationsAsync(int vehicleId, DateTime? from = null, DateTime? to = null, int limit = 100, CancellationToken ct = default)
    {
        var filters = new List<FilterDefinition<VehicleLocation>>
        {
            Builders<VehicleLocation>.Filter.Eq(l => l.VehicleId, vehicleId)
        };

        if (from.HasValue)
            filters.Add(Builders<VehicleLocation>.Filter.Gte(l => l.RecordedAt, from.Value));
        if (to.HasValue)
            filters.Add(Builders<VehicleLocation>.Filter.Lte(l => l.RecordedAt, to.Value));

        var list = await _mongo.VehicleLocations.Find(Builders<VehicleLocation>.Filter.And(filters))
            .SortByDescending(l => l.RecordedAt)
            .Limit(limit)
            .ToListAsync(ct);

        list.Reverse();
        return list;
    }

    public async Task<VehicleLocation?> GetLatestVehicleLocationAsync(int vehicleId, CancellationToken ct = default)
    {
        return await _mongo.VehicleLocations.Find(l => l.VehicleId == vehicleId)
            .SortByDescending(l => l.RecordedAt)
            .FirstOrDefaultAsync(ct);
    }

    // ==================== MAINTENANCE ====================

    public async Task<List<MaintenanceRecord>> GetMaintenanceRecordsAsync(int? vehicleId = null, CancellationToken ct = default)
    {
        var filter = vehicleId.HasValue
            ? Builders<MaintenanceRecord>.Filter.Eq(m => m.VehicleId, vehicleId.Value)
            : Builders<MaintenanceRecord>.Filter.Empty;

        var records = await _mongo.MaintenanceRecords.Find(filter)
            .SortByDescending(m => m.ServiceDate)
            .ToListAsync(ct);

        var vehicleIds = records.Select(r => r.VehicleId).Distinct().ToList();
        var vehicles = (await _mongo.Vehicles.Find(Builders<Vehicle>.Filter.In(v => v.Id, vehicleIds)).ToListAsync(ct))
            .ToDictionary(v => v.Id);

        foreach (var r in records)
        {
            if (vehicles.TryGetValue(r.VehicleId, out var v))
                r.Vehicle = v;
        }

        return records;
    }

    public async Task<MaintenanceRecord> CreateMaintenanceRecordAsync(MaintenanceRecord record, CancellationToken ct = default)
    {
        if (record.Id == 0)
            record.Id = await _mongo.GetNextIntIdAsync("maintenance_records", ct);

        await _mongo.MaintenanceRecords.InsertOneAsync(record, cancellationToken: ct);

        var update = Builders<Vehicle>.Update
            .Set(v => v.HealthStatus, record.Status == MaintenanceStatus.Completed ? "Good" : "Needs Service");
        if (record.NextServiceDate.HasValue)
            update = update.Set(v => v.MaintenanceDueDate, record.NextServiceDate);

        await _mongo.Vehicles.UpdateOneAsync(v => v.Id == record.VehicleId, update, cancellationToken: ct);
        return record;
    }

    // ==================== SEEDING ====================

    public async Task<bool> AnySavedRoutesAsync(CancellationToken ct = default) => await _mongo.SavedRoutes.Find(_ => true).AnyAsync(ct);
    public async Task<bool> AnyVehiclesAsync(CancellationToken ct = default) => await _mongo.Vehicles.Find(_ => true).AnyAsync(ct);
    public async Task<bool> AnyDriversAsync(CancellationToken ct = default) => await _mongo.Drivers.Find(_ => true).AnyAsync(ct);
    public async Task<bool> AnySimulatorConfigsAsync(CancellationToken ct = default) => await _mongo.SimulatorConfigurations.Find(_ => true).AnyAsync(ct);
    public async Task<bool> AnyGeofencesAsync(CancellationToken ct = default) => await _mongo.Geofences.Find(_ => true).AnyAsync(ct);
    public async Task<bool> AnyTripsAsync(CancellationToken ct = default) => await _mongo.Trips.Find(_ => true).AnyAsync(ct);
    public async Task<bool> AnyAlertsAsync(CancellationToken ct = default) => await _mongo.Alerts.Find(_ => true).AnyAsync(ct);
    public async Task<bool> AnyMaintenanceRecordsAsync(CancellationToken ct = default) => await _mongo.MaintenanceRecords.Find(_ => true).AnyAsync(ct);

    public async Task SeedSavedRoutesAsync(IEnumerable<SavedRoute> routes, CancellationToken ct = default)
    {
        var list = routes.ToList();
        foreach (var r in list)
        {
            if (r.Id == 0) r.Id = await _mongo.GetNextIntIdAsync("saved_routes", ct);
        }
        if (list.Count > 0) await _mongo.SavedRoutes.InsertManyAsync(list, cancellationToken: ct);
    }

    public async Task SeedVehiclesAsync(IEnumerable<Vehicle> vehicles, CancellationToken ct = default)
    {
        var list = vehicles.ToList();
        foreach (var v in list)
        {
            if (v.Id == 0) v.Id = await _mongo.GetNextIntIdAsync("vehicles", ct);
        }
        if (list.Count > 0) await _mongo.Vehicles.InsertManyAsync(list, cancellationToken: ct);
    }

    public async Task SeedDriversAsync(IEnumerable<Driver> drivers, CancellationToken ct = default)
    {
        var list = drivers.ToList();
        foreach (var d in list)
        {
            if (d.Id == 0) d.Id = await _mongo.GetNextIntIdAsync("drivers", ct);
        }
        if (list.Count > 0) await _mongo.Drivers.InsertManyAsync(list, cancellationToken: ct);
    }

    public async Task SeedSimulatorConfigsAsync(IEnumerable<SimulatorConfiguration> configs, CancellationToken ct = default)
    {
        var list = configs.ToList();
        foreach (var c in list)
        {
            if (c.Id == 0) c.Id = await _mongo.GetNextIntIdAsync("simulator_configurations", ct);
        }
        if (list.Count > 0) await _mongo.SimulatorConfigurations.InsertManyAsync(list, cancellationToken: ct);
    }

    public async Task SeedGeofencesAsync(IEnumerable<Geofence> geofences, CancellationToken ct = default)
    {
        var list = geofences.ToList();
        foreach (var g in list)
        {
            if (g.Id == 0) g.Id = await _mongo.GetNextIntIdAsync("geofences", ct);
        }
        if (list.Count > 0) await _mongo.Geofences.InsertManyAsync(list, cancellationToken: ct);
    }

    public async Task SeedVehicleLocationsAsync(IEnumerable<VehicleLocation> locations, CancellationToken ct = default)
    {
        var list = locations.ToList();
        foreach (var l in list)
        {
            if (l.Id == 0) l.Id = await _mongo.GetNextLongIdAsync("vehicle_locations", ct);
        }
        if (list.Count > 0) await _mongo.VehicleLocations.InsertManyAsync(list, cancellationToken: ct);
    }

    public async Task SeedAlertsAsync(IEnumerable<Alert> alerts, CancellationToken ct = default)
    {
        var list = alerts.ToList();
        foreach (var a in list)
        {
            if (a.Id == 0) a.Id = await _mongo.GetNextLongIdAsync("alerts", ct);
        }
        if (list.Count > 0) await _mongo.Alerts.InsertManyAsync(list, cancellationToken: ct);
    }

    public async Task SeedMaintenanceRecordsAsync(IEnumerable<MaintenanceRecord> records, CancellationToken ct = default)
    {
        var list = records.ToList();
        foreach (var m in list)
        {
            if (m.Id == 0) m.Id = await _mongo.GetNextIntIdAsync("maintenance_records", ct);
        }
        if (list.Count > 0) await _mongo.MaintenanceRecords.InsertManyAsync(list, cancellationToken: ct);
    }

    // ==================== HYDRATION HELPERS ====================

    private async Task HydrateVehiclesAsync(IEnumerable<Vehicle> vehicles, bool includeDetails, CancellationToken ct)
    {
        var vList = vehicles.ToList();
        if (vList.Count == 0) return;

        var vehicleIds = vList.Select(v => v.Id).ToList();
        var nullableVehicleIds = vehicleIds.Select(id => (int?)id).ToList();
        var drivers = await _mongo.Drivers.Find(Builders<Driver>.Filter.In(d => d.AssignedVehicleId, nullableVehicleIds)).ToListAsync(ct);
        var userIds = drivers.Select(d => d.UserId).Distinct().ToList();
        var users = userIds.Count > 0
            ? (await _mongo.Users.Find(Builders<MongoUserDocument>.Filter.In(u => u.Id, userIds)).ToListAsync(ct))
                .ToDictionary(u => u.Id, MongoUserStore.ToEntity)
            : new Dictionary<string, ApplicationUser>();

        foreach (var d in drivers)
        {
            if (users.TryGetValue(d.UserId, out var u))
                d.User = u;
        }

        var simConfigs = (await _mongo.SimulatorConfigurations
            .Find(Builders<SimulatorConfiguration>.Filter.In(s => s.VehicleId, vehicleIds))
            .ToListAsync(ct))
            .ToDictionary(s => s.VehicleId);

        var fleets = (await _mongo.Fleets.Find(_ => true).ToListAsync(ct)).ToDictionary(f => f.Id);

        foreach (var v in vList)
        {
            v.AssignedDrivers = drivers.Where(d => d.AssignedVehicleId == v.Id).ToList();
            if (v.FleetId.HasValue && fleets.TryGetValue(v.FleetId.Value, out var fl))
                v.Fleet = fl;
            if (simConfigs.TryGetValue(v.Id, out var cfg))
                v.SimulatorConfig = cfg;

            if (includeDetails)
            {
                v.Locations = await _mongo.VehicleLocations.Find(l => l.VehicleId == v.Id)
                    .SortByDescending(l => l.RecordedAt).Limit(20).ToListAsync(ct);
                v.Trips = await _mongo.Trips.Find(t => t.VehicleId == v.Id)
                    .SortByDescending(t => t.StartedAt).Limit(10).ToListAsync(ct);
                v.Alerts = await _mongo.Alerts.Find(a => a.VehicleId == v.Id)
                    .SortByDescending(a => a.CreatedAt).Limit(10).ToListAsync(ct);
                v.MaintenanceRecords = await _mongo.MaintenanceRecords.Find(m => m.VehicleId == v.Id)
                    .SortByDescending(m => m.ServiceDate).Limit(10).ToListAsync(ct);
            }
        }
    }

    private async Task HydrateDriversAsync(IEnumerable<Driver> drivers, CancellationToken ct)
    {
        var dList = drivers.ToList();
        if (dList.Count == 0) return;

        var userIds = dList.Select(d => d.UserId).Distinct().ToList();
        var users = userIds.Count > 0
            ? (await _mongo.Users.Find(Builders<MongoUserDocument>.Filter.In(u => u.Id, userIds)).ToListAsync(ct))
                .ToDictionary(u => u.Id, MongoUserStore.ToEntity)
            : new Dictionary<string, ApplicationUser>();

        var vehicleIds = dList.Where(d => d.AssignedVehicleId.HasValue).Select(d => d.AssignedVehicleId!.Value).Distinct().ToList();
        var vehicles = vehicleIds.Count > 0
            ? (await _mongo.Vehicles.Find(Builders<Vehicle>.Filter.In(v => v.Id, vehicleIds)).ToListAsync(ct))
                .ToDictionary(v => v.Id)
            : new Dictionary<int, Vehicle>();

        var fleets = (await _mongo.Fleets.Find(_ => true).ToListAsync(ct)).ToDictionary(f => f.Id);

        foreach (var d in dList)
        {
            if (users.TryGetValue(d.UserId, out var u))
                d.User = u;
            if (d.FleetId.HasValue && fleets.TryGetValue(d.FleetId.Value, out var fl))
                d.Fleet = fl;
            if (d.AssignedVehicleId.HasValue && vehicles.TryGetValue(d.AssignedVehicleId.Value, out var v))
                d.AssignedVehicle = v;
        }
    }

    private async Task HydrateTripsAsync(IEnumerable<Trip> trips, CancellationToken ct)
    {
        var tList = trips.ToList();
        if (tList.Count == 0) return;

        var vehicleIds = tList.Select(t => t.VehicleId).Distinct().ToList();
        var vehicles = (await _mongo.Vehicles.Find(Builders<Vehicle>.Filter.In(v => v.Id, vehicleIds)).ToListAsync(ct))
            .ToDictionary(v => v.Id);

        var driverIds = tList.Where(t => t.DriverId.HasValue).Select(t => t.DriverId!.Value).Distinct().ToList();
        var drivers = driverIds.Count > 0
            ? await _mongo.Drivers.Find(Builders<Driver>.Filter.In(d => d.Id, driverIds)).ToListAsync(ct)
            : new List<Driver>();

        await HydrateDriversAsync(drivers, ct);
        var driverMap = drivers.ToDictionary(d => d.Id);

        foreach (var t in tList)
        {
            if (vehicles.TryGetValue(t.VehicleId, out var v))
                t.Vehicle = v;
            if (t.DriverId.HasValue && driverMap.TryGetValue(t.DriverId.Value, out var d))
                t.Driver = d;
        }
    }
}
