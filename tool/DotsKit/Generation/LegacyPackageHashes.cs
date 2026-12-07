namespace DotsKit.Generation;

// DANGER ZONE - frozen data, do not edit casually.
//
// Every value below is a fact about a package nuget.org published before 3.0. Together they close the 2.x line: a
// version not named here is refused, so nothing published after 3.0 can be passed off as a release of that line.
// A change to any line needs a reason written in the pull request - which package, why its bytes changed, and where
// the new hash came from - because a wrong hash here either blocks a clean release or admits a poisoned one, and both
// are silent. The chance that this file changes in normal work is close to zero: the table is taken once, from what
// nuget.org served when 3.0 was made, and it does not grow.

/// <summary>
/// ADR-011, section 2, frozen data. The packages published before 3.0 carry no hash on their release, so their SHA-256 is
/// kept here once. The values are <c>const</c>, so the compiler writes them into the binary as literals: there is no file
/// to swap at run time and no collection to edit - a different table means a different build, and a different build
/// means a commit. <see cref="Of"/> is a switch over those constants, so the lookup costs a table jump.
/// </summary>
internal static class LegacyPackageHashes
{
    public const string V2_0_0 = "4f6746ee19f004eb8f27751f69d9fa9167994cbbe8b6322972be44f22a5403cf";
    public const string V2_1_0 = "7444da8a8be4f4f4d57818cae907272b0388a161bbb729275626dc90fd8ba2ef";
    public const string V2_1_1 = "f1c4ba6c92d65552c02874da73550363c13da728ef2151a1de4b1ee4c514551c";
    public const string V2_1_2 = "6058b3ce8ce5170c32a978225bf597a1404151b03b729846e7c9e3c1331eee19";
    public const string V2_1_3 = "9e6192a70c32cc3aa2a6b91b9deaa9b4bb53713d6bc8d36af36be17dc46112f5";
    public const string V2_2_0 = "df3a3945314e70a3cc6dd767460a89d99da479cdaea1e82f4d544c661c0ad963";
    public const string V2_3_0 = "6cd44d5dc333201ddb62f204c98597189439a99a1a7ceff3be54015c28cfd05b";
    public const string V2_4_0 = "6813a731e35cdb4d87e4ef994852fdbd0c0fdb33c2bd7f56c5fdd75b84a5e8db";
    public const string V2_5_0 = "31488aa6dac64f6d5b8550499391653441936dcc5e841078c9e1fd7df56b010a";
    public const string V2_6_0 = "841b26a25d34a4b9babdef7adc44a158384e904b1fbbbbb2363e5cbd5f7c14cc";
    public const string V2_6_1 = "9372c067c0eb9e1e8f576c03770180ddaee4b0a491e025a8bb6463ed70a3e8fc";
    public const string V2_6_2 = "4482c07e365cf851a06a4f4d42bbe6d99df1ef61242177f8ca20ac3e86492564";
    public const string V2_7_0 = "a5f70238ddf2153bc8d4d81654a8668e4e2d95c96a61b49a3c3b8eb5c25da290";
    public const string V2_8_0 = "d51b0fd90d2f49fea54c87edbd514b632ef3a2359ccef8cdf990764cc018de05";
    public const string V2_8_1 = "9e21c2a30aa990618c923b0b93a297010b8db261d0601631527d1eb86caf83c9";
    public const string V2_9_0 = "2cb9d1ba9403b79e51b48339da9161758ff7a578ebd821a88e639c1eb6879bc7";
    public const string V2_9_1 = "cf9bed90e70e2fe908e8cdbd47de68ce9dbc8b80f83416d70e39afec8afbca64";
    public const string V2_9_2 = "23436959e18d4f27eae6d1104272f10a5ccbcdc4e5ce92f55836f6ec777fd24e";

    /// <summary>The SHA-256 frozen for <paramref name="version"/>, or null when the table has none.</summary>
    public static string? Of(string version) => version switch
    {
        "2.0.0" => V2_0_0,
        "2.1.0" => V2_1_0,
        "2.1.1" => V2_1_1,
        "2.1.2" => V2_1_2,
        "2.1.3" => V2_1_3,
        "2.2.0" => V2_2_0,
        "2.3.0" => V2_3_0,
        "2.4.0" => V2_4_0,
        "2.5.0" => V2_5_0,
        "2.6.0" => V2_6_0,
        "2.6.1" => V2_6_1,
        "2.6.2" => V2_6_2,
        "2.7.0" => V2_7_0,
        "2.8.0" => V2_8_0,
        "2.8.1" => V2_8_1,
        "2.9.0" => V2_9_0,
        "2.9.1" => V2_9_1,
        "2.9.2" => V2_9_2,
        _ => null,
    };

    /// <summary>Every version the table names, in order: a test holds this list and the switch to the same set.</summary>
    public static IReadOnlyList<string> Versions { get; } =
    [
        "2.0.0", "2.1.0", "2.1.1", "2.1.2", "2.1.3", "2.2.0", "2.3.0", "2.4.0", "2.5.0",
        "2.6.0", "2.6.1", "2.6.2", "2.7.0", "2.8.0", "2.8.1", "2.9.0", "2.9.1", "2.9.2",
    ];
}
