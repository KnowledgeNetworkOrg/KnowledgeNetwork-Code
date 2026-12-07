using System.Reflection;
using KnowledgeNetworkCode.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

/// <summary>
/// The list of moments a status mapping holds, and the places that must agree about it.
/// </summary>
/// <remarks>
/// Adding a moment once meant editing this type's property, <c>All()</c>, <c>Clean()</c>, the
/// reporter's switch, the settings page and the store's read and write — and nothing failed when one
/// was missed, which is how a column somebody could choose came to be silently unkeepable. The store
/// now cleans through <c>Clean()</c> in both directions, and <see cref="SettingsStoreTests"/> drives
/// its round-trip off this type's own properties, so a moment added here arrives in that test set and
/// fails if it is dropped. This test holds the other pairing: a moment added to the properties cannot
/// be left out of <c>All()</c>, which is what the page and the validation read.
/// </remarks>
public sealed class StatusMappingOptionsTests
{
    [Fact]
    public void All_EveryColumn_IsNamed()
    {
        var properties = typeof(StatusMappingOptions)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.PropertyType == typeof(string))
            .Select(property => property.Name)
            .OrderBy(name => name);

        var named = new StatusMappingOptions()
            .All()
            .Select(entry => entry.Moment)
            .OrderBy(moment => moment);

        named.ShouldBe(properties);
    }
}
