package top.lsfstudio.spcupdater;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.time.Duration;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.function.Consumer;

/** SweetPotatoClient 更新器（控制台 TUI）。 */
public final class Main {
    private static final int MAX_STAT_LINES = 20;
    private static final int MAX_CHANGES_SHOWN = 15;
    private static final int MAX_RELEASE_BODY_LINES = 12;

    private volatile Path client;
    private volatile PclConfig pcl;
    private Path explicitClient;
    private final CountDownLatch cloudReady = new CountDownLatch(1);
    private final CountDownLatch fetchReady = new CountDownLatch(1);
    private volatile String fetchError = "";

    private volatile ReleaseClient.Release latestRelease;
    private volatile String latestReleaseError = "";
    private boolean autoMode;
    private boolean safeMode;
    private boolean optionsBackupActive;
    private volatile String playerName = "";

    private Main(Path client) {
        this.client = client;
        this.pcl = client == null ? null : new PclConfig(client);
    }

    public static void main(String[] args) {
        if (args.length > 0) {
            switch (args[0]) {
                case "--apply-update" -> {
                    if (args.length >= 4) {
                        System.exit(Launcher.applyUpdate(args[1], args[2], args[3]));
                    }
                    return;
                }
                case "--apply-update-pull" -> {
                    if (args.length >= 5) {
                        System.exit(Launcher.applyUpdatePull(args[1], args[2], args[3], args[4]));
                    }
                    return;
                }
                case "--clear-console" -> {
                    Launcher.clearConsole();
                    return;
                }
                default -> {
                }
            }
        }
        boolean wantColor = true;
        boolean forceColor = false;
        boolean autoYes = false;
        boolean consoleMode = false;
        boolean openBrowser = true;
        boolean safeMode = false;
        String command = "";
        Path clientArg = null;
        for (String arg : args) {
            switch (arg) {
                case "--no-color" -> wantColor = false;
                case "--safe" -> safeMode = true;
                case "--console" -> consoleMode = true;
                case "--no-browser" -> openBrowser = false;
                case "updater-update" -> command = "updater-update";
                case "--color" -> forceColor = true;
                case "--version", "-v" -> {
                    System.out.println(UpdaterInfo.VERSION);
                    return;
                }
                case "--help", "-h" -> {
                    printHelp();
                    return;
                }
                default -> {
                    if (arg.startsWith("--client=")) {
                        clientArg = Path.of(arg.substring("--client=".length()));
                    } else if (arg.equalsIgnoreCase("update")) {
                        command = "update";
                    } else if (arg.equalsIgnoreCase("-y") || arg.equalsIgnoreCase("--yes")) {
                        autoYes = true;
                    }
                }
            }
        }
        Ui.init(wantColor, forceColor);
        Main app = new Main(null);
        app.explicitClient = clientArg;
        app.autoMode = autoYes;
        app.safeMode = safeMode;
        app.loadPlayerName();
        if ("update".equals(command)) {
            app.client = app.resolveClientPath();
            if (app.client != null) {
                OptionsBackup.restorePending(app.client);
            }
            app.pcl = new PclConfig(app.client);
            app.runCliUpdate();
        } else if ("updater-update".equals(command)) {
            app.client = app.resolveClientPath();
            if (app.client != null) {
                OptionsBackup.restorePending(app.client);
            }
            app.pcl = new PclConfig(app.client);
            app.updateUpdater();
        } else if (consoleMode) {
            app.startInteractive();
        } else {
            app.startWebUi(openBrowser);
        }
    }

    private void startWebUi(boolean openBrowser) {
        Git.startReadyMonitor();
        Git.awaitReady(30_000L);
        Ui.clear();
        Ui.banner();
        Ui.println("  made by " + UpdaterInfo.AUTHOR);
        Ui.println();
        Ui.println("  正在检查客户端文件......");
        client = resolveClientPathForWebUi();
        if (client != null) {
            OptionsBackup.restorePending(client);
        }
        pcl = client == null ? null : new PclConfig(client);
        removeStaleOldExe();
        if (client == null) {
            Ui.println("  未检测到客户端，WebUI 将打开安装页。");
        }
        try (WebUiServer server = new WebUiServer(this, openBrowser)) {
            server.startAndWait();
        } catch (Exception e) {
            Ui.println(Ui.red("  WebUI 启动失败：" + e.getMessage()));
            Ui.pause("按 Enter 退出...");
        }
    }

    /**
     * WebUI 启动时不能像 TUI 那样停下等待输入：
     * 找到就用，找不到返回 null，由 boot 安装页处理。
     */
    private Path resolveClientPathForWebUi() {
        if (explicitClient != null) {
            Path explicit = explicitClient.toAbsolutePath().normalize();
            if (isUsableClient(explicit)) {
                writeClientEnvironment(explicit);
                return explicit;
            }
            Ui.println(Ui.yellow("  --client 指定的目录不是有效客户端：" + explicit));
        }

        Path envClient = null;
        String envPath = System.getenv("SweetPotatoClient_PATH");
        if (envPath != null && !envPath.isBlank()) {
            envClient = usableClientPath(envPath);
            if (envClient == null) {
                Ui.println(Ui.yellow("  环境变量 SweetPotatoClient_PATH 无效：" + envPath));
            }
        }
        if (envClient == null) {
            String userEnv = queryUserEnvironment("SweetPotatoClient_PATH");
            if (userEnv != null && !userEnv.isBlank()
                    && (envPath == null || !userEnv.equalsIgnoreCase(envPath))) {
                envClient = usableClientPath(userEnv);
                if (envClient == null) {
                    Ui.println(Ui.yellow("  用户变量 SweetPotatoClient_PATH 无效：" + userEnv));
                }
            }
        }

        Path self = Launcher.selfExe();
        Path[] candidates = { self == null ? null : self.getParent(), Path.of("").toAbsolutePath() };
        for (Path candidate : candidates) {
            if (candidate != null && isUsableClient(candidate)) {
                Path local = candidate.toAbsolutePath().normalize();
                if (envClient == null || !isSameDirectory(envClient, local)) {
                    writeClientEnvironment(local);
                }
                return local;
            }
        }
        return envClient;
    }

    public Path clientPath() {
        return client;
    }

    public PclConfig pclConfig() {
        return pcl;
    }

    public String playerName() {
        return playerName == null ? "" : playerName;
    }

    /** 启动时读取 SweetPotatoClient_PlayerName；缺失时保持空字符串，由页面弹窗提醒。 */
    public void loadPlayerName() {
        String value = System.getenv("SweetPotatoClient_PlayerName");
        if (value == null || value.isBlank()) {
            value = queryUserEnvironment("SweetPotatoClient_PlayerName");
        }
        playerName = value == null ? "" : value.trim();
        Git.setPlayerName(playerName);
    }

    /** 页面保存玩家名：写入用户变量，并立即用于 Git 兜底身份。 */
    public String savePlayerName(String value) throws Exception {
        String name = value == null ? "" : value.trim();
        if (name.isEmpty()) {
            throw new IllegalArgumentException("玩家名不能为空");
        }
        if (name.length() > 32) {
            throw new IllegalArgumentException("玩家名不能超过 32 个字符");
        }
        if (name.indexOf('\n') >= 0 || name.indexOf('\r') >= 0) {
            throw new IllegalArgumentException("玩家名包含非法字符");
        }
        setUserEnvironment("SweetPotatoClient_PlayerName", name);
        playerName = name;
        Git.setPlayerName(name);
        return name;
    }

    /** 启动流程：艺术字 → 检查客户端文件 → 解析路径 → 清屏进入主菜单。 */
    private void startInteractive() {
        Git.startReadyMonitor();
        Git.awaitReady(30_000L);
        Ui.clear();
        Ui.banner();
        Ui.println("  made by " + UpdaterInfo.AUTHOR);
        Ui.println();
        Ui.println("  正在检查客户端文件......");
        client = resolveClientPath();
        if (client != null) {
            OptionsBackup.restorePending(client);
        }
        pcl = new PclConfig(client);
        removeStaleOldExe();
        Ui.clear();
        run();
    }

    /**
     * 解析客户端目录：
     * A. 环境变量 SweetPotatoClient_PATH
     * B. Manager.exe 同级目录是否为客户端（json / jar / .git）
     * 都不满足时提示用户输入路径或 install（文件选择器 + git clone）。
     */
    private Path resolveClientPath() {
        if (!Git.ready()) {
            Git.startReadyMonitor();
            Git.awaitReady(30_000L);
        }
        if (explicitClient != null) {
            Path explicit = explicitClient.toAbsolutePath().normalize();
            if (isUsableClient(explicit)) {
                writeClientEnvironment(explicit);
                return explicit;
            }
            if (isClientDir(explicit)) {
                return explicit;
            }
            Ui.println(Ui.red("  --client 指定的目录不是客户端：" + explicit));
        }
        Path envClient = null;
        String envPath = System.getenv("SweetPotatoClient_PATH");
        if (envPath == null || envPath.isBlank()) {
            envPath = queryUserEnvironment("SweetPotatoClient_PATH");
        }
        if (envPath != null && !envPath.isBlank()) {
            Path fromEnv = Path.of(envPath).toAbsolutePath().normalize();
            if (Files.isDirectory(fromEnv) && isUsableClient(fromEnv)) {
                envClient = fromEnv;
            } else {
                Ui.println(Ui.yellow("  环境变量 SweetPotatoClient_PATH 无效或不是有效的客户端仓库：" + fromEnv));
            }
        }
        Path self = Launcher.selfExe();
        Path[] candidates = { self == null ? null : self.getParent(), Path.of("").toAbsolutePath() };
        Path localClient = null;
        for (Path candidate : candidates) {
            if (candidate != null && isUsableClient(candidate)) {
                localClient = candidate.toAbsolutePath().normalize();
                break;
            }
        }
        if (localClient != null) {
            if (envClient != null && !isSameDirectory(envClient, localClient)) {
                Ui.println(Ui.yellow("  环境变量路径与 Manager 所在客户端不一致，改用 Manager 所在目录。"));
                Ui.println(Ui.gray("    环境变量：" + envClient));
                Ui.println(Ui.gray("    实际使用：" + localClient));
                writeClientEnvironment(localClient);
            } else if (envClient == null) {
                Ui.println("  当前目录是客户端：" + Ui.gray(localClient.toString()));
                writeClientEnvironment(localClient);
            } else {
                Ui.println("  使用环境变量 SweetPotatoClient_PATH：" + Ui.gray(localClient.toString()));
            }
            return localClient;
        }
        if (envClient != null) {
            Ui.println("  使用环境变量 SweetPotatoClient_PATH：" + Ui.gray(envClient.toString()));
            return envClient;
        }
        while (true) {
            String prompt = "未检测到客户端实例，输入 " + Ui.cyan("path") + " 手动选择路径或输入 "
                    + Ui.cyan("install") + " 进行全新安装：";
            String line = Ui.readMarked(prompt);
            if (line == null) {
                System.exit(1);
            }
            String text = line.trim().replace("\"", "");
            if (text.isEmpty()) {
                continue;
            }
            if (text.equalsIgnoreCase("install")) {
                if (!ensureGitReadyForPicker()) {
                    continue;
                }
                Path installed = installClient();
                if (installed != null) {
                    return installed;
                }
                continue;
            }
            if (text.equalsIgnoreCase("path")) {
                if (!ensureGitReadyForPicker()) {
                    continue;
                }
                String chosen = pickFolder("选择 SweetPotatoClient 路径");
                if (chosen == null || chosen.isBlank()) {
                    continue;
                }
                Path dir = Path.of(chosen.trim()).toAbsolutePath().normalize();
                if (isUsableClient(dir)) {
                    writeClientEnvironment(dir);
                    return dir;
                }
                Ui.println(Ui.red("  该路径不是 SweetPotatoClient Git 客户端，请重新选择。"));
                continue;
            }
            // 兼容直接输入路径
            Path dir = Path.of(text).toAbsolutePath().normalize();
            if (isUsableClient(dir)) {
                writeClientEnvironment(dir);
                return dir;
            }
            Ui.println(Ui.red("  该路径不是 SweetPotatoClient Git 客户端，请重新输入。"));
        }
    }

    /** 清理上一次自替换留下的 <exe>.old（可能当时还被占用）。 */
    private static void removeStaleOldExe() {
        Path self = Launcher.selfExe();
        if (self == null) {
            return;
        }
        Path old = self.resolveSibling(self.getFileName().toString() + ".old");
        for (int attempt = 0; attempt < 10; attempt++) {
            try {
                if (!Files.exists(old)) {
                    return;
                }
                Files.delete(old);
                return;
            } catch (Exception e) {
                try {
                    Thread.sleep(300);
                } catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                    return;
                }
            }
        }
    }
    /** path/install 回车后：打印 Git 状态，等待就绪后再唤起选择器。 */
    private static boolean ensureGitReadyForPicker() {
        Ui.println("  正在检查 Git 状态......");
        if (!Git.ready()) {
            Ui.println("  " + Ui.yellow("等待 Git 就绪..."));
            if (!Git.awaitReady(180_000L)) {
                Ui.println(Ui.red("  Git 未就绪，无法继续。"));
                return false;
            }
        }
        Ui.println("  " + Ui.green("Git 已就绪"));
        return true;
    }
    /** 严格校验：是 git 仓库、根目录一致、origin 指向 SweetPotatoClient（不是 Updater）。 */
    private static Path usableClientPath(String text) {
        try {
            Path path = Path.of(text.trim().replace("\"", "")).toAbsolutePath().normalize();
            return Files.isDirectory(path) && isUsableClient(path) ? path : null;
        } catch (Exception e) {
            return null;
        }
    }

    public static boolean isUsableClient(Path dir) {
        try {
            if (!Files.isDirectory(dir) || !Files.isDirectory(dir.resolve(".git"))) {
                return false;
            }
            Git.Result top = Git.run(dir, "rev-parse", "--show-toplevel");
            if (!top.ok() || top.first().isBlank()) {
                return false;
            }
            Path topPath = Path.of(top.first().trim()).toAbsolutePath().normalize();
            if (!isSameDirectory(topPath, dir)) {
                return false;
            }
            Git.Result remote = Git.run(dir, "remote", "get-url", "origin");
            if (!remote.ok()) {
                return false;
            }
            String url = remote.first().toLowerCase(java.util.Locale.ROOT);
            return url.contains("sweetpotatoclient") && !url.contains("updater");
        } catch (Exception e) {
            return false;
        }
    }

    private static boolean isSameDirectory(Path a, Path b) {
        try {
            return Files.isSameFile(a, b);
        } catch (Exception e) {
            return a.toAbsolutePath().normalize().equals(b.toAbsolutePath().normalize());
        }
    }
    private static boolean isClientDir(Path dir) {
        if (dir == null || !Files.isDirectory(dir)) {
            return false;
        }
        if (Files.isRegularFile(dir.resolve("SweetPotatoClient.json"))) {
            return true;
        }
        if (Files.isDirectory(dir.resolve(".git"))) {
            return true;
        }
        try (var stream = Files.list(dir)) {
            return stream.anyMatch(path -> path.getFileName().toString().toLowerCase().endsWith(".jar"));
        } catch (Exception e) {
            return false;
        }
    }

    private void writeClientEnvironment(Path dir) {
        writeClientEnvironment(dir, Ui::println);
    }

    /** 写入三套用户环境变量；失败时抛异常且不清理自释放工具。 */
    public boolean writeClientEnvironment(Path dir, Consumer<String> log) {
        try {
            if (userEnvironmentMatches(dir)) {
                Path existingGit = findClientGit(dir);
                if (existingGit != null) {
                    Git.setExecutable(existingGit.toString());
                }
                log.accept("环境变量已是目标值，跳过写入。");
                return true;
            }
            setUserEnvironment("SweetPotatoClient_PATH", dir.toString());
            setUserEnvironment(
                    "SweetPotatoClient_Git_PATH",
                    dir.resolve("git").toString()
            );
            setUserEnvironment(
                    "SweetPotatoClient_Java_PATH",
                    dir.resolve("jdk-25.0.5.0.3").toString()
            );

            Path git = findClientGit(dir);
            if (git != null) {
                Git.setExecutable(git.toString());
            }

            cleanupSelfRelease(dir, git);
            log.accept("已更新环境变量：SweetPotatoClient_PATH / _Git_PATH / _Java_PATH");
            return true;
        } catch (Exception e) {
            log.accept("写入环境变量失败：" + e.getMessage());
            return false;
        }
    }
    private static boolean userEnvironmentMatches(Path dir) {
        String expectedClient = dir.toString();
        String expectedGit = dir.resolve("git").toString();
        String expectedJava = dir.resolve("jdk-25.0.5.0.3").toString();
        return samePath(queryUserEnvironment("SweetPotatoClient_PATH"), expectedClient)
                && samePath(queryUserEnvironment("SweetPotatoClient_Git_PATH"), expectedGit)
                && samePath(queryUserEnvironment("SweetPotatoClient_Java_PATH"), expectedJava);
    }

    private static boolean samePath(String left, String right) {
        return left != null && right != null && left.trim().equalsIgnoreCase(right.trim());
    }

    private static String queryUserEnvironment(String name) {
        try {
            Process process = new ProcessBuilder(
                    "reg", "query", "HKCU\\Environment", "/v", name)
                    .redirectErrorStream(true)
                    .start();
            byte[] bytes;
            try (var input = process.getInputStream()) {
                bytes = input.readAllBytes();
            }
            process.waitFor(3, java.util.concurrent.TimeUnit.SECONDS);
            String text = new String(bytes, java.nio.charset.Charset.defaultCharset());
            for (String line : text.split("\\R")) {
                int marker = line.indexOf("REG_SZ");
                if (marker >= 0) {
                    String value = line.substring(marker + "REG_SZ".length()).trim();
                    if (!value.isEmpty()) {
                        return value;
                    }
                }
            }
        } catch (Exception ignored) {
            // 查询失败时退回 setx
        }
        return null;
    }

    private static void setUserEnvironment(String name, String value) throws Exception {
        Process process = new ProcessBuilder("setx", name, value)
                .redirectErrorStream(true)
                .start();
        boolean finished = process.waitFor(8, java.util.concurrent.TimeUnit.SECONDS);
        if (!finished) {
            process.destroyForcibly();
            throw new IOException("setx 超时：" + name);
        }
        if (process.exitValue() != 0) {
            throw new IOException("setx 失败：" + name + " (exit " + process.exitValue() + ")");
        }
    }

    private static Path findClientGit(Path dir) {
        Path[] candidates = {
                dir.resolve("git").resolve("cmd").resolve("git.exe"),
                dir.resolve("git").resolve("bin").resolve("git.exe"),
                dir.resolve("git").resolve("git.exe"),
                dir.resolve("git.exe")
        };
        for (Path candidate : candidates) {
            if (Files.isRegularFile(candidate)) {
                return candidate;
            }
        }
        return null;
    }

    /** 客户端安装成功后清理自释放的 MinGit / Java；运行时删除延迟到进程退出。 */
    private static void cleanupSelfRelease(Path clientDir, Path installedGit) {
        String localAppData = System.getenv("LOCALAPPDATA");
        if (localAppData == null || localAppData.isBlank()) {
            return;
        }

        Path updaterDir = Path.of(localAppData, "SweetPotatoClient-Manager");
        Path bundledGit = updaterDir.resolve("git");
        Path bundledRuntime = updaterDir.resolve("runtime");
        boolean installedGitExists = installedGit != null
                && Files.isRegularFile(installedGit);
        boolean installedJavaExists = Files.isRegularFile(
                clientDir.resolve("jdk-25.0.5.0.3")
                        .resolve("bin")
                        .resolve("java.exe")
        );

        if (!installedGitExists) {
            return;
        }

        try {
            deleteRecursively(bundledGit);
        } catch (Exception ignored) {
            // 延迟清理脚本会再试
        }

        try {
            Path script = Files.createTempFile("spc-cleanup-", ".cmd");
            String pid = String.valueOf(ProcessHandle.current().pid());
            java.util.List<String> lines = new ArrayList<>();
            lines.add("@echo off");
            lines.add("setlocal");
            lines.add(":wait_spc");
            lines.add("tasklist /FI \"PID eq " + pid + "\" /NH 2>nul | findstr /C:\"" + pid + "\" >nul");
            lines.add("if not errorlevel 1 (");
            lines.add("  timeout /t 1 /nobreak >nul");
            lines.add("  goto wait_spc");
            lines.add(")");
            lines.add("rmdir /s /q \"%LOCALAPPDATA%\\SweetPotatoClient-Manager\\git\" 2>nul");
            if (installedJavaExists) {
                lines.add("rmdir /s /q \"%LOCALAPPDATA%\\SweetPotatoClient-Manager\\runtime\" 2>nul");
            }
            lines.add("del \"%~f0\" 2>nul");
            lines.add("");
            String content = String.join("\r\n", lines);
            Files.writeString(script, content, java.nio.charset.StandardCharsets.US_ASCII);
            ProcessBuilder builder = new ProcessBuilder(
                    "cmd.exe", "/c", script.toString()
            );
            builder.redirectOutput(ProcessBuilder.Redirect.DISCARD);
            builder.redirectError(ProcessBuilder.Redirect.DISCARD);
            builder.start();
        } catch (Exception ignored) {
            // 下一次启动 Manager 也会再次清理 runtime
        }
    }

    private static void deleteRecursively(Path path) throws IOException {
        if (!Files.exists(path)) {
            return;
        }
        try (var stream = Files.walk(path)) {
            stream.sorted(java.util.Comparator.reverseOrder()).forEach(item -> {
                try {
                    Files.deleteIfExists(item);
                } catch (IOException ignored) {
                    // 被占用时留给延迟清理
                }
            });
        }
    }

    /** 控制台 install：选择 versions 目录后交给公共安装逻辑。 */
    private Path installClient() {
        String chosen = pickFolder("选择客户端安装位置（例如 D:\\minecraft\\.minecraft\\versions）");
        if (chosen == null || chosen.isBlank()) {
            Ui.println("  已取消安装。");
            return null;
        }
        return installClientAt(chosen, Ui::println);
    }

    /**
     * 安装/复用客户端：选择目录下创建 SweetPotatoClient，
     * 写入三套环境变量并清理自释放工具。WebUI 也调用此方法。
     */
    public Path installClientAt(String selectedPath, Consumer<String> log) {
        if (selectedPath == null || selectedPath.isBlank()) {
            log.accept("安装路径为空。");
            return null;
        }

        Path selected = Path.of(selectedPath.trim()).toAbsolutePath().normalize();
        Path dir = selected;

        if (dir.getFileName() == null
                || !dir.getFileName().toString().equalsIgnoreCase("SweetPotatoClient")) {
            dir = dir.resolve("SweetPotatoClient");
        }

        if (Files.isDirectory(dir) && isUsableClient(dir)) {
            log.accept("检测到已有客户端，更新环境变量：" + dir);
            writeClientEnvironment(dir, log);
            client = dir;
            pcl = new PclConfig(dir);
            return dir;
        }

        try {
            if (Files.exists(dir) && Files.isDirectory(dir)) {
                try (var stream = Files.list(dir)) {
                    if (stream.findAny().isPresent()) {
                        log.accept("目标目录已存在且不是有效的 SweetPotatoClient Git 客户端：" + dir);
                        return null;
                    }
                }
            }
        } catch (Exception ignored) {
            // 交给 git clone 报错
        }

        if (!Git.ready()) {
            log.accept("等待 Git 就绪......");
            if (!Git.awaitReady(180_000L)) {
                log.accept("Git 未就绪，无法克隆客户端。");
                return null;
            }
        }

        log.accept("正在克隆客户端到：" + dir);
        try {
            Process process = new ProcessBuilder(Git.executable(), "clone",
                    "https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient.git",
                    dir.toString())
                    .redirectErrorStream(true)
                    .start();
            try (var reader = new java.io.BufferedReader(new java.io.InputStreamReader(
                    process.getInputStream(), java.nio.charset.StandardCharsets.UTF_8))) {
                String line;
                while ((line = reader.readLine()) != null) {
                    log.accept(line);
                }
            }
            if (process.waitFor() != 0) {
                log.accept("克隆失败，请检查网络后重试。");
                return null;
            }
        } catch (Exception e) {
            log.accept("克隆失败：" + e.getMessage());
            return null;
        }

        if (!isUsableClient(dir)) {
            log.accept("克隆完成但未检测到 SweetPotatoClient Git 客户端：" + dir);
            return null;
        }

        writeClientEnvironment(dir, log);
        client = dir;
        pcl = new PclConfig(dir);
        return dir;
    }

    /** WebUI 切换到已有客户端，并同步环境变量。 */
    public boolean selectClientAt(String selectedPath, Consumer<String> log) {
        if (selectedPath == null || selectedPath.isBlank()) {
            log.accept("路径为空。");
            return false;
        }
        Path dir = Path.of(selectedPath.trim()).toAbsolutePath().normalize();
        if (!isUsableClient(dir)) {
            log.accept("不是有效的 SweetPotatoClient Git 客户端：" + dir);
            return false;
        }
        client = dir;
        pcl = new PclConfig(dir);
        writeClientEnvironment(dir, log);
        log.accept("已切换客户端：" + dir);
        return true;
    }
    private static String pickFolder(String title) {
        String preset = System.getenv("SPC_PICK_DIR");
        if (preset != null && !preset.isBlank()) {
            return preset;
        }
        String safeTitle = title == null ? "" : title.replace("'", "''");
        String script = String.join("\n",
                "Add-Type -AssemblyName System.Windows.Forms",
                "$f = New-Object System.Windows.Forms.FolderBrowserDialog",
                "$f.Description = '" + safeTitle + "'",
                "if ($f.ShowDialog() -eq 'OK') {",
                "  [IO.File]::WriteAllText($args[0], $f.SelectedPath, (New-Object Text.UTF8Encoding $false))",
                "}");
        Path scriptFile = null;
        Path resultFile = null;
        try {
            Path dir = Path.of(System.getProperty("java.io.tmpdir"));
            scriptFile = dir.resolve("spc-pick-folder-" + ProcessHandle.current().pid() + ".ps1");
            resultFile = dir.resolve("spc-pick-folder-" + ProcessHandle.current().pid() + ".txt");
            Files.deleteIfExists(resultFile);
            // PowerShell 5.1 读无 BOM 的 .ps1 会按 ANSI 解析，中文会乱码，这里带 BOM 写入
            Files.write(scriptFile, ("\uFEFF" + script).getBytes(java.nio.charset.StandardCharsets.UTF_8));
            ProcessBuilder builder = new ProcessBuilder("powershell.exe", "-NoProfile", "-NonInteractive",
                    "-STA", "-ExecutionPolicy", "Bypass", "-File", scriptFile.toString(), resultFile.toString());
            builder.redirectErrorStream(true);
            builder.redirectOutput(ProcessBuilder.Redirect.DISCARD);
            Process process = builder.start();
            process.waitFor(120, java.util.concurrent.TimeUnit.SECONDS);
            if (!Files.isRegularFile(resultFile)) {
                return null;
            }
            String output = Files.readString(resultFile, java.nio.charset.StandardCharsets.UTF_8).trim();
            return output.isEmpty() ? null : output;
        } catch (Exception e) {
            return null;
        } finally {
            try {
                Files.deleteIfExists(scriptFile);
                Files.deleteIfExists(resultFile);
            } catch (Exception ignored) {
                // 忽略清理失败
            }
        }
    }

    private static void printHelp() {
        System.out.println("SweetPotatoClient Manager " + UpdaterInfo.VERSION);
        System.out.println();
        System.out.println("用法：SweetPotatoClient-Manager.exe [选项]");
        System.out.println();
        System.out.println("  启动器默认打开本机 WebUI（随机端口，自动调用浏览器）。");
        System.out.println();
        System.out.println("  --client=<目录>   指定 SweetPotatoClient 根目录（默认自动查找）");
        System.out.println("  --console         改用旧的控制台 TUI");
        System.out.println("  --no-browser      WebUI 启动后不自动打开浏览器");
        System.out.println("  --color           强制彩色输出（默认自动检测）");
        System.out.println("  --no-color        关闭颜色（也可设置 NO_COLOR 环境变量）");
        System.out.println("  --version         显示更新器版本");
        System.out.println("  update [-y]       直接执行客户端更新（-y 自动确认，无交互）");
        System.out.println("  updater-update    直接更新更新器本身");
        System.out.println("  --help            显示帮助");
    }

    /** 优先找 remote 指向 SweetPotatoClient（不是 Updater）的仓库。 */
    private static Path resolveClient(Path explicit) {
        if (explicit != null) {
            Path target = explicit.toAbsolutePath().normalize();
            if (Files.isDirectory(target.resolve(".git"))) {
                return target;
            }
            Path repo = walkUpForAnyRepo(target);
            return repo != null ? repo : target;
        }
        List<Path> primary = new ArrayList<>();
        primary.add(Path.of("").toAbsolutePath().normalize());
        Path envDir = envExeDir();
        if (envDir != null) {
            primary.add(envDir);
            if (envDir.getParent() != null) {
                primary.add(envDir.getParent());
            }
        }
        List<Path> secondary = new ArrayList<>();
        Path exeDir = exeDir();
        if (exeDir != null) {
            secondary.add(exeDir);
            if (exeDir.getParent() != null) {
                secondary.add(exeDir.getParent());
            }
        }
        for (Path seed : primary) {
            Path candidate = walkUpForClientRepo(seed);
            if (candidate != null) {
                return candidate;
            }
        }
        for (Path seed : primary) {
            Path candidate = walkUpForAnyRepo(seed);
            if (candidate != null) {
                return candidate;
            }
        }
        for (Path seed : secondary) {
            Path candidate = walkUpForClientRepo(seed);
            if (candidate != null) {
                return candidate;
            }
        }
        for (Path seed : secondary) {
            Path candidate = walkUpForAnyRepo(seed);
            if (candidate != null) {
                return candidate;
            }
        }
        return primary.get(0);
    }

    private static Path walkUpForAnyRepo(Path start) {
        Path current = start;
        while (current != null) {
            if (Files.isDirectory(current.resolve(".git"))) {
                return current;
            }
            current = current.getParent();
        }
        return null;
    }

    private static Path envExeDir() {
        String value = Launcher.selfExeEnv();
        if (value == null || value.isBlank()) {
            return null;
        }
        return Path.of(value).toAbsolutePath().normalize().getParent();
    }

    private static Path walkUpForClientRepo(Path start) {
        Path current = start;
        while (current != null) {
            if (Files.isDirectory(current.resolve(".git"))) {
                String url = remoteUrl(current);
                String lower = url == null ? "" : url.toLowerCase(Locale.ROOT);
                if (lower.contains("sweetpotatoclient") && !lower.contains("updater")) {
                    return current;
                }
            }
            current = current.getParent();
        }
        return null;
    }

    private static String remoteUrl(Path dir) {
        Git.Result result = Git.run(dir, "config", "--get", "remote.origin.url");
        return result.ok() && !result.first().isBlank() ? result.first() : null;
    }

    private static Path exeDir() {
        try {
            return ProcessHandle.current().info().command()
                    .map(Path::of)
                    .map(Path::getParent)
                    .orElse(null);
        } catch (Exception e) {
            return null;
        }
    }

    // ------------------------------------------------------------ 界面

    private void run() {
        if (!Git.available()) {
            Ui.println("  等待 Git 就绪......");
            Git.awaitReady(180_000L);
        }
        if (!Git.available()) {
            Ui.println(Ui.red("  Git 未就绪（内置 MinGit 释放失败）。"));
            Ui.pause("按 Enter 退出...");
            return;
        }
        if (!Git.isRepo(client)) {
            Ui.clear();
            Ui.println(Ui.red("  当前目录不是 git 仓库：" + client));
            Ui.println(Ui.gray("  请把 SweetPotatoClient-Manager.exe 放到 SweetPotatoClient 根目录，或用 --client=<目录> 指定。"));
            Ui.pause("按 Enter 退出...");
            return;
        }
        Git.ensureIdentity(client);
        startCloudCheck();
        startGitFetch();
        awaitCloudCheck(Duration.ofSeconds(6));
        awaitFetchReady(Duration.ofSeconds(3));
        while (true) {
            drawMenu();
            String choice = Ui.readLine("请选择 [1-5]");
            if (choice == null) {
                return;
            }
            switch (choice.trim()) {
                case "1" -> {
                    if (updateClient()) {
                        return;
                    }
                }
                case "2" -> {
                    if (updateUpdater()) {
                        return;
                    }
                }
                case "3" -> unlockConfig();
                case "4" -> relockConfig();
                case "5" -> {
                    return;
                }
                default -> {
                    // 忽略无效输入，重绘菜单
                }
            }
        }
    }

    /** 后台查询最新 Release，避免阻塞菜单。 */
    private void startCloudCheck() {
        Thread thread = new Thread(() -> {
            try {
                latestRelease = ReleaseClient.fetchLatest(Duration.ofSeconds(8));
                latestReleaseError = "";
            } catch (Exception e) {
                latestReleaseError = e.getMessage() == null ? e.getClass().getSimpleName() : e.getMessage();
            } finally {
                cloudReady.countDown();
            }
        }, "spc-cloud-check");
        thread.setDaemon(true);
        thread.start();
    }

    /** 后台刷新上游引用，避免主菜单显示过期的 origin/main。 */
    private void startGitFetch() {
        Thread thread = new Thread(() -> {
            try {
                Git.Result result = Git.runTimed(client, 8, "fetch", "--prune");
                if (!result.ok()) {
                    fetchError = result.first().isBlank() ? "刷新失败" : result.first();
                }
            } finally {
                fetchReady.countDown();
            }
        }, "spc-git-fetch");
        thread.setDaemon(true);
        thread.start();
    }

    private void awaitFetchReady(Duration timeout) {
        try {
            fetchReady.await(timeout.toMillis(), TimeUnit.MILLISECONDS);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    /** 首屏绘制前最多等一会儿云端版本，避免一直显示「查询中...」。 */
    private void awaitCloudCheck(Duration timeout) {
        try {
            cloudReady.await(timeout.toMillis(), TimeUnit.MILLISECONDS);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    private static String displayVersion(String tag) {
        if (tag == null || tag.isBlank()) {
            return "?";
        }
        return tag.startsWith("v") ? tag : "v" + tag;
    }

    private String cloudVersionText() {
        ReleaseClient.Release release = latestRelease;
        if (release != null) {
            return displayVersion(release.tag());
        }
        if (!latestReleaseError.isEmpty()) {
            return "未知（" + latestReleaseError + "）";
        }
        return "查询中...";
    }

    private boolean hasNewerUpdater() {
        ReleaseClient.Release release = latestRelease;
        return release != null && VersionUtil.isNewer(release.tag(), UpdaterInfo.VERSION);
    }

    private void drawMenu() {
        Ui.clear();
        Ui.banner();
        Ui.println(Ui.gray("  made by " + UpdaterInfo.AUTHOR));
        Ui.println();
        boolean newer = hasNewerUpdater();
        String gitState = Git.ready()
                ? Ui.green("（Git已就绪）")
                : Ui.yellow("（等待Git就绪...）");
        Ui.println("  更新器版本：" + Ui.cyan(UpdaterInfo.VERSION) + " " + gitState);
        Ui.println("  云端版本：" + (newer ? Ui.yellow(cloudVersionText() + "（有新版本）") : Ui.gray(cloudVersionText())));
        Ui.println("  更新器仓库：" + Ui.gray(UpdaterInfo.UPDATER_REPO));
        Ui.println("  客户端仓库：" + Ui.gray(UpdaterInfo.CLIENT_REPO));
        if (newer) {
            Ui.println("  " + Ui.yellow("提示：发现更新器新版本 " + displayVersion(latestRelease.tag()) + "，按 [2] 更新"));
        }
        Ui.println();
        Ui.println("  客户端：" + Ui.gray(client.toString()));
        String upstream = Git.upstream(client);
        int[] aheadBehind = Git.aheadBehind(client, upstream);
        Ui.println("  本地提交：" + Git.shortHash(client, "HEAD") + "  " + Ui.gray(Git.subject(client, "HEAD")));
        String fetchNote = fetchError.isEmpty() ? "" : "（刷新失败，显示缓存）";
        Ui.println("  上游提交：" + Git.shortHash(client, upstream) + "  " + Ui.gray(upstream + fetchNote));
        String state;
        if (aheadBehind[1] > 0) {
            state = Ui.yellow("落后上游 " + aheadBehind[1] + " 个提交");
        } else if (aheadBehind[0] > 0) {
            state = Ui.yellow("本地领先 " + aheadBehind[0] + " 个提交");
        } else {
            state = Ui.green("已与上游同步");
        }
        Ui.println("  状态：" + state);
        if (pcl.exists()) {
            Ui.println("  配置：" + (pcl.isReadOnly() ? Ui.green("已锁定（只读）") : Ui.yellow("已解锁（可写）")));
        } else {
            Ui.println("  配置：" + Ui.yellow("未生成（PCL/config.v1.yml 不存在）"));
        }
        Ui.println();
        Ui.println("  " + Ui.cyan("[1]") + " 更新 SweetPotatoClient");
        Ui.println("  " + Ui.cyan("[2]") + " 更新 SweetPotatoClient-Manager"
                + (newer ? Ui.yellow("  ← 新版本 " + displayVersion(latestRelease.tag())) : ""));
        Ui.println("  " + Ui.cyan("[3]") + " +W 解锁配置文件（PCL 修改设置前）");
        Ui.println("  " + Ui.cyan("[4]") + " -W 回锁配置文件（内置 JDK 路径 + 只读）");
        Ui.println("  " + Ui.cyan("[5]") + " 退出");
        Ui.println();
    }

    // ------------------------------------------------------------ 1 更新客户端

    private boolean updateClient() {
        Ui.title("更新 SweetPotatoClient");
        optionsBackupActive = false;
        reportProgress(3, "准备更新");
        if (!Git.ready()) {
            Ui.println("  等待 Git 就绪......");
            if (!Git.awaitReady(60_000L)) {
                Ui.println(Ui.red("  Git 未就绪，无法更新客户端。"));
                returnHome();
                return false;
            }
        }
        reportProgress(10, "Git 就绪");
        Ui.println("  正在从上游获取最新信息...");
        reportProgress(15, "获取上游信息");
        Git.Result fetch = Git.run(client, "fetch", "--prune");
        if (!fetch.ok()) {
            showOutput(fetch, "获取上游失败（网络或权限问题）：");
            returnHome();
            return false;
        }
        reportProgress(30, "已获取更新信息");
        String upstream = Git.upstream(client);
        int[] aheadBehind = Git.aheadBehind(client, upstream);
        Ui.println("  上游：" + Ui.gray(upstream));
        Ui.println();
        Ui.println("  上游最近提交：");
        Ui.println("    " + Git.commitLine(client, upstream));
        Ui.println("    " + Ui.yellow(Git.subject(client, upstream)));
        List<Git.FileChange> changes = Git.commitChanges(client, upstream);
        if (!changes.isEmpty()) {
            Ui.println();
            Ui.println("  文件变更：");
            int shown = Math.min(changes.size(), MAX_STAT_LINES);
            for (int i = 0; i < shown; i++) {
                Ui.println("    " + Ui.gray(describeChange(changes.get(i))));
            }
            if (changes.size() > shown) {
                Ui.println("    " + Ui.gray("... 其余 " + (changes.size() - shown) + " 项省略"));
            }
        }
        Ui.println();
        if (aheadBehind[1] == 0) {
            Ui.println("  " + Ui.green("已经与上游同步，无需更新。"));
            reportProgress(100, "已是最新");
            Ui.println();
            Ui.println("  本地提交：" + Git.shortHash(client, "HEAD") + "  " + Ui.gray(Git.subject(client, "HEAD")));
            Ui.println("  上游提交：" + Git.shortHash(client, upstream) + "  " + Ui.gray(upstream));
            Ui.println("  配置：" + (pcl.exists()
                    ? (pcl.isReadOnly() ? Ui.green("已锁定（只读）") : Ui.yellow("已解锁（可写）"))
                    : Ui.yellow("未生成")));
            if (aheadBehind[0] > 0) {
                Ui.println("  " + Ui.yellow("本地领先上游 " + aheadBehind[0] + " 个提交（未推送）"));
            }
            returnHome();
            return false;
        }
        Ui.println("  本地落后上游 " + aheadBehind[1] + " 个提交。");

        // 只提示「上游会改到」且本地有改动的文件
        List<String> incoming = Git.incomingPaths(client, upstream);
        List<String> conflicts = new ArrayList<>();
        for (String path : incoming) {
            if (Git.conflictsWithUpdate(client, upstream, path)) {
                conflicts.add(path);
            }
        }
        Path javaHome = Path.of(System.getProperty("java.home")).toAbsolutePath().normalize();
        boolean jdkLocked = false;
        if (javaHome.startsWith(client.toAbsolutePath().normalize())) {
            String rel = client.toAbsolutePath().normalize().relativize(javaHome).toString().replace('\\', '/');
            String prefix = rel + "/";
            jdkLocked = incoming.stream().anyMatch(path -> path.startsWith(prefix) || path.contains("jdk-"));
        }
        String updaterRel = updaterRelativePath();
        boolean updaterInIncoming = updaterRel != null
                && incoming.stream().anyMatch(path -> path.equalsIgnoreCase(updaterRel));
        if (updaterInIncoming) {
            conflicts.removeIf(path -> path.equalsIgnoreCase(updaterRel));
        }
        Ui.println();
        if (conflicts.isEmpty()) {
            Ui.println("  本地没有会被覆盖的冲突文件。");
        } else {
            Ui.println("  " + Ui.red("警告：以下 " + conflicts.size() + " 个本地文件与上游改动冲突，更新会丢弃本地版本："));
            int shown = Math.min(conflicts.size(), MAX_CHANGES_SHOWN);
            for (int i = 0; i < shown; i++) {
                Ui.println("    " + Ui.gray(conflicts.get(i)));
            }
            if (conflicts.size() > shown) {
                Ui.println("    " + Ui.gray("... 其余 " + (conflicts.size() - shown) + " 项省略"));
            }
        }
        if (jdkLocked) {
            Ui.println();
            Ui.println("  " + Ui.yellow("本次更新包含正在使用的 JDK，将在本进程退出后由助手完成更新并重启。"));
        }
        if (updaterInIncoming) {
            Ui.println();
            Ui.println("  " + Ui.yellow("本次更新包含更新器自身（" + updaterRel + "），将通过热替换完成。"));
        }
        Ui.println();
        if (!autoMode && !Ui.confirm("确认更新？(y/n)")) {
            Ui.println("  已取消。");
            returnHome();
            return false;
        }

        try {
            optionsBackupActive = OptionsBackup.create(client);
            if (optionsBackupActive) {
                Ui.println("  已备份 options.txt，更新完成后会覆盖恢复。");
            }
        } catch (Exception e) {
            optionsBackupActive = false;
            Ui.println(Ui.red("  备份 options.txt 失败，已取消更新：" + e.getMessage()));
            returnHome();
            return false;
        }

        if (jdkLocked) {
            return deferGitUpdate();
        }
        if (updaterInIncoming) {
            if (autoMode) {
                // 自动模式（已经从 .old 启动）：可执行文件路径已让出，继续普通 pull
            } else {
                Path renamed = renameRunningUpdater();
                if (renamed != null) {
                    Ui.println("  已把当前更新器重命名为 " + renamed.getFileName()
                            + "，正在以 update -y 热重启完成更新...");
                    if (spawnAutoUpdate(renamed)) {
                        return true;
                    }
                }
                return startUpdaterSelfUpdate(upstream, updaterRel);
            }
        }

        for (String path : conflicts) {
            boolean ok = Git.prepareForPull(client, path);
            Ui.println("    " + (ok ? Ui.gray("已丢弃本地改动：" + path) : Ui.red("无法处理：" + path)));
        }

        pcl.unlock();
        reportProgress(50, "拉取更新");
        Git.Result pull = Git.run(client, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit");
        if (!pull.ok()) {
            Ui.println();
            Ui.println("  " + Ui.yellow("git pull 失败，先尝试只把 mods 恢复为上游版本（不影响玩家配置）..."));
            if (recoverMods(upstream)) {
                pull = Git.run(client, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit");
            }
        }
        if (!pull.ok()) {
            Ui.println();
            Ui.println("  " + Ui.yellow("git pull 失败，尝试清理冲突文件后重试..."));
            List<String> retry = Git.conflicts(pull.lines());
            if (retry.isEmpty()) {
                showOutput(pull, "无法自动判断冲突文件：");
                if (!safeMode && (autoMode || Ui.confirm("是否强制同步到上游？会丢弃本地未提交的改动 (y/n)"))) {
                    if (forceSyncToUpstream(upstream)) {
                        returnHome();
                        return false;
                    }
                }
                pcl.relock();
                returnHome();
                return false;
            }
            for (String path : retry) {
                boolean ok = Git.prepareForPull(client, path);
                Ui.println("    " + (ok ? Ui.gray("已丢弃本地改动：" + path) : Ui.red("无法处理：" + path)));
            }
            pull = Git.run(client, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit");
        }
        if (!pull.ok()) {
            showOutput(pull, "更新失败：");
            boolean doForce;
            if (safeMode) {
                Ui.println("  WebUI 安全模式：不自动强制同步，请检查日志后手动处理。");
                doForce = false;
            } else if (autoMode) {
                Ui.println("  自动模式：强制同步到上游。");
                doForce = true;
            } else {
                doForce = Ui.confirm("更新失败且无法自动处理，是否强制同步到上游？会丢弃本地未提交的改动 (y/n)");
            }
            if (doForce && forceSyncToUpstream(upstream)) {
                returnHome();
                return false;
            }
            pcl.relock();
            returnHome();
            return false;
        }

        reportProgress(85, "应用文件");
        pcl.relock();
        reportProgress(95, "回锁配置");
        Ui.println();
        Ui.println("  " + Ui.green("更新完成！"));
        Ui.println("  当前提交：" + Git.shortHash(client, "HEAD") + "  " + Ui.gray(Git.subject(client, "HEAD")));
        Ui.println("  配置文件已重新回锁（只读）。");
        reportProgress(100, "更新完成");
        Ui.println();
        returnHome();
        return false;
    }

    /** 更新会覆盖正在运行的 JDK：退出，让 C# 助手在 JDK 解锁后 pull/强制同步并重启。 */
    private boolean deferGitUpdate() {
        try {
            Path exe = Launcher.selfExe();
            if (exe == null) {
                Ui.println(Ui.red("  无法定位当前 SweetPotatoClient-Manager.exe，无法延迟更新。"));
                returnHome();
                return false;
            }
            Path helper = createApplyHelper(exe);
            ProcessBuilder builder = new ProcessBuilder(
                    helper.toString(),
                    "--deferred-git",
                    client.toString(),
                    String.valueOf(launcherPid()),
                    exe.toString());
            builder.directory(client.toFile());
            builder.inheritIO();
            Git.applyIdentity(builder);
            builder.start();
            return true;
        } catch (Exception e) {
            Ui.println(Ui.red("  启动延迟更新助手失败：" + e.getMessage()));
            returnHome();
            return false;
        }
    }
    /**
     * 常见 pull 冲突来自 mods/：merge --abort → fetch → checkout 上游的 mods/，
     * 只覆盖 mods，不动 config 等玩家配置。
     */
    private boolean recoverMods(String upstream) {
        Git.run(client, "merge", "--abort");
        Git.Result fetch = Git.run(client, "fetch", "--prune");
        if (!fetch.ok()) {
            return false;
        }
        String target = upstream;
        if (target == null || target.isBlank()) {
            target = Git.upstream(client);
        }
        if (target == null || target.isBlank()) {
            return false;
        }
        if (!Files.isDirectory(client.resolve("mods"))) {
            return false;
        }
        Git.Result checkout = Git.run(client, "checkout", target, "--", "mods");
        if (!checkout.ok()) {
            showOutput(checkout, "恢复 mods 失败：");
            return false;
        }
        // 本地如果已经提交过 mods 改动，先把这个“恢复”提交掉，pull 时 mods 才能干净合并
        Git.Result staged = Git.run(client, "status", "--porcelain", "--", "mods");
        if (staged.ok() && staged.lines().stream().anyMatch(line -> !line.isBlank())) {
            Git.run(client, "commit", "-m", "同步 mods 到上游版本", "--", "mods");
        }
        Ui.println("  " + Ui.green("mods 已恢复为上游版本。"));
        return true;
    }
    /**
     * 无法自动处理的更新异常：强制把客户端同步到上游。
     * 会丢弃本地未提交的改动（git reset --hard），但不会删除被 .gitignore 忽略的文件（如 Manager.exe）。
     */
    private boolean forceSyncToUpstream(String upstream) {
        String target = upstream;
        if (target == null || target.isBlank()) {
            target = Git.upstream(client);
        }
        Ui.println();
        Ui.println("  正在强制同步到上游：" + Ui.gray(String.valueOf(target)));
        pcl.unlock();
        Git.Result fetch = Git.run(client, "fetch", "--prune");
        if (!fetch.ok()) {
            showOutput(fetch, "git fetch 失败，无法强制同步：");
            pcl.relock();
            return false;
        }
        Git.Result reset = Git.run(client, "reset", "--hard", target);
        if (!reset.ok()) {
            showOutput(reset, "git reset --hard 失败：");
            pcl.relock();
            return false;
        }
        Git.run(client, "clean", "-fd");
        pcl.relock();
        Ui.println("  " + Ui.green("已强制同步到上游。"));
        Ui.println("  当前提交：" + Git.shortHash(client, "HEAD") + "  " + Ui.gray(Git.subject(client, "HEAD")));
        return true;
    }
    private static String describeChange(Git.FileChange change) {
        String type = change.type();
        String label;
        if (type.startsWith("A")) {
            label = "新增";
        } else if (type.startsWith("D")) {
            label = "删除";
        } else if (type.startsWith("M")) {
            label = "修改";
        } else if (type.startsWith("R")) {
            label = "重命名";
        } else if (type.startsWith("C")) {
            label = "复制";
        } else if (type.startsWith("T")) {
            label = "类型变更";
        } else {
            label = "变更";
        }
        if (change.oldPath() != null) {
            return label + "  " + change.oldPath() + " -> " + change.path();
        }
        return label + "  " + change.path();
    }
    private void showOutput(Git.Result result, String title) {
        Ui.println("  " + Ui.red(title));
        for (String line : result.lines()) {
            Ui.println("    " + Ui.gray(line));
        }
    }

    // ------------------------------------------------------------ 2 更新 Manager

    /** @return true 表示已启动热替换，需要退出当前进程 */
    private boolean updateUpdater() {
        Ui.title("更新 SweetPotatoClient-Manager");
        reportProgress(2, "查询更新器版本");
        Ui.println("  当前版本：" + Ui.cyan(UpdaterInfo.VERSION));
        Ui.println("  正在查询最新 Release...");
        ReleaseClient.Release release;
        try {
            release = ReleaseClient.fetchLatest(Duration.ofSeconds(12));
            latestRelease = release;
            latestReleaseError = "";
        } catch (Exception e) {
            Ui.println("  " + Ui.red("查询最新 Release 失败：" + e.getMessage()));
            Ui.println("  " + Ui.gray(UpdaterInfo.UPDATER_REPO + "/releases"));
            returnHome();
            return false;
        }
        Ui.println("  最新版本：" + Ui.cyan(displayVersion(release.tag())));
        if (!VersionUtil.isNewer(release.tag(), UpdaterInfo.VERSION)) {
            Ui.println("  " + Ui.green("已经是最新版本，无需更新。"));
            reportProgress(100, "已是最新");
            returnHome();
            return false;
        }
        reportProgress(15, "核对版本");

        String tag = release.tag();
        String versionTag = tag.startsWith("v") ? tag : "v" + tag;
        String[] expectedNames = {
                "SweetPotatoClient-Manager-" + tag + ".exe",
                "SweetPotatoClient-Manager-" + versionTag + ".exe",
                "SweetPotatoClient-Manager.exe",
                "update-" + tag + ".exe",
                "update-" + versionTag + ".exe"
        };
        ReleaseClient.Asset exeAsset = null;
        for (String name : expectedNames) {
            exeAsset = release.asset(name).orElse(null);
            if (exeAsset != null) {
                break;
            }
        }
        if (exeAsset == null) {
            exeAsset = release.firstUpdateExe().orElse(null);
        }
        if (exeAsset == null) {
            Ui.println("  " + Ui.red("该 Release 没有可用的 Manager/update exe 附件。"));
            returnHome();
            return false;
        }
        ReleaseClient.Asset shaAsset = release.asset(exeAsset.name() + ".sha256").orElse(null);

        String body = release.body() == null ? "" : release.body().trim();
        if (!body.isEmpty()) {
            Ui.println();
            Ui.println("  " + Ui.gray("Release 说明："));
            String[] lines = body.split("\\R");
            int shown = Math.min(lines.length, MAX_RELEASE_BODY_LINES);
            for (int i = 0; i < shown; i++) {
                Ui.println("    " + Ui.gray(lines[i]));
            }
            if (lines.length > shown) {
                Ui.println("    " + Ui.gray("...（共 " + lines.length + " 行）"));
            }
        }
        Ui.println();
        Ui.println("  下载附件：" + Ui.gray(exeAsset.name()));
        if (shaAsset == null) {
            Ui.println("  " + Ui.red("缺少 " + exeAsset.name() + ".sha256 校验文件，已取消更新。"));
            Ui.println("  " + Ui.gray("请先给 Release 补传校验文件后再试。"));
            returnHome();
            return false;
        }
        String exeEnv = Launcher.selfExeEnv();
        if (exeEnv == null || exeEnv.isBlank()) {
            Ui.println("  " + Ui.red("自更新需要由 SweetPotatoClient-Manager.exe 启动（当前不是）。"));
            returnHome();
            return false;
        }
        Path exe = Path.of(exeEnv).toAbsolutePath();
        Ui.println();
        if (!autoMode && !Ui.confirm("确认更新？(y/n)")) {
            Ui.println("  已取消。");
            returnHome();
            return false;
        }

        Path temp = exe.resolveSibling(exe.getFileName().toString() + ".new");
        String actualHash;
        reportProgress(20, "准备下载更新器");
        try {
            Files.deleteIfExists(temp);
            actualHash = ReleaseClient.download(exeAsset.url(), temp, (done, total) -> {
                int percent = total > 0 ? (int) (done * 100 / total) : 0;
                if (progressEnabled()) {
                    reportProgress(20 + percent * 70 / 100, "下载更新器 " + percent + "%");
                } else {
                    System.out.print("\r  下载中：" + percent + "%  (" + formatSize(done) + " / " + formatSize(total) + ")   ");
                    System.out.flush();
                }
            });
            System.out.println();
            String expectedHash = ReleaseClient.parseSha256(ReleaseClient.downloadText(shaAsset.url()));
            if (expectedHash == null) {
                throw new IOException("校验文件格式不正确");
            }
            if (!expectedHash.equalsIgnoreCase(actualHash)) {
                throw new IOException("SHA-256 不匹配（期望 " + expectedHash + "，实际 " + actualHash + "）");
            }
            Ui.println("  " + Ui.green("SHA-256 校验通过：") + Ui.gray(actualHash));
            reportProgress(92, "校验完成");
        } catch (Exception e) {
            try {
                Files.deleteIfExists(temp);
            } catch (IOException ignored) {
                // 忽略清理失败
            }
            Ui.println("  " + Ui.red("下载/校验失败：" + e.getMessage()));
            returnHome();
            return false;
        }

        Ui.println("  正在热替换并重启更新器...");
        reportProgress(96, "正在替换更新器");
        try {
            Path helper = createApplyHelper(exe);
            ProcessBuilder builder = new ProcessBuilder(
                    helper.toString(),
                    "--apply-update",
                    temp.toString(),
                    exe.toString(),
                    String.valueOf(launcherPid()));
            builder.directory(exe.getParent().toFile());
            builder.inheritIO();
            builder.start();
            // 助手已经启动；此时再通知 WebUI 退出父 SweetPotatoClient-Manager.exe，
            // 让助手可以在父进程释放文件后完成覆盖。
            reportApply();
        } catch (Exception e) {
            Ui.println("  " + Ui.red("启动替换进程失败：" + e.getMessage()));
            Ui.println("  新版本已下载到：" + Ui.gray(temp.toString()));
            returnHome();
            return false;
        }
        reportProgress(99, "更新器即将重启");
        return true;
    }

    /**
     * 复制当前 SweetPotatoClient-Manager.exe 到临时目录，作为“替换助手”运行。
     * 助手不依赖新版本里是否有替换逻辑，也能覆盖正在运行的旧 exe。
     */
    private static Path createApplyHelper(Path exe) throws IOException {
        Path dir = Path.of(System.getProperty("java.io.tmpdir"), "sweetpotato-updater");
        Files.createDirectories(dir);
        try (var stream = Files.list(dir)) {
            stream.filter(p -> p.getFileName().toString().startsWith("apply-helper-"))
                    .forEach(p -> {
                        try {
                            Files.deleteIfExists(p);
                        } catch (IOException ignored) {
                            // 旧助手可能仍被占用，忽略
                        }
                    });
        }
        Path helper = dir.resolve("apply-helper-" + ProcessHandle.current().pid() + ".exe");
        Files.copy(exe, helper, java.nio.file.StandardCopyOption.REPLACE_EXISTING);
        return helper;
    }

    private void returnHome() {
        if (optionsBackupActive && client != null) {
            if (OptionsBackup.restorePending(client)) {
                Ui.println("  已用备份覆盖 options.txt。");
            } else {
                Ui.println(Ui.yellow("  options.txt 恢复失败，备份已保留，下次启动会重试。"));
            }
            optionsBackupActive = false;
        }
        if (!autoMode) {
            Ui.pause("按 Enter 返回主菜单...");
        }
    }

    /** CLI：update [-y]，直接跑一遍客户端更新，结束后把新版本 updater 拉起来。 */
    private void runCliUpdate() {
        Git.startReadyMonitor();
        if (!Git.available()) {
            System.err.println("未找到 git");
            System.exit(1);
        }
        if (!Git.isRepo(client)) {
            System.err.println("当前目录不是 git 仓库：" + client);
            System.exit(1);
        }
        Git.ensureIdentity(client);
        updateClient();
        launchCanonicalIfNeeded();
    }

    /** 把正在运行的 update.exe 改名成 update.exe.old，让出路径给 git pull。 */
    private Path renameRunningUpdater() {
        String env = Launcher.selfExeEnv();
        if (env == null || env.isBlank()) {
            return null;
        }
        Path exe = Path.of(env).toAbsolutePath();
        Path renamed = exe.resolveSibling(exe.getFileName().toString() + ".old");
        try {
            Files.deleteIfExists(renamed);
            Files.move(exe, renamed);
            return renamed;
        } catch (Exception e) {
            Ui.println("  " + Ui.red("重命名更新器失败：" + e.getMessage() + "，改用助手方式。"));
            return null;
        }
    }

    /** 用改名后的 update.exe.old 以 update -y 参数热重启，自动继续更新。 */
    private boolean spawnAutoUpdate(Path renamedExe) {
        try {
            ProcessBuilder builder = new ProcessBuilder(
                    renamedExe.toString(), "update", "-y", "--client=" + client);
            builder.directory(client.toFile());
            builder.inheritIO();
            Git.applyIdentity(builder);
            builder.start();
            return true;
        } catch (Exception e) {
            Ui.println("  " + Ui.red("热重启失败：" + e.getMessage()));
            return false;
        }
    }

    /** 默认可执行文件：优先 SweetPotatoClient-Manager.exe，兼容旧 update.exe。 */
    private static Path defaultExe(Path clientRoot) {
        Path manager = clientRoot.resolve("SweetPotatoClient-Manager.exe");
        if (Files.isRegularFile(manager)) {
            return manager;
        }
        return clientRoot.resolve("update.exe");
    }

    /** 自动流程结束后：优先拉起 pull 下来的 Manager；若没有则把 .old 还原。 */
    private void launchCanonicalIfNeeded() {
        String selfEnv = Launcher.selfExeEnv();
        Path canonical = selfEnv != null && !selfEnv.isBlank()
                ? Path.of(selfEnv).toAbsolutePath()
                : defaultExe(client);
        Path old = canonical.resolveSibling(canonical.getFileName().toString() + ".old");
        try {
            if (!Files.isRegularFile(canonical) && Files.isRegularFile(old)) {
                Files.move(old, canonical);
            }
        } catch (Exception ignored) {
            // 还原失败就保留 .old
        }
        if (!Files.isRegularFile(canonical)) {
            return;
        }
        String env = Launcher.selfExeEnv();
        if (env != null && !env.isBlank()) {
            try {
                if (Files.isSameFile(Path.of(env).toAbsolutePath(), canonical)) {
                    return;
                }
            } catch (Exception ignored) {
                // 路径已变化，继续启动
            }
        }
        try {
            ProcessBuilder builder = new ProcessBuilder(canonical.toString(), "--client=" + client);
            builder.directory(client.toFile());
            builder.inheritIO();
            builder.start();
        } catch (Exception ignored) {
            // 启动失败保留现场
        }
    }
    private String updaterRelativePath() {
        String env = Launcher.selfExeEnv();
        if (env == null || env.isBlank()) {
            return null;
        }
        Path exe = Path.of(env).toAbsolutePath();
        if (!exe.startsWith(client)) {
            return null;
        }
        return client.relativize(exe).toString().replace('\\', '/');
    }

    /** 更新内容包含更新器本身：导出新 exe，退出后由助手执行 pull + 热替换 + 重启。 */
    private boolean startUpdaterSelfUpdate(String upstream, String updaterRel) {
        String env = Launcher.selfExeEnv();
        if (env == null || env.isBlank()) {
            Ui.println("  " + Ui.red("无法定位当前 SweetPotatoClient-Manager.exe，请通过 SweetPotatoClient-Manager.exe 启动。"));
            returnHome();
            return false;
        }
        Path exe = Path.of(env).toAbsolutePath();
        Path newExe = exe.resolveSibling(exe.getFileName().toString() + ".new");
        Ui.println("  正在导出更新器新版本...");
        if (!Git.exportFile(client, upstream, updaterRel, newExe)) {
            Ui.println("  " + Ui.red("导出更新器失败，请手动处理。"));
            returnHome();
            return false;
        }
        try {
            Path helper = createApplyHelper(exe);
            ProcessBuilder builder = new ProcessBuilder(
                    helper.toString(),
                    "--apply-update-pull",
                    newExe.toString(),
                    exe.toString(),
                    String.valueOf(launcherPid()),
                    client.toString());
            builder.directory(client.toFile());
            builder.inheritIO();
            Git.applyIdentity(builder);
            builder.start();
        } catch (Exception e) {
            Ui.println("  " + Ui.red("启动替换助手失败：" + e.getMessage()));
            returnHome();
            return false;
        }
        return true;
    }
    /** 当前 SweetPotatoClient-Manager.exe 的路径（由启动器通过 SPC_UPDATER_EXE 传入）。 */
    private Path currentExePath() {
        String fromEnv = Launcher.selfExeEnv();
        if (fromEnv != null && !fromEnv.isBlank()) {
            return Path.of(fromEnv).toAbsolutePath();
        }
        Path candidate = defaultExe(client);
        return Files.isRegularFile(candidate) ? candidate.toAbsolutePath() : null;
    }

    /** 需要等待退出的进程：原生 exe 模式等当前进程；旧启动器模式等父进程。 */
    private static long launcherPid() {
        String fromEnv = Launcher.selfExeEnv();
        if (fromEnv == null || fromEnv.isBlank()) {
            return 0L;
        }
        if (System.getenv("SPC_UPDATER_EXE") == null) {
            return ProcessHandle.current().pid();
        }
        return ProcessHandle.current().parent().map(ProcessHandle::pid).orElse(0L);
    }

    /** WebUI 子进程通过 ##PROGRESS 行上报阶段/百分比。 */
    private static void reportProgress(int percent, String phase) {
        if ("1".equals(System.getenv("SPC_UPDATER_PROGRESS"))) {
            System.out.println("##PROGRESS " + Math.max(0, Math.min(100, percent)) + " " + phase);
            System.out.flush();
        }
    }

    private static boolean progressEnabled() {
        return "1".equals(System.getenv("SPC_UPDATER_PROGRESS"));
    }

    /** 更新器即将启动替换助手；WebUI 收到后需要退出父 SweetPotatoClient-Manager.exe。 */
    private static void reportApply() {
        if (progressEnabled()) {
            System.out.println("##APPLY");
            System.out.flush();
        }
    }

    private static String formatSize(long bytes) {        if (bytes < 0) {
            return "?";
        }
        if (bytes < 1024) {
            return bytes + " B";
        }
        if (bytes < 1024 * 1024) {
            return String.format(Locale.ROOT, "%.1f KB", bytes / 1024.0);
        }
        return String.format(Locale.ROOT, "%.1f MB", bytes / (1024.0 * 1024.0));
    }

    // ------------------------------------------------------------ 3 +W / 4 -W

    private void unlockConfig() {
        Ui.title("+W 解锁配置文件");
        if (!pcl.exists()) {
            Ui.println("  " + Ui.red("未找到 PCL/config.v1.yml。"));
            Ui.println("  " + Ui.gray("可以先执行 [4] -W 回锁，它会从模板生成配置文件。"));
            returnHome();
            return;
        }
        pcl.unlock();
        Ui.println("  已解锁：" + Ui.green("PCL\\config.v1.yml") + "（只读已移除）");
        Ui.println();
        Ui.println("  现在可以启动 PCL 修改客户端设置（Java / 内存 / 模组开关等）。");
        Ui.println("  PCL 会改写该文件里的 Java 路径，属于正常现象。");
        Ui.println();
        Ui.println("  " + Ui.yellow("修改完成后，请回到主菜单执行 [4] -W 回锁配置文件。"));
        returnHome();
    }

    private void relockConfig() {
        Ui.title("-W 回锁配置文件");
        if (!pcl.exists()) {
            boolean created = pcl.ensureFromTemplate();
            if (!created) {
                Ui.println("  " + Ui.red("未找到 PCL/config.v1.yml，也没有 PCL/config.v1.yml.template。"));
                returnHome();
                return;
            }
            Ui.println("  " + Ui.gray("已从模板生成 PCL/config.v1.yml。"));
        }
        pcl.relock();
        String javaSelect = pcl.javaSelectLine();
        Ui.println("  已重新固定 Java 路径：");
        Ui.println("    " + Ui.gray(javaSelect.isEmpty() ? "（未找到 VersionArgumentJavaSelect 行）" : javaSelect));
        Ui.println("  已回锁：" + Ui.green("PCL\\config.v1.yml") + "（只读）");
        returnHome();
    }
}
