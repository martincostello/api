// Copyright (c) Martin Costello, 2016. All rights reserved.
// Licensed under the MIT license. See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MartinCostello.Api.Models;
using MartinCostello.OpenApi;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;

namespace MartinCostello.Api;

/// <summary>
/// A class that configures the API endpoints.
/// </summary>
public static class ApiModule
{
    /// <summary>
    /// The maximum length of the plaintext that can be hashed, in characters.
    /// </summary>
    private const int MaxPlaintextLength = 4096;

    /// <summary>
    /// The maximum size of the request body for a hash request, in bytes.
    /// </summary>
    /// <remarks>
    /// Each character of the plaintext could be JSON-escaped as six bytes
    /// (<c>\uXXXX</c>), plus an allowance for the rest of the JSON document.
    /// </remarks>
    private const int MaxHashRequestLength = (MaxPlaintextLength * 6) + 1024;

    /// <summary>
    /// The maximum length of a machine key, in bytes.
    /// </summary>
    private const int MaxMachineKeyLength = 64;

    /// <summary>
    /// A dictionary containing the key sizes and names of the decryption algorithms for machine keys.
    /// </summary>
    private static readonly Dictionary<string, (int KeyLength, string Name)> DecryptionAlgorithms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["3DES"] = (24, "3DES"),
        ["AES-128"] = (16, "AES"),
        ["AES-192"] = (24, "AES"),
        ["AES-256"] = (SHA256.HashSizeInBytes, "AES"),
        ["DES"] = (32, "DES"),
    };

    /// <summary>
    /// A dictionary containing the key sizes and names of the validation algorithms for machine keys.
    /// </summary>
    private static readonly Dictionary<string, (int KeyLength, string Name)> ValidationAlgorithms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["3DES"] = (24, "3DES"),
        ["AES"] = (32, "AES"),
        ["MD5"] = (MD5.HashSizeInBytes, "MD5"),
        ["HMACSHA256"] = (SHA256.HashSizeInBytes, "HMACSHA256"),
        ["HMACSHA384"] = (SHA384.HashSizeInBytes, "HMACSHA384"),
        ["HMACSHA512"] = (SHA512.HashSizeInBytes, "HMACSHA512"),
        ["SHA1"] = (MaxMachineKeyLength, "SHA1"),
    };

    /// <summary>
    /// Maps the API endpoints.
    /// </summary>
    /// <param name="builder">The <see cref="IEndpointRouteBuilder"/> to use.</param>
    /// <returns>
    /// The <see cref="IEndpointRouteBuilder"/> specified by <paramref name="builder"/>.
    /// </returns>
    public static IEndpointRouteBuilder MapApiEndpoints(this IEndpointRouteBuilder builder)
    {
        var group = builder.MapGroup(string.Empty)
                           .RequireCors("DefaultCorsPolicy")
                           .WithTags("API");

        group.MapGet("/time", GetTime)
             .WithName("Time")
             .WithSummary("Gets the current UTC time.")
             .WithDescription("Gets the current date and time in UTC.")
             .ProducesOpenApiResponse(StatusCodes.Status200OK, "The current UTC date and time.");

        group.MapGet("/tools/guid", GenerateGuid)
             .WithName("Guid")
             .WithSummary("Generates a GUID.")
             .WithDescription("Generates a new GUID in the specified format.")
             .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
             .ProducesOpenApiResponse(StatusCodes.Status200OK, "A GUID was generated successfully.")
             .ProducesOpenApiResponse(StatusCodes.Status400BadRequest, "The specified format is invalid.");

        group.MapPost("/tools/hash", GenerateHash)
             .WithName("Hash")
             .WithMetadata(new RequestSizeLimitMetadata(MaxHashRequestLength))
             .WithSummary("Hashes a string.")
             .WithDescription("Generates a hash of some plaintext for a specified hash algorithm and returns it in the required format.")
             .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
             .ProducesOpenApiResponse(StatusCodes.Status200OK, "The hash was generated successfully.")
             .ProducesOpenApiResponse(StatusCodes.Status400BadRequest, "The specified hash algorithm or output format is invalid.");

        group.MapGet("/tools/machinekey", GenerateMachineKey)
             .WithName("MachineKey")
             .WithSummary("Generates a machine key.")
             .WithDescription("Generates a machine key for a Web.config configuration file for ASP.NET.")
             .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
             .ProducesOpenApiResponse(StatusCodes.Status200OK, "The machine key was generated successfully.")
             .ProducesOpenApiResponse(StatusCodes.Status400BadRequest, "The specified decryption or validation algorithm is invalid.");

        builder.MapGet("/version", static () =>
                {
                    return new JsonObject()
                    {
                        ["applicationVersion"] = GitMetadata.Version,
                        ["frameworkDescription"] = RuntimeInformation.FrameworkDescription,
                        ["operatingSystem"] = new JsonObject()
                        {
                            ["description"] = RuntimeInformation.OSDescription,
                            ["architecture"] = RuntimeInformation.OSArchitecture.ToString(),
                            ["version"] = Environment.OSVersion.VersionString,
                            ["is64Bit"] = Environment.Is64BitOperatingSystem,
                        },
                        ["process"] = new JsonObject()
                        {
                            ["architecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
                            ["is64BitProcess"] = Environment.Is64BitProcess,
                            ["isNativeAoT"] = !RuntimeFeature.IsDynamicCodeSupported,
                            ["isPrivilegedProcess"] = Environment.IsPrivilegedProcess,
                        },
                        ["dotnetVersions"] = new JsonObject()
                        {
                            ["runtime"] = GetVersion<object>(),
                            ["aspNetCore"] = GetVersion<HttpContext>(),
                        },
                    };

                    static string GetVersion<T>()
                        => typeof(T).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
                })
               .WithName("Version")
               .ExcludeFromDescription();

        return builder;
    }

    /// <summary>
    /// Returns a <see cref="string"/> containing a hexadecimal representation of the specified <see cref="ReadOnlySpan{T}"/> of bytes.
    /// </summary>
    /// <param name="bytes">The buffer to generate the hash string for.</param>
    /// <param name="toLower">Whether to return the hash in lowercase.</param>
    /// <returns>
    /// A <see cref="string"/> containing the hexadecimal representation of <paramref name="bytes"/>.
    /// </returns>
    private static string BytesToHexString(ReadOnlySpan<byte> bytes, bool toLower = false)
        => toLower ? Convert.ToHexStringLower(bytes) : Convert.ToHexString(bytes);

    private static Ok<TimeResponse> GetTime(TimeProvider timeProvider)
        => TypedResults.Ok(TimeService.Now(timeProvider));

    private static Results<Ok<GuidResponse>, ValidationProblem> GenerateGuid(
        [Description("The format for which to generate a GUID.")][OpenApiExample("D")] string? format,
        [Description("Whether to return the GUID in uppercase.")] bool? uppercase)
    {
        string guid;

        try
        {
            guid = Guid.NewGuid().ToString(format ?? "D", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return Results.Extensions.InvalidRequest($"The specified format '{format}' is invalid.");
        }

        if (uppercase is true)
        {
            guid = guid.ToUpperOrdinal();
        }

        return TypedResults.Ok(new GuidResponse() { Guid = guid });
    }

    private static Results<Ok<HashResponse>, ValidationProblem> GenerateHash(HashRequest? request)
    {
        if (request == null)
        {
            return Results.Extensions.InvalidRequest("No hash request specified.");
        }

        if (string.IsNullOrWhiteSpace(request.Algorithm))
        {
            return Results.Extensions.InvalidRequest("No hash algorithm name specified.");
        }

        if (string.IsNullOrWhiteSpace(request.Format))
        {
            return Results.Extensions.InvalidRequest("No hash output format specified.");
        }

        bool formatAsBase64;

        if (IsName(request.Format, "BASE64"))
        {
            formatAsBase64 = true;
        }
        else if (IsName(request.Format, "HEXADECIMAL"))
        {
            formatAsBase64 = false;
        }
        else
        {
            return Results.Extensions.InvalidRequest($"The specified hash format '{request.Format}' is invalid.");
        }

        string plaintext = request.Plaintext ?? string.Empty;

        if (plaintext.Length > MaxPlaintextLength)
        {
            return Results.Extensions.InvalidRequest($"The plaintext to hash cannot be more than {MaxPlaintextLength} characters in length.");
        }

        HashAlgorithmName algorithm;

        if (IsName(request.Algorithm, "MD5"))
        {
            algorithm = HashAlgorithmName.MD5;
        }
        else if (IsName(request.Algorithm, "SHA1"))
        {
            algorithm = HashAlgorithmName.SHA1;
        }
        else if (IsName(request.Algorithm, "SHA256"))
        {
            algorithm = HashAlgorithmName.SHA256;
        }
        else if (IsName(request.Algorithm, "SHA384"))
        {
            algorithm = HashAlgorithmName.SHA384;
        }
        else if (IsName(request.Algorithm, "SHA512"))
        {
            algorithm = HashAlgorithmName.SHA512;
        }
        else
        {
            return Results.Extensions.InvalidRequest($"The specified hash algorithm '{request.Algorithm}' is not supported.");
        }

        const int MaxStackLength = 512;

        int maxByteCount = Encoding.UTF8.GetMaxByteCount(plaintext.Length);

        byte[]? rented = null;
        Span<byte> buffer = maxByteCount <= MaxStackLength
            ? stackalloc byte[MaxStackLength]
            : (rented = ArrayPool<byte>.Shared.Rent(maxByteCount));

        try
        {
            int length = Encoding.UTF8.GetBytes(plaintext, buffer);

            Span<byte> hash = stackalloc byte[SHA512.HashSizeInBytes];
            int written = CryptographicOperations.HashData(algorithm, buffer[..length], hash);

            hash = hash[..written];

            var result = new HashResponse()
            {
                Hash = formatAsBase64 ? Convert.ToBase64String(hash) : BytesToHexString(hash, toLower: true),
            };

            return TypedResults.Ok(result);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented, clearArray: true);
            }
        }

        static bool IsName(string value, string name)
            => string.Equals(value, name, StringComparison.OrdinalIgnoreCase);
    }

    private static Results<Ok<MachineKeyResponse>, ValidationProblem> GenerateMachineKey(
        [Description("The name of the decryption algorithm.")][OpenApiExample("AES-256")] string? decryptionAlgorithm,
        [Description("The name of the validation algorithm.")][OpenApiExample("SHA1")] string? validationAlgorithm)
    {
        if (string.IsNullOrEmpty(decryptionAlgorithm) ||
            !DecryptionAlgorithms.TryGetValue(decryptionAlgorithm, out var decryption))
        {
            return Results.Extensions.InvalidRequest($"The specified decryption algorithm '{decryptionAlgorithm}' is invalid.");
        }

        if (string.IsNullOrEmpty(validationAlgorithm) ||
            !ValidationAlgorithms.TryGetValue(validationAlgorithm, out var validation))
        {
            return Results.Extensions.InvalidRequest($"The specified validation algorithm '{validationAlgorithm}' is invalid.");
        }

        Span<byte> keys = stackalloc byte[MaxMachineKeyLength * 2];

        var decryptionKey = keys[..decryption.KeyLength];
        var validationKey = keys.Slice(MaxMachineKeyLength, validation.KeyLength);

        RandomNumberGenerator.Fill(decryptionKey);
        RandomNumberGenerator.Fill(validationKey);

        var result = new MachineKeyResponse()
        {
            DecryptionKey = BytesToHexString(decryptionKey),
            ValidationKey = BytesToHexString(validationKey),
        };

        result.MachineKeyXml =
            $@"<machineKey validationKey=""{result.ValidationKey}"" decryptionKey=""{result.DecryptionKey}"" validation=""{validation.Name}"" decryption=""{decryption.Name}"" />";

        return TypedResults.Ok(result);
    }

    private sealed class RequestSizeLimitMetadata(long maxRequestBodySize) : IRequestSizeLimitMetadata
    {
        public long? MaxRequestBodySize { get; } = maxRequestBodySize;
    }
}
