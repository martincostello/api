// Copyright (c) Martin Costello, 2016. All rights reserved.
// Licensed under the MIT license. See the LICENSE file in the project root for full license information.

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace MartinCostello.Api;

#pragma warning disable CA2234

/// <summary>
/// A class that configures the GitHub endpoints.
/// </summary>
public static class GitHubModule
{
    /// <summary>
    /// The name of the <see cref="HttpClient"/> to use for the GitHub endpoints.
    /// </summary>
    internal const string HttpClientName = "GitHub";

    /// <summary>
    /// Maps the GitHub endpoints.
    /// </summary>
    /// <param name="builder">The <see cref="IEndpointRouteBuilder"/> to use.</param>
    /// <returns>
    /// The <see cref="IEndpointRouteBuilder"/> specified by <paramref name="builder"/>.
    /// </returns>
    public static IEndpointRouteBuilder MapGitHubEndpoints(this IEndpointRouteBuilder builder)
    {
        var group = builder.MapGroup("github")
                           .RequireCors("DefaultCorsPolicy")
                           .ExcludeFromDescription();

        // See https://docs.github.com/apps/oauth-apps/building-oauth-apps/authorizing-oauth-apps#step-1-app-requests-the-device-and-user-verification-codes-from-github
        group.MapPost("login/device/code", static async (
            [FromServices] IHttpClientFactory httpClientFactory,
            [FromQuery(Name = "client_id")] string clientId,
            [FromQuery] string scope,
            CancellationToken cancellationToken) =>
        {
            var parameters = new Dictionary<string, string?>(2)
            {
                ["client_id"] = clientId,
                ["scope"] = scope,
            };

            string requestUri = QueryHelpers.AddQueryString("/login/device/code", parameters);

            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await PostAsync(client, requestUri, cancellationToken);

            var jsonTypeInfo = ApplicationJsonSerializerContext.Default.GitHubDeviceCode;

            var deviceCode = await response.Content.ReadFromJsonAsync(
                jsonTypeInfo,
                cancellationToken);

            return Results.Json(deviceCode, jsonTypeInfo);
        });

        // See https://docs.github.com/apps/oauth-apps/building-oauth-apps/authorizing-oauth-apps#step-3-app-polls-github-to-check-if-the-user-authorized-the-device
        group.MapPost("login/oauth/access_token", static async (
            [FromServices] IHttpClientFactory httpClientFactory,
            [FromQuery(Name = "client_id")] string clientId,
            [FromQuery(Name = "device_code")] string deviceCode,
            [FromQuery(Name = "grant_type")] string grantType,
            CancellationToken cancellationToken) =>
        {
            var parameters = new Dictionary<string, string?>(3)
            {
                ["client_id"] = clientId,
                ["device_code"] = deviceCode,
                ["grant_type"] = grantType,
            };

            string requestUri = QueryHelpers.AddQueryString("/login/oauth/access_token", parameters);

            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await PostAsync(client, requestUri, cancellationToken);

            var jsonTypeInfo = ApplicationJsonSerializerContext.Default.GitHubAccessToken;

            var accessToken = await response.Content.ReadFromJsonAsync(
                jsonTypeInfo,
                cancellationToken);

            return Results.Json(accessToken, jsonTypeInfo);
        });

        return builder;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string requestUri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);

        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        try
        {
            response.EnsureSuccessStatusCode();
            return response;
        }
        catch (Exception)
        {
            response.Dispose();
            throw;
        }
    }
}
