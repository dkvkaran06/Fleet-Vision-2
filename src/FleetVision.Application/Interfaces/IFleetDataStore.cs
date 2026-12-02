using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Application.Interfaces;

public interface IFleetDataStore
{
    // Fleets
    Task<List<Fleet>> GetFleetsAsync(CancellationToken ct = default);
    Task<List<Fleet>> GetFleetsByManagerAsync(string managerUserId, CancellationToken ct = default);
    Task<Fleet?> GetFleetByIdAsync(int id, CancellationToken ct = default);
    Task<Fleet> CreateFleetAsync(Fleet fleet, CancellationToken ct = default);
    Task<bool> AnyFleetsAsync(CancellationToken ct = default);
    Task SeedFleetsAsync(IEnumerable<Fleet> fleets, CancellationToken ct = default);

    // Vehicles
    Task<List<Vehicle>> GetVehiclesAsync(bool includeDeleted = false, CancellationToken ct = default);
    Task<Vehicle?> GetVehicleByIdAsync(int id, bool includeDetails = false, CancellationToken ct = default);
    Task<Vehicle?> GetVehicleByNumberAsync(string vehicleNumber, CancellationToken ct = default);
    Task<bool> VehicleExistsAsync(string vehicleNumber, string? registrationNumber = null, int? excludeVehicleId = null, CancellationToken ct = default);
    Task<Vehicle> CreateVehicleAsync(Vehicle vehicle, int? assignedDriverId = null, int? defaultRouteId = null, CancellationToken ct = default);
    Task<bool> UpdateVehicleAsync(Vehicle vehicle, int? assignedDriverId = null, CancellationToken ct = default);
    Task<bool> AssignVehicleFleetAsync(int vehicleId, int fleetId, CancellationToken ct = default);
    Task<bool> SoftDeleteVehicleAsync(int id, CancellationToken ct = default);
    Task UpdateVehicleTelemetryAsync(Vehicle vehicle, CancellationToken ct = default);

    // Drivers & Multi-Vehicle Assignments
    Task<List<Driver>> GetDriversAsync(CancellationToken ct = default);
    Task<Driver?> GetDriverByIdAsync(int id, CancellationToken ct = default);
    Task<Driver?> GetDriverByUserIdAsync(string userId, CancellationToken ct = default);
    Task<List<int>> GetAssignedVehicleIdsForDriverAsync(int driverId, CancellationToken ct = default);
    Task SetDriverVehiclesAsync(int driverId, IEnumerable<int> vehicleIds, CancellationToken ct = default);
    Task<List<Driver>> GetUnassignedOrAssignedDriversAsync(int? vehicleId = null, CancellationToken ct = default);
    Task<bool> DriverLicenseExistsAsync(string licenseNumber, int? excludeDriverId = null, CancellationToken ct = default);
    Task<Driver> CreateDriverAsync(Driver driver, CancellationToken ct = default);
    Task<bool> UpdateDriverAsync(Driver driver, CancellationToken ct = default);
    Task<bool> DeleteDriverAsync(int id, CancellationToken ct = default);

    // Routes & Simulator
    Task<List<SavedRoute>> GetSavedRoutesAsync(CancellationToken ct = default);
    Task<List<SimulatorConfiguration>> GetSimulatorConfigsAsync(CancellationToken ct = default);
    Task UpdateSimulatorRunningAsync(int? vehicleId, bool isRunning, CancellationToken ct = default);
    Task UpdateSimulatorCoordinateIndexAsync(int vehicleId, int coordinateIndex, CancellationToken ct = default);

    // Geofences & Violations
    Task<List<Geofence>> GetGeofencesAsync(bool activeOnly = false, CancellationToken ct = default);
    Task<Geofence?> GetGeofenceByIdAsync(int id, CancellationToken ct = default);
    Task<Geofence> CreateGeofenceAsync(Geofence geofence, CancellationToken ct = default);
    Task<bool> UpdateGeofenceAsync(Geofence geofence, CancellationToken ct = default);
    Task<bool> DeleteGeofenceAsync(int id, CancellationToken ct = default);
    Task<GeofenceViolation> CreateGeofenceViolationAsync(GeofenceViolation violation, CancellationToken ct = default);
    Task<List<GeofenceViolation>> GetGeofenceViolationsAsync(IEnumerable<int>? fleetIds = null, int? vehicleId = null, int limit = 100, CancellationToken ct = default);
    Task<GeofenceViolation?> GetGeofenceViolationByIdAsync(long id, CancellationToken ct = default);
    Task<bool> AcknowledgeGeofenceViolationAsync(long id, string acknowledgedBy, CancellationToken ct = default);

    // Alerts
    Task<List<Alert>> GetAlertsAsync(string? severity = null, int? vehicleId = null, bool unackOnly = false, int limit = 100, CancellationToken ct = default);
    Task<Alert?> GetAlertByIdAsync(long id, CancellationToken ct = default);
    Task<int> GetActiveAlertsCountAsync(CancellationToken ct = default);
    Task<bool> HasUnacknowledgedAlertAsync(int vehicleId, AlertType alertType, string? titlePrefix = null, CancellationToken ct = default);
    Task<Alert> CreateAlertAsync(Alert alert, CancellationToken ct = default);
    Task<bool> AcknowledgeAlertAsync(long id, string acknowledgedBy, CancellationToken ct = default);
    Task<bool> UpdateAlertSosStatusAsync(long id, string sosStatus, string updatedBy, CancellationToken ct = default);
    Task<int> AcknowledgeAllAlertsAsync(string acknowledgedBy, CancellationToken ct = default);
    Task<int> AcknowledgeAlertsForVehiclesAsync(IEnumerable<int> vehicleIds, string acknowledgedBy, CancellationToken ct = default);

    // Fleet Messages & Notifications
    Task<FleetMessage> CreateFleetMessageAsync(FleetMessage message, CancellationToken ct = default);
    Task<List<FleetMessage>> GetMessagesForUserAsync(string userId, int? driverId, IEnumerable<int> vehicleIds, int? driverFleetId, int limit = 100, CancellationToken ct = default);
    Task<List<FleetMessage>> GetSentMessagesForFleetsAsync(IEnumerable<int> fleetIds, int limit = 100, CancellationToken ct = default);
    Task<FleetMessage?> GetFleetMessageByIdAsync(long id, CancellationToken ct = default);
    Task<bool> MarkFleetMessageReadAsync(long id, CancellationToken ct = default);

    Task<Notification> CreateNotificationAsync(Notification notification, CancellationToken ct = default);
    Task<List<Notification>> GetNotificationsForUserAsync(string userId, int limit = 50, CancellationToken ct = default);
    Task<Notification?> GetNotificationByIdAsync(long id, CancellationToken ct = default);
    Task<bool> MarkNotificationReadAsync(long id, CancellationToken ct = default);
    Task<int> MarkAllNotificationsReadAsync(string userId, CancellationToken ct = default);

    // Trips & Locations
    Task<List<Trip>> GetTripsAsync(int? vehicleId = null, int limit = 100, CancellationToken ct = default);
    Task<Trip?> GetTripByIdAsync(long id, CancellationToken ct = default);
    Task<Trip?> GetActiveTripForVehicleAsync(int vehicleId, CancellationToken ct = default);
    Task<Trip> CreateTripAsync(Trip trip, CancellationToken ct = default);
    Task UpdateTripAsync(Trip trip, CancellationToken ct = default);
    Task AddVehicleLocationAsync(VehicleLocation location, CancellationToken ct = default);
    Task<List<VehicleLocation>> GetVehicleLocationsAsync(int vehicleId, DateTime? from = null, DateTime? to = null, int limit = 100, CancellationToken ct = default);
    Task<VehicleLocation?> GetLatestVehicleLocationAsync(int vehicleId, CancellationToken ct = default);

    // Maintenance
    Task<List<MaintenanceRecord>> GetMaintenanceRecordsAsync(int? vehicleId = null, CancellationToken ct = default);
    Task<MaintenanceRecord> CreateMaintenanceRecordAsync(MaintenanceRecord record, CancellationToken ct = default);

    // Seeding support
    Task<bool> AnySavedRoutesAsync(CancellationToken ct = default);
    Task<bool> AnyVehiclesAsync(CancellationToken ct = default);
    Task<bool> AnyDriversAsync(CancellationToken ct = default);
    Task<bool> AnySimulatorConfigsAsync(CancellationToken ct = default);
    Task<bool> AnyGeofencesAsync(CancellationToken ct = default);
    Task<bool> AnyTripsAsync(CancellationToken ct = default);
    Task<bool> AnyAlertsAsync(CancellationToken ct = default);
    Task<bool> AnyMaintenanceRecordsAsync(CancellationToken ct = default);
    Task SeedSavedRoutesAsync(IEnumerable<SavedRoute> routes, CancellationToken ct = default);
    Task SeedVehiclesAsync(IEnumerable<Vehicle> vehicles, CancellationToken ct = default);
    Task SeedDriversAsync(IEnumerable<Driver> drivers, CancellationToken ct = default);
    Task SeedSimulatorConfigsAsync(IEnumerable<SimulatorConfiguration> configs, CancellationToken ct = default);
    Task SeedGeofencesAsync(IEnumerable<Geofence> geofences, CancellationToken ct = default);
    Task SeedVehicleLocationsAsync(IEnumerable<VehicleLocation> locations, CancellationToken ct = default);
    Task SeedAlertsAsync(IEnumerable<Alert> alerts, CancellationToken ct = default);
    Task SeedMaintenanceRecordsAsync(IEnumerable<MaintenanceRecord> records, CancellationToken ct = default);
}
