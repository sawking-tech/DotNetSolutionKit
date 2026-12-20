using Microsoft.Graph;
using Microsoft.Kiota.Abstractions;
using Moq;
using NamespaceRoot.ProductName.Capabilities.Messaging.Notifications.Factories;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.Notifications.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal class GraphClientFactoryTests
{
    private static NotificationEmailSettings CreateSettings() => new()
    {
        Provider = EmailProviderType.GraphApi,
        GraphApi = new GraphApiSettings
        {
            TenantId = "tenant",
            ClientId = "client",
            ClientSecret = "test-do-not-use",
            SenderEmail = "sender@example.com",
        },
    };

    [Test(Description = "GraphClientFactory lazily creates one GraphServiceClient, reuses it across calls, and disposes it on Dispose")]
    public void Should_ReuseSingleClient_AndDisposeIt()
    {
        var created = 0;
        var factory = new Factories.GraphClientFactory(CreateSettings(), _ =>
        {
            Interlocked.Increment(ref created);
            var adapter = new Mock<IRequestAdapter>();
            return new GraphServiceClient(adapter.Object);
        });

        created.ShouldBe(0);

        var first = factory.Create();
        var second = factory.Create();

        first.ShouldNotBeNull();
        second.ShouldNotBeNull();
        created.ShouldBe(1);

        factory.Dispose();
        factory.Dispose();

        Should.Throw<ObjectDisposedException>(() => factory.Create());
    }
}
