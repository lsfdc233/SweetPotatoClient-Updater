package com.sweetpotato.manager

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.toComposeImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import top.lsfstudio.spcupdater.Git
import top.lsfstudio.spcupdater.OptionsBackup
import top.lsfstudio.spcupdater.PclConfig
import top.lsfstudio.spcupdater.UpdaterInfo
import top.yukonga.miuix.kmp.basic.Button
import top.yukonga.miuix.kmp.basic.ButtonDefaults
import top.yukonga.miuix.kmp.basic.Card
import top.yukonga.miuix.kmp.basic.CardDefaults
import top.yukonga.miuix.kmp.basic.LinearProgressIndicator
import top.yukonga.miuix.kmp.basic.Scaffold
import top.yukonga.miuix.kmp.basic.Text
import top.yukonga.miuix.kmp.basic.TextField
import top.yukonga.miuix.kmp.overlay.OverlayDialog
import top.yukonga.miuix.kmp.theme.MiuixTheme
import top.yukonga.miuix.kmp.theme.lightColorScheme
import java.nio.file.Files
import java.nio.file.Path
import java.util.Locale
import javax.swing.JFileChooser
import kotlin.io.path.name

private val ClientAccent = Color(0xFF3482FF)
private val JavaAccent = Color(0xFFE8871E)
private val GitAccent = Color(0xFF7A5AF8)
private val ReadyGreen = Color(0xFF1F9D63)
private val WarningAmber = Color(0xFFC77A16)

private enum class Page(val label: String) {
    OVERVIEW("总览"),
    CLIENT("客户端"),
    UPDATER("更新器"),
    CONFIG("配置"),
    PATHS("路径"),
    LOGS("运行日志"),
}

private enum class UpdateStage { NONE, PREVIEW, CONFIRM, RUNNING }

@Composable
fun ManagerApp(explicitClient: String?, onExit: () -> Unit) {
    val scope = rememberCoroutineScope()
    var page by remember { mutableStateOf(Page.OVERVIEW) }
    var clientPath by remember { mutableStateOf<Path?>(null) }
    var client by remember { mutableStateOf(ClientSnapshot(loading = true)) }
    var manager by remember { mutableStateOf(ManagerSnapshot()) }
    var playerName by remember { mutableStateOf("") }
    var avatar by remember { mutableStateOf<ImageBitmap?>(null) }
    var installPath by remember { mutableStateOf("") }
    var installing by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var progress by remember { mutableIntStateOf(0) }
    var phase by remember { mutableStateOf("就绪") }
    var logs by remember { mutableStateOf(mutableStateListOf<String>()) }
    var showPlayerDialog by remember { mutableStateOf(false) }
    var playerInput by remember { mutableStateOf("") }
    var playerError by remember { mutableStateOf("") }
    var updateStage by remember { mutableStateOf(UpdateStage.NONE) }
    var updateLog by remember { mutableStateOf("") }
    var updateBehind by remember { mutableIntStateOf(0) }
    var showForceDialog by remember { mutableStateOf(false) }
    var showManagerDialog by remember { mutableStateOf(false) }
    var managerNote by remember { mutableStateOf("") }
    val steveAvatar = remember { loadResourceAvatar("steve.webp") }

    fun addLog(message: String) {
        val line = message.trimEnd()
        if (line.isBlank()) return
        logs.add(line)
        while (logs.size > 500) logs.removeAt(0)
    }

    fun refreshClientAsync(silent: Boolean = false) {
        scope.launch(Dispatchers.IO) {
            val path = clientPath
            if (path == null) {
                if (!silent) addLog("尚未选择客户端目录。")
                return@launch
            }
            val next = ClientService.snapshot(path)
            withContext(Dispatchers.Main) {
                client = next
                if (next.error.isNotBlank()) addLog(next.error)
            }
        }
    }

    LaunchedEffect(Unit) {
        playerName = ManagerPaths.readPlayerName()
        Git.setPlayerName(playerName)
        if (playerName.isNotBlank()) {
            scope.launch(Dispatchers.IO) {
                val loaded = PlayerService.loadAvatar(playerName)
                if (loaded != null) withContext(Dispatchers.Main) { avatar = loaded }
            }
        }
        scope.launch(Dispatchers.IO) {
            val gitReady = ClientService.awaitGit()
            addLog(if (gitReady) "Git 已就绪：${Git.executable()}" else "Git 未就绪。")
            val found = ClientService.resolve(explicitClient)
            if (found != null) {
                OptionsBackup.restorePending(found)
                val snapshot = ClientService.snapshot(found)
                withContext(Dispatchers.Main) {
                    clientPath = found
                    client = snapshot
                    installPath = found.parent?.toString().orEmpty()
                }
                addLog("客户端：$found")
            } else {
                withContext(Dispatchers.Main) {
                    client = ClientSnapshot(loading = false, error = "没有找到客户端")
                }
                addLog("没有找到客户端，请安装或选择已有客户端。")
            }
            val checked = ManagerUpdater.check()
            withContext(Dispatchers.Main) {
                manager = checked
                if (checked.error.isNotBlank()) addLog("检查 Manager Release 失败：" + checked.error)
            }
        }
        delay(500)
        if (playerName.isBlank()) {
            playerInput = ""
            showPlayerDialog = true
        }
    }

    fun savePlayerName() {
        val value = playerInput.trim()
        if (value.isBlank()) {
            playerError = "玩家名不能为空"
            return
        }
        scope.launch(Dispatchers.IO) {
            try {
                ManagerPaths.writePlayerName(value)
                val loaded = PlayerService.loadAvatar(value)
                withContext(Dispatchers.Main) {
                    playerName = value
                    avatar = loaded
                    playerError = ""
                    showPlayerDialog = false
                    addLog("玩家名已保存：$value")
                }
            } catch (e: Exception) {
                withContext(Dispatchers.Main) { playerError = e.message ?: "保存失败" }
            }
        }
    }

    fun installClient() {
        val chosen = installPath.trim()
        if (chosen.isBlank()) {
            addLog("安装路径为空。")
            return
        }
        val target = if (Path.of(chosen).name.equals("SweetPotatoClient", ignoreCase = true)) {
            Path.of(chosen)
        } else {
            Path.of(chosen).resolve("SweetPotatoClient")
        }
        installing = true
        busy = true
        phase = "安装客户端"
        progress = 10
        scope.launch(Dispatchers.IO) {
            addLog("开始安装客户端到 $target")
            val ok = ClientService.clone(target) { addLog(it) }
            if (ok) {
                OptionsBackup.restorePending(target)
                val snapshot = ClientService.snapshot(target)
                withContext(Dispatchers.Main) {
                    clientPath = target
                    client = snapshot
                    progress = 100
                    phase = "安装完成"
                    installing = false
                    busy = false
                    page = Page.OVERVIEW
                }
            } else {
                withContext(Dispatchers.Main) {
                    installing = false
                    busy = false
                    phase = "安装失败"
                }
            }
        }
    }

    fun selectExistingClient() {
        scope.launch(Dispatchers.IO) {
            val selected = chooseDirectory("选择 SweetPotatoClient 客户端目录") ?: return@launch
            if (!ClientService.select(selected)) {
                addLog("该目录不是有效客户端：$selected")
                return@launch
            }
            val snapshot = ClientService.snapshot(selected)
            withContext(Dispatchers.Main) {
                clientPath = selected
                client = snapshot
                installPath = selected.parent?.toString().orEmpty()
                addLog("已选择客户端：$selected")
            }
        }
    }

    fun checkClientUpdate() {
        val path = clientPath ?: return
        busy = true
        progress = 5
        phase = "检查客户端更新"
        scope.launch(Dispatchers.IO) {
            addLog("检查客户端更新...")
            val fetch = ClientService.fetch(path)
            if (!fetch.ok) addLog("fetch 失败：${fetch.text.trim()}")
            val snapshot = ClientService.snapshot(path)
            val incoming = ClientService.incomingLog(path)
            withContext(Dispatchers.Main) {
                client = snapshot
                updateBehind = snapshot.behind
                updateLog = incoming.ifBlank { "没有新的上游提交。" }
                updateStage = UpdateStage.PREVIEW
                busy = false
                progress = 0
                phase = "客户端检查完成"
            }
        }
    }

    fun runClientUpdate(force: Boolean) {
        val path = clientPath ?: return
        updateStage = UpdateStage.NONE
        busy = true
        progress = 0
        phase = "更新客户端"
        scope.launch(Dispatchers.IO) {
            addLog(if (force) "开始强制同步客户端..." else "开始更新客户端...")
            val ok = if (force) {
                ClientService.forceSync(path, ::addLog) { value, text ->
                    scope.launch(Dispatchers.Main) { progress = value; phase = text }
                }
            } else {
                ClientService.update(path, ::addLog) { value, text ->
                    scope.launch(Dispatchers.Main) { progress = value; phase = text }
                }
            }
            val snapshot = ClientService.snapshot(path)
            withContext(Dispatchers.Main) {
                client = snapshot
                busy = false
                progress = if (ok) 100 else 0
                phase = if (ok) "更新完成" else "更新未完成"
            }
        }
    }

    fun checkManagerUpdate() {
        busy = true
        phase = "检查 Manager 更新"
        scope.launch(Dispatchers.IO) {
            val checked = ManagerUpdater.check()
            withContext(Dispatchers.Main) {
                manager = checked
                managerNote = if (checked.error.isNotBlank()) {
                    "检查失败：" + checked.error
                } else if (checked.latestTag.isBlank()) {
                    "没有读取到 Release。"
                } else if (!checked.updateAvailable) {
                    "当前版本 ${checked.version} 已是最新；云端最新为 ${checked.latestTag}。"
                } else {
                    checked.body
                }
                showManagerDialog = true
                busy = false
                phase = "就绪"
            }
        }
    }

    fun applyManagerUpdate() {
        val current = manager
        if (current.assetUrl.isBlank()) {
            managerNote = "没有可下载的 Manager 资产。"
            return
        }
        busy = true
        phase = "下载 Manager"
        progress = 0
        scope.launch(Dispatchers.IO) {
            try {
                val file = ManagerUpdater.download(current) { done, total ->
                    val p = if (total > 0) ((done * 100) / total).toInt().coerceIn(0, 99) else 0
                    scope.launch(Dispatchers.Main) { progress = p; phase = "下载 Manager" }
                }
                addLog("Manager 已下载：$file")
                if (ManagerUpdater.applyAndExit(file)) {
                    withContext(Dispatchers.Main) {
                        managerNote = "替换助手已启动，Manager 即将退出。"
                        progress = 100
                        phase = "等待替换"
                    }
                    delay(900)
                    withContext(Dispatchers.Main) { onExit() }
                } else {
                    withContext(Dispatchers.Main) {
                        managerNote = "无法启动替换助手，请确认使用 SweetPotatoClient-Manager.exe 启动。"
                        busy = false
                        progress = 0
                    }
                }
            } catch (e: Exception) {
                withContext(Dispatchers.Main) {
                    managerNote = "Manager 更新失败：" + (e.message ?: e.toString())
                    busy = false
                    progress = 0
                    phase = "更新失败"
                }
            }
        }
    }

    fun togglePcl(lock: Boolean) {
        val path = clientPath ?: return
        scope.launch(Dispatchers.IO) {
            try {
                val pcl = PclConfig(path)
                if (lock) pcl.relock() else pcl.unlock()
                addLog(if (lock) "PCL 配置已回锁为只读。" else "PCL 配置已解锁。")
                refreshClientAsync(silent = true)
            } catch (e: Exception) {
                addLog("修改 PCL 配置失败：" + (e.message ?: e.toString()))
            }
        }
    }

    MiuixTheme(colors = lightColorScheme()) {
        val colors = MiuixTheme.colorScheme
        Scaffold(
            modifier = Modifier.fillMaxSize(),
            containerColor = colors.background,
            contentWindowInsets = WindowInsets(0, 0, 0, 0),
        ) { padding ->
            Row(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(padding)
                    .padding(horizontal = 22.dp, vertical = 18.dp),
                horizontalArrangement = Arrangement.spacedBy(18.dp),
            ) {
                Sidebar(
                    modifier = Modifier.width(244.dp).fillMaxHeight(),
                    page = page,
                    playerName = playerName,
                    version = UpdaterInfo.VERSION,
                    onPage = { page = it },
                )

                Column(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxHeight()
                        .verticalScroll(rememberScrollState()),
                ) {
                    Header(
                        playerName = playerName,
                        avatar = avatar ?: steveAvatar,
                        onPlayer = {
                            playerInput = playerName
                            playerError = ""
                            showPlayerDialog = true
                        },
                    )
                    Spacer(Modifier.height(20.dp))

                    if (busy || progress > 0) {
                        TaskProgress(progress = progress, phase = phase)
                        Spacer(Modifier.height(14.dp))
                    }

                    when {
                        clientPath == null && page != Page.LOGS -> InstallPage(
                            path = installPath,
                            onPath = { installPath = it },
                            installing = installing,
                            onBrowse = {
                                scope.launch(Dispatchers.IO) {
                                    chooseDirectory("选择安装位置")?.let {
                                        withContext(Dispatchers.Main) { installPath = it.toString() }
                                    }
                                }
                            },
                            onSelect = ::selectExistingClient,
                            onInstall = ::installClient,
                        )

                        page == Page.OVERVIEW -> OverviewPage(
                            client = client,
                            manager = manager,
                            onRefresh = { refreshClientAsync() },
                            onCheckUpdate = ::checkClientUpdate,
                            onCheckManager = ::checkManagerUpdate,
                            onOpenClient = { page = Page.CLIENT },
                        )

                        page == Page.CLIENT -> ClientPage(
                            client = client,
                            onRefresh = { refreshClientAsync() },
                            onCheck = ::checkClientUpdate,
                            onUpdate = { updateStage = UpdateStage.PREVIEW },
                            onForce = { showForceDialog = true },
                        )

                        page == Page.UPDATER -> ManagerPage(
                            manager = manager,
                            onCheck = ::checkManagerUpdate,
                        )

                        page == Page.CONFIG -> ConfigPage(
                            client = client,
                            onLock = { togglePcl(true) },
                            onUnlock = { togglePcl(false) },
                        )

                        page == Page.PATHS -> PathsPage(
                            client = client,
                            onSelect = ::selectExistingClient,
                            onReinstall = {
                                installPath = client.path?.parent?.toString().orEmpty()
                                clientPath = null
                            },
                        )

                        page == Page.LOGS -> LogPage(logs)
                    }

                    Spacer(Modifier.height(18.dp))
                    LogStrip(logs.takeLast(10))
                }
            }

            OverlayDialog(
                title = "设置玩家名",
                summary = if (playerName.isBlank()) {
                    "未检测到 SweetPotatoClient_PlayerName，请先设置玩家名。"
                } else {
                    "玩家名用于欢迎语、官方皮肤头像和内置 Git 身份。"
                },
                show = showPlayerDialog,
                onDismissRequest = {
                    if (playerName.isNotBlank()) showPlayerDialog = false
                },
                largeScreen = true,
            ) {
                Column {
                    Text(
                        text = "SweetPotatoClient_PlayerName",
                        style = MiuixTheme.textStyles.footnote1,
                        color = colors.onSurfaceVariantSummary,
                    )
                    Spacer(Modifier.height(8.dp))
                    TextField(
                        value = playerInput,
                        onValueChange = {
                            playerInput = it
                            playerError = ""
                        },
                        label = "Minecraft 玩家名",
                        singleLine = true,
                    )
                    if (playerError.isNotBlank()) {
                        Spacer(Modifier.height(6.dp))
                        Text(playerError, color = Color(0xFFB91C1C), style = MiuixTheme.textStyles.footnote2)
                    }
                    Spacer(Modifier.height(18.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        if (playerName.isNotBlank()) {
                            Button(
                                onClick = { showPlayerDialog = false },
                                modifier = Modifier.weight(1f),
                            ) { Text("取消") }
                        }
                        Button(
                            onClick = ::savePlayerName,
                            modifier = Modifier.weight(1f),
                            colors = ButtonDefaults.buttonColorsPrimary(),
                        ) { Text("保存") }
                    }
                }
            }

            OverlayDialog(
                title = if (updateStage == UpdateStage.RUNNING) "正在更新客户端" else "客户端更新",
                summary = when (updateStage) {
                    UpdateStage.PREVIEW -> "发现上游有 $updateBehind 个新提交，options.txt 将自动备份并在更新后恢复。"
                    UpdateStage.CONFIRM -> "确认开始更新？更新期间不要启动 Minecraft。"
                    UpdateStage.RUNNING -> phase
                    UpdateStage.NONE -> ""
                },
                show = updateStage != UpdateStage.NONE,
                onDismissRequest = {
                    if (updateStage != UpdateStage.RUNNING) updateStage = UpdateStage.NONE
                },
                largeScreen = true,
            ) {
                Column {
                    if (updateStage == UpdateStage.PREVIEW) {
                        Text(updateLog.take(6000), style = MiuixTheme.textStyles.footnote1)
                        Spacer(Modifier.height(16.dp))
                        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            Button(
                                onClick = { updateStage = UpdateStage.NONE },
                                modifier = Modifier.weight(1f),
                            ) { Text("取消") }
                            Button(
                                onClick = { updateStage = UpdateStage.CONFIRM },
                                modifier = Modifier.weight(1f),
                                enabled = updateBehind > 0,
                                colors = ButtonDefaults.buttonColorsPrimary(),
                            ) { Text(if (updateBehind > 0) "开始更新" else "已是最新") }
                        }
                    } else if (updateStage == UpdateStage.CONFIRM) {
                        Text(
                            "更新会丢弃与上游冲突的本地改动，但 options.txt 会按备份恢复；PCL 配置会重新回锁。",
                            style = MiuixTheme.textStyles.body2,
                        )
                        Spacer(Modifier.height(16.dp))
                        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            Button(
                                onClick = { updateStage = UpdateStage.NONE },
                                modifier = Modifier.weight(1f),
                            ) { Text("取消") }
                            Button(
                                onClick = { runClientUpdate(false) },
                                modifier = Modifier.weight(1f),
                                colors = ButtonDefaults.buttonColorsPrimary(),
                            ) { Text("确认更新") }
                        }
                    } else {
                        LinearProgressIndicator(progress = progress / 100f)
                        Spacer(Modifier.height(12.dp))
                        Text(phase, style = MiuixTheme.textStyles.body2)
                        Spacer(Modifier.height(8.dp))
                        Text(
                            logs.takeLast(6).joinToString("\n"),
                            style = MiuixTheme.textStyles.footnote1,
                            color = colors.onSurfaceVariantSummary,
                            modifier = Modifier.heightIn(max = 150.dp).verticalScroll(rememberScrollState()),
                        )
                    }
                }
            }

            OverlayDialog(
                title = "强制同步",
                summary = "会执行 git reset --hard 并丢弃本地未提交改动；options.txt 仍会从备份恢复。",
                show = showForceDialog,
                onDismissRequest = { showForceDialog = false },
                largeScreen = false,
            ) {
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    Button(onClick = { showForceDialog = false }, modifier = Modifier.weight(1f)) {
                        Text("取消")
                    }
                    Button(
                        onClick = {
                            showForceDialog = false
                            runClientUpdate(true)
                        },
                        modifier = Modifier.weight(1f),
                        colors = ButtonDefaults.buttonColorsPrimary(),
                    ) { Text("确认强制同步") }
                }
            }

            OverlayDialog(
                title = "Manager 更新",
                summary = if (manager.error.isNotBlank()) manager.error else managerNote.take(5000).ifBlank { "没有更新说明。" },
                show = showManagerDialog,
                onDismissRequest = { showManagerDialog = false },
                largeScreen = true,
            ) {
                Column {
                    Text(
                        "当前 ${manager.version}  /  云端 ${manager.latestTag.ifBlank { "-" }}",
                        style = MiuixTheme.textStyles.body2,
                        color = colors.onSurfaceVariantSummary,
                    )
                    Spacer(Modifier.height(8.dp))
                    Text(
                        "资产：${manager.assetName.ifBlank { "-" }}",
                        style = MiuixTheme.textStyles.footnote1,
                    )
                    if (busy) {
                        Spacer(Modifier.height(12.dp))
                        LinearProgressIndicator(progress = progress / 100f)
                    }
                    Spacer(Modifier.height(16.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        Button(onClick = { showManagerDialog = false }, modifier = Modifier.weight(1f)) {
                            Text("关闭")
                        }
                        Button(
                            onClick = ::applyManagerUpdate,
                            modifier = Modifier.weight(1f),
                            enabled = manager.updateAvailable && manager.assetUrl.isNotBlank() && !busy,
                            colors = ButtonDefaults.buttonColorsPrimary(),
                        ) { Text("下载并更新") }
                    }
                }
            }
        }
    }
}

@Composable
private fun Sidebar(
    modifier: Modifier,
    page: Page,
    playerName: String,
    version: String,
    onPage: (Page) -> Unit,
) {
    val colors = MiuixTheme.colorScheme
    Card(
        modifier = modifier,
        cornerRadius = 28.dp,
        insideMargin = PaddingValues(20.dp),
        colors = CardDefaults.defaultColors(color = colors.surfaceContainerHigh),
    ) {
        Column(Modifier.fillMaxSize()) {
            PotatoMark(Modifier.size(52.dp))
            Spacer(Modifier.height(12.dp))
            Text("SweetPotatoClient", style = MiuixTheme.textStyles.title3, color = colors.onSurfaceContainer)
            Text("/ Manager", style = MiuixTheme.textStyles.subtitle, color = colors.onSurfaceContainerVariant)
            Spacer(Modifier.height(6.dp))
            Text("Compose Desktop", style = MiuixTheme.textStyles.footnote2, color = colors.onSurfaceVariantSummary)
            Spacer(Modifier.height(24.dp))
            Text("导航", style = MiuixTheme.textStyles.footnote1, color = colors.onSurfaceVariantSummary)
            Spacer(Modifier.height(6.dp))
            Page.entries.forEach { item ->
                NavRow(item.label, selected = item == page) { onPage(item) }
            }
            Spacer(Modifier.weight(1f))
            Card(
                modifier = Modifier.fillMaxWidth(),
                cornerRadius = 18.dp,
                insideMargin = PaddingValues(13.dp),
                colors = CardDefaults.defaultColors(color = colors.secondaryContainer),
            ) {
                Text("当前玩家", style = MiuixTheme.textStyles.footnote1, color = colors.onSecondaryContainer)
                Spacer(Modifier.height(4.dp))
                Text(
                    playerName.ifBlank { "未设置" },
                    style = MiuixTheme.textStyles.body1,
                    color = colors.onSecondaryContainer,
                    fontWeight = FontWeight.SemiBold,
                )
                Spacer(Modifier.height(8.dp))
                Text(version, style = MiuixTheme.textStyles.footnote2, color = colors.onSecondaryContainerVariant)
            }
        }
    }
}

@Composable
private fun NavRow(label: String, selected: Boolean, onClick: () -> Unit) {
    val colors = MiuixTheme.colorScheme
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 2.dp)
            .clip(RoundedCornerShape(13.dp))
            .background(if (selected) colors.primaryContainer else Color.Transparent)
            .clickable(onClick = onClick)
            .padding(horizontal = 13.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier.size(6.dp).background(
                if (selected) colors.primary else colors.outline,
                CircleShape,
            ),
        )
        Spacer(Modifier.width(9.dp))
        Text(
            label,
            style = MiuixTheme.textStyles.body1,
            color = if (selected) colors.onPrimaryContainer else colors.onSurface,
            fontWeight = if (selected) FontWeight.Medium else FontWeight.Normal,
        )
        Spacer(Modifier.weight(1f))
        if (selected) Text("当前", style = MiuixTheme.textStyles.footnote2, color = colors.primary)
    }
}

@Composable
private fun Header(
    playerName: String,
    avatar: ImageBitmap?,
    onPlayer: () -> Unit,
) {
    val colors = MiuixTheme.colorScheme
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(
                if (playerName.isBlank()) "欢迎！玩家" else "欢迎！$playerName",
                style = MiuixTheme.textStyles.headline1,
                color = colors.onBackground,
            )
            Spacer(Modifier.height(5.dp))
            Text(
                "SweetPotatoClient / Manager · 原生 Miuix 控制台",
                style = MiuixTheme.textStyles.body2,
                color = colors.onSurfaceVariantSummary,
            )
        }
        Spacer(Modifier.width(14.dp))
        Card(
            modifier = Modifier.width(280.dp).clickable(onClick = onPlayer),
            cornerRadius = 22.dp,
            insideMargin = PaddingValues(13.dp),
            colors = CardDefaults.defaultColors(color = colors.secondaryContainer),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(
                    modifier = Modifier
                        .size(56.dp)
                        .clip(RoundedCornerShape(15.dp))
                        .background(colors.secondaryContainerVariant),
                    contentAlignment = Alignment.Center,
                ) {
                    if (avatar != null) {
                        Image(
                            bitmap = avatar,
                            contentDescription = "玩家头像",
                            modifier = Modifier.fillMaxSize(),
                            contentScale = ContentScale.Crop,
                        )
                    } else {
                        SteveFacePlaceholder(Modifier.fillMaxSize())
                    }
                }
                Spacer(Modifier.width(11.dp))
                Column(Modifier.weight(1f)) {
                    Text(
                        playerName.ifBlank { "未设置玩家名" },
                        style = MiuixTheme.textStyles.title3,
                        color = colors.onSecondaryContainer,
                    )
                    Spacer(Modifier.height(3.dp))
                    Text(
                        if (playerName.isBlank()) "点击设置玩家名" else "官方皮肤头像",
                        style = MiuixTheme.textStyles.footnote2,
                        color = colors.onSecondaryContainerVariant,
                    )
                    Spacer(Modifier.height(5.dp))
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.size(6.dp).background(if (playerName.isBlank()) WarningAmber else ReadyGreen, CircleShape))
                        Spacer(Modifier.width(5.dp))
                        Text(
                            if (playerName.isBlank()) "待设置" else "已配置",
                            style = MiuixTheme.textStyles.footnote2,
                            color = colors.onSecondaryContainerVariant,
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun OverviewPage(
    client: ClientSnapshot,
    manager: ManagerSnapshot,
    onRefresh: () -> Unit,
    onCheckUpdate: () -> Unit,
    onCheckManager: () -> Unit,
    onOpenClient: () -> Unit,
) {
    val colors = MiuixTheme.colorScheme
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.fillMaxWidth()) {
        MetricCard(Modifier.weight(1f), "客户端", if (client.exists) "已就绪" else "未安装", client.path?.fileName?.toString() ?: "-", ClientAccent, "C")
        MetricCard(Modifier.weight(1f), "Git", if (client.upstream.isNotBlank()) "已同步" else "未连接", client.branch.ifBlank { "-" }, GitAccent, "G")
        MetricCard(Modifier.weight(1f), "待更新", if (client.behind > 0) "${client.behind} 个提交" else "已最新", client.head.ifBlank { "-" }, if (client.behind > 0) WarningAmber else ReadyGreen, "U")
        MetricCard(Modifier.weight(1f), "Manager", if (manager.updateAvailable) manager.latestTag else manager.version, if (manager.updateAvailable) manager.assetName.ifBlank { "发现新版本" } else "已是最新", JavaAccent, "M")
    }
    Spacer(Modifier.height(16.dp))
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 24.dp,
        insideMargin = PaddingValues(20.dp),
        colors = CardDefaults.defaultColors(color = colors.primaryContainer),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("客户端状态", style = MiuixTheme.textStyles.title3, color = colors.onPrimaryContainer)
                Spacer(Modifier.height(5.dp))
                Text(
                    "${client.branch.ifBlank { "?" }} · ${client.head.ifBlank { "-" }}  ${client.subject}",
                    style = MiuixTheme.textStyles.body2,
                    color = colors.onPrimaryContainer.copy(alpha = 0.8f),
                )
            }
            Spacer(Modifier.width(12.dp))
            Button(onClick = onRefresh) { Text("刷新") }
            Spacer(Modifier.width(8.dp))
            Button(onClick = onCheckUpdate, colors = ButtonDefaults.buttonColorsPrimary()) {
                Text("检查更新")
            }
        }
    }
    Spacer(Modifier.height(14.dp))
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.fillMaxWidth()) {
        InfoCard(Modifier.weight(1f), "客户端操作", listOf(
            "路径：${client.path ?: "-"}",
            "本地改动：未扫描工作区",
            "上游：${client.upstream.ifBlank { "-" }}",
        )) {
            Button(onClick = onOpenClient, modifier = Modifier.fillMaxWidth()) { Text("打开客户端页") }
        }
        InfoCard(Modifier.weight(1f), "Manager", listOf(
            "当前：${manager.version}",
            "云端：${manager.latestTag.ifBlank { "-" }}",
            "资产：${manager.assetName.ifBlank { "-" }}",
        )) {
            Button(onClick = onCheckManager, modifier = Modifier.fillMaxWidth()) { Text("检查 Manager 更新") }
        }
    }
}

@Composable
private fun ClientPage(
    client: ClientSnapshot,
    onRefresh: () -> Unit,
    onCheck: () -> Unit,
    onUpdate: () -> Unit,
    onForce: () -> Unit,
) {
    SectionTitle("客户端", "SweetPotatoClient 仓库与同步状态")
    Spacer(Modifier.height(12.dp))
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 22.dp,
        insideMargin = PaddingValues(19.dp),
    ) {
        Column {
            DetailRow("客户端路径", client.path?.toString() ?: "-")
            DetailRow("分支", client.branch.ifBlank { "-" })
            DetailRow("本地提交", "${client.head.ifBlank { "-" }}  ${client.subject}")
            DetailRow("上游", client.upstream.ifBlank { "-" })
            DetailRow("同步状态", if (client.behind > 0) "落后 ${client.behind} 个提交" else "已与上游同步")
            DetailRow("本地改动", if (client.dirtyCount < 0) "未扫描工作区（避免阻塞）" else if (client.dirtyCount == 0) "无" else "${client.dirtyCount} 项")
            Spacer(Modifier.height(14.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(9.dp)) {
                Button(onClick = onRefresh) { Text("刷新") }
                Button(onClick = onCheck) { Text("检查更新") }
                Button(onClick = onUpdate, colors = ButtonDefaults.buttonColorsPrimary()) { Text("立即更新") }
                Button(onClick = onForce) { Text("强制同步") }
            }
        }
    }
    Spacer(Modifier.height(12.dp))
    Text(
        "更新前会备份 options.txt，无论 Git 是否修改该文件，更新后都会用备份覆盖恢复；PCL 配置会自动解锁并在完成后回锁。",
        style = MiuixTheme.textStyles.footnote1,
        color = MiuixTheme.colorScheme.onSurfaceVariantSummary,
    )
}

@Composable
private fun ManagerPage(manager: ManagerSnapshot, onCheck: () -> Unit) {
    SectionTitle("更新器", "Manager 自身 Release 更新")
    Spacer(Modifier.height(12.dp))
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 22.dp,
        insideMargin = PaddingValues(19.dp),
    ) {
        Column {
            DetailRow("当前版本", manager.version)
            DetailRow("云端版本", manager.latestTag.ifBlank { "尚未检查" })
            DetailRow("资产", manager.assetName.ifBlank { "-" })
            DetailRow("SHA-256", manager.sha256.ifBlank { "-" })
            if (manager.error.isNotBlank()) {
                DetailRow("错误", manager.error)
            }
            Spacer(Modifier.height(14.dp))
            Button(onClick = onCheck, colors = ButtonDefaults.buttonColorsPrimary()) { Text("检查 Manager 更新") }
        }
    }
}

@Composable
private fun ConfigPage(client: ClientSnapshot, onLock: () -> Unit, onUnlock: () -> Unit) {
    SectionTitle("PCL 配置", "更新期间自动解锁，完成后回锁")
    Spacer(Modifier.height(12.dp))
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 22.dp,
        insideMargin = PaddingValues(19.dp),
    ) {
        Column {
            DetailRow("配置文件", client.path?.resolve("PCL/config.v1.yml")?.toString() ?: "-")
            DetailRow("状态", if (client.pclReadOnly) "只读锁定" else "已解锁")
            DetailRow("PCL 存在", if (client.pclExists) "是" else "否")
            Spacer(Modifier.height(14.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(9.dp)) {
                Button(onClick = onUnlock) { Text("解锁配置") }
                Button(onClick = onLock) { Text("回锁配置") }
            }
        }
    }
}

@Composable
private fun PathsPage(client: ClientSnapshot, onSelect: () -> Unit, onReinstall: () -> Unit) {
    SectionTitle("路径与环境", "客户端、Git、Java 用户变量")
    Spacer(Modifier.height(12.dp))
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 22.dp,
        insideMargin = PaddingValues(19.dp),
    ) {
        Column {
            DetailRow("SweetPotatoClient_PATH", client.path?.toString() ?: "-")
            DetailRow("SweetPotatoClient_Git_PATH", client.path?.resolve("git")?.toString() ?: "-")
            DetailRow("SweetPotatoClient_Java_PATH", client.path?.resolve("jdk-25.0.5.0.3")?.toString() ?: "-")
            Spacer(Modifier.height(14.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(9.dp)) {
                Button(onClick = onSelect) { Text("选择已有客户端") }
                Button(onClick = onReinstall) { Text("重新安装") }
            }
        }
    }
}

@Composable
private fun InstallPage(
    path: String,
    onPath: (String) -> Unit,
    installing: Boolean,
    onBrowse: () -> Unit,
    onSelect: () -> Unit,
    onInstall: () -> Unit,
) {
    SectionTitle("安装 SweetPotatoClient", "没有找到客户端，请选择安装位置或已有客户端")
    Spacer(Modifier.height(12.dp))
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 22.dp,
        insideMargin = PaddingValues(19.dp),
    ) {
        Column {
            Text("安装位置", style = MiuixTheme.textStyles.footnote1, color = MiuixTheme.colorScheme.onSurfaceVariantSummary)
            Spacer(Modifier.height(7.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.weight(1f)) {
                    TextField(value = path, onValueChange = onPath, label = "例如 D:\\minecraft\\.minecraft\\versions")
                }
                Spacer(Modifier.width(8.dp))
                Button(onClick = onBrowse) { Text("浏览") }
            }
            Spacer(Modifier.height(10.dp))
            Text(
                "如果选择的目录本身不以 SweetPotatoClient 结尾，会自动创建 SweetPotatoClient 子目录。",
                style = MiuixTheme.textStyles.footnote1,
                color = MiuixTheme.colorScheme.onSurfaceVariantSummary,
            )
            Spacer(Modifier.height(16.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(9.dp)) {
                Button(onClick = onSelect) { Text("选择已有客户端") }
                Button(
                    onClick = onInstall,
                    enabled = !installing,
                    colors = ButtonDefaults.buttonColorsPrimary(),
                ) { Text(if (installing) "安装中..." else "开始安装") }
            }
        }
    }
}

@Composable
private fun LogPage(logs: List<String>) {
    SectionTitle("运行日志", "只读任务输出")
    Spacer(Modifier.height(12.dp))
    LogCard(logs.joinToString("\n").ifBlank { "等待操作..." }, Modifier.fillMaxWidth().heightIn(min = 300.dp, max = 520.dp))
}

@Composable
private fun LogStrip(logs: List<String>) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 18.dp,
        insideMargin = PaddingValues(14.dp),
        colors = CardDefaults.defaultColors(color = MiuixTheme.colorScheme.surfaceContainer),
    ) {
        Column {
            Text("最近日志", style = MiuixTheme.textStyles.footnote1, color = MiuixTheme.colorScheme.onSurfaceVariantSummary)
            Spacer(Modifier.height(5.dp))
            Text(
                logs.joinToString("\n").ifBlank { "等待操作..." },
                style = MiuixTheme.textStyles.footnote2,
                color = MiuixTheme.colorScheme.onSurfaceContainerVariant,
                maxLines = 10,
            )
        }
    }
}

@Composable
private fun LogCard(text: String, modifier: Modifier = Modifier) {
    Card(
        modifier = modifier,
        cornerRadius = 22.dp,
        insideMargin = PaddingValues(17.dp),
        colors = CardDefaults.defaultColors(color = MiuixTheme.colorScheme.surfaceContainer),
    ) {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            Text(text, style = MiuixTheme.textStyles.footnote2, color = MiuixTheme.colorScheme.onSurfaceContainerVariant)
        }
    }
}

@Composable
private fun SectionTitle(title: String, subtitle: String) {
    Text(title, style = MiuixTheme.textStyles.headline2, color = MiuixTheme.colorScheme.onBackground)
    Spacer(Modifier.height(3.dp))
    Text(subtitle, style = MiuixTheme.textStyles.footnote1, color = MiuixTheme.colorScheme.onSurfaceVariantSummary)
}

@Composable
private fun DetailRow(label: String, value: String) {
    Row(Modifier.fillMaxWidth().padding(vertical = 5.dp), verticalAlignment = Alignment.Top) {
        Text(
            label,
            style = MiuixTheme.textStyles.body2,
            color = MiuixTheme.colorScheme.onSurfaceVariantSummary,
            modifier = Modifier.width(170.dp),
        )
        Text(
            value,
            style = MiuixTheme.textStyles.body2,
            color = MiuixTheme.colorScheme.onSurface,
        )
    }
}

@Composable
private fun MetricCard(
    modifier: Modifier,
    title: String,
    value: String,
    sub: String,
    accent: Color,
    mark: String,
) {
    val colors = MiuixTheme.colorScheme
    Card(
        modifier = modifier.height(118.dp),
        cornerRadius = 21.dp,
        insideMargin = PaddingValues(15.dp),
        colors = CardDefaults.defaultColors(color = colors.surfaceContainer),
    ) {
        Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.SpaceBetween) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(
                    Modifier.size(32.dp).clip(RoundedCornerShape(9.dp)).background(accent.copy(alpha = 0.14f)),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(mark, color = accent, fontWeight = FontWeight.SemiBold, style = MiuixTheme.textStyles.title4)
                }
                Spacer(Modifier.weight(1f))
                Box(Modifier.size(6.dp).background(accent, CircleShape))
            }
            Column {
                Text(title, style = MiuixTheme.textStyles.footnote1, color = colors.onSurfaceVariantSummary)
                Text(value, style = MiuixTheme.textStyles.title3, color = colors.onSurfaceContainer)
                Text(sub, style = MiuixTheme.textStyles.footnote2, color = colors.onSurfaceVariantSummary, maxLines = 1)
            }
        }
    }
}

@Composable
private fun InfoCard(
    modifier: Modifier,
    title: String,
    lines: List<String>,
    action: @Composable () -> Unit,
) {
    Card(
        modifier = modifier,
        cornerRadius = 21.dp,
        insideMargin = PaddingValues(17.dp),
        colors = CardDefaults.defaultColors(color = MiuixTheme.colorScheme.surfaceContainer),
    ) {
        Column {
            Text(title, style = MiuixTheme.textStyles.title3, color = MiuixTheme.colorScheme.onSurfaceContainer)
            Spacer(Modifier.height(8.dp))
            lines.forEach {
                Text(it, style = MiuixTheme.textStyles.footnote1, color = MiuixTheme.colorScheme.onSurfaceVariantSummary, maxLines = 1)
                Spacer(Modifier.height(3.dp))
            }
            Spacer(Modifier.height(10.dp))
            action()
        }
    }
}

@Composable
private fun TaskProgress(progress: Int, phase: String) {
    val colors = MiuixTheme.colorScheme
    Card(
        modifier = Modifier.fillMaxWidth(),
        cornerRadius = 18.dp,
        insideMargin = PaddingValues(14.dp),
        colors = CardDefaults.defaultColors(color = colors.primaryContainer),
    ) {
        Column {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(phase, style = MiuixTheme.textStyles.body2, color = colors.onPrimaryContainer, modifier = Modifier.weight(1f))
                Text("$progress%", style = MiuixTheme.textStyles.footnote1, color = colors.onPrimaryContainer)
            }
            Spacer(Modifier.height(7.dp))
            LinearProgressIndicator(progress = progress / 100f)
        }
    }
}

@Composable
private fun PotatoMark(modifier: Modifier) {
    Canvas(modifier) {
        val w = size.width
        val h = size.height
        drawOval(Color(0xFF6FBF73), Offset(w * 0.54f, h * 0.01f), Size(w * 0.32f, h * 0.17f))
        drawOval(
            brush = Brush.linearGradient(
                listOf(Color(0xFFFFD166), Color(0xFFF59E42)),
                start = Offset(w * 0.2f, h * 0.2f),
                end = Offset(w * 0.8f, h * 0.9f),
            ),
            topLeft = Offset(w * 0.07f, h * 0.16f),
            size = Size(w * 0.86f, h * 0.74f),
        )
        drawCircle(Color(0xFF5A3A1A), w * 0.036f, Offset(w * 0.37f, h * 0.50f))
        drawCircle(Color(0xFF5A3A1A), w * 0.036f, Offset(w * 0.63f, h * 0.50f))
        drawArc(
            Color(0xFF5A3A1A), 20f, 140f, false,
            topLeft = Offset(w * 0.37f, h * 0.52f),
            size = Size(w * 0.26f, h * 0.18f),
            style = Stroke(width = w * 0.032f),
        )
    }
}

@Composable
private fun SteveFacePlaceholder(modifier: Modifier) {
    Canvas(modifier) {
        val cell = size.width / 8f
        val hair = Color(0xFF3B2A1E)
        val skin = Color(0xFFC79A6B)
        val eye = Color(0xFFF5F5F5)
        val mouth = Color(0xFF8B5A3C)
        val pixels = listOf(
            "HHHHHHHH", "HHHHHHHH", "SSSSSSSS", "SEESSEES",
            "SSSSSSSS", "SSSMMSSS", "SSSSSSSS", "SSSSSSSS",
        )
        pixels.forEachIndexed { y, row ->
            row.forEachIndexed { x, c ->
                val color = when (c) {
                    'H' -> hair
                    'S' -> skin
                    'E' -> eye
                    'M' -> mouth
                    else -> skin
                }
                drawRect(color, Offset(x * cell, y * cell), Size(cell, cell))
            }
        }
    }
}

private fun loadResourceAvatar(name: String): ImageBitmap? {
    val bytes = Thread.currentThread().contextClassLoader.getResourceAsStream(name)?.use { it.readBytes() }
        ?: return null
    return runCatching {
        org.jetbrains.skia.Image.makeFromEncoded(bytes).toComposeImageBitmap()
    }.getOrNull()
}

private fun chooseDirectory(title: String): Path? {
    return try {
        var result: Path? = null
        javax.swing.SwingUtilities.invokeAndWait {
            val chooser = JFileChooser().apply {
                dialogTitle = title
                fileSelectionMode = JFileChooser.DIRECTORIES_ONLY
                isAcceptAllFileFilterUsed = false
            }
            if (chooser.showOpenDialog(null) == JFileChooser.APPROVE_OPTION) {
                result = chooser.selectedFile?.toPath()
            }
        }
        result
    } catch (_: Exception) {
        null
    }
}
