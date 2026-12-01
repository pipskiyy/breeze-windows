using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Breeze.Services;

/// <summary>
/// Fetches and decodes the Panasonic Comfort Cloud App 5.x dynamic security key parameters
/// used to sign the <c>X-CFC-API-KEY</c> header. Falls back to known 5.1.2 defaults if offline.
/// </summary>
public sealed class SecurityKeyProvider
{
    private const string InitializeUrl = "https://accsmart.panasonic.com/resources/Initialize/V_5_0_0/initialize_android.json";
    private const string PublicKeySpkiBase64 =
        "MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDaZEmYUsl3PON0oD+3O5rlL1RBVtKXyVxDv2eN1JP+A0jWmuWm" +
        "rgtaws/7OQokkcYIX4G9BRz8s6T2UMjaGrAk+5ImUxaS9q9IEVhdhVAckHrBAR980j/IubC+y3Xa0Rd0EwN79Mom" +
        "mayrXg9SrmJGHIEqkku7UAz5k2Nu5V/OuQIDAQAB";

    private const string DefaultAppNameHash = "d2bf5231251384fb684dacf71344674b";
    private const string DefaultInsertString = "cfc";

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private string _salt = AppNameHashToSalt(DefaultAppNameHash);
    private string _insert = DefaultInsertString;
    private DateTimeOffset _nextRefresh = DateTimeOffset.MinValue;

    public async Task<(string Salt, string Insert)> GetAsync(HttpClient httpClient, CancellationToken ct = default)
    {
        if (DateTimeOffset.UtcNow < _nextRefresh)
        {
            return (_salt, _insert);
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (DateTimeOffset.UtcNow < _nextRefresh)
            {
                return (_salt, _insert);
            }

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, InitializeUrl);
                req.Headers.TryAddWithoutValidation("user-agent", "G-RAC");
                using var resp = await httpClient.SendAsync(req, ct);
                resp.EnsureSuccessStatusCode();

                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var root = doc.RootElement;

                if (root.TryGetProperty("appNameHash", out var appHashEl) &&
                    root.TryGetProperty("keyInsertString", out var insertEl))
                {
                    var decodedHash = DecodeOaepPublicKeyBlob(appHashEl.GetString() ?? string.Empty);
                    var decodedInsert = DecodeOaepPublicKeyBlob(insertEl.GetString() ?? string.Empty);
                    var salt = AppNameHashToSalt(decodedHash);

                    if (salt.Length >= 32 && !string.IsNullOrEmpty(decodedInsert))
                    {
                        _salt = salt;
                        _insert = decodedInsert;
                        _nextRefresh = DateTimeOffset.UtcNow + RefreshInterval;
                        return (_salt, _insert);
                    }
                }
            }
            catch
            {
                _nextRefresh = DateTimeOffset.UtcNow + RetryInterval;
            }

            return (_salt, _insert);
        }
        finally
        {
            _lock.Release();
        }
    }

    public static string AppNameHashToSalt(string appNameHash)
    {
        if (appNameHash.Length < 20) return appNameHash;
        static string Reverse(string s)
        {
            var chars = s.ToCharArray();
            Array.Reverse(chars);
            return new string(chars);
        }

        return Reverse(appNameHash[..10]) + Reverse(appNameHash[10..20]) + Reverse(appNameHash[20..]);
    }

    public static string ComputeApiKey(string timestamp, string accessToken, string salt, string insert)
    {
        var dt = DateTime.ParseExact(timestamp, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        var utc = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        var timestampMs = new DateTimeOffset(utc).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

        var payload = $"Comfort Cloud{salt}{timestampMs}Bearer {accessToken}";
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        var hashHex = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return string.Concat(hashHex.AsSpan(0, 9), insert, hashHex.AsSpan(9));
    }

    /// <summary>
    /// Decodes a base64 RSA-OAEP(SHA-256) blob using the public RSA operation (c^e mod n),
    /// matching Comfort Cloud 5.x's initialize_android.json format.
    /// </summary>
    public static string DecodeOaepPublicKeyBlob(string base64Blob)
    {
        var (modulus, exponent, keySize) = ParseRsaPublicKey(PublicKeySpkiBase64);
        var cipherBytes = Convert.FromBase64String(base64Blob);
        var cipherInt = new BigInteger(cipherBytes, isUnsigned: true, isBigEndian: true);
        var encodedInt = BigInteger.ModPow(cipherInt, exponent, modulus);

        var rawEncoded = encodedInt.ToByteArray(isUnsigned: true, isBigEndian: true);
        var encoded = new byte[keySize];
        if (rawEncoded.Length > keySize)
        {
            throw new CryptographicException("Invalid OAEP decoded block length.");
        }
        Buffer.BlockCopy(rawEncoded, 0, encoded, keySize - rawEncoded.Length, rawEncoded.Length);

        const int hashLen = 32; // SHA-256
        if (encoded[0] != 0)
        {
            throw new CryptographicException("Invalid OAEP leading byte.");
        }

        var maskedSeed = encoded[1..(1 + hashLen)];
        var maskedDb = encoded[(1 + hashLen)..];

        var seedMask = Mgf1Sha256(maskedDb, hashLen);
        var seed = Xor(maskedSeed, seedMask);

        var dbMask = Mgf1Sha256(seed, maskedDb.Length);
        var db = Xor(maskedDb, dbMask);

        var expectedLabelHash = SHA256.HashData(Array.Empty<byte>());
        if (!db.AsSpan(0, hashLen).SequenceEqual(expectedLabelHash))
        {
            throw new CryptographicException("Invalid OAEP label hash.");
        }

        int idx = hashLen;
        while (idx < db.Length && db[idx] == 0) idx++;
        if (idx >= db.Length || db[idx] != 1)
        {
            throw new CryptographicException("Invalid OAEP separator byte.");
        }

        return Encoding.UTF8.GetString(db, idx + 1, db.Length - (idx + 1));
    }

    private static (BigInteger Modulus, BigInteger Exponent, int KeySize) ParseRsaPublicKey(string spkiBase64)
    {
        var der = Convert.FromBase64String(spkiBase64);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(der, out _);
        var p = rsa.ExportParameters(includePrivateParameters: false);
        var modulus = new BigInteger(p.Modulus!, isUnsigned: true, isBigEndian: true);
        var exponent = new BigInteger(p.Exponent!, isUnsigned: true, isBigEndian: true);
        return (modulus, exponent, p.Modulus!.Length);
    }

    private static byte[] Mgf1Sha256(byte[] seed, int length)
    {
        var output = new byte[length];
        var counterBuf = new byte[seed.Length + 4];
        Buffer.BlockCopy(seed, 0, counterBuf, 0, seed.Length);

        int offset = 0;
        uint counter = 0;
        while (offset < length)
        {
            counterBuf[^4] = (byte)(counter >> 24);
            counterBuf[^3] = (byte)(counter >> 16);
            counterBuf[^2] = (byte)(counter >> 8);
            counterBuf[^1] = (byte)counter;

            var hash = SHA256.HashData(counterBuf);
            int toCopy = Math.Min(hash.Length, length - offset);
            Buffer.BlockCopy(hash, 0, output, offset, toCopy);
            offset += toCopy;
            counter++;
        }

        return output;
    }

    private static byte[] Xor(byte[] a, byte[] b)
    {
        var result = new byte[a.Length];
        for (int i = 0; i < a.Length; i++)
        {
            result[i] = (byte)(a[i] ^ b[i]);
        }
        return result;
    }
}
