using Azure.Identity;
using Microsoft.Graph;
using NamespaceRoot.ProductName.Capabilities.Messaging.Notifications.Adapters;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.Notifications.Factories;

internal interface IGraphClientFactory
{
    IGraphClientAdapter Create();
}

internal sealed class GraphClientFactory : IGraphClientFactory, IDisposable
{
    private readonly INotificationEmailSettings _settings;
    private readonly Func<INotificationGraphApiSettings, GraphServiceClient> _clientFactory;
    private readonly Lock _gate = new();
    private GraphServiceClient? _client;
    private bool _disposed;

    public GraphClientFactory(INotificationEmailSettings settings)
        : this(settings, static graph => new GraphServiceClient(
            new ClientSecretCredential(graph.TenantId, graph.ClientId, graph.ClientSecret)))
    {
    }

    internal GraphClientFactory(
        INotificationEmailSettings settings,
        Func<INotificationGraphApiSettings, GraphServiceClient> clientFactory)
    {
        _settings = settings;
        _clientFactory = clientFactory;
    }

    public IGraphClientAdapter Create()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client is null)
            {
                var graph = _settings.GraphApi ?? throw new InvalidOperationException("GraphApi configuration is missing.");
                _client = _clientFactory(graph);
            }

            return new GraphClientAdapter(_client);
        }
    }

    public void Dispose()
    {
        GraphServiceClient? client;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            client = _client;
            _client = null;
        }

        client?.Dispose();
    }
}
