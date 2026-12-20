using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ValiantAccountManager.Services;

/// <summary>Saves objects as DPAPI-encrypted files tied to this Windows user.</summary>
public static class SecureStore
{
    // Same value as the first version, so data saved earlier still opens. Do not change.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RoMulti.v1");

    public static string Dir { get; }

    static SecureStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Dir = Path.Combine(appData, "ValiantAccountManager");
        Directory.CreateDirectory(Dir);

        // Carry over accounts saved under the old app name.
        try
        {
            var oldFile = Path.Combine(appData, "RoMulti", "accounts.dat");
            var newFile = Path.Combine(Dir, "accounts.dat");
            if (File.Exists(oldFile) && !File.Exists(newFile)) File.Copy(oldFile, newFile);
        }
        catch { }
    }

    public static T? Load<T>(string name) where T : class
    {
        var path = Path.Combine(Dir, name);
        if (!File.Exists(path)) return null;
        try
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<T>(plain);
        }
        catch
        {
            // Never overwrite something we could not read: keep it aside.
            try { File.Move(path, path + ".unreadable-" + DateTime.Now.ToString("yyyyMMddHHmmss")); } catch { }
            return null;
        }
    }

    public static void Save<T>(string name, T value)
    {
        var path = Path.Combine(Dir, name);
        var json = JsonSerializer.SerializeToUtf8Bytes(value);
        var enc = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, enc);
        File.Move(tmp, path, true);
    }
}
