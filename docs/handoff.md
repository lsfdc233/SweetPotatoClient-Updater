# 当前状态与交接

> 功能版本：`v0.2.4-02301`  
> 代码基线：`main` @ `90a11ff`，tag `v0.2.4-02301`  
> 整理时间：2026-12-10

## 1. 当前代码与产物

| 项目 | 状态 |
|---|---|
| 当前版本 | `v0.2.4-02301` |
| 分支 | `main` |
| 客户端安装/更新 | 内置 Git smart HTTP v2 fetch |
| 无 Git 可执行文件 | 是 |
| 无 `.git` 对象库 | 是 |
| 轻量元数据 | `.sweetpotato/manifest.json` + `trees` + `commits` |
| 应用目录 | 约 216.95 MB / 520 文件 |
| 安装包 | `神秘红薯管理器.exe`，约 60.78 MB |
| 安装包 SHA-256 | `5769be36fba7790fce610de090e27d8a93e1c306b26d03cca9ed0ecceae4ac17f` |
| 应用签名 | Valid |
| 安装包签名 | Valid |
| Manager 自更新 zip | `dist/SweetPotatoClient-Manager-v0.2.4-02301.zip`，约 87.65 MB |
| 自更新 zip SHA-256 | `db2fc32e0de0c4eee654ceba5acf6c767afcd562eb30ef5891cc3026503512a4` |
| 证书 | `CN=LiSFeDCo_`，自签名，3 年 |
| 证书指纹 | `706452B75A6900C29DCB1422BF5373B86E846E04` |

构建：

```powershell
.\build-installer.ps1
```

脚本现在会在签名应用后生成 Manager 自更新目录 zip，再编译安装包。

前置：

```text
Inno Setup 7: D:\lsfdc\IDE\Inno Setup 7\ISCC.exe
signtool: Windows SDK
Git 源码参考: D:\minecraft\.minecraft\versions\SweetPotatoClient\SweetPotatoClient-Manager\git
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

当前 Manager：`v0.2.4-02301`，签名 Valid，配置保留。

## 3. 当前客户端状态

```text
客户端根：D:\minecraft\.minecraft\versions\SweetPotatoClient
version.txt：8e87926b7ec304f952e717a7f355738cbe0d9fd9
.git：不存在
.sweetpotato：不存在（真实客户端尚未执行 Git 快照更新）
PCL config.v1.yml：只读锁定
旧环境变量：空
上游最新（2026-12-09）：ce095560b2916a0886198d17342ea24a41591ebd
```

真实客户端此前删除了 `git/` 目录，而旧 tree 仍跟踪其中文件；首次从 `8e87926` 更新时 thin 基对象无法从本地恢复，会回退完整 Git 快照（约 2.3 GB、数分钟）。完成后会恢复 tracked 文件并建立 `.sweetpotato`。

## 4. 已验证事实

1. Git protocol v2 发现/ls-refs/fetch。
2. 完整 Git 浅安装：约 172–202 秒，约 6030–6035 tracked 文件，约 2.3 GB。
3. 无 thin 增量：`8e87926 → ce095560` 22 个 pack 对象，约 2.5 秒。
4. tree-only 基线：`filter blob:none + deepen 1`，561 个对象（1 commit + 560 tree），约 0.4 秒。
5. pack SHA-1 trailer 校验：完整快照/基线测试通过。
6. thin-pack 请求与本地 manifest/tree/commit 基对象解析已实现；缺基对象回退完整快照。
7. 新 mod 写入、旧 mod 删除、`options.txt` 保留、manifest/version 更新。
8. 安装包当前用户安装、启动成功；包含 Windows App SDK 与 SharpZipLib。
9. Manager 自更新目录 zip 已生成（未上传 Release）。
10. 首次启动/版本恢复/通知流程前序版本已验证。

## 5. 未完成/待办

1. **Release 资产上传**：自更新 zip 已生成，但尚未上传到 Forgejo Release；Updater 页自动更新需要该资产。
2. **真实客户端尚未执行更新**：首次会回退完整快照。
3. `C:\Program Files\神秘红薯管理器` 旧安装需要管理员运行新安装包覆盖。
4. submodule/gitlink、Windows symlink 语义仍不实现。
5. 自签名证书在其他玩家电脑默认不受信任。
6. 只实现 fetch，push/merge/rebase/完整历史是明确非目标。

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

1. 读本文件确认版本/产物/未完成项。
2. 读 `docs/technical.md` 的 Git 协议、pack 校验、thin、tree-only 基线。
3. 遵守 `docs/development-rules.md` 的 Git 流式协议约定。
4. 不要提交 `signing/*.pfx`、`password.txt`、`dist/`、安装包 exe、自更新 zip。
5. 不要重新引入 Git 可执行文件、`.git` 对象库、Java、Gradle、WebUI、自解压启动器。
