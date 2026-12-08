using System.Net;
using System.Reflection;
using System.Text.Json;
using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Tests;

/// <summary>
/// P1-11 : la version du produit n'est plus ecrite en dur. Elle vient de Directory.Build.props,
/// est gravee dans les assemblies a la compilation et relue a l'execution par l'API (/health) et
/// par le client WPF (StationIdentity, qui passe par le meme ProductVersion).
/// </summary>
public sealed class ProductVersionTests : IClassFixture<RaqmiApiFactory>
{
    private readonly RaqmiApiFactory _factory;

    public ProductVersionTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Health_exposes_the_version_compiled_into_the_api_assembly()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var exposed = body.RootElement.GetProperty("version").GetString();

        var informational = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        Assert.False(string.IsNullOrWhiteSpace(informational));
        Assert.Equal(ProductVersion.Parse(informational).Version, exposed);

        // La version de l'API est celle de toute la solution : la suite de tests, compilee depuis
        // le meme Directory.Build.props, porte le meme numero.
        Assert.Equal(ProductVersion.Of(typeof(ProductVersionTests).Assembly).Version, exposed);
        Assert.Equal(ProductVersion.Current.Version, exposed);

        // Une version SemVer, sans la metadonnee de build collee a la version.
        Assert.DoesNotContain("+", exposed, StringComparison.Ordinal);
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", exposed);
    }

    [Fact]
    public async Task Health_exposes_the_short_commit_when_the_build_knew_it()
    {
        using var client = _factory.CreateClient();

        using var body = JsonDocument.Parse(await client.GetStringAsync("/health"));
        var commit = body.RootElement.GetProperty("commit");

        var expected = ProductVersion.Of(typeof(Program).Assembly).ShortCommit;

        if (expected is null)
        {
            Assert.Equal(JsonValueKind.Null, commit.ValueKind);
        }
        else
        {
            Assert.Equal(expected, commit.GetString());
            Assert.True(expected.Length <= ProductVersion.ShortCommitLength);
        }
    }

    [Theory]
    [InlineData("1.2.3-alpha+0123456789abcdef0123", "1.2.3-alpha", "0123456789abcdef0123", "0123456789ab")]
    [InlineData("1.2.3", "1.2.3", null, null)]
    [InlineData("2.0.0-rc.1+abc", "2.0.0-rc.1", "abc", "abc")]
    [InlineData("1.0.0+", "1.0.0", null, null)]
    public void Parse_splits_the_version_from_the_build_metadata(
        string informational,
        string version,
        string? commit,
        string? shortCommit)
    {
        var parsed = ProductVersion.Parse(informational);

        Assert.Equal(version, parsed.Version);
        Assert.Equal(commit, parsed.Commit);
        Assert.Equal(shortCommit, parsed.ShortCommit);
    }

    [Fact]
    public void Parse_falls_back_on_the_assembly_version_then_on_unknown()
    {
        Assert.Equal("1.0.0.0", ProductVersion.Parse(null, "1.0.0.0").Version);
        Assert.Equal(ProductVersion.UnknownVersion, ProductVersion.Parse("  ", null).Version);
    }

    [Fact]
    public void Display_appends_the_short_commit_only_when_known()
    {
        Assert.Equal("1.2.3 (0123456789ab)", ProductVersion.Parse("1.2.3+0123456789abcdef").Display);
        Assert.Equal("1.2.3", ProductVersion.Parse("1.2.3").Display);
    }

    [Theory]
    [InlineData("1.0.0-alpha", "1.0.0-alpha+abc", true)]
    [InlineData("1.0.0-alpha", "1.0.0-ALPHA", true)]
    [InlineData("1.0.0-alpha", "1.0.1", false)]
    [InlineData("1.0.0", "1.0.0-alpha", false)]
    [InlineData(null, "1.0.0", true)]
    [InlineData("inconnue", "1.0.0", true)]
    public void Is_same_release_compares_versions_without_build_metadata(string? left, string? right, bool expected)
    {
        Assert.Equal(expected, ProductVersion.IsSameRelease(left, right));
    }
}
