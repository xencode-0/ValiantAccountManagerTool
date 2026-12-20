using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text;
using Microsoft.Win32;

namespace ValiantAccountManager.Services;

public sealed class LicenseData
{
    public string Key { get; set; } = "";
}

public sealed record LicenseResult(bool Ok, string Message, string Name = "");

/// <summary>
/// Checks a signed license key. Keys are made with the KeyGen tool (private key stays with the owner),
/// are tied to one PC (Machine ID) and can have an expiry date.
/// </summary>
public static class LicenseService
{
    // Optional: a web link to a plain text file with one Key ID per line. Anyone listed there is
    // blocked the next time they start the app (while online). Leave empty to turn this off.
    private const string RevocationUrl = "";

    public static string MachineId { get; } = ComputeMachineId();
    public static string LicensedTo { get; private set; } = "";

    private static string ComputeMachineId()
    {
        string guid = "";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            guid = k?.GetValue("MachineGuid") as string ?? "";
        }
        catch { }
        if (guid.Length == 0) guid = Environment.MachineName + "|" + Environment.UserName;

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("VAM-machine|" + guid));
        var hex = Convert.ToHexString(hash, 0, 10); // 20 hex characters
        return string.Join("-", Enumerable.Range(0, 5).Select(i => hex.Substring(i * 4, 4)));
    }

    private static string? LoadPublicKey()
    {
        using var s = typeof(LicenseService).Assembly.GetManifestResourceStream("license.pub");
        if (s == null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd().Trim();
    }

    /// <summary>True when keys have been created and built into this exe.</summary>
    public static bool Enforced
    {
        get
        {
            var pub = LoadPublicKey();
            return !string.IsNullOrEmpty(pub) && pub != "NOT_SET";
        }
    }

    /// <summary>Run at startup: is there a saved key that is still valid for this PC?</summary>
    public static LicenseResult Check()
    {
        if (!Enforced) return new LicenseResult(true, "Development build (no license enforced).");

        var saved = SecureStore.Load<LicenseData>("license.dat");
        if (saved == null || string.IsNullOrWhiteSpace(saved.Key))
            return new LicenseResult(false, "");

        var r = Validate(saved.Key);
        if (r.Ok) LicensedTo = r.Name;
        return r;
    }

    public static LicenseResult Activate(string key)
    {
        var r = Validate(key);
        if (!r.Ok) return r;
        SecureStore.Save("license.dat", new LicenseData { Key = Clean(key) });
        LicensedTo = r.Name;
        return r;
    }

    private static string Clean(string key) =>
        new string(key.Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static LicenseResult Validate(string rawKey)
    {
        try
        {
            var key = Clean(rawKey);
            if (!key.StartsWith("VAM1-")) return Bad("That doesn't look like a valid key.");

            var parts = key.Substring(5).Split('.');
            if (parts.Length != 2) return Bad("That doesn't look like a valid key.");

            var payload = B64UrlDecode(parts[0]);
            var sig = B64UrlDecode(parts[1]);

            var pub = LoadPublicKey();
            if (string.IsNullOrEmpty(pub) || pub == "NOT_SET") return Bad("This build has no license keys set up.");

            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pub), out _);
            if (!ec.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return Bad("Invalid key.");

            var f = Encoding.UTF8.GetString(payload).Split('|');
            if (f.Length != 3) return Bad("Invalid key.");

            if (!string.Equals(f[1], MachineId, StringComparison.OrdinalIgnoreCase))
                return Bad("This key was made for a different PC.");

            long exp = long.Parse(f[2]);
            if (exp != 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp)
                return Bad("This key has expired.");

            var keyId = Convert.ToHexString(SHA256.HashData(payload)).Substring(0, 8);
            if (IsRevoked(keyId)) return Bad("This key has been disabled by the owner.");

            return new LicenseResult(true, "OK", f[0]);
        }
        catch
        {
            return Bad("That doesn't look like a valid key.");
        }
    }

    private static LicenseResult Bad(string msg) => new(false, msg);

    private static bool IsRevoked(string keyId)
    {
        if (string.IsNullOrWhiteSpace(RevocationUrl)) return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var text = Task.Run(() => http.GetStringAsync(RevocationUrl)).GetAwaiter().GetResult();
            return text.Split(new[] { '\n', '\r', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)
                       .Any(l => l.Equals(keyId, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; } // offline = allowed
    }

    private static byte[] B64UrlDecode(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }
}
