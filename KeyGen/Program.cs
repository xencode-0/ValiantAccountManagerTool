using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Keys live in %APPDATA%\ValiantKeyGen so they can't get zipped up by accident.
string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ValiantKeyGen");
string privPath = Path.Combine(dir, "private.key");
string logPath = Path.Combine(dir, "issued-keys.txt");
string pubPath = Path.Combine(Directory.GetCurrentDirectory(), "ValiantAccountManager", "license.pub");

if (args.Length == 0)
{
    Console.WriteLine("Usage:  init   |   make <name> <machineId> [days]");
    return 1;
}

switch (args[0].ToLowerInvariant())
{
    case "init": return Init();
    case "make": return Make(args);
    default:
        Console.WriteLine("Unknown command: " + args[0]);
        return 1;
}

int Init()
{
    if (!Directory.Exists(Path.GetDirectoryName(pubPath)))
    {
        Console.WriteLine("Run this from the folder that contains the ValiantAccountManager folder.");
        return 1;
    }

    // Keys already made earlier: reuse them and just copy the public key into this project.
    if (File.Exists(privPath))
    {
        using var existing = ECDsa.Create();
        existing.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText(privPath).Trim()), out _);
        File.WriteAllText(pubPath, Convert.ToBase64String(existing.ExportSubjectPublicKeyInfo()));

        Console.WriteLine("You already had keys, so I reused them (nothing was replaced).");
        Console.WriteLine("The matching public key was copied into this project:");
        Console.WriteLine("  " + pubPath);
        Console.WriteLine();
        Console.WriteLine("Keys you made before still work with this build.");
        Console.WriteLine("Next: run 3-BuildExe.bat to make the exe you give out.");
        return 0;
    }

    using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    Directory.CreateDirectory(dir);
    File.WriteAllText(privPath, Convert.ToBase64String(ec.ExportPkcs8PrivateKey()));
    File.WriteAllText(pubPath, Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()));

    Console.WriteLine("Done. Your keys are ready.");
    Console.WriteLine();
    Console.WriteLine("PRIVATE key (secret - back it up, never share it):");
    Console.WriteLine("  " + privPath);
    Console.WriteLine("PUBLIC key was built into the app project:");
    Console.WriteLine("  " + pubPath);
    Console.WriteLine();
    Console.WriteLine("Next: run 3-BuildExe.bat to make the exe you give out.");
    return 0;
}

int Make(string[] a)
{
    if (a.Length < 3)
    {
        Console.WriteLine("Usage: make <name> <machineId> [days]");
        return 1;
    }
    if (!File.Exists(privPath))
    {
        Console.WriteLine("No keys yet. Run 1-CreateKeys.bat first.");
        return 1;
    }

    string name = new string(a[1].Where(c => c != '|' && !char.IsControl(c)).ToArray()).Trim();
    if (name.Length > 40) name = name[..40];
    if (name.Length == 0) { Console.WriteLine("The name can't be empty."); return 1; }

    string mid = a[2].Trim().ToUpperInvariant();
    if (!Regex.IsMatch(mid, @"^[0-9A-F]{4}(-[0-9A-F]{4}){4}$"))
    {
        Console.WriteLine("That Machine ID doesn't look right. It should look like: 1A2B-3C4D-5E6F-7A8B-9C0D");
        return 1;
    }

    int days = 0;
    if (a.Length > 3) int.TryParse(a[3], out days);
    if (days < 0) days = 0;
    long exp = days > 0 ? DateTimeOffset.UtcNow.AddDays(days).ToUnixTimeSeconds() : 0;

    var payload = Encoding.UTF8.GetBytes($"{name}|{mid}|{exp}");

    using var ec = ECDsa.Create();
    ec.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText(privPath).Trim()), out _);
    var sig = ec.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    string key = "VAM1-" + B64(payload) + "." + B64(sig);
    string keyId = Convert.ToHexString(SHA256.HashData(payload))[..8];
    string until = exp == 0 ? "never expires" : "expires " + DateTimeOffset.FromUnixTimeSeconds(exp).LocalDateTime.ToString("yyyy-MM-dd");

    Console.WriteLine($"Key for {name} ({until}):");
    Console.WriteLine();
    Console.WriteLine(key);
    Console.WriteLine();
    Console.WriteLine("Key ID (to disable it later): " + keyId);

    try
    {
        File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm}  {name}  {mid}  {until}  id={keyId}{Environment.NewLine}");
        Console.WriteLine("Logged in: " + logPath);
    }
    catch { }
    return 0;
}

static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
