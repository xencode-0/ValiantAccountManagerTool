using System.Windows;
using System.Windows.Controls;
using ValiantAccountManager.ViewModels;

namespace ValiantAccountManager;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var vm = new MainViewModel();
        DataContext = vm;

        Closing += (_, _) => vm.SaveSettings();

        // A maximized borderless window overhangs the screen edges by a few pixels.
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is RadioButton rb && rb.Tag is string page) vm.Page = page;
    }

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is RadioButton rb && rb.Tag is string t) vm.IsDetailed = t == "detailed";
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.ContextMenu != null)
        {
            b.ContextMenu.PlacementTarget = b;
            b.ContextMenu.IsOpen = true;
        }
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Log_TextChanged(object sender, TextChangedEventArgs e) => ((TextBox)sender).ScrollToEnd();
}
