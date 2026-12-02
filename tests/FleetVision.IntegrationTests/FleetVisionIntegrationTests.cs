using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using FleetVision.Core.DTOs;
using FleetVision.Core.Enums;

namespace FleetVision.IntegrationTests;

public class FleetVisionIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public FleetVisionIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    private HttpClient CreateUnauthenticatedClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

    private Task<HttpClient> CreateAuthenticatedAdminClientAsync()
        => CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string email, string password)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginGet = await client.GetAsync("/Account/Login");
        var loginHtml = await loginGet.Content.ReadAsStringAsync();
        var match = Regex.Match(loginHtml, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        var token = match.Success ? match.Groups[1].Value : "";

        var form = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("__RequestVerificationToken", token),
            new KeyValuePair<string, string>("Email", email),
            new KeyValuePair<string, string>("Password", password),
            new KeyValuePair<string, string>("RememberMe", "false")
        });

        var loginPost = await client.PostAsync("/Account/Login", form);
        Assert.Equal(HttpStatusCode.Redirect, loginPost.StatusCode);
        return client;
    }

    [Fact]
    public async Task RootEndpoint_RedirectsToLogin_WhenUnauthenticated()
    {
        var client = CreateUnauthenticatedClient();
        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.ToString() ?? "");
    }

    [Fact]
    public async Task ProtectedPagesAndApis_RedirectToLogin_WhenUnauthenticated()
    {
        var client = CreateUnauthenticatedClient();
        var dashRes = await client.GetAsync("/Dashboard");
        var vehiclesRes = await client.GetAsync("/Vehicles");
        var apiRes = await client.GetAsync("/api/vehicles");

        Assert.Equal(HttpStatusCode.Redirect, dashRes.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, vehiclesRes.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, apiRes.StatusCode);
    }

    [Fact]
    public async Task AccountLogin_AndRegister_ReturnSuccessStatusCode()
    {
        var client = CreateUnauthenticatedClient();
        var loginRes = await client.GetAsync("/Account/Login");
        var registerRes = await client.GetAsync("/Account/Register");
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        Assert.Equal(HttpStatusCode.OK, registerRes.StatusCode);
    }

    [Fact]
    public async Task ApiVehicles_ReturnsSuccessStatusCodeAndData_WhenAuthenticated()
    {
        var client = await CreateAuthenticatedAdminClientAsync();
        var response = await client.GetAsync("/api/vehicles");
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Status: {response.StatusCode}, Content: {content}");

        var vehicles = await response.Content.ReadFromJsonAsync<List<VehicleDto>>();
        Assert.NotNull(vehicles);
        Assert.NotEmpty(vehicles);
    }

    [Fact]
    public async Task ApiSimulatorStatus_ReturnsSuccessStatusCode_WhenAuthenticated()
    {
        var client = await CreateAuthenticatedAdminClientAsync();
        var response = await client.GetAsync("/api/simulator/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = await response.Content.ReadFromJsonAsync<SimulatorStatusDto>();
        Assert.NotNull(status);
        Assert.True(status.TotalSimulatedVehicles > 0);
    }

    [Fact]
    public async Task ApiTelemetryIngest_ValidKey_ReturnsSuccess()
    {
        var client = CreateUnauthenticatedClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/telemetry/ingest")
        {
            Content = JsonContent.Create(new IngestTelemetryDto
            {
                VehicleNumber = "PB10AB1234",
                Latitude = 30.9010m,
                Longitude = 75.8573m,
                Speed = 45m,
                Heading = 180m,
                IgnitionOn = true
            })
        };
        request.Headers.Add("X-API-KEY", "FV-DEVICE-KEY-DEMO-2026");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ApiTrackingLive_ReturnsSuccessStatusCode_WhenAuthenticated()
    {
        var client = await CreateAuthenticatedAdminClientAsync();
        var response = await client.GetAsync("/api/tracking/live");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var list = await response.Content.ReadFromJsonAsync<List<VehicleTelemetryDto>>();
        Assert.NotNull(list);
    }

    [Fact]
    public async Task ApiGeofences_ReturnsSuccessStatusCode_WhenAuthenticated()
    {
        var client = await CreateAuthenticatedAdminClientAsync();
        var response = await client.GetAsync("/api/geofences");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var list = await response.Content.ReadFromJsonAsync<List<GeofenceDto>>();
        Assert.NotNull(list);
        Assert.NotEmpty(list);
    }

    [Fact]
    public async Task ApiAlerts_ReturnsSuccessStatusCode_WhenAuthenticated()
    {
        var client = await CreateAuthenticatedAdminClientAsync();
        var response = await client.GetAsync("/api/alerts");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ApiTrips_ReturnsSuccessStatusCode_WhenAuthenticated()
    {
        var client = await CreateAuthenticatedAdminClientAsync();
        var response = await client.GetAsync("/api/trips");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ApiTelemetryIngest_WithoutApiKey_ReturnsUnauthorized()
    {
        var client = CreateUnauthenticatedClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/telemetry/ingest")
        {
            Content = JsonContent.Create(new IngestTelemetryDto
            {
                VehicleNumber = "PB10AB1234",
                Latitude = 30.9010m,
                Longitude = 75.8573m,
                Speed = 45m,
                Heading = 180m,
                IgnitionOn = true
            })
        };

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Test1_DriverIsolation_EnforcesOwnVehicleAccessAndBlocksOthers()
    {
        var managerA = await CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");
        var allFleet1Vehicles = await managerA.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");
        Assert.NotNull(allFleet1Vehicles);
        var driverAVehicle = allFleet1Vehicles.First(v => v.VehicleNumber == "PB10AB1234");
        var driverBVehicle = allFleet1Vehicles.First(v => v.VehicleNumber == "PB08CD5678");

        var driverA = await CreateAuthenticatedClientAsync("driver1@fleetvision.com", "Driver@123456");

        // Driver A sees only their own assigned vehicle
        var myVehicles = await driverA.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");
        Assert.NotNull(myVehicles);
        Assert.Single(myVehicles);
        Assert.Equal("PB10AB1234", myVehicles[0].VehicleNumber);

        // Driver A can access their own vehicle
        Assert.Equal(HttpStatusCode.OK, (await driverA.GetAsync($"/api/vehicles/{driverAVehicle.Id}")).StatusCode);

        // Driver A is denied (403) when attempting to access Driver B's vehicle via direct IDs
        Assert.Equal(HttpStatusCode.Forbidden, (await driverA.GetAsync($"/api/vehicles/{driverBVehicle.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driverA.GetAsync($"/api/tracking/vehicle/{driverBVehicle.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driverA.GetAsync($"/api/tracking/history/{driverBVehicle.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driverA.GetAsync($"/api/trips?vehicleId={driverBVehicle.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driverA.GetAsync("/api/simulator/status")).StatusCode);
        AssertDeniedMvc(await driverA.GetAsync($"/Vehicles/Details/{driverBVehicle.Id}"));
        AssertDeniedMvc(await driverA.GetAsync("/Drivers"));
        AssertDeniedMvc(await driverA.GetAsync("/Geofences"));
    }

    private static void AssertDeniedMvc(HttpResponseMessage response)
    {
        bool isForbidden = response.StatusCode == HttpStatusCode.Forbidden;
        bool isAccessDeniedRedirect = response.StatusCode == HttpStatusCode.Redirect &&
            (response.Headers.Location?.ToString().Contains("AccessDenied", StringComparison.OrdinalIgnoreCase) ?? false);
        Assert.True(isForbidden || isAccessDeniedRedirect, $"Expected 403 or AccessDenied redirect, got {response.StatusCode}");
    }

    [Fact]
    public async Task Test2_LiveTracking_DriverSeesOwnVehicleAndManagerSeesAuthorizedFleet()
    {
        var driverA = await CreateAuthenticatedClientAsync("driver1@fleetvision.com", "Driver@123456");
        var driverLive = await driverA.GetFromJsonAsync<List<VehicleTelemetryDto>>("/api/tracking/live");
        Assert.NotNull(driverLive);
        Assert.Single(driverLive);
        Assert.Equal("PB10AB1234", driverLive[0].VehicleNumber);

        var managerA = await CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");
        var managerLive = await managerA.GetFromJsonAsync<List<VehicleTelemetryDto>>("/api/tracking/live");
        Assert.NotNull(managerLive);
        Assert.True(managerLive.Count >= 5);
        Assert.Contains(managerLive, v => v.VehicleNumber == "PB10AB1234");
        Assert.Contains(managerLive, v => v.VehicleNumber == "PB08CD5678");
        Assert.DoesNotContain(managerLive, v => v.VehicleNumber == "DL01GH3456");
    }

    [Fact]
    public async Task Test3_SosEmergency_NotifiesManagerAndSameFleetDriversOnly()
    {
        var managerA = await CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");
        var fleet1Vehicles = await managerA.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");
        var driverBVehicle = fleet1Vehicles!.First(v => v.VehicleNumber == "PB08CD5678");

        var driverA = await CreateAuthenticatedClientAsync("driver1@fleetvision.com", "Driver@123456");

        // Driver A cannot trigger SOS for Driver B's vehicle
        var crossVehSos = await driverA.PostAsJsonAsync("/api/alerts/sos", new TriggerSosDto
        {
            VehicleId = driverBVehicle.Id,
            EmergencyMessage = "Unauthorized SOS attempt"
        });
        Assert.Equal(HttpStatusCode.Forbidden, crossVehSos.StatusCode);

        // Driver A triggers SOS for their own vehicle
        var sosMsg = $"Engine failure emergency test {Guid.NewGuid():N}";
        var sosRes = await driverA.PostAsJsonAsync("/api/alerts/sos", new TriggerSosDto
        {
            EmergencyMessage = sosMsg
        });
        Assert.Equal(HttpStatusCode.OK, sosRes.StatusCode);

        // Manager A receives the SOS alert and notification immediately
        var managerAlerts = await managerA.GetFromJsonAsync<List<AlertDto>>("/api/alerts?severity=Critical");
        Assert.NotNull(managerAlerts);
        var createdSos = managerAlerts.FirstOrDefault(a => a.EmergencyMessage == sosMsg);
        Assert.NotNull(createdSos);
        Assert.Equal("Active", createdSos.SosStatus);
        Assert.Equal("PB10AB1234", createdSos.VehicleNumber);

        var managerNotifs = await managerA.GetFromJsonAsync<List<NotificationDto>>("/api/notifications");
        Assert.NotNull(managerNotifs);
        Assert.Contains(managerNotifs, n => n.NotificationType == "SOS" && n.Message.Contains(sosMsg));

        // Same-fleet driver (driver2) receives the fleet SOS notification in /api/notifications,
        // while /api/alerts remains strictly scoped to driver2's own assigned vehicle
        var driverB = await CreateAuthenticatedClientAsync("driver2@fleetvision.com", "Driver@123456");
        var driverBNotifs = await driverB.GetFromJsonAsync<List<NotificationDto>>("/api/notifications");
        Assert.NotNull(driverBNotifs);
        Assert.Contains(driverBNotifs, n => n.NotificationType == "SOS" && n.Message.Contains(sosMsg));

        var driverBAlerts = await driverB.GetFromJsonAsync<List<AlertDto>>("/api/alerts");
        Assert.NotNull(driverBAlerts);
        Assert.DoesNotContain(driverBAlerts, a => a.VehicleNumber == "PB10AB1234");

        // Unrelated fleet (Manager B & Driver 4 in Fleet 2) cannot see or acknowledge the SOS alert
        var managerB = await CreateAuthenticatedClientAsync("manager2@fleetvision.com", "Admin@123456");
        var managerBAlerts = await managerB.GetFromJsonAsync<List<AlertDto>>("/api/alerts?severity=Critical");
        Assert.NotNull(managerBAlerts);
        Assert.DoesNotContain(managerBAlerts, a => a.EmergencyMessage == sosMsg);

        var ackForbidden = await managerB.PutAsync($"/api/alerts/{createdSos.Id}/acknowledge", null);
        Assert.Equal(HttpStatusCode.Forbidden, ackForbidden.StatusCode);

        var driver4 = await CreateAuthenticatedClientAsync("driver4@fleetvision.com", "Driver@123456");
        var driver4Notifs = await driver4.GetFromJsonAsync<List<NotificationDto>>("/api/notifications");
        Assert.NotNull(driver4Notifs);
        Assert.DoesNotContain(driver4Notifs, n => n.Message.Contains(sosMsg));
    }

    [Fact]
    public async Task Test4_ManagerCommunication_IndividualMultiAndFleetBroadcastIsolation()
    {
        var managerA = await CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");
        var fleet1Vehicles = await managerA.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");
        var v1 = fleet1Vehicles!.First(v => v.VehicleNumber == "PB10AB1234");
        var v2 = fleet1Vehicles!.First(v => v.VehicleNumber == "PB08CD5678");

        // 1. Individual driver message
        var directBody = $"Direct check-in {Guid.NewGuid():N}";
        var directRes = await managerA.PostAsJsonAsync("/api/messages/send", new SendFleetMessageDto
        {
            TargetMode = "Driver",
            DriverId = v1.AssignedDriverId,
            Category = MessageCategory.Instruction,
            Subject = "Direct Instruction",
            Body = directBody
        });
        Assert.Equal(HttpStatusCode.OK, directRes.StatusCode);

        // 2. Multi-vehicle message
        var multiBody = $"Multi-vehicle weather advisory {Guid.NewGuid():N}";
        var multiRes = await managerA.PostAsJsonAsync("/api/messages/send", new SendFleetMessageDto
        {
            TargetMode = "MultiVehicle",
            VehicleIds = new List<int> { v1.Id, v2.Id },
            Category = MessageCategory.EmergencyInstruction,
            Subject = "Storm Advisory",
            Body = multiBody
        });
        Assert.Equal(HttpStatusCode.OK, multiRes.StatusCode);

        // 3. Fleet broadcast
        var broadcastBody = $"Fleet 1 safety briefing {Guid.NewGuid():N}";
        var broadcastRes = await managerA.PostAsJsonAsync("/api/messages/send", new SendFleetMessageDto
        {
            TargetMode = "FleetBroadcast",
            FleetId = v1.FleetId,
            Category = MessageCategory.General,
            Subject = "Safety Briefing",
            Body = broadcastBody
        });
        Assert.Equal(HttpStatusCode.OK, broadcastRes.StatusCode);

        // Driver 1 receives all 3 and can mark read
        var driver1 = await CreateAuthenticatedClientAsync("driver1@fleetvision.com", "Driver@123456");
        var d1Msgs = await driver1.GetFromJsonAsync<List<FleetMessageDto>>("/api/messages");
        Assert.NotNull(d1Msgs);
        var d1Direct = d1Msgs.FirstOrDefault(m => m.Body == directBody);
        Assert.NotNull(d1Direct);
        Assert.Contains(d1Msgs, m => m.Body == multiBody);
        Assert.Contains(d1Msgs, m => m.Body == broadcastBody);

        var readRes = await driver1.PutAsync($"/api/messages/{d1Direct.Id}/read", null);
        Assert.Equal(HttpStatusCode.OK, readRes.StatusCode);

        // Driver 2 receives multi-vehicle & fleet broadcast, but NOT Driver 1's direct message
        var driver2 = await CreateAuthenticatedClientAsync("driver2@fleetvision.com", "Driver@123456");
        var d2Msgs = await driver2.GetFromJsonAsync<List<FleetMessageDto>>("/api/messages");
        Assert.NotNull(d2Msgs);
        Assert.DoesNotContain(d2Msgs, m => m.Body == directBody);
        Assert.Contains(d2Msgs, m => m.Body == multiBody);
        Assert.Contains(d2Msgs, m => m.Body == broadcastBody);

        // Unrelated fleet driver (driver4 in Fleet 2) receives NONE of them
        var driver4 = await CreateAuthenticatedClientAsync("driver4@fleetvision.com", "Driver@123456");
        var d4Msgs = await driver4.GetFromJsonAsync<List<FleetMessageDto>>("/api/messages");
        Assert.NotNull(d4Msgs);
        Assert.DoesNotContain(d4Msgs, m => m.Body == directBody || m.Body == multiBody || m.Body == broadcastBody);
    }

    [Fact]
    public async Task Test5_Geofencing_DetectsBoundaryCrossingAndAllowsWarning()
    {
        var deviceClient = CreateUnauthenticatedClient();

        // Step 1: Ensure baseline outside Phagwara Restricted Zone (31.2230, 75.7710, radius 1200m)
        var outsideReq = new HttpRequestMessage(HttpMethod.Post, "/api/telemetry/ingest")
        {
            Content = JsonContent.Create(new IngestTelemetryDto
            {
                VehicleNumber = "PB10AB1234",
                Latitude = 31.1800m,
                Longitude = 75.7300m,
                Speed = 52m,
                Heading = 45m,
                IgnitionOn = true
            })
        };
        outsideReq.Headers.Add("X-API-KEY", "FV-DEVICE-KEY-DEMO-2026");
        Assert.Equal(HttpStatusCode.OK, (await deviceClient.SendAsync(outsideReq)).StatusCode);

        // Step 2: Cross boundary INTO Phagwara Restricted Zone
        var insideReq = new HttpRequestMessage(HttpMethod.Post, "/api/telemetry/ingest")
        {
            Content = JsonContent.Create(new IngestTelemetryDto
            {
                VehicleNumber = "PB10AB1234",
                Latitude = 31.2230m,
                Longitude = 75.7710m,
                Speed = 60m,
                Heading = 45m,
                IgnitionOn = true
            })
        };
        insideReq.Headers.Add("X-API-KEY", "FV-DEVICE-KEY-DEMO-2026");
        Assert.Equal(HttpStatusCode.OK, (await deviceClient.SendAsync(insideReq)).StatusCode);

        var managerA = await CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");
        var violations = await managerA.GetFromJsonAsync<List<GeofenceViolationDto>>("/api/geofences/violations");
        Assert.NotNull(violations);
        Assert.Contains(violations, v => v.VehicleNumber == "PB10AB1234" && v.EventType == "Entry" && v.GeofenceName.Contains("Phagwara"));

        // Manager B (Fleet 2) does not see Fleet 1's violation
        var managerB = await CreateAuthenticatedClientAsync("manager2@fleetvision.com", "Admin@123456");
        var mgrBViolations = await managerB.GetFromJsonAsync<List<GeofenceViolationDto>>("/api/geofences/violations");
        Assert.NotNull(mgrBViolations);
        Assert.DoesNotContain(mgrBViolations, v => v.VehicleNumber == "PB10AB1234");

        // Manager A sends geofence warning to driver of PB10AB1234
        var fleet1Vehicles = await managerA.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");
        var pb10 = fleet1Vehicles!.First(v => v.VehicleNumber == "PB10AB1234");
        var warnRes = await managerA.PostAsJsonAsync("/api/messages/send", new SendFleetMessageDto
        {
            TargetMode = "Vehicle",
            VehicleIds = new List<int> { pb10.Id },
            Category = MessageCategory.GeofenceWarning,
            Subject = "Geofence Breach Warning",
            Body = "Exit Phagwara restricted zone immediately."
        });
        Assert.Equal(HttpStatusCode.OK, warnRes.StatusCode);
    }

    [Fact]
    public async Task Test6_ManagerIsolation_PreventsCrossFleetAccess()
    {
        var managerA = await CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");
        var managerB = await CreateAuthenticatedClientAsync("manager2@fleetvision.com", "Admin@123456");

        var fleet1Vehicles = await managerA.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");
        var fleet2Vehicles = await managerB.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");

        Assert.NotNull(fleet1Vehicles);
        Assert.NotNull(fleet2Vehicles);

        var fleet1Veh = fleet1Vehicles.First(v => v.VehicleNumber == "PB10AB1234");
        var fleet2Veh = fleet2Vehicles.First(v => v.VehicleNumber == "DL01GH3456");

        // Manager A cannot access Manager B's vehicle, tracking, trips, or simulator
        Assert.Equal(HttpStatusCode.Forbidden, (await managerA.GetAsync($"/api/vehicles/{fleet2Veh.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerA.GetAsync($"/api/tracking/vehicle/{fleet2Veh.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerA.GetAsync($"/api/trips?vehicleId={fleet2Veh.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerA.PostAsync($"/api/simulator/start/{fleet2Veh.Id}", null)).StatusCode);
        AssertDeniedMvc(await managerA.GetAsync($"/Vehicles/Details/{fleet2Veh.Id}"));

        // Manager B cannot access Manager A's vehicle, tracking, trips, or simulator
        Assert.Equal(HttpStatusCode.Forbidden, (await managerB.GetAsync($"/api/vehicles/{fleet1Veh.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerB.GetAsync($"/api/tracking/vehicle/{fleet1Veh.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerB.GetAsync($"/api/trips?vehicleId={fleet1Veh.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerB.PostAsync($"/api/simulator/start/{fleet1Veh.Id}", null)).StatusCode);
        AssertDeniedMvc(await managerB.GetAsync($"/Vehicles/Details/{fleet1Veh.Id}"));
    }

    [Fact]
    public async Task ManagerInitiatedSos_NotifiesTargetDriverPortalAndNotManagerSelf()
    {
        var managerA = await CreateAuthenticatedClientAsync("admin@fleetvision.com", "Admin@123456");
        var fleet1Vehicles = await managerA.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles");
        var pb10 = fleet1Vehicles!.First(v => v.VehicleNumber == "PB10AB1234");

        var sosMsg = $"Manager emergency dispatch {Guid.NewGuid():N}";
        var res = await managerA.PostAsJsonAsync("/api/alerts/sos", new TriggerSosDto
        {
            VehicleId = pb10.Id,
            EmergencyMessage = sosMsg
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        // Manager should NOT receive a self-notification for their own manager-initiated SOS
        var mgrNotifs = await managerA.GetFromJsonAsync<List<NotificationDto>>("/api/notifications");
        Assert.NotNull(mgrNotifs);
        Assert.DoesNotContain(mgrNotifs, n => n.Message.Contains(sosMsg));

        // Target driver (driver1) DOES receive notification, message, and dashboard SOS banner
        var driver1 = await CreateAuthenticatedClientAsync("driver1@fleetvision.com", "Driver@123456");
        var d1Notifs = await driver1.GetFromJsonAsync<List<NotificationDto>>("/api/notifications");
        Assert.NotNull(d1Notifs);
        Assert.Contains(d1Notifs, n => n.NotificationType == "SOS" && n.Message.Contains(sosMsg));

        var d1Msgs = await driver1.GetFromJsonAsync<List<FleetMessageDto>>("/api/messages");
        Assert.NotNull(d1Msgs);
        Assert.Contains(d1Msgs, m => m.Category == MessageCategory.SosEmergency && m.Body == sosMsg);

        var d1Dash = await (await driver1.GetAsync("/Dashboard")).Content.ReadAsStringAsync();
        Assert.Contains(sosMsg, d1Dash);
    }
}
