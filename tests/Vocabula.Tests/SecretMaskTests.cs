using Vocabula.Core;

namespace Vocabula.Tests;

/// <summary>A saved key as Settings shows it in its field (#51).</summary>
public sealed class SecretMaskTests
{
    [Fact]
    public void A_long_key_shows_its_first_three_and_last_four_characters() =>
        Assert.Equal("sk-…X9aQ", SecretStore.Mask("sk-proj-abcdefghijklmnopX9aQ"));

    [Fact]
    public void A_short_value_shows_dots_only() =>
        Assert.Equal("••••••••", SecretStore.Mask("short-secret"));

    [Fact]
    public void No_value_shows_nothing()
    {
        Assert.Equal("", SecretStore.Mask(null));
        Assert.Equal("", SecretStore.Mask(""));
    }
}
