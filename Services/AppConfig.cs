using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace SweetPotatoManager.Services;

public sealed class AppConfig
{
    public string PlayerName { get; set; } = "";
    public string ClientPath { get; set; } = "";
    public string Repository { get; set; } = AppInfo.ClientRepositoryApi;
    public string Branch { get; set; } = "main";
    public bool DeveloperMode { get; set; }
    public string LaunchVersion { get; set; } = "";
    public int MemoryMb { get; set; } = 4096;
}

public static class ConfigStore
{
    private static readonly object Sync = new();
    private static AppConfig? _config;
    private static string? _configDirectory;

    public static bool IsNewConfig { get; private set; }

    public static string ConfigDirectory
    {
        get
        {
            lock (Sync)
            {
                return _configDirectory ??= ResolveConfigDirectory();
            }
        }
    }

    public static string ConfigFile => Path.Combine(ConfigDirectory, "config.yaml");

    /// <summary>
    /// 便携目录可写时使用程序目录下的 Config；安装到 Program Files 等只读目录时
    /// 自动回退到 %LOCALAPPDATA%\SweetPotatoClient-Manager\Config。
    /// </summary>
    private static string ResolveConfigDirectory()
    {
        var portable = Path.Combine(AppContext.BaseDirectory, "Config");
        if (CanWriteDirectory(portable))
        {
            return portable;
        }

        var local = Path.Combine(AppEnvironment.LocalAppData, "SweetPotatoClient-Manager", "Config");
        try
        {
            Directory.CreateDirectory(local);
            var portableFile = Path.Combine(portable, "config.yaml");
            var localFile = Path.Combine(local, "config.yaml");
            if (File.Exists(portableFile) && !File.Exists(localFile))
            {
                File.Copy(portableFile, localFile);
            }
            return local;
        }
        catch
        {
            return portable;
        }
    }

    private static bool CanWriteDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "1");
            File.Delete(probe);
            var config = Path.Combine(directory, "config.yaml");
            if (File.Exists(config))
            {
                var attributes = File.GetAttributes(config);
                if (attributes.HasFlag(FileAttributes.ReadOnly)) return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static AppConfig Current
    {
        get
        {
            lock (Sync)
            {
                return _config ??= LoadOrCreate();
            }
        }
    }

    public static void Save()
    {
        lock (Sync)
        {
            if (_config == null) return;
            Directory.CreateDirectory(ConfigDirectory);
            var yaml = new SerializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
                .Build()
                .Serialize(_config);
            File.WriteAllText(ConfigFile, yaml, new UTF8Encoding(false));
        }
    }

    public static void MarkConfigured()
    {
        IsNewConfig = false;
    }

    public static void Update(Action<AppConfig> update)
    {
        lock (Sync)
        {
            update(Current);
            Save();
        }
    }

    private static AppConfig LoadOrCreate()
    {
        IsNewConfig = !File.Exists(ConfigFile);
        try
        {
            if (!IsNewConfig)
            {
                var yaml = new DeserializerBuilder()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                    .IgnoreUnmatchedProperties()
                    .Build()
                    .Deserialize<AppConfig>(File.ReadAllText(ConfigFile)) ?? new AppConfig();
                Normalize(yaml);
                return yaml;
            }
        }
        catch (Exception e)
        {
            AppEnvironment.Log("读取 config.yaml 失败，将使用默认配置：" + e.Message);
        }

        var legacyPlayer = LegacyEnvironment.Read("SweetPotatoClient_PlayerName");
        var legacyClient = LegacyEnvironment.Read("SweetPotatoClient_PATH");
        var config = new AppConfig
        {
            PlayerName = legacyPlayer,
            ClientPath = legacyClient,
            Repository = AppInfo.ClientRepositoryApi,
            Branch = "main",
        };

        if (!string.IsNullOrWhiteSpace(config.ClientPath))
        {
            LegacyMigrator.MigrateClient(config.ClientPath);
        }

        Directory.CreateDirectory(ConfigDirectory);
        var serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();
        File.WriteAllText(ConfigFile, serializer.Serialize(config), new UTF8Encoding(false));
        LegacyEnvironment.DeleteAllManagerVariables();
        return config;
    }

    private static void Normalize(AppConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Repository)) config.Repository = AppInfo.ClientRepositoryApi;
        if (string.IsNullOrWhiteSpace(config.Branch)) config.Branch = "main";
        config.PlayerName = config.PlayerName?.Trim() ?? "";
        config.ClientPath = config.ClientPath?.Trim() ?? "";
        config.LaunchVersion = config.LaunchVersion?.Trim() ?? "";
        if (config.MemoryMb < 512) config.MemoryMb = 4096;
    }
}

public static class LegacyEnvironment
{
    private static readonly string[] Names =
    {
        "SweetPotatoClient_PATH",
        "SweetPotatoClient_Git_PATH",
        "SweetPotatoClient_Java_PATH",
        "SweetPotatoClient_PlayerName",
    };

    public static string Read(string name)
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

    public static void DeleteAllManagerVariables()
    {
        foreach (var name in Names)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "reg",
                    Arguments = $"delete \"HKCU\\Environment\" /v {name} /f",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                });
                process?.WaitForExit(5000);
            }
            catch
            {
                // 权限不足时忽略
            }
        }
    }
}

public static class LegacyMigrator
{
    /// <summary>
    /// 识别旧 Git 客户端：读取 HEAD 哈希写入 version.txt，删除 .git，清理旧环境变量。
    /// </summary>
    public static string? MigrateClient(string clientPath)
    {
        try
        {
            if (!Directory.Exists(clientPath)) return null;
            if (!AppEnvironment.IsSweetPotatoClient(clientPath)) return null;
            var versionFile = Path.Combine(clientPath, "version.txt");
            var gitDir = Path.Combine(clientPath, ".git");
            if (!Directory.Exists(gitDir))
            {
                return File.Exists(versionFile) ? File.ReadAllText(versionFile).Trim() : null;
            }

            var configText = File.Exists(Path.Combine(gitDir, "config"))
                ? File.ReadAllText(Path.Combine(gitDir, "config"))
                : "";
            if (!configText.Contains("SweetPotatoClient", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var hash = ReadHead(gitDir);
            if (string.IsNullOrWhiteSpace(hash)) return null;

            File.WriteAllText(versionFile, hash.Trim(), new UTF8Encoding(false));
            TryDeleteDirectory(gitDir);
            LegacyEnvironment.DeleteAllManagerVariables();
            AppEnvironment.Log($"旧 Git 客户端已迁移：{clientPath} @ {hash}");
            return hash.Trim();
        }
        catch (Exception e)
        {
            AppEnvironment.Log("旧 Git 客户端迁移失败：" + e.Message);
            return null;
        }
    }

    private static string ReadHead(string gitDir)
    {
        try
        {
            var head = File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim();
            if (!head.StartsWith("ref:", StringComparison.OrdinalIgnoreCase))
            {
                return head;
            }
            var reference = head[4..].Trim();
            var refFile = Path.Combine(gitDir, reference.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(refFile)) return File.ReadAllText(refFile).Trim();

            var packed = Path.Combine(gitDir, "packed-refs");
            if (File.Exists(packed))
            {
                foreach (var line in File.ReadLines(packed))
                {
                    if (line.StartsWith("#", StringComparison.Ordinal)) continue;
                    var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 2 && string.Equals(parts[1].Trim(), reference, StringComparison.Ordinal))
                    {
                        return parts[0].Trim();
                    }
                }
            }
        }
        catch
        {
            // 忽略
        }
        return "";
    }

    private static void TryDeleteDirectory(string path)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                }
                Directory.Delete(path, true);
                return;
            }
            catch
            {
                Thread.Sleep(300);
            }
        }
    }
}
