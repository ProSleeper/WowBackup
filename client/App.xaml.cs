using System.Windows;
using System.Windows.Threading;
using WowBackup.Core;

namespace WowBackup
{
    public partial class App : Application
    {
        private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(Loc.Current.F("UnexpectedError", e.Exception.Message), Loc.Current["AppTitle"],
                MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
