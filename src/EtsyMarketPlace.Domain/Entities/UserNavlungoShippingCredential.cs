namespace EtsyMarketPlace.Domain.Entities;

using System;

/// <summary>
/// Kullanıcı bazlı şifreli Resmî Navlungo Shipping API (client_credentials) kimlik bilgileri ve gönderici adresi.
/// PostgreSQL: user_navlungo_shipping_credentials (AspNetUsers.Id 1:1 FK, ON DELETE CASCADE).
/// </summary>
public class UserNavlungoShippingCredential
{
    public string UserId { get; set; } = string.Empty;
    public string Environment { get; set; } = "Qa";
    public string ClientId { get; set; } = string.Empty;
    public string EncryptedClientSecret { get; set; } = string.Empty;
    public string EncryptedSenderAddressJson { get; set; } = "{}";
    public bool IsVerified { get; set; }
    public DateTime? LastTestedAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
