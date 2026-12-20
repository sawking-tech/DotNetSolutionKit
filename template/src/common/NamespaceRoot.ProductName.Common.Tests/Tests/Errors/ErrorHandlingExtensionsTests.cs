using System.Text.Json;
using NamespaceRoot.ProductName.Common.Web.Errors;

namespace NamespaceRoot.ProductName.Common.Tests.Tests.Errors;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal class ErrorHandlingExtensionsTests
{
    private static IEnumerable<TestCaseData> RenameCases()
    {
        yield return new TestCaseData(
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["Name"] = ["Required"],
                ["name"] = ["Too short"],
            },
            JsonNamingPolicy.CamelCase,
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["name"] = ["Required", "Too short"],
            }).SetName("Colliding keys merge instead of throwing ArgumentException");

        yield return new TestCaseData(
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["Items[0].Price"] = ["Must be positive"],
                ["items[0].price"] = ["Required"],
                ["Email"] = ["Invalid"],
            },
            JsonNamingPolicy.CamelCase,
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["items[0].price"] = ["Must be positive", "Required"],
                ["email"] = ["Invalid"],
            }).SetName("Nested colliding paths merge while preserving indices and distinct keys");

        yield return new TestCaseData(
            new Dictionary<string, string[]>(StringComparer.Ordinal),
            JsonNamingPolicy.CamelCase,
            new Dictionary<string, string[]>(StringComparer.Ordinal))
            .SetName("Empty dictionary remains empty");

        yield return new TestCaseData(
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["Name"] = ["Required"],
            },
            null,
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["Name"] = ["Required"],
            }).SetName("Null naming policy leaves keys unchanged");
    }

    [TestCaseSource(nameof(RenameCases))]
    public void RenameFields_handles_collisions_and_preserves_messages(
        IDictionary<string, string[]> errors,
        JsonNamingPolicy? naming,
        IDictionary<string, string[]> expected)
    {
        ErrorHandlingExtensions.RenameFields(errors, naming);

        errors.Keys.OrderBy(k => k, StringComparer.Ordinal)
            .ShouldBe(expected.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (key, messages) in expected)
            errors[key].ShouldBe(messages);
    }
}
