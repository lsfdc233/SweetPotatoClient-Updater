namespace SweetPotatoManager.Services;

public sealed class PclService
{
    public string ClientPath { get; }
    public string ConfigPath => Path.Combine(ClientPath, "PCL", "config.v1.yml");

    public PclService(string clientPath)
    {
        ClientPath = clientPath;
    }

    public bool Exists => File.Exists(ConfigPath);

    public bool IsReadOnly
    {
        get
        {
            try
            {
                return Exists && File.GetAttributes(ConfigPath).HasFlag(FileAttributes.ReadOnly);
            }
            catch
            {
                return false;
            }
        }
    }

    public void Unlock()
    {
        if (!Exists) return;
        var attributes = File.GetAttributes(ConfigPath);
        if (attributes.HasFlag(FileAttributes.ReadOnly))
        {
            File.SetAttributes(ConfigPath, attributes & ~FileAttributes.ReadOnly);
        }
    }

    public void Relock()
    {
        if (!Exists) return;
        var attributes = File.GetAttributes(ConfigPath);
        if (!attributes.HasFlag(FileAttributes.ReadOnly))
        {
            File.SetAttributes(ConfigPath, attributes | FileAttributes.ReadOnly);
        }
    }
}

public static class OptionsBackupService
{
    private static string BackupFile => Path.Combine(AppEnvironment.OptionsBackupDir, "options.txt");
    private static string MarkerFile => Path.Combine(AppEnvironment.OptionsBackupDir, "options.path");

    public static bool Create(string clientPath)
    {
        var source = Path.Combine(clientPath, "options.txt");
        if (!File.Exists(source)) return false;
        Directory.CreateDirectory(AppEnvironment.OptionsBackupDir);
        File.Copy(source, BackupFile, true);
        File.WriteAllText(MarkerFile, Path.GetFullPath(clientPath));
        return true;
    }

    public static bool RestorePending(string clientPath)
    {
        if (!File.Exists(BackupFile) || !File.Exists(MarkerFile)) return false;
        try
        {
            var target = File.ReadAllText(MarkerFile).Trim();
            if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(clientPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            File.Copy(BackupFile, Path.Combine(clientPath, "options.txt"), true);
            File.Delete(BackupFile);
            File.Delete(MarkerFile);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool HasPending => File.Exists(BackupFile) && File.Exists(MarkerFile);
}
