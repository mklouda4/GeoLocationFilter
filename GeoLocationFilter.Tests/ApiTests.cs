using GeoLocationFilter.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace GeoLocationFilter.Tests
{
    public class ApiTests
    {
        private static HttpClient CreateClient(IGeoLocationService? location = null)
            => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseSetting("RateLimit:Validation:PermitLimit", "3");
                builder.UseSetting("Security:AllowedCountries:0", "CZ");
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IStartupFilter, ProxyAddressFilter>();
                    services.AddSingleton(location ?? new FakeLocation(DateTime.UtcNow));
                });
            }).CreateClient();

        private static async Task<HttpResponseMessage> Validate(HttpClient client, string ip, string? cloudflareIp = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/validate");
            request.Headers.Add("X-Real-IP", ip);
            if (cloudflareIp != null)
                request.Headers.Add("CF-Connecting-IP", cloudflareIp);
            return await client.SendAsync(request);
        }

        [Fact]
        public async Task RateLimit_IsCountedPerClient()
        {
            var client = CreateClient();
            for (var i = 0; i < 3; i++)
                Assert.Equal(HttpStatusCode.OK, (await Validate(client, "203.0.113.1")).StatusCode);

            var rejected = await Validate(client, "203.0.113.1");
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.True(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero);

            Assert.Equal(HttpStatusCode.OK, (await Validate(client, "203.0.113.2")).StatusCode);
        }

        [Fact]
        public async Task ForeignClient_CannotPretendToBeLocalOrAllowed()
        {
            var client = CreateClient();
            Assert.Equal(HttpStatusCode.Forbidden, (await Validate(client, "198.51.100.1", "203.0.113.1")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Validate(client, "198.51.100.1", "192.168.1.1")).StatusCode);
        }

        [Theory]
        [InlineData(1, "Healthy")]
        [InlineData(61, "Degraded")]
        [InlineData(null, "Degraded")]
        public async Task Health_ReportsMissingOrOutdatedDatabase(int? ageInDays, string expected)
        {
            var client = CreateClient(new FakeLocation(ageInDays is { } days ? DateTime.UtcNow.AddDays(-days) : null));
            Assert.Equal(expected, await client.GetStringAsync("/health"));
        }

        private sealed class FakeLocation(DateTime? buildDate) : IGeoLocationService
        {
            public bool IsReady => buildDate != null;
            public DateTime? DatabaseBuildDate => buildDate;
            public Task<string?> GetCountryCodeAsync(string ipAddress)
                => Task.FromResult<string?>(ipAddress.StartsWith("203.0.113.") ? "CZ" : "US");
        }

        // The in-memory server has no remote address; act as a reverse proxy on a private network.
        private sealed class ProxyAddressFilter : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use((context, nextMiddleware) =>
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse("172.17.0.1");
                    return nextMiddleware(context);
                });
                next(app);
            };
        }
    }
}
