using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Jira.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Jira.HttpClients;

public sealed class JiraOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration configuration) : IJiraOpenApiHttpClient
{
    private volatile Uri? _validatedAddress;
    private string? _httpClientCacheKey;

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        string? configuredUrl = configuration["Jira:ClientBaseUrl"];
        Uri? baseAddress = _validatedAddress;
        if (baseAddress is null || !string.Equals(baseAddress.OriginalString, configuredUrl, StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(configuredUrl, UriKind.Absolute, out baseAddress) ||
                baseAddress.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(baseAddress.UserInfo) ||
                !string.IsNullOrEmpty(baseAddress.Query) || !string.IsNullOrEmpty(baseAddress.Fragment))
                throw new InvalidOperationException("Jira:ClientBaseUrl must be an absolute HTTPS API base URL without credentials, query, or fragment.");

            _validatedAddress = baseAddress;
        }

        return httpClientCache.Get(Volatile.Read(ref _httpClientCacheKey) ?? InitializeCacheKey(), baseAddress, static address => new HttpClientOptions
        {
            BaseAddress = NormalizeAddress(address),
            DefaultRequestHeaders = new Dictionary<string, string> { ["Accept"] = "application/json" }
        }, cancellationToken);
    }

    private static Uri NormalizeAddress(Uri address)
    {
        string url = address.AbsoluteUri;
        if (!url.EndsWith('/'))
            return new Uri(url + "/");

        if (url[^2] == '/')
            return new Uri(string.Concat(url.AsSpan().TrimEnd('/'), "/"));

        return address.OriginalString == url ? address : new Uri(url);
    }

    private string InitializeCacheKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        string key = System.Buffers.Text.Base64Url.EncodeToString(bytes);
        return Interlocked.CompareExchange(ref _httpClientCacheKey, key, null) ?? key;
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _httpClientCacheKey) is { } key)
            httpClientCache.RemoveSync(key);
    }

    public ValueTask DisposeAsync()
    {
        return Volatile.Read(ref _httpClientCacheKey) is { } key ? httpClientCache.Remove(key) : default;
    }
}
