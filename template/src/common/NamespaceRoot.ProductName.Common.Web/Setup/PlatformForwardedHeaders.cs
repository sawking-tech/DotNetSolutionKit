using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace NamespaceRoot.ProductName.Common.Web.Setup;

/// <summary>
/// The request as the proxy in front received it: the client address, scheme, host and path base from
/// <c>X-Forwarded-For</c>, <c>-Proto</c>, <c>-Host</c> and <c>-Prefix</c>.
/// </summary>
/// <remarks>
/// Behind a TLS proxy or a gateway a service sees plain HTTP from the proxy's address, sent to the
/// service's own host and path. Without this the access token cookie would be written without
/// <c>Secure</c>, every log line and rate limit would carry the proxy's address instead of the client's,
/// and the links a service builds - the <c>Location</c> of a 201, a redirect - would point at the
/// service's internal address, which the client cannot reach and should not see. YARP sends all four
/// headers by default.
///
/// <c>ForwardedHeaders:AllowedHosts</c> lists the public host names <c>X-Forwarded-Host</c> may carry
/// (<c>*.example.com</c> for subdomains); empty takes any, as the service takes any <c>Host</c>.
///
/// By default the headers are accepted from any address: in containers the proxy's address changes, and
/// the deployment files publish a service on the host's loopback only, so nothing but the proxy reaches
/// it. A service reachable from elsewhere lists its proxies in <c>ForwardedHeaders:KnownProxies</c> or
/// <c>ForwardedHeaders:KnownNetworks</c> (CIDR), and the headers from any other address are ignored.
/// <c>ForwardedHeaders:ForwardLimit</c> is the number of proxies in the chain, 1 by default.
/// </remarks>
public static class PlatformForwardedHeaders
{
    public const string SectionName = "ForwardedHeaders";

    public static IServiceCollection AddPlatformForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        var proxies = section.GetSection("KnownProxies").Get<string[]>() ?? [];
        var networks = section.GetSection("KnownNetworks").Get<string[]>() ?? [];
        var allowedHosts = section.GetSection("AllowedHosts").Get<string[]>() ?? [];

        var parsedProxies = new List<IPAddress>(proxies.Length);
        foreach (var proxy in proxies)
        {
            if (!IPAddress.TryParse(proxy, out var address))
                throw new InvalidOperationException(
                    $"Invalid IP address '{proxy}' in 'ForwardedHeaders:KnownProxies'.");

            parsedProxies.Add(address);
        }

        var parsedNetworks = new List<System.Net.IPNetwork>(networks.Length);
        foreach (var network in networks)
        {
            var parts = network.Split('/');
            if (parts.Length != 2
                || !IPAddress.TryParse(parts[0], out var address)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefixLength)
                || prefixLength > (address.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32))
            {
                throw new InvalidOperationException(
                    $"Invalid CIDR network '{network}' in 'ForwardedHeaders:KnownNetworks'. Expected '<ip>/<prefixLength>'.");
            }

            parsedNetworks.Add(new System.Net.IPNetwork(address, prefixLength));
        }

        return services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedPrefix;
            options.ForwardLimit = section.GetValue("ForwardLimit", 1);
            foreach (var host in allowedHosts)
                options.AllowedHosts.Add(host);

            // The defaults trust only loopback, which in a container is never the proxy.
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var proxy in parsedProxies)
                options.KnownProxies.Add(proxy);
            foreach (var network in parsedNetworks)
                options.KnownIPNetworks.Add(network);
        });
    }

    public static WebApplication UsePlatformForwardedHeaders(this WebApplication app)
    {
        app.UseForwardedHeaders();
        return app;
    }
}
