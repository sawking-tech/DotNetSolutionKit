using DotsKit.Generation;
using DotsKit.Io;
using Microsoft.Extensions.DependencyInjection;

namespace DotsKit.Tests.Infrastructure;

/// <summary>
/// CLI-adapted <c>TestExecutionContext</c>, mirroring the template's <c>Framework.Testing.TestExecutionContext</c>:
/// provides scoped DI registration with singleton-within-test semantics, separate <see cref="ActAsync"/> and
/// <see cref="AssertAsync"/> scopes, and an isolated <see cref="IRunWorkspace"/> cleaned up on disposal.
/// </summary>
internal sealed class CliTestExecutionContext : IDisposable, IAsyncDisposable
{
    private readonly Dictionary<Type, Func<object>> _instanceFactories = [];
    private readonly Dictionary<Type, object> _cachedInstances = [];
    private readonly RunWorkspace _workspace;
    private ServiceProvider? _serviceProvider;
    private bool _disposed;

    public CliTestExecutionContext(DotsKitRunOptions? runOptions = null)
    {
        _workspace = new RunWorkspace();
        var options = runOptions ?? new DotsKitRunOptions(
            ToolVersion: "4.0.0-alpha",
            OnSources: false,
            Cooldown: new Cooldown(null, 0),
            SourcesFolder: () => null,
            SelfCommand: "dotskit");

        Services.AddDotsKit(options);
        Register<IRunWorkspace, RunWorkspace>(_workspace);
    }

    public IServiceCollection Services { get; } = new ServiceCollection();

    public IRunWorkspace Workspace => _workspace;

    private ServiceProvider GetServiceProvider()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _serviceProvider ??= Services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
    }

    public void Register<TService, TImplementation>(Func<TImplementation>? factory = null)
        where TService : class
        where TImplementation : class, TService
    {
        if (factory is not null)
        {
            _instanceFactories[typeof(TImplementation)] = factory;
            Services.AddScoped<TImplementation>(_ => GetOrCreateInstance<TImplementation>());
            Services.AddScoped<TService>(sp => sp.GetRequiredService<TImplementation>());
        }
        else
        {
            Services.AddScoped<TImplementation>();
            Services.AddScoped<TService>(sp => sp.GetRequiredService<TImplementation>());
        }
    }

    public void Register<TService, TImplementation>(TImplementation instance)
        where TService : class
        where TImplementation : class, TService
    {
        _cachedInstances[typeof(TService)] = instance;
        _cachedInstances[typeof(TImplementation)] = instance;
        // Externally-owned instances use AddSingleton(object) so MS DI does not dispose them when ActAsync's scope exits.
        Services.AddSingleton<TService>(instance);
        Services.AddSingleton<TImplementation>(instance);
    }

    public void Register<TImplementation>(TImplementation instance) where TImplementation : class
    {
        _cachedInstances[typeof(TImplementation)] = instance;
        Services.AddSingleton(instance);
    }

    public async Task ActAsync(Func<IServiceProvider, Task> action)
    {
        await using var scope = GetServiceProvider().CreateAsyncScope();
        await action(scope.ServiceProvider);
    }

    public async Task<TResult> ActAsync<TResult>(Func<IServiceProvider, Task<TResult>> action)
    {
        await using var scope = GetServiceProvider().CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public async Task AssertAsync(Func<IServiceProvider, Task> assertion)
    {
        await using var scope = GetServiceProvider().CreateAsyncScope();
        await assertion(scope.ServiceProvider);
    }

    public void Assert(Action<IServiceProvider> assertion)
    {
        using var scope = GetServiceProvider().CreateScope();
        assertion(scope.ServiceProvider);
    }

    private T GetOrCreateInstance<T>() where T : class
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var type = typeof(T);
        if (_cachedInstances.TryGetValue(type, out var instance))
        {
            return (T)instance;
        }

        if (_instanceFactories.TryGetValue(type, out var factory))
        {
            var created = factory();
            _cachedInstances[type] = created;
            return (T)created;
        }

        throw new InvalidOperationException($"No factory registered for {type.Name}.");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _serviceProvider?.Dispose();
        _workspace.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync();
        }

        _workspace.Dispose();
    }
}
