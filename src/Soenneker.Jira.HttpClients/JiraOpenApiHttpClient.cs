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
    private readonly string _httpClientCacheKey = $"{nameof(JiraOpenApiHttpClient)}:{Guid.NewGuid():N}";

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

        return httpClientCache.Get(_httpClientCacheKey, baseAddress, static address => new HttpClientOptions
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

    public void Dispose() => httpClientCache.RemoveSync(_httpClientCacheKey);

    public ValueTask DisposeAsync() => httpClientCache.Remove(_httpClientCacheKey);
}
