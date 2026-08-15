using System.Security.Cryptography;
using System.Text;

namespace FileSync.Web.Services;

/// <summary>
/// Validates the static key presented by a connector when it first registers a hub connection.
/// </summary>
public sealed class ConnectorAuthenticationService
{
    private readonly byte[] _connectionKey;

    public ConnectorAuthenticationService(string connectionKey)
    {
        _connectionKey = Encoding.UTF8.GetBytes(connectionKey);
    }

    /// <summary>
    /// Returns whether the supplied registration key matches the configured static connector key.
    /// </summary>
    public bool IsValid(string? suppliedKey)
    {
        return suppliedKey is not null &&
            CryptographicOperations.FixedTimeEquals(_connectionKey, Encoding.UTF8.GetBytes(suppliedKey));
    }
}
