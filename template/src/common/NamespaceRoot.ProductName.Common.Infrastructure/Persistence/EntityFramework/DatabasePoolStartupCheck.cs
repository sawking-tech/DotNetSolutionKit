using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NamespaceRoot.ProductName.Capabilities.Persistence;

namespace NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Runs once at startup to inspect database connection limits and sibling service schemas
/// via <see cref="IDatabasePoolAdvisor"/>. Fail-open: logs warnings and never blocks startup.
/// </summary>
public sealed class DatabasePoolStartupCheck(
    IDatabasePoolAdvisor advisor,
    IOptions<DatabasePoolOptions> options,
    string serviceName,
    ILogger<DatabasePoolStartupCheck> logger) : IHostedService
{
    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var resolved = options.Value.Resolve();

        DatabasePoolAssessment assessment;
        try
        {
            assessment = await advisor.AssessAsync(resolved, serviceName, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Database pool startup check skipped for {ServiceName}", serviceName);
            return;
        }

        if (assessment.Warnings.Count > 0)
        {
            foreach (var warning in assessment.Warnings)
            {
                logger.LogWarning("Database pool check ({ServiceName}): {Warning}", serviceName, warning);
            }

            return;
        }

        logger.LogInformation(
            "Database pool check ({ServiceName}): topology={Topology}, maxPoolSize={MaxPoolSize}, " +
            "serverMaxConnections={ServerMaxConnections}, roleConnectionLimit={RoleConnectionLimit}, " +
            "detectedServices={DetectedServices}, activeApplicationNames={ActiveApplicationNames}",
            serviceName,
            assessment.Topology.ToString().ToLowerInvariant(),
            assessment.EffectiveMaxPoolSize,
            assessment.ServerMaxConnections,
            assessment.RoleConnectionLimit,
            assessment.DetectedServices,
            assessment.ActiveApplicationNames);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
