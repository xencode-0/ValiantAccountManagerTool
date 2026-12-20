using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace ValiantAccountManager;

/// <summary>
/// Real Roblox login page in an isolated browser profile (captchas / 2-step work normally).
/// ValiantAccountManager never sees the password; it only reads the session cookie once login succeeds.
/// </summary>
public partial class LoginWindow : Window
{
    public static readonly string RootDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ValiantAccountManager", "wv");

    private readonly string _dataDir = Path.Combine(RootDir, Guid.NewGuid().ToString("N"));
    private bool _done;

    public string? Cookie { get; private set; }

    public LoginWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await InitAsync();
        Closed += (_, _) =>
        {
            try { Web.Dispose(); } catch { }
            try { Directory.Delete(_dataDir, true); } catch { }   // leftovers are cleaned at next start
        };
    }

    private async Task InitAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _dataDir);
            await Web.EnsureCoreWebView2Async(env);
            Web.CoreWebView2.NavigationCompleted += async (_, _) => await CheckAsync();
            Web.CoreWebView2.Navigate("https://www.roblox.com/login");
        }
        catch (Exception ex)
        {
            MessageBox.Show("The embedded browser (WebView2) could not start.\n\n" + ex.Message, "Valiant Account Manager");
            Close();
        }
    }

    private async Task CheckAsync()
    {
        if (_done) return;
        var cookies = await Web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.roblox.com");
        var c = cookies.FirstOrDefault(x => x.Name == ".ROBLOSECURITY");
        if (c != null && !string.IsNullOrEmpty(c.Value))
        {
            _done = true;
            Cookie = c.Value;
            DialogResult = true;
        }
    }
}
