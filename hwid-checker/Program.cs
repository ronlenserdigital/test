namespace HwidChecker;

/// <summary>One copy at a time: two would both write the same history and settings files.</summary>
static class SingleInstance
{
    static Mutex mutex;
    static EventWaitHandle show;

    public static bool Acquire(bool waitForOld)
    {
        try
        {
            mutex = new Mutex(false, @"Local\HWIDChecker.Running");
            show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HWIDChecker.Show");
            bool mine;
            try { mine = mutex.WaitOne(waitForOld ? 15000 : 0); } catch (AbandonedMutexException) { mine = true; }
            if (!mine) show.Set();
            return mine;
        }
        catch { return true; } // never stop the app from opening because of this check
    }

    public static void OnShow(Action a)
    {
        if (show != null) ThreadPool.RegisterWaitForSingleObject(show, (_, _) => a(), null, -1, false);
    }
}

static class Program
{
    [STAThread]
    static void Main()
    {
        var args = Environment.GetCommandLineArgs();
        if (!SingleInstance.Acquire(waitForOld: args.Contains("--updated"))) return; // already open: that window comes forward instead
        // an update downloaded last session is installed before any window opens
        if (!args.Contains("--updated") && Updater.ApplyPendingAtLaunch(args)) return;
        if (args.Contains("--updated")) Updater.Cleanup();
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
