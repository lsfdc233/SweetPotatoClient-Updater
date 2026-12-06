package com.sweetpotato.manager

import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.toComposeImageBitmap
import top.lsfstudio.spcupdater.Git
import top.lsfstudio.spcupdater.Launcher
import top.lsfstudio.spcupdater.OptionsBackup
import top.lsfstudio.spcupdater.PclConfig
import top.lsfstudio.spcupdater.ReleaseClient
import top.lsfstudio.spcupdater.UpdaterInfo
import top.lsfstudio.spcupdater.VersionUtil
import java.awt.image.BufferedImage
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.net.URI
import java.net.URLEncoder
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.nio.file.Path
import java.time.Duration
import java.util.Base64
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap
import java.util.regex.Pattern
import javax.imageio.ImageIO
import kotlin.io.path.exists
import kotlin.io.path.isDirectory
import kotlin.io.path.isRegularFile
import kotlin.io.path.name

/**
 * 原生 Compose 版本的 Manager 核心服务。
 * Git / Release / PCL / options 备份复用已验证的 Java 实现，UI 与任务调度全部在 Kotlin。
 */
object ManagerPaths {
    private val localAppData: Path by lazy {
        System.getenv("LOCALAPPDATA")?.takeIf { it.isNotBlank() }?.let(Path::of)
            ?: Path.of(System.getProperty("java.io.tmpdir"))
    }

    val dataRoot: Path get() = localAppData.resolve("SweetPotatoClient-Manager")
    val tempRoot: Path get() = dataRoot.resolve("temp")

    fun selfExe(): Path? = runCatching { Launcher.selfExe() }.getOrNull()

    fun javaHome(): Path = Path.of(System.getProperty("java.home"))
    fun javaVersion(): String = System.getProperty("java.version", "?")

    fun clientGit(client: Path): Path = client.resolve("git")
    fun clientJava(client: Path): Path = client.resolve("jdk-25.0.5.0.3")
    fun clientPcl(client: Path): Path = client.resolve("PCL/config.v1.yml")

    fun queryUser(name: String): String? {
        return try {
            val process = ProcessBuilder("reg", "query", "HKCU\\Environment", "/v", name)
                .redirectErrorStream(true)
                .start()
            val output = process.inputStream.bufferedReader(Charsets.UTF_8).readText()
            process.waitFor()
            output.lineSequence()
                .firstOrNull { it.trim().startsWith(name, ignoreCase = true) }
                ?.substringAfter("REG_SZ", "")
                ?.trim()
                ?.takeIf { it.isNotBlank() }
        } catch (_: Exception) {
            null
        }
    }

    fun setUser(name: String, value: String) {
        val process = ProcessBuilder("setx", name, value)
            .redirectErrorStream(true)
            .start()
        process.inputStream.readBytes()
        val code = process.waitFor()
        if (code != 0) {
            throw IllegalStateException("setx $name 失败（退出码 $code）")
        }
    }

    fun writeClientEnvironment(client: Path) {
        setUser("SweetPotatoClient_PATH", client.toString())
        setUser("SweetPotatoClient_Git_PATH", clientGit(client).toString())
        setUser("SweetPotatoClient_Java_PATH", clientJava(client).toString())
        refreshGit(clientGit(client))
    }

    fun refreshGit(gitPath: Path) {
        val exe = when {
            gitPath.isRegularFile() -> gitPath
            gitPath.resolve("cmd/git.exe").isRegularFile() -> gitPath.resolve("cmd/git.exe")
            gitPath.resolve("bin/git.exe").isRegularFile() -> gitPath.resolve("bin/git.exe")
            gitPath.resolve("git.exe").isRegularFile() -> gitPath.resolve("git.exe")
            else -> null
        }
        if (exe != null) Git.setExecutable(exe.toString())
    }

    fun readPlayerName(): String {
        val fromProcess = System.getenv("SweetPotatoClient_PlayerName")
        if (!fromProcess.isNullOrBlank()) return fromProcess.trim()
        return queryUser("SweetPotatoClient_PlayerName").orEmpty().trim()
    }

    fun writePlayerName(name: String) {
        setUser("SweetPotatoClient_PlayerName", name)
        Git.setPlayerName(name)
    }
}

enum class GitReadyState { PROBING, READY, FAILED }

data class ClientSnapshot(
    val path: Path? = null,
    val exists: Boolean = false,
    val branch: String = "",
    val head: String = "",
    val subject: String = "",
    val upstream: String = "",
    val ahead: Int = 0,
    val behind: Int = 0,
    val dirtyCount: Int = 0,
    val pclExists: Boolean = false,
    val pclReadOnly: Boolean = false,
    val loading: Boolean = false,
    val error: String = "",
)

data class ManagerSnapshot(
    val version: String = UpdaterInfo.VERSION,
    val latestTag: String = "",
    val body: String = "",
    val assetName: String = "",
    val assetUrl: String = "",
    val sha256: String = "",
    val updateAvailable: Boolean = false,
    val checking: Boolean = false,
    val error: String = "",
)

data class CommandOutput(val code: Int, val text: String) {
    val ok: Boolean get() = code == 0
}

object Shell {
    fun run(client: Path, vararg args: String): CommandOutput {
        return try {
            val builder = ProcessBuilder(listOf(Git.executable()) + args)
                .directory(client.toFile())
                .redirectErrorStream(true)
            builder.environment()["GIT_TERMINAL_PROMPT"] = "0"
            Git.applyIdentity(builder)
            val process = builder.start()
            val text = process.inputStream.bufferedReader(Charsets.UTF_8).readText()
            val code = if (process.waitFor(180, java.util.concurrent.TimeUnit.SECONDS)) {
                process.exitValue()
            } else {
                process.destroyForcibly()
                -1
            }
            CommandOutput(code, text)
        } catch (e: Exception) {
            CommandOutput(-1, e.message ?: e.toString())
        }
    }

    fun runCommand(vararg command: String, cwd: Path? = null): CommandOutput {
        return try {
            val builder = ProcessBuilder(*command).redirectErrorStream(true)
            if (cwd != null) builder.directory(cwd.toFile())
            val process = builder.start()
            val text = process.inputStream.bufferedReader(Charsets.UTF_8).readText()
            val code = process.waitFor()
            CommandOutput(code, text)
        } catch (e: Exception) {
            CommandOutput(-1, e.message ?: e.toString())
        }
    }
}

object ClientService {
    fun awaitGit(timeoutMillis: Long = 30_000): Boolean {
        Git.startReadyMonitor()
        return Git.awaitReady(timeoutMillis)
    }

    fun isClient(path: Path?): Boolean {
        if (path == null || !path.isDirectory()) return false
        if (!path.resolve(".git").isDirectory()) return false
        if (!Git.isRepo(path)) return false
        val remote = Git.run(path, "remote", "get-url", "origin").first()
            .lowercase(Locale.ROOT)
        return remote.contains("sweetpotatoclient") && !remote.contains("updater")
    }

    fun resolve(explicit: String?): Path? {
        awaitGit()

        explicit?.takeIf { it.isNotBlank() }?.let {
            val path = Path.of(it).toAbsolutePath().normalize()
            if (isClient(path)) {
                runCatching { ManagerPaths.writeClientEnvironment(path) }
                return path
            }
        }

        System.getenv("SweetPotatoClient_PATH")
            ?.takeIf { it.isNotBlank() }
            ?.let {
                val path = Path.of(it).toAbsolutePath().normalize()
                if (isClient(path)) return path
            }

        ManagerPaths.queryUser("SweetPotatoClient_PATH")
            ?.takeIf { it.isNotBlank() }
            ?.let {
                val path = Path.of(it).toAbsolutePath().normalize()
                if (isClient(path)) return path
            }

        val cwd = Path.of(System.getProperty("user.dir")).toAbsolutePath().normalize()
        if (isClient(cwd)) {
            runCatching { ManagerPaths.writeClientEnvironment(cwd) }
            return cwd
        }

        ManagerPaths.selfExe()?.parent?.let { parent ->
            if (isClient(parent)) {
                runCatching { ManagerPaths.writeClientEnvironment(parent) }
                return parent
            }
        }
        return null
    }

    fun snapshot(path: Path?, checking: Boolean = false): ClientSnapshot {
        if (path == null || !isClient(path)) {
            return ClientSnapshot(path = path, loading = checking)
        }
        val branch = Git.run(path, "rev-parse", "--abbrev-ref", "HEAD").first()
        val head = Git.shortHash(path, "HEAD")
        val subject = Git.subject(path, "HEAD")
        val upstream = Git.upstream(path)
        val aheadBehind = if (upstream.isNotBlank()) Git.aheadBehind(path, upstream) else intArrayOf(0, 0)
        // 不在启动/刷新时扫描整个工作区：真实客户端有大量本地文件，扫描会明显卡顿。
        val dirty = -1
        val pcl = PclConfig(path)
        return ClientSnapshot(
            path = path,
            exists = true,
            branch = branch,
            head = head,
            subject = subject,
            upstream = upstream,
            ahead = aheadBehind.getOrElse(0) { 0 },
            behind = aheadBehind.getOrElse(1) { 0 },
            dirtyCount = dirty,
            pclExists = pcl.exists(),
            pclReadOnly = pcl.isReadOnly,
            loading = checking,
        )
    }

    fun fetch(client: Path): CommandOutput {
        return Shell.run(client, "fetch", "--prune", "origin")
    }

    fun incomingPaths(client: Path): List<String> {
        val upstream = Git.upstream(client)
        if (upstream.isBlank()) return emptyList()
        return Git.incomingPaths(client, upstream)
    }

    fun incomingLog(client: Path): String {
        val upstream = Git.upstream(client)
        if (upstream.isBlank()) return ""
        val commits = Git.run(client, "log", "--oneline", "--max-count=20", "HEAD..$upstream").text()
        val changes = incomingPaths(client)
        return buildString {
            if (commits.isNotBlank()) {
                appendLine(commits.trim())
            }
            if (changes.isNotEmpty()) {
                appendLine()
                appendLine("文件变更：")
                changes.take(40).forEach { appendLine("  $it") }
                if (changes.size > 40) appendLine("  ... 其余 ${changes.size - 40} 项")
            }
        }.trim()
    }

    fun update(
        client: Path,
        log: (String) -> Unit,
        progress: (Int, String) -> Unit,
    ): Boolean {
        val upstream = Git.upstream(client)
        if (upstream.isBlank()) {
            log("未找到上游分支，无法更新。")
            return false
        }

        progress(5, "备份 options.txt")
        val optionsBackup = try {
            OptionsBackup.create(client)
        } catch (e: Exception) {
            log("备份 options.txt 失败：" + e.message)
            return false
        }
        if (optionsBackup) log("已备份 options.txt")

        val pcl = PclConfig(client)
        var pulled = false
        try {
            Git.ensureIdentity(client)
            pcl.unlock()
            progress(20, "检查冲突")
            val conflicts = incomingPaths(client)
                .filter { Git.conflictsWithUpdate(client, upstream, it) }
            conflicts.forEach { path ->
                val ok = Git.prepareForPull(client, path)
                log(if (ok) "已丢弃本地冲突：$path" else "无法处理冲突：$path")
            }
            // options.txt 即使不在冲突列表，也在 pull 前还原到当前版本，
            // 更新结束后统一用备份覆盖恢复。
            Git.prepareForPull(client, "options.txt")

            progress(45, "拉取更新")
            var pull = Shell.run(client, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit")
            if (!pull.ok) {
                log("git pull 失败，尝试恢复 mods 后重试...")
                recoverMods(client, upstream, log)
                pull = Shell.run(client, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit")
            }
            if (!pull.ok) {
                val retry = Git.conflicts(pull.text.lines())
                retry.forEach { path ->
                    val ok = Git.prepareForPull(client, path)
                    log(if (ok) "已丢弃冲突：$path" else "无法处理：$path")
                }
                if (retry.isNotEmpty()) {
                    pull = Shell.run(client, "-c", "pull.rebase=false", "pull", "--no-rebase", "--no-edit")
                }
            }
            if (!pull.ok) {
                log("更新失败：")
                log(pull.text.trim().take(4000))
                return false
            }
            pulled = true
            progress(90, "恢复 options.txt")
            return true
        } catch (e: Exception) {
            log("更新异常：" + (e.message ?: e.toString()))
            return false
        } finally {
            if (optionsBackup) {
                if (OptionsBackup.restorePending(client)) {
                    log("已用备份覆盖 options.txt")
                } else {
                    log("options.txt 恢复失败，备份保留，下次启动重试。")
                }
            }
            runCatching { pcl.relock() }
            progress(if (pulled) 100 else 0, if (pulled) "更新完成" else "更新未完成")
        }
    }

    private fun recoverMods(client: Path, upstream: String, log: (String) -> Unit) {
        Shell.run(client, "merge", "--abort")
        val fetch = Shell.run(client, "fetch", "--prune")
        if (!fetch.ok) return
        if (!client.resolve("mods").isDirectory()) return
        val checkout = Shell.run(client, "checkout", upstream, "--", "mods")
        if (!checkout.ok) {
            log("恢复 mods 失败：" + checkout.text.trim().take(500))
            return
        }
        val staged = Shell.run(client, "status", "--porcelain", "--", "mods")
        if (staged.ok && staged.text.isNotBlank()) {
            Shell.run(client, "commit", "-m", "同步 mods 到上游版本", "--", "mods")
        }
    }

    fun forceSync(
        client: Path,
        log: (String) -> Unit,
        progress: (Int, String) -> Unit,
    ): Boolean {
        val upstream = Git.upstream(client)
        if (upstream.isBlank()) {
            log("未找到上游分支。")
            return false
        }
        val backup = runCatching { OptionsBackup.create(client) }.getOrDefault(false)
        val pcl = PclConfig(client)
        try {
            progress(20, "fetch")
            pcl.unlock()
            val fetch = Shell.run(client, "fetch", "--prune")
            if (!fetch.ok) {
                log("fetch 失败：" + fetch.text.trim())
                return false
            }
            progress(60, "reset --hard")
            val reset = Shell.run(client, "reset", "--hard", upstream)
            if (!reset.ok) {
                log("reset 失败：" + reset.text.trim())
                return false
            }
            Shell.run(client, "clean", "-fd")
            log("已强制同步到 $upstream")
            return true
        } finally {
            if (backup) {
                if (OptionsBackup.restorePending(client)) log("已恢复 options.txt")
                else log("options.txt 恢复失败，已保留备份。")
            }
            runCatching { pcl.relock() }
        }
    }

    fun clone(target: Path, log: (String) -> Unit): Boolean {
        if (!awaitGit()) {
            log("Git 未就绪。")
            return false
        }
        if (Files.exists(target) && Files.list(target).use { it.findAny().isPresent }) {
            log("目标目录不是空目录：$target")
            return false
        }
        Files.createDirectories(target.parent)
        val result = Shell.runCommand(
            Git.executable(),
            "clone",
            UpdaterInfo.CLIENT_REPO,
            target.toString(),
            cwd = target.parent,
        )
        log(result.text.trim().take(4000))
        if (!result.ok) return false
        ManagerPaths.writeClientEnvironment(target)
        return true
    }

    fun select(path: Path): Boolean {
        if (!isClient(path)) return false
        ManagerPaths.writeClientEnvironment(path)
        return true
    }
}

object ManagerUpdater {
    private val HTTP = HttpClient.newBuilder()
        .version(HttpClient.Version.HTTP_1_1)
        .connectTimeout(Duration.ofSeconds(15))
        .followRedirects(HttpClient.Redirect.NORMAL)
        .build()

    fun check(current: String = UpdaterInfo.VERSION): ManagerSnapshot {
        return try {
            val release = ReleaseClient.fetchLatest(Duration.ofSeconds(20))
            val asset = release.firstUpdateExe().orElse(null)
            val shaAsset = asset?.let { a ->
                release.asset(a.name() + ".sha256").orElse(null)
            }
            val sha = shaAsset?.let {
                runCatching { ReleaseClient.parseSha256(ReleaseClient.downloadText(it.url())) }.getOrDefault("")
            }.orEmpty()
            ManagerSnapshot(
                version = current,
                latestTag = release.tag(),
                body = release.body(),
                assetName = asset?.name().orEmpty(),
                assetUrl = asset?.url().orEmpty(),
                sha256 = sha,
                updateAvailable = VersionUtil.isNewer(release.tag(), current),
            )
        } catch (e: Exception) {
            ManagerSnapshot(version = current, error = e.message ?: e.toString())
        }
    }

    fun download(
        snapshot: ManagerSnapshot,
        progress: (Long, Long) -> Unit,
    ): Path {
        if (snapshot.assetUrl.isBlank()) throw IllegalStateException("没有可下载的 Manager 资产")
        Files.createDirectories(ManagerPaths.tempRoot)
        val target = ManagerPaths.tempRoot.resolve(snapshot.assetName)
        val sha = ReleaseClient.download(snapshot.assetUrl, target) { done, total ->
            progress(done, total)
        }
        if (snapshot.sha256.isNotBlank() && !sha.equals(snapshot.sha256, ignoreCase = true)) {
            Files.deleteIfExists(target)
            throw IllegalStateException("SHA-256 校验失败")
        }
        return target
    }

    fun applyAndExit(downloaded: Path): Boolean {
        val self = ManagerPaths.selfExe() ?: return false
        return try {            ProcessBuilder(
                self.toString(),
                "--apply-update",
                downloaded.toString(),
                self.toString(),
                ProcessHandle.current().pid().toString(),
            ).start()
            true
        } catch (_: Exception) {
            false
        }
    }
}

object PlayerService {
    private val HTTP = HttpClient.newBuilder()
        .version(HttpClient.Version.HTTP_1_1)
        .connectTimeout(Duration.ofSeconds(8))
        .followRedirects(HttpClient.Redirect.NORMAL)
        .build()

    private val ID = Pattern.compile("\"id\"\\s*:\\s*\"([0-9a-fA-F]+)\"")
    private val VALUE = Pattern.compile("\"value\"\\s*:\\s*\"([^\"]+)\"")
    private val SKIN = Pattern.compile("\"SKIN\"\\s*:\\s*\\{[^}]*?\"url\"\\s*:\\s*\"([^\"]+)\"", Pattern.DOTALL)
    private val cache = ConcurrentHashMap<String, ImageBitmap>()

    fun loadAvatar(name: String): ImageBitmap? {
        val key = name.trim().lowercase(Locale.ROOT)
        if (key.isBlank()) return null
        return cache[key] ?: runCatching {
            val bytes = fetchSkin(name) ?: return@runCatching null
            val image = cropHead(bytes)
            image?.also { cache[key] = it }
        }.getOrNull()
    }

    private fun fetchSkin(name: String): ByteArray? {
        try {
            val encoded = URLEncoder.encode(name, StandardCharsets.UTF_8)
            val profileRequest = HttpRequest.newBuilder(
                URI.create("https://api.mojang.com/users/profiles/minecraft/$encoded"),
            ).timeout(Duration.ofSeconds(8))
                .header("User-Agent", "SweetPotatoClient-Manager/${UpdaterInfo.VERSION}")
                .GET().build()
            val profile = HTTP.send(profileRequest, HttpResponse.BodyHandlers.ofString(StandardCharsets.UTF_8))
            if (profile.statusCode() != 200) return null
            val idMatcher = ID.matcher(profile.body())
            if (!idMatcher.find()) return null
            val uuid = idMatcher.group(1)

            val sessionRequest = HttpRequest.newBuilder(
                URI.create("https://sessionserver.mojang.com/session/minecraft/profile/$uuid"),
            ).timeout(Duration.ofSeconds(8))
                .header("User-Agent", "SweetPotatoClient-Manager/${UpdaterInfo.VERSION}")
                .GET().build()
            val session = HTTP.send(sessionRequest, HttpResponse.BodyHandlers.ofString(StandardCharsets.UTF_8))
            if (session.statusCode() != 200) return null
            val value = VALUE.matcher(session.body())
            if (!value.find()) return null
            val decoded = String(Base64.getDecoder().decode(value.group(1)), StandardCharsets.UTF_8)
            val skin = SKIN.matcher(decoded)
            if (!skin.find()) return null

            val imageRequest = HttpRequest.newBuilder(URI.create(skin.group(1)))
                .timeout(Duration.ofSeconds(8))
                .header("User-Agent", "SweetPotatoClient-Manager/${UpdaterInfo.VERSION}")
                .GET().build()
            val image = HTTP.send(imageRequest, HttpResponse.BodyHandlers.ofByteArray())
            if (image.statusCode() != 200) return null
            return image.body()
        } catch (_: Exception) {
            return null
        }
    }

    private fun cropHead(skinBytes: ByteArray): ImageBitmap? {
        val source = ImageIO.read(ByteArrayInputStream(skinBytes)) ?: return null
        val canvas = BufferedImage(128, 128, BufferedImage.TYPE_INT_ARGB)
        val graphics = canvas.createGraphics()
        graphics.drawImage(source.getSubimage(8, 8, 8, 8), 0, 0, 128, 128, null)
        if (source.width >= 48 && source.height >= 16) {
            graphics.drawImage(source.getSubimage(40, 8, 8, 8), 0, 0, 128, 128, null)
        }
        graphics.dispose()
        val output = ByteArrayOutputStream()
        ImageIO.write(canvas, "png", output)
        return org.jetbrains.skia.Image.makeFromEncoded(output.toByteArray()).toComposeImageBitmap()
    }
}
