using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace SweetPotatoManager.Services;

public static class AppEnvironment
{
    public const string PlayerNameVariable = "SweetPotatoClient_PlayerName";
    public const string ClientPathVariable = "SweetPotatoClient_PATH";
    public const string GitPathVariable = "SweetPotatoClient_Git_PATH";
    public const string JavaPathVariable = "SweetPotatoClient_Java_PATH";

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

    public static string ReadVariable(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        try
        {
            return (Registry.GetValue(@"HKEY_CURRENT_USER\Environment", name, null) as string)?.Trim() ?? "";
        }
        catch
        {
            return "";
        }
    }

    public static void WriteVariable(string name, string value)
    {
        var info = new ProcessStartInfo
        {
            FileName = "setx",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add(name);
        info.ArgumentList.Add(value);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动 setx");
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"setx {name} 失败：{output.Trim()}");
        }
    }

    public static string GitExecutable(string clientPath)
    {
        var configured = ReadVariable(GitPathVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var candidate = ResolveGitCandidate(configured);
            if (candidate != null) return candidate;
        }

        if (!string.IsNullOrWhiteSpace(clientPath))
        {
            foreach (var relative in new[]
                     {
                         "git/cmd/git.exe",
                         "git/bin/git.exe",
                         "git/git.exe",
                         "MinGit/cmd/git.exe",
                     })
            {
                var candidate = Path.Combine(clientPath, relative.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate)) return candidate;
            }
        }

        return "git";
    }

    private static string? ResolveGitCandidate(string configured)
    {
        if (File.Exists(configured)) return configured;
        if (!Directory.Exists(configured)) return null;
        foreach (var relative in new[] { "cmd/git.exe", "bin/git.exe", "git.exe" })
        {
            var candidate = Path.Combine(configured, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public static string JavaHome(string clientPath)
    {
        var configured = ReadVariable(JavaPathVariable);
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)) return configured;
        var bundled = Path.Combine(clientPath, "jdk-25.0.5.0.3");
        return Directory.Exists(bundled) ? bundled : Path.GetDirectoryName(Environment.ProcessPath) ?? "";
    }

    public static string? ResolveClient(string? explicitPath)
    {
        foreach (var candidate in new[]
                 {
                     explicitPath,
                     Environment.GetEnvironmentVariable(ClientPathVariable),
                     ReadVariable(ClientPathVariable),
                     Environment.CurrentDirectory,
                     Path.GetDirectoryName(SelfExe),
                 })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var full = Path.GetFullPath(candidate);
            if (IsClient(full)) return full;
        }
        return null;
    }

    public static bool IsClient(string path)
    {
        if (!Directory.Exists(path)) return false;
        if (!Directory.Exists(Path.Combine(path, ".git"))) return false;
        try
        {
            var git = GitExecutable(path);
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = git,
                Arguments = "remote get-url origin",
                WorkingDirectory = path,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (process == null) return false;
            var remote = process.StandardOutput.ReadToEnd().Trim().ToLowerInvariant();
            process.WaitForExit(8000);
            return process.ExitCode == 0
                   && remote.Contains("sweetpotatoclient")
                   && !remote.Contains("updater");
        }
        catch
        {
            return false;
        }
    }

    public static string WriteClientEnvironment(string clientPath)
    {
        WriteVariable(ClientPathVariable, clientPath);
        WriteVariable(GitPathVariable, Path.Combine(clientPath, "git"));
        WriteVariable(JavaPathVariable, Path.Combine(clientPath, "jdk-25.0.5.0.3"));
        return GitExecutable(clientPath);
    }

    public static string PlayerName() => ReadVariable(PlayerNameVariable);

    public static void SavePlayerName(string value)
    {
        WriteVariable(PlayerNameVariable, value);
    }

    public static string ResolvePlayerName() => PlayerName().Trim();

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
