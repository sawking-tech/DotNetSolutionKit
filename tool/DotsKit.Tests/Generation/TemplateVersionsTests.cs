using DotsKit.Generation;

namespace DotsKit.Tests.Generation;

/// <summary>The Messaging value as each version states it: since 3.0 the value names the transport too.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class TemplateVersionsTests
{
    [TestCase("2.9.1", false)]
    [TestCase("3.0.0", true)]
    [TestCase("3.0.0-rc", true)]
    [TestCase("source", true)]
    public void NamesTransport_TellsTheVersionsThatNameTheTransport(string version, bool names) =>
        TemplateVersions.NamesTransport(version).ShouldBe(names);

    /// <summary>The package the tool installs the template from: the new id since 3.0, the old one before it - the boundary is the major.</summary>
    [TestCase("1.0.0", "SawKing.DotNetSolutionKit")]
    [TestCase("2.9.2", "SawKing.DotNetSolutionKit")]
    [TestCase("3.0.0-rc", "SawKing.DotsKit.Template")]
    [TestCase("3.0.0", "SawKing.DotsKit.Template")]
    public void TheTemplatesPackage_IsNamedByTheVersionsMajor(string version, string package) =>
        TemplateVersions.PackageIdOf(version).ShouldBe(package);

    /// <summary>
    /// The tool takes any earlier version: a 1.0.0 solution goes over as well as a 2.9.2 one. The one-pass
    /// guarantee is about 2.9.x - the version the tests and the release notes prove - not a gate on the rest.
    /// </summary>
    [TestCase("1.0.0", "3.0.0-rc", true)]
    [TestCase("2.0.0", "3.0.0-rc", true)]
    [TestCase("2.8.0", "3.0.0", true)]
    [TestCase("2.9.0", "3.0.0-rc", true)]
    [TestCase("2.9.2", "3.0.0", true)]
    [TestCase("2.9.0", "2.9.2", true)]
    public void ASolutionOfAnyEarlierVersion_IsTaken(string from, string tool, bool allowed) =>
        (TemplateVersions.WhyNotUpgraded(from, tool, onSources: false) is null).ShouldBe(allowed);

    [TestCase("2.9.1", "outbox", null)]
    [TestCase("2.9.1", "rabbitmq:outbox", null)]
    [TestCase("3.0.0", "outbox", "rabbitmq:outbox")]
    [TestCase("3.0.0", "direct", "rabbitmq:direct")]
    [TestCase("3.0.0", "rabbitmq:outbox", null)]
    [TestCase("source", "direct", "rabbitmq:direct")]
    public void WhyNotATransport_RefusesTheDeliveryOfAnOlderRelease(string version, string value, string? transport)
    {
        var why = TemplateVersions.WhyNotATransport(value, version);

        if (transport is null)
        {
            why.ShouldBeNull();
        }
        else
        {
            why.ShouldNotBeNull().ShouldContain($"--Messaging {transport}");
        }
    }

    [TestCase("2.9.1", "outbox", "outbox")]
    [TestCase("2.9.1", "rabbitmq:direct", "direct")]
    [TestCase("3.0.0", "outbox", "rabbitmq:outbox")]
    [TestCase("3.0.0", "rabbitmq:direct", "rabbitmq:direct")]
    [TestCase("source", "outbox", "rabbitmq:outbox")]
    public void TransportValueFor_SpeaksTheWordsOfTheVersion(string version, string value, string expected) =>
        TemplateVersions.TransportValueFor(version, value).ShouldBe(expected);

    [TestCase("3.0.0", "3.0.0-rc.1", true)]
    [TestCase("4.0.0-rc.2", "4.0.0-rc.1", true)]
    [TestCase("4.0.0-rc.10", "4.0.0-rc.2", true)]
    [TestCase("4.0.0-rc.1", "4.0.0", false)]
    [TestCase("4.0.0", "4.0.0", false)]
    public void IsNewer_RespectsSemVerPreReleaseOrdering(string candidate, string current, bool expected) =>
        TemplateVersions.IsNewer(candidate, current).ShouldBe(expected);

    [Test]
    public void WhyNotTarget_AllowsUpgradingFromRcToFinalRelease() =>
        TemplateVersions.WhyNotTarget("4.0.0-rc.1", "4.0.0", "4.0.0", onSources: false).ShouldBeNull();
}
