// Copyright (c) Martin Costello, 2016. All rights reserved.
// Licensed under the MIT license. See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MartinCostello.Api.Integration;

/// <summary>
/// A class containing tests for loading resources in the website.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="ResourceTests"/> class.
/// </remarks>
/// <param name="fixture">The fixture to use.</param>
/// <param name="outputHelper">The test output helper to use.</param>
[Collection<TestServerCollection>]
public class ResourceTests(TestServerFixture fixture, ITestOutputHelper outputHelper) : IntegrationTest(fixture, outputHelper)
{
    [Theory]
    [InlineData("/", MediaTypeNames.Text.Html)]
    [InlineData("/assets/css/main.css", "text/css")]
    [InlineData("/assets/css/main.css.map", MediaTypeNames.Text.Plain)]
    [InlineData("/assets/js/main.js", "text/javascript")]
    [InlineData("/assets/js/main.js.map", MediaTypeNames.Text.Plain)]
    [InlineData("BingSiteAuth.xml", MediaTypeNames.Text.Xml)]
    [InlineData("browserconfig.xml", MediaTypeNames.Text.Xml)]
    [InlineData("/docs", MediaTypeNames.Text.Html)]
    [InlineData("/error.html", MediaTypeNames.Text.Html)]
    [InlineData("/favicon.ico", "image/x-icon")]
    [InlineData("/googled1107923138d0b79.html", MediaTypeNames.Text.Html)]
    [InlineData("/gss.xsl", MediaTypeNames.Text.Xml)]
    [InlineData("/humans.txt", MediaTypeNames.Text.Plain)]
    [InlineData("/keybase.txt", MediaTypeNames.Text.Plain)]
    [InlineData("/openapi/api.json", MediaTypeNames.Application.Json)]
    [InlineData("/openapi/api.yaml", "text/plain+yaml")]
    [InlineData("/robots.txt", MediaTypeNames.Text.Plain)]
    [InlineData("/robots933456.txt", MediaTypeNames.Text.Plain)]
    [InlineData("/sitemap.xml", MediaTypeNames.Text.Xml)]
    [InlineData("/time", MediaTypeNames.Application.Json)]
    [InlineData("/tools/guid", MediaTypeNames.Application.Json)]
    [InlineData("/tools/guid?uppercase=false", MediaTypeNames.Application.Json)]
    [InlineData("/tools/guid?uppercase=true", MediaTypeNames.Application.Json)]
    [InlineData("/tools/machinekey?decryptionAlgorithm=3DES&validationAlgorithm=3DES", MediaTypeNames.Application.Json)]
    [InlineData("/version", MediaTypeNames.Application.Json)]
    public async Task Can_Load_Resource_As_Get(string requestUri, string contentType)
    {
        // Arrange
        using var client = Fixture.CreateClient();

        // Act
        using var response = await client.GetAsync(requestUri, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.ShouldNotBeNull();
        response.Content!.Headers.ContentType?.MediaType?.ShouldBe(contentType);
    }

    [Theory]
    [InlineData("/", MediaTypeNames.Text.Html)]
    public async Task Can_Load_Resource_As_Head(string requestUri, string contentType)
    {
        // Arrange
        using var client = Fixture.CreateClient();
        using var message = new HttpRequestMessage(HttpMethod.Head, requestUri);

        // Act
        using var response = await client.SendAsync(message, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.ShouldNotBeNull();
        response.Content!.Headers.ContentType?.MediaType?.ShouldBe(contentType);
    }

    [Theory]
    [InlineData("GET", "/time")]
    [InlineData("GET", "/tools/guid")]
    [InlineData("POST", "/tools/hash")]
    [InlineData("GET", "/tools/machinekey?decryptionAlgorithm=3DES&validationAlgorithm=3DES")]
    public async Task Can_Load_Resource_With_Cors(string requestMethod, string requestUri)
    {
        // Arrange
        using var client = Fixture.CreateClient();

        client.DefaultRequestHeaders.Add("Access-Control-Request-Method", requestMethod);
        client.DefaultRequestHeaders.Add("Origin", "https://localhost:50001");

        using var message = new HttpRequestMessage(HttpMethod.Options, requestUri);

        // Act
        using var response = await client.SendAsync(message, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.Contains("Access-Control-Allow-Methods").ShouldBeTrue();
        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeTrue();
        response.Headers.Contains("Access-Control-Allow-Headers").ShouldBeTrue();
    }

    [Fact]
    public async Task Response_Headers_Contains_Expected_Headers()
    {
        // Arrange
        string[] expectedHeaders =
        [
            "content-security-policy",
            "Cross-Origin-Embedder-Policy",
            "Cross-Origin-Opener-Policy",
            "Cross-Origin-Resource-Policy",
            "Permissions-Policy",
            "Referrer-Policy",
            "X-Content-Type-Options",
            "X-Download-Options",
            "X-Frame-Options",
            "X-Instance",
            "X-Request-Id",
            "X-Revision",
            "X-XSS-Protection",
        ];

        using var client = Fixture.CreateClient();

        // Act
        using var response = await client.GetAsync("/", CancellationToken);

        // Assert
        foreach (string expected in expectedHeaders)
        {
            response.Headers.Contains(expected).ShouldBeTrue($"The '{expected}' response header was not found.");
        }
    }

    [Theory]
    [InlineData("/foo", HttpStatusCode.NotFound)]
    [InlineData("/error", HttpStatusCode.InternalServerError)]
    [InlineData("/error?id=399", HttpStatusCode.InternalServerError)]
    [InlineData("/error?id=400", HttpStatusCode.BadRequest)]
    [InlineData("/error?id=600", HttpStatusCode.InternalServerError)]
    public async Task Can_Load_Resource(string requestUri, HttpStatusCode expected)
    {
        // Arrange
        using var client = Fixture.CreateClient(new WebApplicationFactoryClientOptions() { AllowAutoRedirect = false });

        // Act
        using var response = await client.GetAsync(requestUri, CancellationToken);

        // Assert
        response.StatusCode.ShouldBe(expected, $"Incorrect status code for {requestUri}");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/docs")]
    public async Task Html_Pages_Are_Cached_Regardless_Of_Query_String(string requestUri)
    {
        // Arrange
        using var client = Fixture.CreateClient();

        // Act
        using var first = await client.GetAsync($"{requestUri}?value={Guid.NewGuid()}", CancellationToken);
        using var second = await client.GetAsync($"{requestUri}?value={Guid.NewGuid()}", CancellationToken);

        // Assert
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);

        second.Headers.Age.ShouldNotBeNull("The response was not served from the output cache.");

        string expected = await first.Content.ReadAsStringAsync(CancellationToken);
        string actual = await second.Content.ReadAsStringAsync(CancellationToken);

        actual.ShouldBe(expected);

        // The headers that are specific to the request should not be cached
        second.Headers.GetValues("X-Request-Id").ShouldNotBe(first.Headers.GetValues("X-Request-Id"));
    }

    [Fact]
    public async Task Version_Returns_Consistent_Json()
    {
        // Arrange
        using var client = Fixture.CreateClient();

        // Act
        string first = await client.GetStringAsync("/version", CancellationToken);
        string second = await client.GetStringAsync("/version", CancellationToken);

        // Assert
        second.ShouldBe(first);

        using var document = System.Text.Json.JsonDocument.Parse(first);

        document.RootElement.GetProperty("applicationVersion").GetString().ShouldNotBeNullOrWhiteSpace();
        document.RootElement.GetProperty("dotnetVersions").GetProperty("runtime").GetString().ShouldNotBeNullOrWhiteSpace();
        document.RootElement.GetProperty("operatingSystem").GetProperty("description").GetString().ShouldNotBeNullOrWhiteSpace();
        document.RootElement.GetProperty("process").GetProperty("isNativeAoT").GetBoolean().ShouldBeFalse();
    }
}
