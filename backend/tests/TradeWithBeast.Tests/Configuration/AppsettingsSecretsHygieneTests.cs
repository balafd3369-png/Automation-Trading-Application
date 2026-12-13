using System.Text.RegularExpressions;

namespace TradeWithBeast.Tests.Configuration;

/// <summary>
/// P0-SEC-002 — tracked appsettings must not contain JWT or other long bearer tokens.
/// </summary>
public sealed class AppsettingsSecretsHygieneTests
{
    private static readonly Regex JwtInJson =
        new(@"""AccessToken""\s*:\s*""eyJ[^""]{20,}""", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [InlineData("appsettings.Production.json")]
    [InlineData("appsettings.Testing.json")]
    [InlineData("appsettings.Development.example.json")]
    public void Appsettings_files_do_not_contain_committed_jwt_access_tokens(string fileName)
    {
        var backendRoot = FindBackendRoot();
        var path = Path.Combine(backendRoot, fileName);
        Assert.True(File.Exists(path), $"Expected appsettings file at {path}");

        var text = File.ReadAllText(path);
        Assert.False(
            JwtInJson.IsMatch(text),
            $"{fileName} must not contain a JWT in AccessToken. Use dotnet user-secrets set \"Dhan:AccessToken\" instead.");
    }

    private static string FindBackendRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}