using System.Windows;

namespace CDRipper;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "CD Ripper", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
    }
}
