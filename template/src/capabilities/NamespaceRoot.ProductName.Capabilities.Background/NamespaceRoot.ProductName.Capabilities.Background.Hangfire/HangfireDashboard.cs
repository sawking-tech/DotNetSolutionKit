using System.Reflection;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace NamespaceRoot.ProductName.Capabilities.Background.Hangfire;

/// <summary>
/// Extensions for configuring Hangfire background jobs and dashboard.
/// </summary>
public static class HangfireDashboard
{
    /// <summary>
    /// Configures Hangfire dashboard with administrative authorization.
    /// </summary>
    /// <param name="app">Application builder.</param>
    /// <param name="dashboardTitle">Optional dashboard title. Defaults to the entry assembly name or "Background Jobs".</param>
    /// <returns>Updated application builder.</returns>
    public static WebApplication UseAppHangfire(this WebApplication app, string? dashboardTitle = null)
    {
        var settings = app.Services.GetRequiredService<IHangfireSettings>();
        var title = string.IsNullOrWhiteSpace(dashboardTitle)
            ? Assembly.GetEntryAssembly()?.GetName().Name is { Length: > 0 } entryName
                ? $"{entryName} Jobs"
                : "Background Jobs"
            : dashboardTitle;

        app.UseHangfireDashboard("/hangfire", new DashboardOptions
        {
            Authorization = [new HangfireAdminAuthorizationFilter(settings)],
            DashboardTitle = title,
            AppPath = "/swagger"
        });

        return app;
    }
}
