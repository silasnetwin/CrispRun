using System.Diagnostics;

namespace CrispRun;

internal static class Uninstaller
{
    /// <summary>Asks for confirmation, cleans up and schedules self-deletion. Returns true when the app should exit.</summary>
    public static bool Run(IWin32Window? owner)
    {
        try
        {
            var confirm = MessageBox.Show(owner,
                "Do you want to uninstall CrispRun?\n\nThis will remove the autostart entry and Start Menu shortcut.",
                "Uninstall CrispRun",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            if (confirm != DialogResult.Yes)
                return false;

            var removeData = MessageBox.Show(owner,
                "Also remove all CrispRun data (settings, cached rates, logs)?\n\nThis deletes: %AppData%\\CrispRun",
                "Remove CrispRun data?",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            // Remove autostart
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                key?.DeleteValue("CrispRun", false);
            }
            catch { }

            // Remove Start Menu shortcut
            try
            {
                var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Windows\Start Menu\Programs\CrispRun.lnk");
                if (File.Exists(shortcut)) File.Delete(shortcut);
            }
            catch { }

            // Remove app data
            if (removeData == DialogResult.Yes)
            {
                try
                {
                    var dataDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispRun");
                    if (Directory.Exists(dataDir))
                        Directory.Delete(dataDir, recursive: true);
                }
                catch { }
            }

            // Schedule self-delete of the running EXE (best effort)
            TryScheduleSelfDelete();

            MessageBox.Show(owner,
                "CrispRun has been uninstalled.\n\nThe app will now exit.",
                "CrispRun",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            return true;
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            MessageBox.Show(owner, "Uninstall failed: " + ex.Message, "CrispRun",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private static void TryScheduleSelfDelete()
    {
        try
        {
            string? exe = Application.ExecutablePath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            // Wait briefly for process exit, then delete the exe. Also remove the publish dir if it becomes empty.
            string exeDir = Path.GetDirectoryName(exe) ?? string.Empty;
            string cmd = $"/c timeout /t 2 /nobreak >nul & del /f /q \"{exe}\" & rmdir \"{exeDir}\" 2>nul";
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = cmd,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }
}
