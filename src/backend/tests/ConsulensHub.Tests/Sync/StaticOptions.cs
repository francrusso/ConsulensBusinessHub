using Microsoft.Extensions.Options;

namespace ConsulensHub.Tests;

/// <summary>Fixed options for services built by hand in the tests.</summary>
public sealed class StaticOptions<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;
    public T Get(string? name) => value;
    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
