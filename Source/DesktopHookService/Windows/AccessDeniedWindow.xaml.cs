using System.Windows;

namespace DesktopHookService;

public partial class AccessDeniedWindow : Window
{
    public AccessDeniedWindow() => InitializeComponent();

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
