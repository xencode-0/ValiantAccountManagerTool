using System.Windows;
using ValiantAccountManager.Services;

namespace ValiantAccountManager;

public partial class LicenseWindow : Window
{
    public LicenseWindow(string? error = null)
    {
        InitializeComponent();
        MachineBox.Text = LicenseService.MachineId;
        if (!string.IsNullOrEmpty(error)) ErrorText.Text = error;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(MachineBox.Text); } catch { }
    }

    private void Activate_Click(object sender, RoutedEventArgs e)
    {
        var r = LicenseService.Activate(KeyBox.Text);
        if (r.Ok) DialogResult = true;
        else ErrorText.Text = r.Message;
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
