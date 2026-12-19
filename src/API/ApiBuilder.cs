// Copyright (c) Martin Costello, 2016. All rights reserved.
// Licensed under the MIT license. See the LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Net.Mime;
using MartinCostello.Api.Extensions;
using MartinCostello.Api.Middleware;
using MartinCostello.Api.Options;
using MartinCostello.Api.Slices;
using Microsoft.AspNetCore.CookiePolicy;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MartinCostello.Api;

/// <summary>
/// A class that builds and configures the API.
/// </summary>
public static class ApiBuilder
{
    /// <summary>
    /// The name of the output cache policy to use for HTML pages.
    /// </summary>
    private const string PagesCachePolicy = "Pages";

    /// <summary>
    /// Configures the specified <see cref="WebApplicationBuilder"/> and returns the created <see cref="WebApplication"/>.
    /// </summary>
    /// <param name="builder">The <see cref="WebApplicationBuilder"/> to use.</param>
    /// <returns>
    /// The built <see cref="WebApplication"/>.
    /// </returns>
    public static WebApplication Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddOptions();
        builder.Services.Configure<SiteOptions>(builder.Configuration.GetSection("Site"));

        builder.AddTelemetry();

        builder.Services.AddAntiforgery((options) =>
        {
            options.Cookie.HttpOnly = true;
            options.Cookie.Name = "_anti-forgery";
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.FormFieldName = "_anti-forgery";
            options.HeaderName = "x-anti-forgery";
        });

        builder.Services.AddCors();
        builder.Services.Configure<CorsOptions>((corsOptions) =>
        {
            var siteOptions = new SiteOptions();
            builder.Configuration.Bind("Site", siteOptions);

            corsOptions.AddPolicy(
                "DefaultCorsPolicy",
                (policy) =>
                {
                    policy.WithExposedHeaders(siteOptions.Api?.Cors?.ExposedHeaders ?? [])
                          .WithHeaders(siteOptions.Api?.Cors?.Headers ?? [])
                          .WithMethods(siteOptions.Api?.Cors?.Methods ?? []);

                    if (siteOptions.Api?.Cors?.AllowAnyOrigin is true)
                    {
                        policy.AllowAnyOrigin();
                    }
                    else
                    {
                        policy.WithOrigins(siteOptions.Api?.Cors?.Origins ?? []);
                    }
                });
        });

        builder.Services.AddGrpc();

        builder.Services.Configure<BrotliCompressionProviderOptions>((p) => p.Level = CompressionLevel.Fastest);
        builder.Services.Configure<GzipCompressionProviderOptions>((p) => p.Level = CompressionLevel.Fastest);
        builder.Services.Configure<ZstandardCompressionOptions>((p) => p.Quality = 1);

        builder.Services.ConfigureHttpJsonOptions((options) =>
        {
            options.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
            options.SerializerOptions.PropertyNameCaseInsensitive = false;
            options.SerializerOptions.WriteIndented = true;
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, ApplicationJsonSerializerContext.Default);
        });

        builder.Services.AddResponseCompression((options) =>
        {
            options.Providers.Add<ZstandardCompressionProvider>();
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
        });

        builder.Services.Configure<RouteOptions>((options) =>
        {
            options.AppendTrailingSlash = true;
            options.LowercaseUrls = true;
        });

        builder.Services.Configure<StaticFileOptions>((options) =>
        {
            var provider = new FileExtensionContentTypeProvider();
            provider.Mappings[".webmanifest"] = "application/manifest+json";

            options.ContentTypeProvider = provider;
            options.DefaultContentType = MediaTypeNames.Application.Json;

            const string DefaultCacheControl = "max-age=604800";
            const string LongCacheControl = "max-age=31536000";

            bool isProduction = builder.Environment.IsProduction();

            options.OnPrepareResponse = (context) =>
            {
                string cacheControl = DefaultCacheControl;

                if (isProduction && context.File.Exists)
                {
                    var extension = Path.GetExtension(context.File.Name.AsSpan());

                    // These files are served with a content hash in the URL so can be cached for longer
                    bool isScriptOrStyle =
                        extension.Equals(".css", StringComparison.OrdinalIgnoreCase) ||
                        extension.Equals(".js", StringComparison.OrdinalIgnoreCase);

                    if (isScriptOrStyle)
                    {
                        cacheControl = LongCacheControl;
                    }
                }

                context.Context.Response.Headers.CacheControl = cacheControl;
            };
        });

        if (!builder.Environment.IsDevelopment())
        {
            builder.Services.AddHsts((options) =>
            {
                options.MaxAge = TimeSpan.FromDays(365);
                options.IncludeSubDomains = false;
                options.Preload = false;
            });
        }

        builder.Services.AddHttpClient();
        builder.Services.AddHttpClient(GitHubModule.HttpClientName, (client) =>
        {
            client.BaseAddress = new("https://github.com");
            client.DefaultRequestHeaders.Accept.Add(new("application/json"));
        });

        builder.Services.AddOpenApiDocumentation();
        builder.Services.AddOutputCache((options) =>
        {
            options.AddPolicy(PagesCachePolicy, (policy) => policy.SetVaryByQuery([]));
        });

        builder.Services.TryAddSingleton(TimeProvider.System);

        // Workaround for https://github.com/dotnet/extensions/issues/5962
        if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
        {
            builder.Services.AddResourceMonitoring();
        }

        builder.WebHost.CaptureStartupErrors(true);
        builder.WebHost.ConfigureKestrel((options) =>
        {
            options.AddServerHeader = false;

            if (builder.Configuration["ASPNETCORE_HTTP_PORTS"] is { Length: > 0 } httpPort &&
                int.TryParse(httpPort, CultureInfo.InvariantCulture, out int port))
            {
                options.ListenAnyIP(port);
            }

            if (builder.Configuration["HTTP20_ONLY_PORT"] is { Length: > 0 } http20Port &&
                int.TryParse(http20Port, CultureInfo.InvariantCulture, out port))
            {
                options.ListenAnyIP(port, (p) => p.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http2);
            }
        });

        if (builder.Configuration["Sentry:Dsn"] is { Length: > 0 } dsn)
        {
            builder.WebHost.UseSentry((options) =>
            {
                options.DisableSentryHttpMessageHandler = true;
                options.Dsn = dsn;
            });
        }

        var app = builder.Build();

        if (ApplicationTelemetry.IsPyroscopeConfigured())
        {
            app.UseMiddleware<PyroscopeK6Middleware>();
        }

        app.UseMiddleware<CustomHttpHeadersMiddleware>();

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/error");
        }

        app.UseStatusCodePagesWithReExecute("/error", "?id={0}");

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();

            if (!string.Equals(app.Configuration["ForwardedHeaders_Enabled"], bool.TrueString, StringComparison.OrdinalIgnoreCase))
            {
                app.UseHttpsRedirection();
            }
        }

        app.UseResponseCompression();

        app.UseCors();
        app.UseOutputCache();

        app.MapOpenApi().CacheOutput();
        app.MapOpenApi("/openapi/{documentName}.yaml").CacheOutput();

        app.UseStaticFiles();

        app.UseCookiePolicy(new()
        {
            HttpOnly = HttpOnlyPolicy.Always,
            Secure = app.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always,
        });

        app.MapApiEndpoints();
        app.MapGitHubEndpoints();
        app.MapGrpcService<TimeGrpcService>();

        string[] methods = [HttpMethod.Get.Method, HttpMethod.Head.Method];

        app.MapMethods("/", methods, () => Results.RazorSlice<Home>())
           .CacheOutput(PagesCachePolicy)
           .ExcludeFromDescription();

        app.MapMethods("/docs", methods, () => Results.RazorSlice<Docs>())
           .CacheOutput(PagesCachePolicy)
           .ExcludeFromDescription();

        app.MapMethods("/error", methods, (int? id) =>
        {
            int statusCode = StatusCodes.Status500InternalServerError;

            if (id is { } status &&
                status >= 400 && status < 599)
            {
                statusCode = status;
            }

            return Results.RazorSlice<Error>(statusCode);
        }).ExcludeFromDescription();

        return app;
    }
}
