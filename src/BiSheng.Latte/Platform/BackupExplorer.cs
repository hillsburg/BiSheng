using System.Diagnostics;
using System.IO;

namespace BiSheng.Latte.Platform;

/// <summary>Windows 资源管理器操作，仅由桌面展示层调用。</summary>
public static class BackupExplorer
{
    /// <summary>在资源管理器中定位文件</summary>
    public static void RevealInExplorer(string path)
    {
        if (!File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", Path.GetDirectoryName(path) ?? path)
            {
                UseShellExecute = true,
            });
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
        {
            UseShellExecute = true,
        });
    }

    /// <summary>打开备份目录</summary>
    public static void OpenBackupDirectory(string backupDirectory)
    {
        Directory.CreateDirectory(backupDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", backupDirectory)
        {
            UseShellExecute = true,
        });
    }

}
