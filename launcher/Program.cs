using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

// Launcher: extracts the embedded GameCleanup.ps1 to a private temp file and runs it
// in 64-bit Windows PowerShell in this console window. Admin rights come from app.manifest.
internal static class Program
{
    private static int Main()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "gc_" + Guid.NewGuid().ToString("N"));
        string script = Path.Combine(tempDir, "GameCleanup.ps1");
        try
        {
            Directory.CreateDirectory(tempDir);
            using (Stream res = Assembly.GetExecutingAssembly().GetManifestResourceStream("GameCleanup.ps1"))
            using (FileStream fs = File.Create(script))
            {
                if (res == null) { Console.Error.WriteLine("Embedded script missing."); return 2; }
                // UTF-8 BOM so Windows PowerShell 5.1 reads the file as UTF-8.
                fs.Write(new byte[] { 0xEF, 0xBB, 0xBF }, 0, 3);
                res.CopyTo(fs);
            }

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // From a 32-bit process, Sysnative reaches the real 64-bit System32.
            string ps = Path.Combine(winDir, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32",
                                     "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(ps)) ps = "powershell.exe";

            var psi = new ProcessStartInfo(ps, "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"")
            {
                UseShellExecute = false,
                WorkingDirectory = tempDir
            };
            psi.EnvironmentVariables["RRC_LAUNCHER"] = Assembly.GetExecutingAssembly().Location;

            using (Process p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Could not start the cleaner: " + ex.Message);
            Console.WriteLine("Press Enter to close");
            Console.ReadLine();
            return 1;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
