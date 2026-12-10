# 当前状态与交接

> 功能版本：`v0.2.5-02500`  
> 代码基线：`main` @ `6e416f6`，tag `v0.2.5-02500`  
> 项目路径：`D:\lsfdc\Projects\SweetPotatoClient-Manager`  
> 整理时间：2026-12-10

## 1. 当前代码与产物

| 项目 | 状态 |
|---|---|
| 当前版本 | `v0.2.5-02500` |
| 分支 | `main` |
| UI | 五页：首页 / 启动 / 安装 / 工具 / 关于 |
| 客户端启动 | 仅配置目录中的 SweetPotatoClient |
| 客户端识别 | `SweetPotatoClient.json` / `SweetPotatoClient.jar` 标识文件 |
| 安装/更新 | 内置 Git smart HTTP v2 fetch |
| 开发人员模式 | 首次启动复选框，写入 config.yaml |
| 应用目录 | 约 217.04 MB / 523 文件 |
| 安装包 | `神秘红薯管理器 v0.2.5-02500.exe`，约 60.81 MB |
| 安装包 SHA-256 | `01bf7e0072cf476ecaa7896d7c9495742aab61b926286f71ece13de748f043c5` |
| 应用签名 | Valid |
| 安装包签名 | Valid |
| Manager 自更新 zip | `dist/SweetPotatoClient-Manager-v0.2.5-02500.zip`，约 87.69 MB |
| 自更新 zip SHA-256 | `5c586fdafb1e368263c351f4a072677737202b8424fbdf54213b974e58f76274` |
| 主仓库 | `https://github.com/lsfdc233/SweetPotatoClient-Manager` |
| 备用仓库 | `https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient-Updater` |
| 国内加速 | `https://gh-proxy.com/` |
| GitHub Release | `v0.2.5-02500`，含安装包/zip/sha256 |
| Forgejo Release | `v0.2.5-02500`，含安装包/zip |

> GitHub 原仓库若曾是 SHA-256 对象格式，无法接收本地 SHA-1 历史；已将空仓库改名为 `SweetPotatoClient-Manager-sha256-archive`，新建 SHA-1 主仓库并推送 main/tags。

构建：

```powershell
.\build-installer.ps1
```

## 2. 当前部署位置

当前便携 Manager 已部署 `0.2.5`：

```text
D:\minecraft\.minecraft\versions\SweetPotatoClient\Manager
```

并保留：

```text
Manager\Config\config.yaml
```

快捷方式：

```text
D:\minecraft\.minecraft\versions\SweetPotatoClient\SweetPotatoClient-Manager.lnk
```

## 3. 当前客户端状态

```text
客户端根：D:\minecraft\.minecraft\versions\SweetPotatoClient
version.txt：ce095560b2916a0886198d17342ea24a41591ebd
标识：SweetPotatoClient.json / SweetPotatoClient.jar
.git：不存在
.sweetpotato：不存在（真实客户端尚未执行 Git 快照更新）
PCL config.v1.yml：当前状态需在工具页确认
```

**不要自动启动该客户端**：启动真实客户端会造成卡顿。启动页只在用户显式点击时启动；测试时禁止点击“启动游戏”。

Manager 不再识别 `versions/` 中的其他实例，启动页也只显示当前配置的 SweetPotatoClient。

## 4. 已验证事实

1. 五页侧栏、首页、启动页、安装页、工具页、关于页均可编译/显示。
2. 启动页只显示 SweetPotatoClient，不再列其他 versions。
3. 启动参数解析能进入 Minecraft/NeoForge 启动流程（测试时曾启动，按要求已停止，不再自动启动）。
4. 首次启动设置含开发人员模式复选框，写入 config.yaml。
5. GitHub main/tags 已推送；GitHub Release v0.2.5-02500 已上传 4 个资产。
6. Forgejo Release v0.2.5-02500 已上传安装包/zip。
7. 安装包文件名动态生成并在本机安装测试通过。
8. Git 流式安装/更新、thin/校验/tree-only 基线为上一版本已验证，当前保留。

## 5. 未完成/待办

1. `C:\Program Files\神秘红薯管理器` 旧安装需要管理员运行新版本化安装包覆盖。
2. 真实客户端尚未执行 Git `.sweetpotato` 更新；首次可能回退完整快照。
3. GitHub 空 SHA-256 归档仓库 `SweetPotatoClient-Manager-sha256-archive` 未删除（token 缺 delete_repo 权限）。
4. 启动页未实现 Microsoft/第三方登录、PCL 高级资源管理；当前离线玩家启动。
5. 自签名证书其他电脑默认不受信任。
6. 只实现 fetch；push/merge/rebase/完整历史是明确非目标。

## 6. 文档位置

```text
docs/
├─ README.md
├─ technical.md
├─ changelog.md
├─ development-rules.md
├─ handoff.md
└─ old-version/
```

## 7. 下次会话建议

1. 读本文件确认部署/仓库状态。
2. 读 `docs/technical.md` 的 UI、启动器、客户端识别、远程源章节。
3. 遵守 `docs/development-rules.md` 的五页 UI/标识文件/双仓库规则。
4. **不要自动启动 SweetPotatoClient**。
5. 不要提交 `signing/`、`dist/`、版本化安装包、`PCL-CE/`、`git/`。
