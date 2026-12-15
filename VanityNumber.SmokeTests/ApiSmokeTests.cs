using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace VanityNumber.SmokeTests;

/// <summary>
/// Boots the real API host in-process (full DI, middleware and routing) and hits its endpoints,
/// so a framework upgrade that breaks startup or the request pipeline fails the build.
/// </summary>
public class ApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ApiSmokeTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Dictionaries_ReturnsAllDictionariesWithWords()
    {
        var response = await _client.GetAsync("/api/VanityNumber/dictionaries");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var dictionaries = json.RootElement.EnumerateArray().ToList();
        Assert.Equal(3, dictionaries.Count);
        Assert.All(dictionaries, d => Assert.True(d.GetProperty("wordCount").GetInt32() > 0));
    }

    [Fact]
    public async Task Convert_ReturnsMatches()
    {
        var response = await _client.GetAsync("/api/VanityNumber/convert/2255?dictionaries=English");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotEqual(0, json.RootElement.GetProperty("matches").GetArrayLength());
    }

    [Fact]
    public async Task OpenApiDocument_IsServed()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/api/VanityNumber/dictionaries", await response.Content.ReadAsStringAsync());
    }
}
