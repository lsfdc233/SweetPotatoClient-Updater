// SweetPotatoClient Manager 启动器（单文件 SweetPotatoClient-Manager.exe）
// 由 Gradle 的 buildExe 任务用 csc 编译；内置 update.jar，运行时用客户端自带的 JDK。
// 兼容 C# 5（.NET Framework 4.x 的 csc）。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal static class UpdateLauncher
{
    private const string JarResource = "update.jar";

    private const int StdOutputHandle = -11;
    private const uint EnableVirtualTerminalProcessing = 0x0004;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);

    [StructLayout(LayoutKind.Sequential)]
    private struct Coordinates
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SmallRectangle
    {
        public short Left;
        public short Top;
        public short Right;
        public short Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ConsoleScreenBufferInfo
    {
        public Coordinates Size;
        public Coordinates CursorPosition;
        public ushort Attributes;
        public SmallRectangle Window;
        public Coordinates MaximumWindowSize;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleScreenBufferInfo(IntPtr handle, out ConsoleScreenBufferInfo info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool FillConsoleOutputCharacterW(IntPtr handle, char character, uint length,
        Coordinates position, out uint written);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FillConsoleOutputAttribute(IntPtr handle, ushort attribute, uint length,
        Coordinates position, out uint written);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCursorPosition(IntPtr handle, Coordinates position);

    /// <summary>用 Win32 API 清空整个控制台缓冲区（含回滚区），比 ANSI 3J 在旧终端上更可靠。</summary>
    private static void ClearConsoleBuffer()
    {
        try
        {
            IntPtr handle = GetStdHandle(StdOutputHandle);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return;
            }
            ConsoleScreenBufferInfo info;
            if (!GetConsoleScreenBufferInfo(handle, out info))
            {
                return;
            }
            uint cells = (uint)(info.Size.X * info.Size.Y);
            Coordinates origin = new Coordinates();
            uint written;
            FillConsoleOutputCharacterW(handle, ' ', cells, origin, out written);
            FillConsoleOutputAttribute(handle, info.Attributes, cells, origin, out written);
            SetConsoleCursorPosition(handle, origin);
        }
        catch (Exception)
        {
            // 非控制台环境：忽略
        }
    }
    /// <summary>给当前控制台打开 ANSI/VT 转义支持；成功返回 true。</summary>
    private static bool EnableAnsiOnConsole()
    {
        try
        {
            IntPtr handle = GetStdHandle(StdOutputHandle);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return false;
            }
            uint mode;
            if (!GetConsoleMode(handle, out mode))
            {
                return false;
            }
            if ((mode & EnableVirtualTerminalProcessing) != 0)
            {
                return true;
            }
            return SetConsoleMode(handle, mode | EnableVirtualTerminalProcessing);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static int Main(string[] args)
    {

        try
        {
            if (args != null && args.Length >= 1
                && string.Equals(args[0], "--clear-console", StringComparison.OrdinalIgnoreCase))
            {
                ClearConsoleBuffer();
                return 0;
            }
            if (args != null && args.Length >= 4
                && string.Equals(args[0], "--deferred-git", StringComparison.OrdinalIgnoreCase))
            {
                return DeferredGit(args[1], args[2], args[3]);
            }
            if (args != null && args.Length >= 5
                && string.Equals(args[0], "--apply-update-pull", StringComparison.OrdinalIgnoreCase))
            {
                return ApplyUpdateWithPull(args[1], args[2], args[3], args[4]);
            }
            if (args != null && args.Length >= 4
                && string.Equals(args[0], "--apply-update", StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(args[1]))
                {
                    Console.Error.WriteLine("[SweetPotatoClient-Manager] 待替换文件不存在：" + args[1]);
                    return 2;
                }
                return ApplyUpdate(args[1], args[2], args[3]);
            }
            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            string exeDir = Path.GetDirectoryName(Path.GetFullPath(exePath));
            bool consoleHidden = HideConsoleIfOwned();
            CleanupStaleUpdate(exeDir);

            string gitBase = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SweetPotatoClient-Manager");
            try
            {
                Directory.CreateDirectory(gitBase);
                File.Delete(Path.Combine(gitBase, "git-status.txt"));
            }
            catch (Exception)
            {
                // 忽略状态文件清理失败
            }

            if (!PrepareGit(gitBase))
            {
                ShowConsoleIfHidden(consoleHidden);
                Fail("没有找到可用的 Git，内置 MinGit 释放也失败。");
                return 3;
            }

            // 检查顺序：用户变量 -> 系统 Java -> 自释放运行时。
            string java = FindEnvJava();
            if (java == null)
            {
                java = FindSystemJava();
            }
            if (java != null)
            {
                RemoveExtractedRuntime();
            }
            if (java == null)
            {
                java = EnsureEmbeddedRuntime();
            }
            if (java == null)
            {
                ShowConsoleIfHidden(consoleHidden);
                Fail("没有找到 Java 21+，内置运行时释放也失败。");
                return 3;
            }
            ShowConsoleIfHidden(consoleHidden);
            string workingDir = exeDir;
            string jar = ExtractJar();
            bool ansi = EnableAnsiOnConsole();
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = java;
            startInfo.Arguments = "-Xshare:off -jar \"" + jar + "\"" + QuoteArgs(args);
            startInfo.WorkingDirectory = workingDir;
            startInfo.UseShellExecute = false;
            startInfo.EnvironmentVariables["SPC_UPDATER_EXE"] = exePath;
            if (ansi)
            {
                startInfo.EnvironmentVariables["SPC_UPDATER_ANSI"] = "1";
            }
            Process process = Process.Start(startInfo);
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception e)
        {
            Fail("启动失败：" + e.Message);
            return 1;
        }
    }

    private static void Fail(string message)
    {
        if (GetConsoleWindow() == IntPtr.Zero)
        {
            MessageBoxW(IntPtr.Zero, message, "SweetPotatoClient-Manager", 0x10);
            return;
        }
        Console.Error.WriteLine("[SweetPotatoClient-Manager] " + message);
        try
        {
            Console.WriteLine("按 Enter 退出...");
            Console.ReadLine();
        }
        catch (Exception)
        {
            // 非交互环境
        }
    }

    private static string QuoteArgs(string[] args)
    {
        StringBuilder builder = new StringBuilder();
        if (args == null)
        {
            return string.Empty;
        }
        foreach (string arg in args)
        {
            builder.Append(' ');
            if (arg.IndexOf(' ') >= 0 || arg.IndexOf('"') >= 0 || arg.IndexOf('=') >= 0)
            {
                builder.Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
            }
            else
            {
                builder.Append(arg);
            }
        }
        return builder.ToString();
    }

    private static string FindClientRoot(string start)
    {
        string current = start;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "SweetPotatoClient.json"))
                || Directory.Exists(Path.Combine(current, "PCL")))
            {
                return current;
            }
            DirectoryInfo parent = Directory.GetParent(current);
            current = parent == null ? null : parent.FullName;
        }
        return null;
    }

    /// <summary>把内嵌的 runtime.zip 解压到 %LOCALAPPDATA%\SweetPotatoClient-Manager\runtime。</summary>
    private static string EnsureEmbeddedRuntime()
    {
        try
        {
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SweetPotatoClient-Manager");
            string runtime = Path.Combine(baseDir, "runtime");
            string java = Path.Combine(runtime, "bin", "java.exe");
            if (File.Exists(java))
            {
                return java;
            }
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime.zip"))
            {
                if (stream == null)
                {
                    return null;
                }
                Directory.CreateDirectory(baseDir);
                string zip = Path.Combine(baseDir, "runtime.zip.tmp");
                using (FileStream output = File.Create(zip))
                {
                    stream.CopyTo(output);
                }
                if (Directory.Exists(runtime))
                {
                    Directory.Delete(runtime, true);
                }
                ZipFile.ExtractToDirectory(zip, runtime);
                File.Delete(zip);
            }
            return File.Exists(java) ? java : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList(uint[] processList, uint count);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private const int SwHide = 0;
    private const int SwShow = 5;

    /// <summary>双击启动（控制台只有自己）时先隐藏窗口，Java 检查通过后再显示。</summary>
    private static bool HideConsoleIfOwned()
    {
        IntPtr window = GetConsoleWindow();
        if (window == IntPtr.Zero)
        {
            return false;
        }
        uint[] processes = new uint[16];
        uint count = GetConsoleProcessList(processes, (uint)processes.Length);
        if (count > 1)
        {
            return false;
        }
        ShowWindow(window, SwHide);
        return true;
    }

    private static void ShowConsoleIfHidden(bool hidden)
    {
        if (!hidden)
        {
            return;
        }
        IntPtr window = GetConsoleWindow();
        if (window != IntPtr.Zero)
        {
            ShowWindow(window, SwShow);
        }
    }
    /// <summary>
    /// 检查顺序：用户变量 Git -> 系统 PATH Git -> 自释放 MinGit。
    /// 变量可用时优先使用变量；系统存在但变量不可用才回退系统。
    /// </summary>
    private static bool PrepareGit(string baseDir)
    {
        string statusFile = Path.Combine(baseDir, "git-status.txt");
        try
        {
            string envGit = FindEnvGit();
            if (envGit != null)
            {
                File.WriteAllText(statusFile, "env|" + envGit);
                return true;
            }

            if (FindSystemGit())
            {
                File.WriteAllText(statusFile, "system|系统 PATH");
                return true;
            }

            string gitDir = Path.Combine(baseDir, "git");
            string gitExe = Path.Combine(gitDir, "cmd", "git.exe");
            if (!File.Exists(gitExe))
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("mingit.zip"))
                {
                    if (stream == null)
                    {
                        File.WriteAllText(statusFile, "failed|内置 MinGit 资源缺失");
                        return false;
                    }
                    string zip = Path.Combine(baseDir, "mingit.zip.tmp");
                    using (FileStream output = File.Create(zip))
                    {
                        stream.CopyTo(output);
                    }
                    if (Directory.Exists(gitDir))
                    {
                        Directory.Delete(gitDir, true);
                    }
                    ZipFile.ExtractToDirectory(zip, gitDir);
                    File.Delete(zip);
                }
            }

            if (File.Exists(gitExe))
            {
                File.WriteAllText(statusFile, "bundled|" + gitExe);
                return true;
            }

            File.WriteAllText(statusFile, "failed|git.exe 不存在");
            return false;
        }
        catch (Exception e)
        {
            try
            {
                File.WriteAllText(statusFile, "failed|" + e.Message);
            }
            catch (Exception)
            {
                // 忽略
            }
            return false;
        }
    }

    /// <summary>先读当前进程，再读 HKCU\Environment；setx 后不重启也能生效。</summary>
    private static string ReadUserEnvironment(string name)
    {
        try
        {
            string current = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(current))
            {
                return current;
            }
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey("Environment"))
            {
                if (key != null)
                {
                    object value = key.GetValue(name);
                    if (value != null)
                    {
                        return value.ToString();
                    }
                }
            }
        }
        catch (Exception)
        {
            // 忽略注册表读取失败
        }
        return null;
    }

    /// <summary>用户变量 SweetPotatoClient_Git_PATH，兼容 git 根目录或 git.exe。</summary>
    private static string FindEnvGit()
    {
        try
        {
            string configured = ReadUserEnvironment("SweetPotatoClient_Git_PATH");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                string path = configured.Trim().Trim('"');
                string found = ProbeGit(path);
                if (found != null)
                {
                    return found;
                }
            }

            string client = ReadUserEnvironment("SweetPotatoClient_PATH");
            if (!string.IsNullOrWhiteSpace(client))
            {
                string found = ProbeGit(Path.Combine(client.Trim().Trim('"'), "git"));
                if (found != null)
                {
                    return found;
                }
            }
        }
        catch (Exception)
        {
            // 变量路径非法
        }
        return null;
    }

    private static string ProbeGit(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        List<string> candidates = new List<string>();
        if (File.Exists(path) && path.EndsWith("git.exe", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(path);
        }
        candidates.Add(Path.Combine(path, "cmd", "git.exe"));
        candidates.Add(Path.Combine(path, "bin", "git.exe"));
        candidates.Add(Path.Combine(path, "git.exe"));

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate) && IsUsableGit(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static bool IsUsableGit(string executable)
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo(executable, "--version");
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.CreateNoWindow = true;
            using (Process process = Process.Start(info))
            {
                if (!process.WaitForExit(5000))
                {
                    try { process.Kill(); } catch (Exception) { }
                    return false;
                }
                string output = process.StandardOutput.ReadToEnd();
                return process.ExitCode == 0 && output.StartsWith("git version", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool FindSystemGit()
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo("git", "--version");
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.CreateNoWindow = true;
            using (Process process = Process.Start(info))
            {
                if (!process.WaitForExit(5000))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception)
                    {
                        // 忽略
                    }
                    return false;
                }
                return process.ExitCode == 0;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }
    /// <summary>
    /// 用户变量 Java 优先：SweetPotatoClient_Java_PATH（JDK 根目录或 java.exe），
    /// 兼容旧变量 SweetPotatoClient_PATH 指向的客户端 JDK。
    /// </summary>
    private static string FindEnvJava()
    {
        try
        {
            string configured = ReadUserEnvironment("SweetPotatoClient_Java_PATH");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                string path = configured.Trim().Trim('"');
                if (path.EndsWith("java.exe", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(path)
                    && IsUsableJava(path))
                {
                    return path;
                }
                string java = Path.Combine(path, "bin", "java.exe");
                if (File.Exists(java) && IsUsableJava(java))
                {
                    return java;
                }
            }

            string client = ReadUserEnvironment("SweetPotatoClient_PATH");
            if (!string.IsNullOrWhiteSpace(client))
            {
                return FindClientJava(client.Trim().Trim('"'));
            }
        }
        catch (Exception)
        {
            // 变量路径非法
        }
        return null;
    }

    /// <summary>已找到外部 Java 时，删掉以前自解压到 %LOCALAPPDATA% 的运行时。</summary>
    private static void RemoveExtractedRuntime()
    {
        try
        {
            string runtime = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SweetPotatoClient-Manager", "runtime");
            if (Directory.Exists(runtime))
            {
                Directory.Delete(runtime, true);
            }
        }
        catch (Exception)
        {
            // 仍被占用时忽略，下次启动再删
        }
    }
    private static string FindBundledJava(string exeDir)
    {
        string bundled = Path.Combine(exeDir, "update-runtime", "bin", "java.exe");
        return File.Exists(bundled) && IsUsableJava(bundled) ? bundled : null;
    }

    private static string FindClientJava(string client)
    {
        string preferred = Path.Combine(client, "jdk-25.0.5.0.3", "bin", "java.exe");
        if (File.Exists(preferred) && IsUsableJava(preferred))
        {
            return preferred;
        }
        List<string> candidates = new List<string>();
        try
        {
            foreach (string dir in Directory.GetDirectories(client, "jdk*"))
            {
                string name = Path.GetFileName(dir);
                if (name.EndsWith("-full") || name.EndsWith("-min") || name.EndsWith("-old"))
                {
                    continue;
                }
                string java = Path.Combine(dir, "bin", "java.exe");
                if (File.Exists(java) && IsUsableJava(java))
                {
                    candidates.Add(java);
                }
            }
        }
        catch (Exception)
        {
            // 忽略目录读取失败
        }
        candidates.Sort(delegate(string a, string b)
        {
            int byLength = a.Length.CompareTo(b.Length);
            return byLength != 0 ? byLength : string.CompareOrdinal(a, b);
        });
        return candidates.Count > 0 ? candidates[0] : null;
    }

    private static string FindSystemJava()
    {
        // 1) 显式指定：SPC_JAVA（java.exe 或 Java 根目录）
        string fromEnv = Environment.GetEnvironmentVariable("SPC_JAVA");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            string path = Path.HasExtension(fromEnv) && fromEnv.EndsWith("java.exe", StringComparison.OrdinalIgnoreCase)
                    ? fromEnv
                    : Path.Combine(fromEnv, "bin", "java.exe");
            if (File.Exists(path) && IsUsableJava(path))
            {
                return path;
            }
        }
        // 2) JAVA_HOME
        string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome))
        {
            string path = Path.Combine(javaHome, "bin", "java.exe");
            if (File.Exists(path) && IsUsableJava(path))
            {
                return path;
            }
        }
        // 3) PATH
        string pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }
                try
                {
                    string path = Path.Combine(dir.Trim(), "java.exe");
                    if (File.Exists(path) && IsUsableJava(path))
                    {
                        return path;
                    }
                }
                catch (Exception)
                {
                    // 非法 PATH 项
                }
            }
        }
        // 4) 注册表（JavaSoft / 各发行版）
        foreach (string home in RegistryJavaHomes())
        {
            string path = Path.Combine(home, "bin", "java.exe");
            if (File.Exists(path) && IsUsableJava(path))
            {
                return path;
            }
        }
        // 5) 常见安装目录
        foreach (string root in JavaRoots())
        {
            if (!Directory.Exists(root))
            {
                continue;
            }
            try
            {
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string path = Path.Combine(dir, "bin", "java.exe");
                    if (File.Exists(path) && IsUsableJava(path))
                    {
                        return path;
                    }
                }
            }
            catch (Exception)
            {
                // 忽略
            }
        }
        return null;
    }

    private static IEnumerable<string> RegistryJavaHomes()
    {
        List<string> homes = new List<string>();
        string[] roots = {
            @"SOFTWARE\JavaSoft\Java Development Kit",
            @"SOFTWARE\JavaSoft\Java Runtime Environment",
            @"SOFTWARE\Eclipse Adoptium\JDK",
            @"SOFTWARE\Eclipse Foundation\JDK",
            @"SOFTWARE\Microsoft\JDK",
            @"SOFTWARE\Azul Systems\Zulu",
            @"SOFTWARE\Amazon Corretto",
            @"SOFTWARE\BellSoft\LibericaJDK"
        };
        RegistryKey[] bases = {
            Registry.LocalMachine,
            Registry.CurrentUser,
            Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node", false)
        };
        foreach (RegistryKey baseKey in bases)
        {
            if (baseKey == null)
            {
                continue;
            }
            foreach (string root in roots)
            {
                try
                {
                    using (RegistryKey key = baseKey.OpenSubKey(root))
                    {
                        if (key == null)
                        {
                            continue;
                        }
                        foreach (string sub in key.GetSubKeyNames())
                        {
                            using (RegistryKey version = key.OpenSubKey(sub))
                            {
                                object value = version == null ? null : version.GetValue("JavaHome");
                                if (value != null)
                                {
                                    homes.Add(value.ToString());
                                }
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // 忽略注册表访问失败
                }
            }
        }
        return homes;
    }

    private static IEnumerable<string> JavaRoots()
    {
        List<string> roots = new List<string>();
        string[] bases = {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };
        string[] names = { "Java", "Eclipse Adoptium", "Eclipse Foundation", "Microsoft", "Zulu", "Amazon Corretto", "BellSoft" };
        foreach (string b in bases)
        {
            if (string.IsNullOrEmpty(b))
            {
                continue;
            }
            foreach (string n in names)
            {
                roots.Add(Path.Combine(b, n));
            }
            roots.Add(Path.Combine(b, "Programs", "Eclipse Adoptium"));
            roots.Add(Path.Combine(b, "Programs", "Microsoft"));
        }
        return roots;
    }

    private static bool IsUsableJava(string javaPath)
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo(javaPath, "-version");
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.CreateNoWindow = true;
            using (Process process = Process.Start(info))
            {
                string text = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(5000))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception)
                    {
                        // 忽略
                    }
                    return false;
                }
                Match match = Regex.Match(text, "version \"(\\d+)");
                return match.Success && int.Parse(match.Groups[1].Value) >= 21;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }
    private static string ExtractJar()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();
        using (Stream stream = assembly.GetManifestResourceStream(JarResource))
        {
            if (stream == null)
            {
                throw new InvalidOperationException("内置 " + JarResource + " 资源缺失");
            }
            string hash;
            using (SHA256 sha = SHA256.Create())
            {
                hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).Substring(0, 16);
            }
            stream.Position = 0;
            string dir = Path.Combine(Path.GetTempPath(), "sweetpotato-updater");
            Directory.CreateDirectory(dir);
            string jar = Path.Combine(dir, "update-" + hash + ".jar");
            if (!File.Exists(jar))
            {
                string temp = jar + ".tmp";
                using (FileStream output = File.Create(temp))
                {
                    stream.CopyTo(output);
                }
                if (File.Exists(jar))
                {
                    File.Delete(jar);
                }
                File.Move(temp, jar);
            }
            return jar;
        }
    }
    /// <summary>先 git pull（此时旧 Manager.exe 已退出，可写），再热替换并重启。</summary>
    /// <summary>优先用内置 MinGit 的绝对路径（从 git-status.txt 读取），否则用 PATH 里的 git。</summary>
    private static string ResolveGitExecutable()
    {
        try
        {
            string statusFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SweetPotatoClient-Manager", "git-status.txt");
            if (File.Exists(statusFile))
            {
                string line = File.ReadAllText(statusFile).Trim();
                if (line.StartsWith("bundled|"))
                {
                    string path = line.Substring("bundled|".Length).Trim();
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
            }
        }
        catch (Exception)
        {
            // 忽略
        }
        return "git";
    }
    /// <summary>等旧进程退出后，在 JDK 解锁状态下完成 pull（必要时 mods 恢复/强制同步），再重启更新器。</summary>
    private static int DeferredGit(string repoDir, string launcherPidText, string exePath)
    {
        int pid;
        int.TryParse(launcherPidText, out pid);
        DateTime deadline = DateTime.UtcNow.AddSeconds(180);
        while (pid > 0 && ProcessExists(pid) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
        }

        string git = ResolveGitExecutable();
        Console.WriteLine("正在完成客户端更新...");
        int code = RunGit(git, repoDir, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit");
        if (code != 0)
        {
            RunGit(git, repoDir, "merge", "--abort");
            RunGit(git, repoDir, "fetch", "--prune");
            string upstream = RunGitCapture(git, repoDir, "rev-parse", "--abbrev-ref", "@{u}").Trim();
            if (string.IsNullOrEmpty(upstream) || upstream.Contains(" "))
            {
                upstream = "origin/main";
            }
            if (Directory.Exists(Path.Combine(repoDir, "mods")))
            {
                RunGit(git, repoDir, "checkout", upstream, "--", "mods");
            }
            code = RunGit(git, repoDir, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit");
            if (code != 0)
            {
                Console.WriteLine("pull 仍失败，强制同步到上游...");
                RunGit(git, repoDir, "fetch", "--prune");
                RunGit(git, repoDir, "reset", "--hard", upstream);
                RunGit(git, repoDir, "clean", "-fd");
            }
        }

        if (File.Exists(exePath))
        {
            ProcessStartInfo start = new ProcessStartInfo(exePath);
            start.UseShellExecute = false;
            start.WorkingDirectory = repoDir;
            Process.Start(start);
        }
        return 0;
    }

    private static int RunGit(string git, string repoDir, params string[] arguments)
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo(git);
            info.Arguments = string.Join(" ", arguments);
            info.WorkingDirectory = repoDir;
            info.UseShellExecute = false;
            info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            using (Process process = Process.Start(info))
            {
                process.WaitForExit();
                return process.ExitCode;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[SweetPotatoClient-Manager] git 执行失败：" + e.Message);
            return -1;
        }
    }

    private static string RunGitCapture(string git, string repoDir, params string[] arguments)
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo(git);
            info.Arguments = string.Join(" ", arguments);
            info.WorkingDirectory = repoDir;
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            using (Process process = Process.Start(info))
            {
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return output;
            }
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
    private static int ApplyUpdateWithPull(string sourcePath, string targetPath, string launcherPidText, string repoDir)
    {
        int pid;
        int.TryParse(launcherPidText, out pid);
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);
        while (pid > 0 && ProcessExists(pid) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
        }

        try
        {
            Console.WriteLine("正在执行 git pull ...");
            ProcessStartInfo git = new ProcessStartInfo(ResolveGitExecutable());
            git.Arguments = "-c pull.rebase=false pull --no-rebase --no-edit";
            git.WorkingDirectory = repoDir;
            git.UseShellExecute = false;
            git.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            using (Process process = Process.Start(git))
            {
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    Console.Error.WriteLine("[SweetPotatoClient-Manager] git pull 返回 " + process.ExitCode + "，可稍后在更新器里重试。");
                }
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[SweetPotatoClient-Manager] git pull 失败：" + e.Message);
        }

        return ApplyUpdate(sourcePath, targetPath, "0");
    }
    private static int ApplyUpdate(string sourcePath, string targetPath, string launcherPidText)
    {
        string dir = Path.GetDirectoryName(targetPath);
        int pid;
        int.TryParse(launcherPidText, out pid);
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);
        while (pid > 0 && ProcessExists(pid) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
        }
        DateTime copyDeadline = DateTime.UtcNow.AddSeconds(30);
        Exception last = null;
        while (DateTime.UtcNow < copyDeadline)
        {
            try
            {
                File.Copy(sourcePath, targetPath, true);
                last = null;
                break;
            }
            catch (Exception e)
            {
                last = e;
                Thread.Sleep(250);
            }
        }
        if (last != null)
        {
            Log(dir, "替换失败：" + last.Message);
            Console.Error.WriteLine("[SweetPotatoClient-Manager] 替换失败：" + last.Message);
            Console.Error.WriteLine("新版本文件：" + sourcePath);
            Console.Error.WriteLine("请手动把它复制为：" + targetPath);
            return 4;
        }
        try
        {
            File.Delete(sourcePath);
        }
        catch (Exception)
        {
            // 删不掉也无妨
        }
        try
        {
            // 始终继承当前控制台：新版本会接在原窗口里运行，不会另开窗口也不会“看起来没起来”
            ProcessStartInfo startInfo = new ProcessStartInfo(targetPath);
            startInfo.UseShellExecute = false;
            startInfo.WorkingDirectory = Path.GetDirectoryName(targetPath);
            Process.Start(startInfo);
        }
        catch (Exception)
        {
            // 文件已替换，用户可手动启动
        }
        return 0;
    }


    private static void Log(string dir, string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(dir, "update-apply.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
        }
        catch (Exception)
        {
            // 忽略日志失败
        }
    }

    private static bool ProcessExists(int pid)
    {
        try
        {
            using (Process process = Process.GetProcessById(pid))
            {
                return !process.HasExited;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void CleanupStaleUpdate(string exeDir)
    {
        string name = Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName);
        TryDelete(Path.Combine(exeDir, name + ".new"));
        TryDelete(Path.Combine(exeDir, name + ".old"));
    }

    private static void TryDelete(string path)
    {
        for (int attempt = 0; attempt < 15; attempt++)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }
                File.Delete(path);
                return;
            }
            catch (Exception)
            {
                Thread.Sleep(300);
            }
        }
    }
}