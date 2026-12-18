namespace EtsyMarketPlace.Infrastructure.Shipping;

using System;
using System.Security.Cryptography;
using System.Text;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// Resmî Navlungo Store API OAuth2 PKCE üreticisi.
/// ÖNEMLİ: Navlungo resmî dokümanına (store-api/README.md) göre code_challenge
/// Base64Url DEĞİL, standart Base64(SHA256(UTF8(code_verifier))) biçiminde üretilir
/// ve authorize URL'inde Uri.EscapeDataString ile kaçırılır.
/// </summary>
public static class NavlungoPkceGenerator
{
    private const string VerifierAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

    public static string GenerateCodeVerifier(int length = 64)
    {
        int clamped = Math.Clamp(length, 43, 128);
        byte[] randomBytes = RandomNumberGenerator.GetBytes(clamped);
        char[] chars = new char[clamped];
        for (int i = 0; i < clamped; i++)
        {
            chars[i] = VerifierAlphabet[randomBytes[i] % VerifierAlphabet.Length];
        }
        return new string(chars);
    }

    public static string GenerateState(int byteLength = 32)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(Math.Clamp(byteLength, 16, 64));
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>
    /// Navlungo resmî C# örneğine birebir uyumlu SHA-256 standart Base64 code_challenge.
    /// </summary>
    public static string ComputeCodeChallenge(string codeVerifier)
    {
        if (string.IsNullOrWhiteSpace(codeVerifier))
            throw new ArgumentException("code_verifier boş olamaz.", nameof(codeVerifier));

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(codeVerifier));
        return Convert.ToBase64String(hash);
    }

    public static string BuildAuthorizeUrl(
        NavlungoEnvironment environment,
        string clientId,
        string codeChallenge,
        string state)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("client_id boş olamaz.", nameof(clientId));
        if (string.IsNullOrWhiteSpace(codeChallenge))
            throw new ArgumentException("code_challenge boş olamaz.", nameof(codeChallenge));
        if (string.IsNullOrWhiteSpace(state))
            throw new ArgumentException("state boş olamaz.", nameof(state));

        string baseUrl = NavlungoEnvironmentHelper.GetAuthorizeBaseUrl(environment);
        return $"{baseUrl}?client_id={Uri.EscapeDataString(clientId.Trim())}" +
               $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
               $"&state={Uri.EscapeDataString(state)}";
    }
}
