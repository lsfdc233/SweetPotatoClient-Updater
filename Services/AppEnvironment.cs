namespace SweetPotatoManager.Services;

public static class AppEnvironment
{
    public static string LocalAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string DataRoot => Path.Combine(LocalAppData, "SweetPotatoClient-Manager");
    public static string TempRoot => Path.Combine(DataRoot, "temp");
    public static string OptionsBackupDir => Path.Combine(DataRoot, "options-backup");
    public static string LogPath => Path.Combine(DataRoot, "manager.log");

    public static string SelfExe
    {
        get
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path)) return path;
            return Path.Combine(AppContext.BaseDirectory, "SweetPotatoClient-Manager.exe");
        }
    }

    public static string? ResolveClient(string? explicitPath)
    {
        foreach (var candidate in new[]
                 {
                     explicitPath,
                     ConfigStore.Current.ClientPath,
                     Environment.CurrentDirectory,
                     Path.GetDirectoryName(SelfExe),
                 })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var full = Path.GetFullPath(candidate);
            if (!Directory.Exists(full)) continue;
            if (IsClientCandidate(full)) return full;
        }
        return null;
    }

    /// <summary>有客户端特征即可进入恢复流程；version.txt/.git 可以缺失。</summary>
    public static bool IsClientCandidate(string path)
    {
        if (!Directory.Exists(path)) return false;
        if (IsClient(path)) return true;
        return Directory.Exists(Path.Combine(path, "mods"))
               || Directory.Exists(Path.Combine(path, "config"))
               || Directory.Exists(Path.Combine(path, "PCL"))
               || File.Exists(Path.Combine(path, "options.txt"));
    }

    public static bool IsClient(string path)
    {
        if (!Directory.Exists(path)) return false;
        if (File.Exists(Path.Combine(path, "version.txt"))) return true;

        var gitDir = Path.Combine(path, ".git");
        if (!Directory.Exists(gitDir)) return false;
        try
        {
            var config = Path.Combine(gitDir, "config");
            return File.Exists(config) &&
                   File.ReadAllText(config).Contains("SweetPotatoClient", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static string PlayerName()
    {
        return ConfigStore.Current.PlayerName.Trim();
    }

    public static void SavePlayerName(string value)
    {
        ConfigStore.Update(c => c.PlayerName = value.Trim());
    }

    public static void SaveClientPath(string clientPath)
    {
        ConfigStore.Update(c => c.ClientPath = clientPath);
    }

    public static string ReadVersion(string clientPath)
    {
        try
        {
            var file = Path.Combine(clientPath, "version.txt");
            return File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        }
        catch
        {
            return "";
        }
    }

    public static void WriteVersion(string clientPath, string hash)
    {
        File.WriteAllText(Path.Combine(clientPath, "version.txt"), hash.Trim());
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(DataRoot);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // 日志失败不应中断操作
        }
    }
}
