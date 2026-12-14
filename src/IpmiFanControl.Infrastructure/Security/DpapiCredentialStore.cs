using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IpmiFanControl.Core.Abstractions;

namespace IpmiFanControl.Infrastructure.Security;

/// <summary>
/// Stores BMC credentials encrypted with Windows DPAPI under the current user account.
/// Prefer this local store when Windows Credential Manager APIs are unavailable.
/// Secrets are never returned via API responses.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiCredentialStore : ICredentialStore
{
    private readonly string _directory;

    public DpapiCredentialStore(string? rootDirectory = null)
    {
        _directory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IpmiFanControl",
            "credentials");
        Directory.CreateDirectory(_directory);
    }

    public Task SaveAsync(string key, BmcCredentials credentials, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var payload = JsonSerializer.Serialize(new CredPayload(credentials.Username, credentials.Password));
        var bytes = Encoding.UTF8.GetBytes(payload);
        var protectedBytes = ProtectedData.Protect(bytes, optionalEntropy: null, scope: DataProtectionScope.CurrentUser);
        var path = GetPath(key);
        return File.WriteAllBytesAsync(path, protectedBytes, ct);
    }

    public async Task<BmcCredentials?> GetAsync(string key, CancellationToken ct = default)
    {
        var path = GetPath(key);
        if (!File.Exists(path))
        {
            return null;
        }

        var protectedBytes = await File.ReadAllBytesAsync(path, ct);
        var bytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, scope: DataProtectionScope.CurrentUser);
        var payload = JsonSerializer.Deserialize<CredPayload>(Encoding.UTF8.GetString(bytes));
        if (payload is null || string.IsNullOrWhiteSpace(payload.Username))
        {
            return null;
        }

        return new BmcCredentials { Username = payload.Username, Password = payload.Password ?? string.Empty };
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = GetPath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string GetPath(string key)
    {
        var safe = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return Path.Combine(_directory, $"{safe}.dpapi");
    }

    private sealed record CredPayload(string Username, string? Password);
}
