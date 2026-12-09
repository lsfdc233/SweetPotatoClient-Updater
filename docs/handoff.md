# 当前状态与交接

> 这是给后续会话/接手者的**现场快照**，不是发布说明。  
> 功能基线：`v0.2.2-02202` / `main` @ `3387f3d`  
> 整理时间：2026-12-09

## 1. 当前代码与产物

| 项目 | 状态 |
|---|---|
| 当前版本 | `v0.2.2-02202` |
| 功能基线 commit | `3387f3d` |
| 分支 | `main`，已推送 |
| 文档提交 | `bc2ea01`（之后可能还有交接文档提交） |
| 应用目录 | `dist\SweetPotatoClient-Manager` |
| 应用大小 | 约 216.64 MB / 515 文件 |
| 安装包 | `神秘红薯管理器.exe` |
| 安装包大小 | 约 60.65 MB |
| 安装包 SHA-256 | `a69a94f2cf7cbdec500da3ef011d196a2f2d18e38cc88731c3fe6e3e3bba9377` |
| 应用签名 | Valid |
| 安装包签名 | Valid |
| 证书 | `CN=LiSFeDCo_`，自签名，3 年 |
| 证书指纹 | `706452B75A6900C29DCB1422BF5373B86E846E04` |

构建命令：

```powershell
.\build-installer.ps1
```

前置：

```text
Inno Setup 7: D:\lsfdc\IDE\Inno Setup 7\ISCC.exe
signtool: Windows SDK 10.0.26100+ / 10.0.28000+
```

## 2. 当前部署位置

便携版 Manager：

```text
D:\minecraft\.minecraft\versions\SweetPotatoClient\Manager
```

快捷方式：

```text
D:\minecraft\.minecraft\versions\SweetPotatoClient\SweetPotatoClient-Manager.lnk
```

当前 Manager：

```text
SweetPotatoClient-Manager.exe
版本：v0.2.2-02202
签名：Valid
自包含 Windows App SDK：是
```

便携版配置：

```text
D:\minecraft\.minecraft\versions\SweetPotatoClient\Manager\Config\config.yaml
```

已保留。

## 3. 当前客户端状态

```text
客户端根：D:\minecraft\.minecraft\versions\SweetPotatoClient
version.txt：8e87926b7ec304f952e717a7f355738cbe0d9fd9
.git：不存在
客户端 git/ 目录：已删除（历史操作）
PCL config.v1.yml：只读锁定
客户端版本：落后上游 2 个提交（未执行真实更新）
```

旧 `SweetPotatoClient_*` 用户环境变量为空：

```text
SweetPotatoClient_PATH=
SweetPotatoClient_Git_PATH=
SweetPotatoClient_Java_PATH=
SweetPotatoClient_PlayerName=
```

## 4. 本机验证过的事实

以下不是推断，是在本机实际执行过的：

1. **首次启动设置**  
   删除/缺少 `Config` 时，弹窗出现玩家名和客户端目录；截图保存在开发临时目录，未随仓库提交。

2. **版本缺失恢复提示**  
   用只有 `mods/`、`options.txt`、没有 `version.txt` 的临时客户端启动，正确出现“无法获取客户端版本”确认框。

3. **Windows 原生通知**  
   实际弹出“SweetPotatoClient Manager / Windows 原生通知测试”的 Windows Toast；截图有保存。  
   `manager.log` 有“Windows 原生通知已注册”。

4. **自包含安装包**  
   当前用户模式安装到 `%LOCALAPPDATA%\Programs\神秘红薯管理器`，安装后应用成功启动，目录内含 `Microsoft.WindowsAppRuntime.dll`。

5. **archive 安装**  
   空目录安装最新 archive 成功：约 6031 文件、2311 MB，`version.txt` 正确。

6. **增量更新**  
   临时客户端从 `8e87926` 更新到 `4b3a153`，raw 文件下载、删除旧文件、version.txt 写入、options 恢复均验证过。

7. **只读目录配置回退**  
   将程序目录 ACL 改为只读后启动，Config 成功写入：
   ```text
   %LOCALAPPDATA%\SweetPotatoClient-Manager\Config\config.yaml
   ```

## 5. 当前未完成/待办

1. **Program Files 实际覆盖安装未完成**  
   本机不是管理员，当前 `C:\Program Files\神秘红薯管理器` 仍是旧安装；需要管理员运行 `神秘红薯管理器.exe` 覆盖。

2. **Manager 自更新 Release 资产未准备**  
   `ReleaseService` 要求 WinUI 目录 zip；当前发布记录没有对应的 zip 资产。  
   在补上 Release zip 之前，Updater 页“下载并更新”不可用。

3. **完整 2 GB 恢复流程没有再次端到端执行**  
   archive 安装本身验证过；恢复提示、备份/恢复逻辑已测试，但“直接对真实客户端执行完整恢复”未做。

4. **自签名证书不是公共信任证书**  
   其他玩家电脑默认可能显示未知发布者，SmartScreen 可能拦截。用户明确接受。

5. **Tag 历史已修正**  
   当前 tag：
   ```text
   v0.2.0-02001 -> 79eebfb
   v0.2.0-02002 -> d0e1878
   v0.2.1-02107 -> 959fdb1
   v0.2.2-02201 -> 4439b35
   v0.2.2-02202 -> 3387f3d
   ```
   `94fac7e` / `01d5e29` 当前没有 release tag。

6. **旧版 02201 安装包仍依赖 Windows App Runtime**  
   必须使用 02202 安装包；旧包不能作为“修复运行时”发布。

## 6. 文档位置

```text
docs/
├─ README.md                  文档索引
├─ technical.md               当前技术文档
├─ changelog.md               当前更新日志
├─ development-rules.md       当前开发规则
├─ handoff.md                 本文件
└─ old-version/               ≤ v0.0.7-00731 旧更新器文档
   ├─ README.md
   ├─ technical.md
   ├─ changelog.md
   └─ development-rules.md
```

## 7. 下次会话建议阅读顺序

1. `docs/handoff.md`（本文件，确认现状）
2. `docs/development-rules.md`（当前规则）
3. `docs/technical.md`（源码/流程）
4. `docs/changelog.md`（版本边界与 tag 修正）
5. `docs/old-version/README.md`（只在需要历史实现时）

## 8. 不要在后续会话重复做的事

- 不要把 `WindowsAppSDKSelfContained` 改回 `false`，除非同时捆绑 Windows App Runtime 安装器。
- 不要重新引入 Git/Java/Gradle/WebUI/自解压。
- 不要把 Config 写回安装目录后不处理 `Program Files` 权限。
- 不要删除/覆盖当前 `signing/` 下的 PFX 和密码文件。
- 不要无条件 force-move 已发布 tag；如需调整，先记录映射。
- 不要提交 `signing/*.pfx`、`signing/password.txt`、`dist/`、安装包 exe。
