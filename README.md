# SweetPotatoClient-Manager

SweetPotatoClient 的 Windows 原生 Manager，WinUI 3 / C#/.NET。

**不使用 Git 可执行文件，不依赖 Java，不使用 WebUI、Gradle 或自解压启动器。**

## 项目位置

```text
D:\lsfdc\Projects\SweetPotatoClient-Manager
```

## 五个页面

| 页面 | 作用 |
|---|---|
| 首页 | 玩家、客户端、版本、更新状态等基本信息 |
| 启动 | 只启动配置目录中的 SweetPotatoClient，不扫描其他 Minecraft 实例 |
| 安装 | 安装 SweetPotatoClient 整合包，检查/更新当前客户端 |
| 工具 | 开发人员模式、PCL 配置、日志等占位工具 |
| 关于 | 版本、主/备仓库、贡献者、更新检查 |

启动页是 WinUI 重新设计，不复用 PCL-CE 的 Avalonia 顶栏；只复用 Minecraft 启动参数逻辑。

## 首次启动

检测不到 `config.yaml` 时弹窗询问：

- 玩家名
- 客户端目录
- **开发人员模式**复选框（写入配置）

配置写入：

```text
Config/config.yaml
```

安装到 `Program Files` 时回退：

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\Config\config.yaml
```

## 客户端识别

Manager 只识别：

```text
SweetPotatoClient.json
或 SweetPotatoClient.jar
```

标识文件所在的目录，不通过 `mods/`、`options.txt` 等特征猜测，也不会把 `versions/` 下的其他实例当成 SweetPotatoClient。

启动页只启动配置目录中的这一个客户端。

## Git 流式安装/更新

- 内置 Git smart HTTP v2 fetch，无 Git 可执行文件
- `.sweetpotato/manifest.json` + tree/commit 缓存
- thin-pack、pack SHA-1 校验、tree-only 基线
- 安装/更新仍会保护 `options.txt` 和 PCL 配置
- 下载/安装页负责客户端安装和更新

## 远程仓库与更新回退

主仓库：

```text
https://github.com/lsfdc233/SweetPotatoClient-Manager
```

备用：

```text
https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient-Updater
```

国内加速：

```text
https://gh-proxy.com/
```

Manager 检查更新顺序：

```text
GitHub 主仓库
→ GitHub 资产经 gh-proxy
→ Forgejo 备用仓库
```

任一源失败自动尝试下一个；贡献者从 GitHub 主仓库拉取。

当前 GH Release：

```text
v0.2.5-02500
```

包含版本化和自更新 zip。

## 构建

```powershell
.\build-installer.ps1
```

脚本自动：

1. 读取 `VERSION`
2. 同步 Inno `MyAppVersion`
3. 构建自包含程序目录
4. 签名 exe
5. 生成 Manager 自更新目录 zip
6. Inno Setup 7 编译
7. 签名安装包

输出示例：

```text
神秘红薯管理器 v0.2.5-02500.exe
```

安装包文件名由版本号动态生成。

## 文档

- [docs/README.md](docs/README.md)
- [docs/technical.md](docs/technical.md)
- [docs/changelog.md](docs/changelog.md)
- [docs/development-rules.md](docs/development-rules.md)
- [docs/handoff.md](docs/handoff.md)
- [docs/old-version/README.md](docs/old-version/README.md)

## 当前版本

```text
v0.2.5-02500
```
