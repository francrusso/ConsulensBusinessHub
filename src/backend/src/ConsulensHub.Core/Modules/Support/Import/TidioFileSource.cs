namespace ConsulensHub.Core.Modules.Support.Import;

/// <summary>Downloads a file a Tidio chat links to. The caller has already checked the host against <see cref="TidioImportOptions.FileHosts"/>.</summary>
public interface ITidioFileSource
{
    /// <summary>The file content, or null when it is no longer available (404, 403).</summary>
    Task<Stream?> OpenAsync(string url, CancellationToken ct);
}

/// <summary>Plain HTTPS download, without following redirects (they could lead to another host).</summary>
public sealed class HttpTidioFileSource : ITidioFileSource, IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(2) };

    public async Task<Stream?> OpenAsync(string url, CancellationToken ct)
    {
        var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            response.Dispose();
            return null;
        }
        return await response.Content.ReadAsStreamAsync(ct);
    }

    public void Dispose() => _http.Dispose();
}
