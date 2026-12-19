using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ALNoor.Api.Features.Push;

/// <summary>
/// Settings for calls to students' phones through Firebase Cloud Messaging (section "Push"). Optional: without a
/// service account nothing is sent and everything else works as before.
/// </summary>
public sealed class PushOptions
{
    public const string SectionName = "Push";

    /// <summary>The Firebase service account key file (JSON), base64 encoded. A secret: environment only.</summary>
    public string? ServiceAccountBase64 { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ServiceAccountBase64);

    /// <summary>Null when not configured or not a usable key.</summary>
    internal FirebaseServiceAccount? ReadServiceAccount()
    {
        if (!IsConfigured)
        {
            return null;
        }

        try
        {
            var account = JsonSerializer.Deserialize<FirebaseServiceAccount>(Convert.FromBase64String(ServiceAccountBase64!));
            if (account is null || string.IsNullOrWhiteSpace(account.ProjectId) || string.IsNullOrWhiteSpace(account.ClientEmail) || string.IsNullOrWhiteSpace(account.PrivateKey))
            {
                return null;
            }

            using var rsa = RSA.Create();
            rsa.ImportFromPem(account.PrivateKey);
            return account;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException or CryptographicException)
        {
            return null; // Reported by the startup validation, without showing the key.
        }
    }
}

internal sealed record FirebaseServiceAccount(
    [property: JsonPropertyName("project_id")] string ProjectId,
    [property: JsonPropertyName("client_email")] string ClientEmail,
    [property: JsonPropertyName("private_key")] string PrivateKey);
