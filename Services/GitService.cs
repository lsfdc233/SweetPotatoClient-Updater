using System.Diagnostics;
using System.Text;

namespace SweetPotatoManager.Services;

public static class GitService
{
    private const string FallbackEmail = "no-reply@lsfstudio.top";

    public static CommandResult Run(string clientPath, params string[] arguments)
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = AppEnvironment.GitExecutable(clientPath),
                WorkingDirectory = clientPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            var player = AppEnvironment.PlayerName().Trim();
            if (!string.IsNullOrWhiteSpace(player))
            {
                info.Environment["GIT_AUTHOR_NAME"] = player;
                info.Environment["GIT_COMMITTER_NAME"] = player;
                info.Environment["GIT_AUTHOR_EMAIL"] = FallbackEmail;
                info.Environment["GIT_COMMITTER_EMAIL"] = FallbackEmail;
            }

            using var process = Process.Start(info);
            if (process == null)
            {
                return new CommandResult { ExitCode = -1, Output = "无法启动 git" };
            }
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180_000))
            {
                try { process.Kill(true); } catch { }
                return new CommandResult { ExitCode = -1, Output = "git 超时" };
            }
            var output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            return new CommandResult { ExitCode = process.ExitCode, Output = output.Trim() };
        }
        catch (Exception e)
        {
            return new CommandResult { ExitCode = -1, Output = e.Message };
        }
    }

    public static string FirstLine(string clientPath, params string[] arguments)
    {
        var result = Run(clientPath, arguments);
        return result.Ok
            ? result.Output.Replace("\r\n", "\n").Split('\n').FirstOrDefault()?.Trim() ?? ""
            : "";
    }

    public static bool IsRepo(string clientPath)
    {
        return Directory.Exists(Path.Combine(clientPath, ".git"));
    }

    public static string Remote(string clientPath) => FirstLine(clientPath, "remote", "get-url", "origin");

    public static string Branch(string clientPath) => FirstLine(clientPath, "rev-parse", "--abbrev-ref", "HEAD");

    public static string Head(string clientPath) => FirstLine(clientPath, "rev-parse", "--short", "HEAD");

    public static string Subject(string clientPath) => FirstLine(clientPath, "log", "-1", "--format=%s", "HEAD");

    public static string Upstream(string clientPath) =>
        FirstLine(clientPath, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}");

    public static CommandResult Fetch(string clientPath) => Run(clientPath, "fetch", "--prune", "origin");

    public static (int Ahead, int Behind) AheadBehind(string clientPath, string upstream)
    {
        if (string.IsNullOrWhiteSpace(upstream)) return (0, 0);
        var result = Run(clientPath, "rev-list", "--left-right", "--count", $"HEAD...{upstream}");
        if (!result.Ok) return (0, 0);
        var parts = result.Output.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return (0, 0);
        int.TryParse(parts[0], out var ahead);
        int.TryParse(parts[1], out var behind);
        return (ahead, behind);
    }

    public static IReadOnlyList<string> IncomingPaths(string clientPath, string upstream)
    {
        if (string.IsNullOrWhiteSpace(upstream)) return Array.Empty<string>();
        var result = Run(clientPath, "diff", "--name-only", $"HEAD..{upstream}");
        if (!result.Ok) return Array.Empty<string>();
        return result.Output
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }

    public static string IncomingLog(string clientPath, string upstream)
    {
        if (string.IsNullOrWhiteSpace(upstream)) return "";
        var log = Run(clientPath, "log", "--oneline", "--max-count=20", $"HEAD..{upstream}").Output;
        var paths = IncomingPaths(clientPath, upstream);
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(log)) builder.AppendLine(log.Trim());
        if (paths.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("文件变更：");
            foreach (var path in paths.Take(40)) builder.AppendLine("  " + path);
            if (paths.Count > 40) builder.AppendLine($"  ... 其余 {paths.Count - 40} 项");
        }
        return builder.ToString().Trim();
    }

    public static IReadOnlyList<string> Status(string clientPath)
    {
        var result = Run(clientPath, "status", "--porcelain", "--untracked-files=no");
        if (!result.Ok) return Array.Empty<string>();
        return result.Output.Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToArray();
    }

    public static bool IsTracked(string clientPath, string relativePath)
    {
        return Run(clientPath, "ls-files", "--error-unmatch", "--", relativePath).Ok;
    }

    public static void RestorePathToHead(string clientPath, string relativePath)
    {
        if (IsTracked(clientPath, relativePath))
        {
            Run(clientPath, "checkout", "--", relativePath);
        }
        else
        {
            var file = Path.Combine(clientPath, relativePath);
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch
            {
                // UI 会显示 pull 的真实错误
            }
        }
    }

    public static string CurrentUserName(string clientPath)
    {
        return FirstLine(clientPath, "config", "--get", "user.name");
    }

    public static string CurrentUserEmail(string clientPath)
    {
        return FirstLine(clientPath, "config", "--get", "user.email");
    }

    public static bool EnsureIdentity(string clientPath)
    {
        var name = CurrentUserName(clientPath);
        var email = CurrentUserEmail(clientPath);
        var player = AppEnvironment.PlayerName().Trim();
        if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(player))
        {
            Run(clientPath, "config", "user.name", player);
        }
        if (string.IsNullOrWhiteSpace(email))
        {
            Run(clientPath, "config", "user.email", FallbackEmail);
        }
        return true;
    }
}
