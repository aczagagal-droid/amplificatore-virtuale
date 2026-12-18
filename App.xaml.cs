using System.Windows;

namespace AmpliVirtuale;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Priorità alta: riduce il rischio di crepitii quando il PC è sotto carico.
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.High; } catch { }
        base.OnStartup(e);
    }
}
