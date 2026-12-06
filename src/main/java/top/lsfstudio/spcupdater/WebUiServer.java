package top.lsfstudio.spcupdater;

import com.sun.net.httpserver.Headers;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.URI;
import java.net.URLDecoder;
import java.net.URLEncoder;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.time.Duration;
import java.time.Instant;
import java.util.ArrayList;
import java.util.Base64;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;
import java.util.concurrent.ConcurrentHashMap;
import java.util.function.Consumer;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * 本地 WebUI：随机端口监听 127.0.0.1，启动后调用默认浏览器。
 * 所有破坏性操作都通过异步任务执行，页面轮询任务日志。
 */
public final class WebUiServer implements AutoCloseable {
    private static final Pattern ANSI = Pattern.compile("\\u001B\\[[;\\d?]*[ -/]*[@-~]");
    private static final Pattern FIELD = Pattern.compile("\"([A-Za-z0-9_]+)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
    private static final int MAX_LOG_LINES = 600;
    private static final Pattern MOJANG_ID = Pattern.compile("\"id\"\\s*:\\s*\"([0-9a-fA-F]+)\"");
    private static final Pattern TEXTURE_VALUE = Pattern.compile("\"value\"\\s*:\\s*\"([^\"]+)\"");
    private static final Pattern SKIN_URL = Pattern.compile(
            "\"SKIN\"\\s*:\\s*\\{[^}]*?\"url\"\\s*:\\s*\"([^\"]+)\"",
            Pattern.DOTALL
    );
    private static final HttpClient AVATAR_HTTP = HttpClient.newBuilder()
            .version(HttpClient.Version.HTTP_1_1)
            .connectTimeout(Duration.ofSeconds(8))
            .followRedirects(HttpClient.Redirect.NORMAL)
            .build();

    private final Main app;
    private final boolean openBrowser;
    private final HttpServer server;
    private final int port;
    private final ExecutorService httpPool = Executors.newFixedThreadPool(4, runnable -> {
        Thread thread = new Thread(runnable, "spc-webui-http");
        thread.setDaemon(true);
        return thread;
    });
    private final ExecutorService taskPool = Executors.newSingleThreadExecutor(runnable -> {
        Thread thread = new Thread(runnable, "spc-webui-task");
        thread.setDaemon(true);
        return thread;
    });
    private final CountDownLatch stopped = new CountDownLatch(1);
    private final TaskManager tasks = new TaskManager();
    private final CloudState cloud = new CloudState();
    private final AtomicReference<String> lastError = new AtomicReference<>();
    private volatile Map<String, String> userEnvCache = Map.of();
    private volatile long userEnvCacheAt;
    private volatile RepoState repoState = RepoState.loading();
    private final AtomicBoolean repoLoading = new AtomicBoolean();
    private final Map<String, SkinData> avatarCache = new ConcurrentHashMap<>();

    public WebUiServer(Main app, boolean openBrowser) throws IOException {
        this.app = app;
        this.openBrowser = openBrowser;
        this.server = HttpServer.create(new InetSocketAddress(InetAddress.getByName("127.0.0.1"), 0), 0);
        this.port = server.getAddress().getPort();
        this.server.setExecutor(httpPool);
        this.server.createContext("/api/", this::handleApi);
        this.server.createContext("/", this::handleStatic);
        this.cloud.refreshAsync();
        refreshRepoAsync();
    }

    /** 后台读取仓库状态，避免每次轮询都启动多个 git 进程阻塞页面。 */
    private void refreshRepoAsync() {
        if (!repoLoading.compareAndSet(false, true)) {
            return;
        }
        Thread thread = new Thread(() -> {
            Path client = app.clientPath();
            RepoState state;
            try {
                boolean repo = client != null
                        && Files.isDirectory(client.resolve(".git"))
                        && Git.isRepo(client);
                if (repo) {
                    String upstream = Git.upstream(client);
                    int[] aheadBehind = Git.aheadBehind(client, upstream);
                    state = new RepoState(
                            true,
                            true,
                            Git.run(client, "rev-parse", "--abbrev-ref", "HEAD").first(),
                            Git.shortHash(client, "HEAD"),
                            Git.subject(client, "HEAD"),
                            upstream,
                            Git.shortHash(client, upstream),
                            Git.subject(client, upstream),
                            aheadBehind[0],
                            aheadBehind[1]
                    );
                } else {
                    state = RepoState.empty(client != null);
                }
            } catch (Exception e) {
                state = RepoState.empty(client != null);
            } finally {
                repoLoading.set(false);
            }
            repoState = state;
        }, "spc-webui-repo");
        thread.setDaemon(true);
        thread.start();
    }

    public int port() {
        return port;
    }

    public String url() {
        return "http://127.0.0.1:" + port + "/";
    }

    /** 启动并阻塞到 /api/action exit 或进程关闭。 */
    public void startAndWait() throws InterruptedException {
        server.start();
        System.out.println("  WebUI 已启动：" + url());
        System.out.println("  浏览器未自动打开时可手动访问上面的地址。");
        if (openBrowser) {
            openBrowser(url());
        }
        try {
            stopped.await();
        } finally {
            close();
        }
    }

    @Override
    public void close() {
        try {
            server.stop(0);
        } catch (Exception ignored) {
            // 已停止
        }
        httpPool.shutdownNow();
        taskPool.shutdownNow();
        stopped.countDown();
    }

    private void handleStatic(HttpExchange exchange) throws IOException {
        if (!isAllowedHost(exchange)) {
            sendText(exchange, 403, "Forbidden");
            return;
        }
        String path = exchange.getRequestURI().getPath();
        if (path.equals("/") || path.isEmpty() || path.equals("/index.html")) {
            if (!hasClient()) {
                sendRedirect(exchange, "/boot.html");
                return;
            }
            serveResource(exchange, "/webui/index.html", "text/html; charset=utf-8");
            return;
        }
        if (path.equals("/boot.html")) {
            serveResource(exchange, "/webui/boot.html", "text/html; charset=utf-8");
            return;
        }
        if (path.equals("/steve.webp")) {
            serveResource(exchange, "/webui/steve.webp", "image/webp");
            return;
        }
        if (path.equals("/favicon.ico")) {
            exchange.sendResponseHeaders(204, -1);
            exchange.close();
            return;
        }
        sendText(exchange, 404, "Not Found");
    }

    private boolean hasClient() {
        Path client = app.clientPath();
        return client != null && Files.isDirectory(client.resolve(".git"));
    }

    private void serveResource(HttpExchange exchange, String resource, String contentType) throws IOException {
        try (InputStream input = WebUiServer.class.getResourceAsStream(resource)) {
            if (input == null) {
                sendText(exchange, 500, "WebUI resource missing");
                return;
            }
            byte[] bytes = input.readAllBytes();
            Headers headers = exchange.getResponseHeaders();
            headers.set("Content-Type", contentType);
            headers.set("Cache-Control", "no-store");
            exchange.sendResponseHeaders(200, bytes.length);
            try (OutputStream output = exchange.getResponseBody()) {
                output.write(bytes);
            }
        }
    }

    private void sendRedirect(HttpExchange exchange, String location) throws IOException {
        exchange.getResponseHeaders().set("Location", location);
        exchange.getResponseHeaders().set("Cache-Control", "no-store");
        exchange.sendResponseHeaders(302, -1);
        exchange.close();
    }

    private void handleApi(HttpExchange exchange) throws IOException {
        if (!isAllowedHost(exchange)) {
            sendJson(exchange, 403, errorJson("只允许本机访问"));
            return;
        }
        if (!isAllowedOrigin(exchange)) {
            sendJson(exchange, 403, errorJson("拒绝跨站请求"));
            return;
        }
        String path = exchange.getRequestURI().getPath();
        try {
            if ("/api/overview".equals(path) && "GET".equalsIgnoreCase(exchange.getRequestMethod())) {
                sendJson(exchange, 200, overviewJson());
                return;
            }
            if ("/api/action".equals(path) && "POST".equalsIgnoreCase(exchange.getRequestMethod())) {
                handleAction(exchange);
                return;
            }
            if ("/api/update/check".equals(path) && "POST".equalsIgnoreCase(exchange.getRequestMethod())) {
                handleUpdateCheck(exchange);
                return;
            }
            if ("/api/player-name".equals(path) && "POST".equalsIgnoreCase(exchange.getRequestMethod())) {
                handlePlayerName(exchange);
                return;
            }
            if ("/api/player-skin".equals(path) && "GET".equalsIgnoreCase(exchange.getRequestMethod())) {
                handlePlayerSkin(exchange);
                return;
            }
            if ("/api/refresh".equals(path) && "POST".equalsIgnoreCase(exchange.getRequestMethod())) {
                cloud.refreshAsync();
                sendJson(exchange, 200, "{\"ok\":true}");
                return;
            }
            sendJson(exchange, 404, errorJson("接口不存在"));
        } catch (Exception e) {
            lastError.set(e.toString());
            sendJson(exchange, 500, errorJson("服务异常：" + safeMessage(e)));
        }
    }

    /** 保存 SweetPotatoClient_PlayerName 用户变量。 */
    private void handlePlayerName(HttpExchange exchange) throws IOException {
        String body = readBody(exchange, 4 * 1024);
        String name = field(body, "name");
        try {
            String saved = app.savePlayerName(name);
            sendJson(exchange, 200, "{\"ok\":true,\"name\":" + quote(saved) + "}");
        } catch (Exception e) {
            sendJson(exchange, 400, errorJson(safeMessage(e)));
        }
    }

    /** 代理 Mojang 官方皮肤 PNG；前端 canvas 裁成 128px 头像。 */
    private void handlePlayerSkin(HttpExchange exchange) throws IOException {
        String query = exchange.getRequestURI().getRawQuery();
        String name = "";
        if (query != null) {
            for (String part : query.split("&")) {
                int eq = part.indexOf('=');
                if (eq > 0 && "name".equals(part.substring(0, eq))) {
                    name = URLDecoder.decode(part.substring(eq + 1), StandardCharsets.UTF_8);
                    break;
                }
            }
        }
        name = name.trim();
        if (name.isEmpty() || name.length() > 32) {
            exchange.sendResponseHeaders(404, -1);
            exchange.close();
            return;
        }
        SkinData skin = avatarCache.get(name.toLowerCase(Locale.ROOT));
        if (skin == null) {
            skin = fetchSkin(name);
            if (skin != null) {
                avatarCache.put(name.toLowerCase(Locale.ROOT), skin);
            }
        }
        if (skin == null) {
            exchange.sendResponseHeaders(404, -1);
            exchange.close();
            return;
        }
        exchange.getResponseHeaders().set("Content-Type", skin.type());
        exchange.getResponseHeaders().set("Cache-Control", "public, max-age=3600");
        exchange.sendResponseHeaders(200, skin.bytes().length);
        try (OutputStream output = exchange.getResponseBody()) {
            output.write(skin.bytes());
        }
    }

    private SkinData fetchSkin(String name) {
        try {
            String encodedName = URLEncoder.encode(name, StandardCharsets.UTF_8);
            HttpRequest profileRequest = HttpRequest.newBuilder(
                            URI.create("https://api.mojang.com/users/profiles/minecraft/" + encodedName))
                    .timeout(Duration.ofSeconds(8))
                    .header("User-Agent", "SweetPotatoClient-Manager/" + UpdaterInfo.VERSION)
                    .GET()
                    .build();
            HttpResponse<String> profileResponse = AVATAR_HTTP.send(
                    profileRequest, HttpResponse.BodyHandlers.ofString(StandardCharsets.UTF_8));
            if (profileResponse.statusCode() != 200) {
                return null;
            }
            Matcher idMatcher = MOJANG_ID.matcher(profileResponse.body());
            if (!idMatcher.find()) {
                return null;
            }
            String uuid = idMatcher.group(1);

            HttpRequest sessionRequest = HttpRequest.newBuilder(URI.create(
                            "https://sessionserver.mojang.com/session/minecraft/profile/" + uuid))
                    .timeout(Duration.ofSeconds(8))
                    .header("User-Agent", "SweetPotatoClient-Manager/" + UpdaterInfo.VERSION)
                    .GET()
                    .build();
            HttpResponse<String> sessionResponse = AVATAR_HTTP.send(
                    sessionRequest, HttpResponse.BodyHandlers.ofString(StandardCharsets.UTF_8));
            if (sessionResponse.statusCode() != 200) {
                return null;
            }
            Matcher valueMatcher = TEXTURE_VALUE.matcher(sessionResponse.body());
            if (!valueMatcher.find()) {
                return null;
            }
            String decoded = new String(
                    Base64.getDecoder().decode(valueMatcher.group(1)),
                    StandardCharsets.UTF_8
            );
            Matcher skinMatcher = SKIN_URL.matcher(decoded);
            if (!skinMatcher.find()) {
                return null;
            }
            HttpRequest imageRequest = HttpRequest.newBuilder(URI.create(skinMatcher.group(1)))
                    .timeout(Duration.ofSeconds(8))
                    .header("User-Agent", "SweetPotatoClient-Manager/" + UpdaterInfo.VERSION)
                    .GET()
                    .build();
            HttpResponse<byte[]> imageResponse = AVATAR_HTTP.send(
                    imageRequest, HttpResponse.BodyHandlers.ofByteArray());
            if (imageResponse.statusCode() != 200 || imageResponse.body().length == 0) {
                return null;
            }
            String type = imageResponse.headers().firstValue("Content-Type").orElse("image/png");
            return new SkinData(imageResponse.body(), type);
        } catch (Exception e) {
            return null;
        }
    }

    private record SkinData(byte[] bytes, String type) {
    }
    /** 只检查、不修改工作区；返回版本、提交日志或 Release 说明。 */
    private void handleUpdateCheck(HttpExchange exchange) throws IOException {
        if (tasks.running()) {
            sendJson(exchange, 409, errorJson("已有任务正在执行"));
            return;
        }
        String body = readBody(exchange, 16 * 1024);
        String kind = field(body, "kind");
        try {
            if ("client".equals(kind)) {
                Path client = app.clientPath();
                if (client == null) {
                    throw new IOException("客户端路径未初始化");
                }
                if (!Git.ready()) {
                    Git.startReadyMonitor();
                    Git.awaitReady(20_000L);
                }
                Git.Result fetch = Git.run(client, "fetch", "--prune");
                if (!fetch.ok()) {
                    throw new IOException("获取上游失败：" + (fetch.first().isBlank() ? "未知错误" : fetch.first()));
                }
                String upstream = Git.upstream(client);
                int[] aheadBehind = Git.aheadBehind(client, upstream);
                List<String> commits = Git.run(
                        client, "log", "--format=%h  %s", "-n", "30", "HEAD.." + upstream
                ).lines();
                StringBuilder json = new StringBuilder(4096);
                json.append('{');
                field(json, "ok", true);
                field(json, "kind", "client");
                field(json, "hasUpdate", aheadBehind[1] > 0);
                field(json, "message", aheadBehind[1] > 0
                        ? "发现 " + aheadBehind[1] + " 个新提交"
                        : "客户端已是最新");
                field(json, "current", Git.shortHash(client, "HEAD"));
                field(json, "latest", Git.shortHash(client, upstream));
                field(json, "currentSubject", Git.subject(client, "HEAD"));
                field(json, "latestSubject", Git.subject(client, upstream));
                field(json, "upstream", upstream);
                number(json, "ahead", aheadBehind[0]);
                number(json, "behind", aheadBehind[1]);
                array(json, "commits", commits);
                if (json.charAt(json.length() - 1) == ',') {
                    json.setLength(json.length() - 1);
                }
                json.append('}');
                sendJson(exchange, 200, json.toString());
                return;
            }

            if ("updater".equals(kind)) {
                ReleaseClient.Release release = ReleaseClient.fetchLatest(Duration.ofSeconds(12));
                boolean newer = VersionUtil.isNewer(release.tag(), UpdaterInfo.VERSION);
                ReleaseClient.Asset asset = release.firstUpdateExe().orElse(null);
                StringBuilder json = new StringBuilder(4096);
                json.append('{');
                field(json, "ok", true);
                field(json, "kind", "updater");
                field(json, "hasUpdate", newer);
                field(json, "message", newer ? "发现更新器新版本" : "更新器已是最新");
                field(json, "current", UpdaterInfo.VERSION);
                field(json, "latest", release.tag());
                field(json, "body", release.body());
                field(json, "asset", asset == null ? "" : asset.name());
                if (json.charAt(json.length() - 1) == ',') {
                    json.setLength(json.length() - 1);
                }
                json.append('}');
                sendJson(exchange, 200, json.toString());
                return;
            }

            sendJson(exchange, 400, errorJson("未知更新类型：" + kind));
        } catch (Exception e) {
            sendJson(exchange, 500, errorJson("检查更新失败：" + safeMessage(e)));
        }
    }

    private void handleAction(HttpExchange exchange) throws IOException {        String body = readBody(exchange, 64 * 1024);
        String action = field(body, "action");
        String path = field(body, "path");

        switch (action) {
            case "client-update" -> {
                if (!tasks.start("client-update", "更新 SweetPotatoClient",
                        log -> runExeTask(log, "更新客户端", true, "update", "-y"))) {
                    sendJson(exchange, 409, errorJson("已有任务正在执行"));
                    return;
                }
            }
            case "updater-update" -> {
                if (!tasks.start("updater-update", "更新 SweetPotatoClient-Manager",
                        log -> runExeTask(log, "更新更新器", false, "updater-update", "-y"))) {
                    sendJson(exchange, 409, errorJson("已有任务正在执行"));
                    return;
                }
            }
            case "config-unlock" -> {
                if (!tasks.start("config-unlock", "解锁配置文件", log -> {
                    PclConfig pcl = requirePcl();
                    if (!pcl.exists()) {
                        throw new IOException("未找到 PCL/config.v1.yml");
                    }
                    tasks.progress(50, "写入配置");
                    pcl.unlock();
                    tasks.progress(90, "完成");
                    log.accept("已解锁 PCL/config.v1.yml（只读已移除）");
                })) {
                    sendJson(exchange, 409, errorJson("已有任务正在执行"));
                    return;
                }
            }
            case "config-relock" -> {
                if (!tasks.start("config-relock", "回锁配置文件", log -> {
                    PclConfig pcl = requirePcl();
                    if (!pcl.exists()) {
                        boolean created = pcl.ensureFromTemplate();
                        if (!created) {
                            throw new IOException("未找到 PCL/config.v1.yml，也没有模板");
                        }
                        log.accept("已从模板生成 PCL/config.v1.yml");
                    }
                    tasks.progress(50, "写入配置");
                    pcl.relock();
                    tasks.progress(90, "完成");
                    log.accept("已固定 Java 路径并恢复只读：PCL/config.v1.yml");
                })) {
                    sendJson(exchange, 409, errorJson("已有任务正在执行"));
                    return;
                }
            }
            case "install" -> {
                if (path == null || path.isBlank()) {
                    sendJson(exchange, 400, errorJson("安装路径为空"));
                    return;
                }
                if (!tasks.start("install", "安装客户端", log -> {
                    tasks.progress(10, "准备安装");
                    Path installed = app.installClientAt(path, log);
                    if (installed == null) {
                        throw new IOException("安装失败，请查看日志");
                    }
                    tasks.progress(90, "写入环境变量");
                    log.accept("安装完成：" + installed);
                })) {
                    sendJson(exchange, 409, errorJson("已有任务正在执行"));
                    return;
                }
            }
            case "select-client" -> {
                if (path == null || path.isBlank()) {
                    sendJson(exchange, 400, errorJson("客户端路径为空"));
                    return;
                }
                if (!tasks.start("select-client", "切换客户端", log -> {
                    tasks.progress(30, "校验客户端");
                    if (!app.selectClientAt(path, log)) {
                        throw new IOException("客户端路径无效");
                    }
                    tasks.progress(90, "完成");
                })) {
                    sendJson(exchange, 409, errorJson("已有任务正在执行"));
                    return;
                }
            }
            case "open-folder" -> {
                openFolder();
                sendJson(exchange, 200, "{\"ok\":true}");
                return;
            }
            case "open-browser" -> {
                openBrowser(url());
                sendJson(exchange, 200, "{\"ok\":true}");
                return;
            }
            case "exit" -> {
                sendJson(exchange, 200, "{\"ok\":true}");
                new Thread(() -> {
                    try {
                        Thread.sleep(250);
                    } catch (InterruptedException ignored) {
                        Thread.currentThread().interrupt();
                    }
                    System.exit(0);
                }, "spc-webui-exit").start();
                return;
            }
            default -> {
                sendJson(exchange, 400, errorJson("未知操作：" + action));
                return;
            }
        }
        sendJson(exchange, 200, "{\"ok\":true}");
    }

    private PclConfig requirePcl() throws IOException {
        PclConfig pcl = app.pclConfig();
        if (pcl == null) {
            throw new IOException("客户端配置未初始化");
        }
        return pcl;
    }

    /** 通过当前 update.exe 执行 CLI 子流程，复用控制台版的完整更新逻辑。 */
    private void runExeTask(Consumer<String> log, String title, boolean safe, String... subcommand) throws IOException, InterruptedException {
        Path client = app.clientPath();
        if (client == null) {
            throw new IOException("客户端路径未初始化");
        }
        Path exe = Launcher.selfExe();
        if (exe == null || !Files.isRegularFile(exe)) {
            exe = client.resolve("SweetPotatoClient-Manager.exe");
        }
        if (!Files.isRegularFile(exe)) {
            exe = client.resolve("update.exe");
        }
        if (!Files.isRegularFile(exe)) {
            throw new IOException("找不到 SweetPotatoClient-Manager.exe，无法执行：" + title);
        }

        List<String> command = new ArrayList<>();
        command.add(exe.toString());
        Collections.addAll(command, subcommand);
        command.add("--client=" + client);
        command.add("--no-color");
        if (safe) {
            command.add("--safe");
        }

        log.accept("执行：" + exe);
        log.accept("参数：" + String.join(" ", command));
        ProcessBuilder builder = new ProcessBuilder(command);
        builder.directory(client.toFile());
        builder.redirectErrorStream(true);
        builder.environment().put("SPC_UPDATER_OUTPUT_ENCODING", "UTF-8");
        builder.environment().put("SPC_UPDATER_PROGRESS", "1");
        Git.applyIdentity(builder);
        Process process = builder.start();
        try (BufferedReader reader = new BufferedReader(new InputStreamReader(
                process.getInputStream(), StandardCharsets.UTF_8))) {
            String line;
            while ((line = reader.readLine()) != null) {
                if (line.equals("##APPLY")) {
                    log.accept("更新器替换助手已启动，WebUI 即将退出以便覆盖 SweetPotatoClient-Manager.exe。");
                    new Thread(() -> {
                        try {
                            Thread.sleep(100);
                        } catch (InterruptedException ignored) {
                            Thread.currentThread().interrupt();
                        }
                        close();
                    }, "spc-webui-apply").start();
                    return;
                }
                if (line.startsWith("##PROGRESS ")) {
                    String[] parts = line.split(" ", 3);
                    try {
                        int percent = Integer.parseInt(parts[1]);
                        String phase = parts.length > 2 ? parts[2] : "";
                        tasks.progress(percent, phase);
                    } catch (Exception ignored) {
                        // 忽略无法解析的进度行
                    }
                    continue;
                }
                log.accept(line);
            }
        }
        int code = process.waitFor();
        if (code != 0) {
            throw new IOException(title + "进程退出码 " + code);
        }
    }

    private String overviewJson() {
        Path client = app.clientPath();
        PclConfig pcl = app.pclConfig();
        StringBuilder json = new StringBuilder(4096);
        json.append('{');
        field(json, "ok", true);
        field(json, "version", UpdaterInfo.VERSION);
        field(json, "author", UpdaterInfo.AUTHOR);
        field(json, "client", client == null ? "" : client.toString());
        field(json, "gitExecutable", Git.executable());
        field(json, "gitDisplayPath", Git.displayPath());
        field(json, "gitReady", Git.ready());
        field(json, "gitStatus", safeRead(Git.statusFile()));
        field(json, "javaHome", System.getProperty("java.home", ""));
        field(json, "javaVersion", System.getProperty("java.version", ""));
        Map<String, String> userEnv = userEnvironment();
        field(json, "envClient", env("SweetPotatoClient_PATH"));
        field(json, "envGit", env("SweetPotatoClient_Git_PATH"));
        field(json, "envJava", env("SweetPotatoClient_Java_PATH"));
        field(json, "envClientUser", userEnv.getOrDefault("SweetPotatoClient_PATH", ""));
        field(json, "envGitUser", userEnv.getOrDefault("SweetPotatoClient_Git_PATH", ""));
        field(json, "envJavaUser", userEnv.getOrDefault("SweetPotatoClient_Java_PATH", ""));
        field(json, "suggestedInstallPath", suggestedInstallPath(userEnv.get("SweetPotatoClient_PATH")));
        field(json, "lastError", lastError.get());
        field(json, "server", "http://127.0.0.1:" + port);
        field(json, "playerName", app.playerName());
        field(json, "playerNameMissing", app.playerName().isBlank());

        RepoState repo = repoState;
        field(json, "repoReady", repo.ready());
        field(json, "repo", repo.repo());
        field(json, "branch", repo.branch());
        field(json, "head", repo.head());
        field(json, "headSubject", repo.headSubject());
        field(json, "upstream", repo.upstream());
        field(json, "upstreamShort", repo.upstreamShort());
        field(json, "upstreamSubject", repo.upstreamSubject());
        number(json, "ahead", repo.ahead());
        number(json, "behind", repo.behind());
        // 工作区可能有上千个本地配置改动，概览不扫描工作区。
        number(json, "dirty", -1);

        boolean configExists = pcl != null && pcl.exists();
        boolean readOnly = pcl != null && pcl.isReadOnly();
        field(json, "configExists", configExists);
        field(json, "configReadOnly", readOnly);
        field(json, "configPath", pcl == null ? "" : pcl.config().toString());

        field(json, "cloudLatest", cloud.latest);
        field(json, "cloudError", cloud.error);
        field(json, "cloudCheckedAt", cloud.checkedAt);
        field(json, "cloudLoading", cloud.loading);
        boolean newer = cloud.latest != null && !cloud.latest.isBlank()
                && VersionUtil.isNewer(cloud.latest, UpdaterInfo.VERSION);
        field(json, "updaterNewer", newer);

        TaskManager.Snapshot task = tasks.snapshot();
        field(json, "task", task);
        if (json.charAt(json.length() - 1) == ',') {
            json.setLength(json.length() - 1);
        }
        json.append('}');
        return json.toString();
    }

    private static void field(StringBuilder json, String name, boolean value) {
        json.append(quote(name)).append(':').append(value).append(',');
    }

    private static void field(StringBuilder json, String name, TaskManager.Snapshot value) {
        if (value == null) {
            json.append(quote(name)).append(":null,");
            return;
        }
        json.append(quote(name)).append(":{");
        field(json, "action", value.action());
        field(json, "title", value.title());
        field(json, "running", value.running());
        field(json, "ok", value.ok());
        field(json, "message", value.message());
        number(json, "progress", value.progress());
        field(json, "phase", value.phase());
        field(json, "startedAt", value.startedAt());
        field(json, "finishedAt", value.finishedAt());
        json.append(quote("log")).append(":[");
        List<String> lines = value.log();
        for (int i = 0; i < lines.size(); i++) {
            if (i > 0) {
                json.append(',');
            }
            json.append(quote(lines.get(i)));
        }
        json.append("]},");
    }

    private static void field(StringBuilder json, String name, String value) {
        json.append(quote(name)).append(':').append(value == null ? "null" : quote(value)).append(',');
    }

    private static void number(StringBuilder json, String name, int value) {
        json.append(quote(name)).append(':').append(value).append(',');
    }

    private static void array(StringBuilder json, String name, List<String> values) {
        json.append(quote(name)).append(":[");
        for (int i = 0; i < values.size(); i++) {
            if (i > 0) {
                json.append(',');
            }
            json.append(quote(values.get(i)));
        }
        json.append("],");
    }

    private static String quote(String value) {
        if (value == null) {
            return "null";
        }
        StringBuilder out = new StringBuilder(value.length() + 2);
        out.append('"');
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            switch (c) {
                case '"' -> out.append("\\\"");
                case '\\' -> out.append("\\\\");
                case '\n' -> out.append("\\n");
                case '\r' -> out.append("\\r");
                case '\t' -> out.append("\\t");
                default -> {
                    if (c < 0x20) {
                        out.append(String.format("\\u%04x", (int) c));
                    } else {
                        out.append(c);
                    }
                }
            }
        }
        out.append('"');
        return out.toString();
    }

    private static String field(String body, String name) {
        if (body == null) {
            return null;
        }
        Matcher matcher = FIELD.matcher(body);
        while (matcher.find()) {
            if (matcher.group(1).equals(name)) {
                return unescape(matcher.group(2));
            }
        }
        return null;
    }

    private static String unescape(String raw) {
        StringBuilder out = new StringBuilder(raw.length());
        for (int i = 0; i < raw.length(); i++) {
            char c = raw.charAt(i);
            if (c != '\\' || i + 1 >= raw.length()) {
                out.append(c);
                continue;
            }
            char next = raw.charAt(++i);
            switch (next) {
                case 'n' -> out.append('\n');
                case 'r' -> out.append('\r');
                case 't' -> out.append('\t');
                case '"' -> out.append('"');
                case '\\' -> out.append('\\');
                case '/' -> out.append('/');
                case 'u' -> {
                    if (i + 4 < raw.length()) {
                        try {
                            out.append((char) Integer.parseInt(raw.substring(i + 1, i + 5), 16));
                            i += 4;
                        } catch (NumberFormatException ignored) {
                            out.append("\\u");
                        }
                    }
                }
                default -> out.append(next);
            }
        }
        return out.toString();
    }

    private static String readBody(HttpExchange exchange, int limit) throws IOException {
        try (InputStream input = exchange.getRequestBody()) {
            byte[] bytes = input.readNBytes(limit + 1);
            if (bytes.length > limit) {
                throw new IOException("请求体过大");
            }
            return new String(bytes, StandardCharsets.UTF_8);
        }
    }

    private static void sendJson(HttpExchange exchange, int status, String json) throws IOException {
        byte[] bytes = json.getBytes(StandardCharsets.UTF_8);
        Headers headers = exchange.getResponseHeaders();
        headers.set("Content-Type", "application/json; charset=utf-8");
        headers.set("Cache-Control", "no-store");
        exchange.sendResponseHeaders(status, bytes.length);
        try (OutputStream output = exchange.getResponseBody()) {
            output.write(bytes);
        }
    }

    private static void sendText(HttpExchange exchange, int status, String text) throws IOException {
        byte[] bytes = text.getBytes(StandardCharsets.UTF_8);
        exchange.getResponseHeaders().set("Content-Type", "text/plain; charset=utf-8");
        exchange.sendResponseHeaders(status, bytes.length);
        try (OutputStream output = exchange.getResponseBody()) {
            output.write(bytes);
        }
    }

    private static String errorJson(String message) {
        return "{\"ok\":false,\"message\":" + quote(message) + "}";
    }

    private static String safeMessage(Throwable e) {
        return e.getMessage() == null ? e.getClass().getSimpleName() : e.getMessage();
    }

    private static String safeRead(Path path) {
        try {
            return Files.isRegularFile(path) ? Files.readString(path, StandardCharsets.UTF_8).trim() : "";
        } catch (Exception e) {
            return "";
        }
    }

    private static String env(String name) {
        String value = System.getenv(name);
        return value == null ? "" : value;
    }

    private String suggestedInstallPath(String configuredClient) {
        Path client = app.clientPath();
        if (client != null && client.getParent() != null) {
            return client.getParent().toString();
        }
        if (configuredClient != null && !configuredClient.isBlank()) {
            try {
                Path path = Path.of(configuredClient.trim().replace("\"", ""));
                if (path.getFileName() != null
                        && path.getFileName().toString().equalsIgnoreCase("SweetPotatoClient")
                        && path.getParent() != null) {
                    return path.getParent().toString();
                }
            } catch (Exception ignored) {
                // 变量路径非法
            }
        }
        return "";
    }

    /** 读取 HKCU\\Environment，避免 WebUI 显示当前进程继承到的旧变量。 */
    private Map<String, String> userEnvironment() {
        long now = System.currentTimeMillis();
        if (now - userEnvCacheAt < 5000L) {
            return userEnvCache;
        }
        Map<String, String> values = new HashMap<>();
        try {
            Process process = new ProcessBuilder("reg", "query", "HKCU\\Environment")
                    .redirectErrorStream(true)
                    .start();
            try (BufferedReader reader = new BufferedReader(new InputStreamReader(
                    process.getInputStream(), java.nio.charset.Charset.defaultCharset()))) {
                Pattern linePattern = Pattern.compile("^\\s+(\\S+)\\s+REG_\\S+\\s+(.*)$");
                String line;
                while ((line = reader.readLine()) != null) {
                    Matcher matcher = linePattern.matcher(line);
                    if (matcher.matches()) {
                        values.put(matcher.group(1), matcher.group(2));
                    }
                }
            }
            process.waitFor(3, TimeUnit.SECONDS);
        } catch (Exception ignored) {
            // 读取失败时前端退回进程变量
        }
        userEnvCache = Map.copyOf(values);
        userEnvCacheAt = now;
        return userEnvCache;
    }

    private boolean isAllowedOrigin(HttpExchange exchange) {
        String origin = exchange.getRequestHeaders().getFirst("Origin");
        if (origin == null || origin.isBlank()) {
            return true;
        }
        String normalized = origin.toLowerCase(Locale.ROOT);
        return normalized.equals("http://127.0.0.1:" + port)
                || normalized.equals("http://localhost:" + port);
    }

    private static boolean isAllowedHost(HttpExchange exchange) {
        try {
            if (!exchange.getRemoteAddress().getAddress().isLoopbackAddress()) {
                return false;
            }
            String host = exchange.getRequestHeaders().getFirst("Host");
            if (host == null) {
                return false;
            }
            String normalized = host.toLowerCase(Locale.ROOT);
            return normalized.startsWith("127.0.0.1:")
                    || normalized.startsWith("localhost:")
                    || normalized.equals("127.0.0.1")
                    || normalized.equals("localhost");
        } catch (Exception e) {
            return false;
        }
    }

    private void openFolder() {
        Path client = app.clientPath();
        if (client == null) {
            return;
        }
        try {
            new ProcessBuilder("explorer.exe", client.toString()).start();
        } catch (Exception ignored) {
            // 浏览器端仍可通过路径复制
        }
    }

    private static void openBrowser(String url) {
        try {
            new ProcessBuilder("rundll32", "url.dll,FileProtocolHandler", url).start();
        } catch (Exception ignored) {
            // 控制台已打印 URL
        }
    }

    private record RepoState(boolean ready, boolean repo, String branch, String head,
                             String headSubject, String upstream, String upstreamShort,
                             String upstreamSubject, int ahead, int behind) {
        static RepoState loading() {
            return new RepoState(false, false, "", "", "", "", "", "", 0, 0);
        }

        static RepoState empty(boolean clientKnown) {
            return new RepoState(true, false, "", "", "", "", "", "", 0, 0);
        }
    }

    /** 单任务队列：同一时间只允许一个会改文件的操作。 */
    private final class TaskManager {
        private final Object lock = new Object();
        private final AtomicReference<TaskState> current = new AtomicReference<>(TaskState.idle());

        boolean start(String action, String title, ThrowingConsumer<Consumer<String>> body) {
            synchronized (lock) {
                TaskState running = current.get();
                if (running != null && running.running) {
                    return false;
                }
                TaskState state = new TaskState(action, title);
                current.set(state);
                taskPool.submit(() -> {
                    try {
                        body.accept(state::log);
                        state.finish(true, "完成");
                    } catch (Throwable e) {
                        state.log("错误：" + safeMessage(e));
                        state.finish(false, safeMessage(e));
                    } finally {
                        refreshRepoAsync();
                    }
                });
                return true;
            }
        }

        Snapshot snapshot() {
            return current.get().snapshot();
        }

        boolean running() {
            TaskState state = current.get();
            return state != null && state.running;
        }

        void progress(int percent, String phase) {
            current.get().progress(percent, phase);
        }

        record Snapshot(String action, String title, boolean running, boolean ok,
                        String message, int progress, String phase,
                        String startedAt, String finishedAt, List<String> log) {
        }

        static final class TaskState {
            private final String action;
            private final String title;
            private final List<String> logs = Collections.synchronizedList(new ArrayList<>());
            private volatile boolean running = true;
            private volatile boolean ok;
            private volatile String message = "执行中";
            private volatile int progress;
            private volatile String phase = "准备中";
            private final String startedAt = Instant.now().toString();
            private volatile String finishedAt = "";

            TaskState(String action, String title) {
                this.action = action;
                this.title = title;
            }

            static TaskState idle() {
                TaskState state = new TaskState("", "");
                state.running = false;
                state.ok = true;
                state.message = "空闲";
                state.finishedAt = state.startedAt;
                return state;
            }

            void log(String line) {
                if (line == null) {
                    return;
                }
                String cleaned = ANSI.matcher(line).replaceAll("").stripTrailing();
                synchronized (logs) {
                    logs.add(cleaned);
                    while (logs.size() > MAX_LOG_LINES) {
                        logs.remove(0);
                    }
                }
                System.out.println(cleaned);
            }

            void finish(boolean success, String text) {
                ok = success;
                message = text;
                if (success) {
                    progress = 100;
                    phase = "完成";
                }
                running = false;
                finishedAt = Instant.now().toString();
            }

            void progress(int percent, String phase) {
                this.progress = Math.max(0, Math.min(100, percent));
                if (phase != null && !phase.isBlank()) {
                    this.phase = phase;
                }
            }

            Snapshot snapshot() {
                List<String> copy;
                synchronized (logs) {
                    copy = List.copyOf(logs);
                }
                return new Snapshot(action, title, running, ok, message,
                        progress, phase, startedAt, finishedAt, copy);
            }
        }
    }

    private interface ThrowingConsumer<T> {
        void accept(T value) throws Exception;
    }

    private final class CloudState {
        private volatile String latest = "";
        private volatile String error = "";
        private volatile String checkedAt = "";
        private volatile boolean loading;

        void refreshAsync() {
            if (loading) {
                return;
            }
            loading = true;
            Thread thread = new Thread(() -> {
                try {
                    ReleaseClient.Release release = ReleaseClient.fetchLatest(Duration.ofSeconds(8));
                    latest = release.tag();
                    error = "";
                } catch (Exception e) {
                    error = safeMessage(e);
                } finally {
                    checkedAt = Instant.now().toString();
                    loading = false;
                }
            }, "spc-webui-cloud");
            thread.setDaemon(true);
            thread.start();
        }
    }
}
