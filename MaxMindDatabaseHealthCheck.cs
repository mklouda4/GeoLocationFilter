using GeoLocationFilter.Services;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GeoLocationFilter
{
    /// <summary>
    /// Reports Degraded (not Unhealthy) when the MaxMind database is missing,
    /// because the service can still resolve countries via the fallback API.
    /// An outdated database is Degraded too — it means the regular update stopped working.
    /// </summary>
    public class MaxMindDatabaseHealthCheck(IGeoLocationService locationService) : IHealthCheck
    {
        public static readonly TimeSpan MaxAge = TimeSpan.FromDays(60);

        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(locationService switch
            {
                { IsReady: false } => HealthCheckResult.Degraded("MaxMind database not loaded — falling back to external geo API"),
                { DatabaseBuildDate: { } built } when DateTime.UtcNow - built > MaxAge
                    => HealthCheckResult.Degraded($"MaxMind database is outdated (built {built:yyyy-MM-dd})"),
                _ => HealthCheckResult.Healthy("MaxMind database loaded")
            });
    }
}
