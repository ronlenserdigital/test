namespace HwidChecker;

/// <summary>
/// Full paths of Windows' own tools. Starting them by bare name would look in the app's folder first (often Downloads),
/// where another program could plant a fake one that then runs as administrator.
/// </summary>
static class WinTool
{
    static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string Path(string exe) => exe switch
    {
        "explorer.exe" => System.IO.Path.Combine(Win, exe),
        "powershell.exe" => System.IO.Path.Combine(Win, "System32", "WindowsPowerShell", "v1.0", exe),
        _ => System.IO.Path.Combine(Win, "System32", exe),
    };
}
