using Breeze.UI;

namespace Breeze;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\BreezePanasonicACWindowsSingleInstance";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            return;
        }

        ApplicationConfiguration.Initialize();
        bool startMinimized = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        Application.Run(new TrayAppContext(startMinimized));
    }
}
