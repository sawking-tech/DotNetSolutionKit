using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NamespaceRoot.ProductName.Common.Exceptions;

namespace NamespaceRoot.ProductName.Capabilities.Security.CredentialStore;

/// <summary>
/// Makes the configuration store one more configuration source, so nothing downstream knows a value came from it.
/// </summary>
/// <remarks>
/// Values are read from the shared folder first and the service's own folder second, so a service can
/// override a shared value. A key name maps to a configuration path by the usual convention -
/// <c>ConnectionStrings__DefaultConnection</c> becomes <c>ConnectionStrings:DefaultConnection</c> -
/// which is the same spelling environment variables already use.
/// </remarks>
public sealed class ConfigurationStoreProvider : ConfigurationProvider, IDisposable
{
    /// <summary>
    /// When and why the last reload could not read the store; the service keeps the values it had.
    /// </summary>
    public const string ReloadErrorKey = "Secrets:ReloadError";

    private static readonly string[] StatusKeys = [ReloadErrorKey];

    private readonly ConfigurationStoreOptions _options;
    private readonly IConfigurationStore _store;
    private readonly ILogger<ConfigurationStoreProvider>? _logger;
    private Timer? _reloadTimer;
    private int _reloading;
    private int _disposed;

    public ConfigurationStoreProvider(
        ConfigurationStoreOptions options,
        IConfigurationStore store,
        ILogger<ConfigurationStoreProvider>? logger = null)
    {
        _options = options;
        _store = store;
        _logger = logger;
    }

    public override void Load()
    {
        // Configuration is built synchronously, before the host exists. Blocking here is deliberate: a
        // service must not reach its first request before it knows whether it has its secrets.
        LoadAsync().GetAwaiter().GetResult();
        StartReloading();
    }

    /// <summary>
    /// Reads the store every <see cref="ConfigurationStoreOptions.ReloadSeconds"/>, so a value changed there reaches
    /// the running service: whatever reads it through <c>IOptionsMonitor</c> or <c>IReloadable</c> sees the
    /// new value, and what was built from it at startup keeps the old one until a restart.
    /// </summary>
    private void StartReloading()
    {
        if (_reloadTimer is not null || !_options.IsConfigured || _options.ReloadSeconds <= 0)
            return;

        var period = TimeSpan.FromSeconds(_options.ReloadSeconds);
        _reloadTimer = new Timer(_ => _ = ReloadFromTimerAsync(), null, period, period);
    }

    internal async Task ReloadFromTimerAsync()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        try
        {
            await ReloadAsync();
        }
        catch (Exception ex) when (Volatile.Read(ref _disposed) != 0 && ex is ObjectDisposedException or OperationCanceledException)
        {
            // Shutdown raced with an in-flight reload; ignore expected teardown faults.
        }
        catch (Exception ex)
        {
            ReportError("Configuration store reload failed unexpectedly.", ex);
        }
    }

    /// <summary>
    /// One reload: new values replace the old and raise the change token; a store that does not answer
    /// leaves the values as they are and says so in <see cref="ReloadErrorKey"/>.
    /// </summary>
    internal async Task ReloadAsync()
    {
        // A slow store must not stack reloads on top of each other.
        if (Interlocked.Exchange(ref _reloading, 1) == 1)
            return;

        try
        {
            Dictionary<string, string?> loaded;
            try
            {
                loaded = await ReadStoreAsync();
            }
            catch (ConfigurationException exception)
            {
                Data = new Dictionary<string, string?>(Data, StringComparer.OrdinalIgnoreCase)
                {
                    [ReloadErrorKey] = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC: {exception.Message}",
                };
                return;
            }

            var changed = !SameValues(loaded, Data);
            Data = loaded;
            if (changed)
                RaiseReload();
        }
        finally
        {
            Volatile.Write(ref _reloading, 0);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        var timer = Interlocked.Exchange(ref _reloadTimer, null);
        timer?.Dispose();
        (_store as IDisposable)?.Dispose();
    }

    // A listener that throws, such as options whose new value fails validation, must not stop the reloads
    // that come after: the values are already in, and the next change raises the token again.
    private void RaiseReload()
    {
        try
        {
            OnReload();
        }
        catch (Exception ex)
        {
            ReportError("Configuration store reload callback failed.", ex);
        }
    }

    private void ReportError(string message, Exception ex)
    {
        if (_logger is not null)
        {
            _logger.LogError(ex, "{Message}", message);
        }
        else
        {
            Console.Error.WriteLine($"{message} {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool SameValues(IDictionary<string, string?> next, IDictionary<string, string?> current)
    {
        var values = current.Where(pair => !StatusKeys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        var nextValues = next.Where(pair => !StatusKeys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        return values.Count == nextValues.Count
               && nextValues.All(pair => current.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    private async Task LoadAsync()
    {
        if (!_options.IsConfigured)
        {
            if (!_options.Optional)
            {
                throw new ConfigurationException(
                    "The configuration store is not configured: project, environment and machine identity are all required.");
            }

            // Nothing configured and explicitly optional - a local run reading its values from files.
            return;
        }

        Dictionary<string, string?> loaded;
        try
        {
            loaded = await ReadStoreAsync();
        }
        catch (ConfigurationException)
        {
            // The store was configured but could not be read. The values live there and in the memory of a
            // running service, nowhere else, so a service that starts now has none: running without the store
            // is allowed only where the service was told it may.
            if (_options.Optional)
                return;

            throw;
        }

        Data = loaded;
    }

    private async Task<Dictionary<string, string?>> ReadStoreAsync()
    {
        var loaded = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in PathsToRead())
        {
            foreach (var (key, value) in await _store.ReadAsync(path))
            {
                loaded[ToConfigurationKey(key)] = value;
            }
        }

        return loaded;
    }

    private IEnumerable<string> PathsToRead()
    {
        if (!string.IsNullOrWhiteSpace(_options.SharedPath))
        {
            yield return _options.SharedPath;
        }

        // Read last so it wins: the service's own value overrides the shared one of the same name.
        if (!string.IsNullOrWhiteSpace(_options.ServicePath)
            && !string.Equals(_options.ServicePath, _options.SharedPath, StringComparison.OrdinalIgnoreCase))
        {
            yield return _options.ServicePath;
        }
    }

    /// <summary>
    /// A key name uses a double underscore where a configuration path uses a colon, because a colon is
    /// not allowed in a key name - the same convention environment variables follow.
    /// </summary>
    internal static string ToConfigurationKey(string keyName) =>
        keyName.Replace("__", ConfigurationPath.KeyDelimiter, StringComparison.Ordinal);
}

/// <summary>
/// The source that produces <see cref="ConfigurationStoreProvider"/>.
/// </summary>
public sealed class ConfigurationStoreSource : IConfigurationSource
{
    private readonly ConfigurationStoreOptions _options;
    private readonly Func<IConfigurationStore> _storeFactory;

    public ConfigurationStoreSource(ConfigurationStoreOptions options, Func<IConfigurationStore> storeFactory)
    {
        _options = options;
        _storeFactory = storeFactory;
    }

    public IConfigurationProvider Build(IConfigurationBuilder builder) =>
        new ConfigurationStoreProvider(_options, _storeFactory());
}
