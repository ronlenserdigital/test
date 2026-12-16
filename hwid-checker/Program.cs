namespace HwidChecker;

static class Program
{
    [STAThread]
    static void Main()
    {
        var args = Environment.GetCommandLineArgs();
        // an update downloaded last session is installed before any window opens
        if (!args.Contains("--updated") && Updater.ApplyPendingAtLaunch(args)) return;
        if (args.Contains("--updated")) Updater.Cleanup();
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
