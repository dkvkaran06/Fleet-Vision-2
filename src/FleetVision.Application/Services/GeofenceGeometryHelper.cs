using System.Text.Json;
using FleetVision.Core.Entities;
using FleetVision.Core.Enums;

namespace FleetVision.Application.Services;

public static class GeofenceGeometryHelper
{
    public static bool IsInsideGeofence(Geofence geofence, double lat, double lon)
    {
        if (geofence.ShapeType == GeofenceShapeType.Circle)
        {
            var distMeters = CalculateHaversineDistanceKm((double)geofence.CenterLatitude, (double)geofence.CenterLongitude, lat, lon) * 1000.0;
            return distMeters <= (double)geofence.Radius;
        }

        if (geofence.ShapeType == GeofenceShapeType.Polygon && !string.IsNullOrWhiteSpace(geofence.PolygonCoordinates))
        {
            try
            {
                var coords = JsonSerializer.Deserialize<double[][]>(geofence.PolygonCoordinates);
                if (coords != null && coords.Length >= 3)
                {
                    return IsPointInPolygon(lat, lon, coords);
                }
            }
            catch
            {
                // Ignore invalid polygon JSON
            }
        }

        return false;
    }

    public static bool IsPointInPolygon(double lat, double lon, double[][] polygon)
    {
        bool inside = false;
        int j = polygon.Length - 1;
        for (int i = 0; i < polygon.Length; i++)
        {
            double yi = polygon[i][0], xi = polygon[i][1];
            double yj = polygon[j][0], xj = polygon[j][1];

            if (((yi > lat) != (yj > lat)) && (lon < (xj - xi) * (lat - yi) / (yj - yi) + xi))
            {
                inside = !inside;
            }
            j = i;
        }
        return inside;
    }

    public static double CalculateHaversineDistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return R * c;
    }
}
