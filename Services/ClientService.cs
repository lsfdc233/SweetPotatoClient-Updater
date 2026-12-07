namespace SweetPotatoManager.Services;

public sealed class ClientService
{
    public event Action<string>? Log;

    public ClientSnapshot Snapshot(string? clientPath)
    {
        if (string.IsNullOrWhiteSpace(clientPath) || !Directory.Exists(clientPath))
        {
            return new ClientSnapshot { Path = clientPath ?? "", Loading = false, Error = "没有客户端" };
        }

        try
        {
            var branch = GitService.Branch(clientPath);
            var head = GitService.Head(clientPath);
            var subject = GitService.Subject(clientPath);
            var upstream = GitService.Upstream(clientPath);
            var (ahead, behind) = GitService.AheadBehind(clientPath, upstream);
            var pcl = new PclService(clientPath);
            return new ClientSnapshot
            {
                Path = clientPath,
                Exists = true,
                Branch = string.IsNullOrWhiteSpace(branch) ? "-" : branch,
                Head = string.IsNullOrWhiteSpace(head) ? "-" : head,
                Subject = subject,
                Upstream = string.IsNullOrWhiteSpace(upstream) ? "-" : upstream,
                Ahead = ahead,
                Behind = behind,
                PclExists = pcl.Exists,
                PclReadOnly = pcl.IsReadOnly,
            };
        }
        catch (Exception e)
        {
            return new ClientSnapshot { Path = clientPath, Exists = false, Error = e.Message };
        }
    }

    public UpdatePreview Preview(string clientPath)
    {
        var fetch = GitService.Fetch(clientPath);
        if (!fetch.Ok) Log?.Invoke("git fetch 失败：" + fetch.Output);
        var upstream = GitService.Upstream(clientPath);
        var (_, behind) = GitService.AheadBehind(clientPath, upstream);
        return new UpdatePreview
        {
            ClientPath = clientPath,
            Upstream = upstream,
            Behind = behind,
            CommitLog = GitService.IncomingLog(clientPath, upstream),
            IncomingPaths = GitService.IncomingPaths(clientPath, upstream),
        };
    }

    public bool Update(
        string clientPath,
        Action<string> log,
        Action<int, string> progress)
    {
        var upstream = GitService.Upstream(clientPath);
        if (string.IsNullOrWhiteSpace(upstream))
        {
            log("未找到上游分支，无法更新。");
            return false;
        }

        progress(5, "备份 options.txt");
        var optionsBackup = false;
        try
        {
            optionsBackup = OptionsBackupService.Create(clientPath);
            if (optionsBackup) log("已备份 options.txt");
        }
        catch (Exception e)
        {
            log("备份 options.txt 失败：" + e.Message);
            return false;
        }

        var pcl = new PclService(clientPath);
        var pulled = false;
        try
        {
            GitService.EnsureIdentity(clientPath);
            pcl.Unlock();
            progress(20, "检查冲突");
            var incoming = GitService.IncomingPaths(clientPath, upstream);
            var status = GitService.Status(clientPath);
            foreach (var line in status)
            {
                var path = ExtractStatusPath(line);
                if (string.IsNullOrWhiteSpace(path)) continue;
                if (incoming.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
                {
                    GitService.RestorePathToHead(clientPath, path);
                    log("已丢弃本地冲突：" + path);
                }
            }

            // options.txt 永远先恢复到当前版本，更新完成后统一用备份覆盖。
            if (GitService.IsTracked(clientPath, "options.txt"))
            {
                GitService.RestorePathToHead(clientPath, "options.txt");
            }
            else
            {
                try
                {
                    var options = Path.Combine(clientPath, "options.txt");
                    if (File.Exists(options)) File.Delete(options);
                }
                catch
                {
                    // pull 会给出真实错误
                }
            }

            progress(45, "拉取更新");
            var pull = GitService.Run(clientPath, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit");
            if (!pull.Ok)
            {
                log("git pull 失败，尝试恢复 mods 后重试...");
                RecoverMods(clientPath, upstream, log);
                pull = GitService.Run(clientPath, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit");
            }
            if (!pull.Ok)
            {
                log("更新失败：");
                log(pull.Output.Length > 4000 ? pull.Output[..4000] : pull.Output);
                return false;
            }

            pulled = true;
            progress(90, "恢复 options.txt");
            return true;
        }
        catch (Exception e)
        {
            log("更新异常：" + e.Message);
            return false;
        }
        finally
        {
            if (optionsBackup)
            {
                if (OptionsBackupService.RestorePending(clientPath)) log("已用备份覆盖 options.txt");
                else log("options.txt 恢复失败，备份保留，下次启动重试。");
            }
            pcl.Relock();
            progress(pulled ? 100 : 0, pulled ? "更新完成" : "更新未完成");
        }
    }

    private static string ExtractStatusPath(string line)
    {
        if (line.Length < 4) return "";
        var path = line[3..].Trim();
        var arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
        if (arrow >= 0) path = path[(arrow + 4)..];
        return path.Trim('"');
    }

    private static void RecoverMods(string clientPath, string upstream, Action<string> log)
    {
        GitService.Run(clientPath, "merge", "--abort");
        var fetch = GitService.Run(clientPath, "fetch", "--prune");
        if (!fetch.Ok) return;
        if (!Directory.Exists(Path.Combine(clientPath, "mods"))) return;
        var checkout = GitService.Run(clientPath, "checkout", upstream, "--", "mods");
        if (!checkout.Ok)
        {
            log("恢复 mods 失败：" + checkout.Output);
            return;
        }
        var staged = GitService.Run(clientPath, "status", "--porcelain", "--", "mods");
        if (staged.Ok && !string.IsNullOrWhiteSpace(staged.Output))
        {
            GitService.Run(clientPath, "commit", "-m", "同步 mods 到上游版本", "--", "mods");
        }
    }

    public bool ForceSync(string clientPath, Action<string> log, Action<int, string> progress)
    {
        var upstream = GitService.Upstream(clientPath);
        if (string.IsNullOrWhiteSpace(upstream))
        {
            log("未找到上游分支。");
            return false;
        }

        var backup = false;
        var pcl = new PclService(clientPath);
        try
        {
            backup = OptionsBackupService.Create(clientPath);
            progress(20, "fetch");
            pcl.Unlock();
            var fetch = GitService.Fetch(clientPath);
            if (!fetch.Ok)
            {
                log("fetch 失败：" + fetch.Output);
                return false;
            }
            progress(60, "reset --hard");
            var reset = GitService.Run(clientPath, "reset", "--hard", upstream);
            if (!reset.Ok)
            {
                log("reset 失败：" + reset.Output);
                return false;
            }
            GitService.Run(clientPath, "clean", "-fd");
            log("已强制同步到 " + upstream);
            return true;
        }
        finally
        {
            if (backup)
            {
                if (OptionsBackupService.RestorePending(clientPath)) log("已恢复 options.txt");
                else log("options.txt 恢复失败，已保留备份。");
            }
            pcl.Relock();
            progress(100, "强制同步完成");
        }
    }

    public bool Install(string target, Action<string> log)
    {
        try
        {
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                log("目标目录不是空目录：" + target);
                return false;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? target);
            var git = AppEnvironment.GitExecutable("");
            var result = new CommandResult();
            var info = new System.Diagnostics.ProcessStartInfo
            {
                FileName = git,
                WorkingDirectory = Path.GetDirectoryName(target) ?? target,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            info.ArgumentList.Add("clone");
            info.ArgumentList.Add(AppInfo.ClientRepo);
            info.ArgumentList.Add(target);
            using var process = System.Diagnostics.Process.Start(info);
            if (process == null)
            {
                log("无法启动 Git。");
                return false;
            }
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            log(output.Trim());
            if (process.ExitCode != 0) return false;
            AppEnvironment.WriteClientEnvironment(target);
            return true;
        }
        catch (Exception e)
        {
            log("安装失败：" + e.Message);
            return false;
        }
    }

    public bool Select(string clientPath, Action<string> log)
    {
        if (!AppEnvironment.IsClient(clientPath))
        {
            log("该目录不是有效的 SweetPotatoClient 客户端。");
            return false;
        }
        AppEnvironment.WriteClientEnvironment(clientPath);
        log("已选择客户端：" + clientPath);
        return true;
    }
}
