# 当前状态与交接

> 功能版本：`v0.2.3-02202`  
> 代码基线：`main` @ `42ab257`，tag `v0.2.3-02202`  
> 整理时间：2026-12-09

## 1. 当前代码与产物

| 项目 | 状态 |
|---|---|
| 当前版本 | `v0.2.3-02202` |
| 分支 | `main` |
| 客户端安装/更新 | 内置 Git smart HTTP v2 fetch |
| 无 Git 可执行文件 | 是 |
| 无 `.git` 对象库 | 是 |
| 轻量元数据 | `.sweetpotato/manifest.json` + `.sweetpotato/trees/*.tree` |
| 应用目录 | 约 216.94 MB / 520 文件 |
| 安装包 | `神秘红薯管理器.exe`，约 60.78 MB |
| 安装包 SHA-256 | `8fe89d56de6a2c768731b044c7b21bf5c5dcfb0ad5af560ef8a978ac853f7b41` |
| 应用签名 | Valid |
| 安装包签名 | Valid |
| 证书 | `CN=LiSFeDCo_`，自签名，3 年 |
| 证书指纹 | `706452B75A6900C29DCB1422BF5373B86E846E04` |

> `.sweetpotato` 拼写以源码/实际目录为准；若此处笔误请以 `ManifestStore` 的 `.sweetpotato` 为准。

构建：

```powershell
.\build-installer.ps1
```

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

当前 Manager：

```text
SweetPotatoClient-Manager.exe
版本：v0.2.3-02202
签名：Valid
自包含 Windows App SDK：是
SharpZipLib：已随目录分发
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
.sweetpotato：不存在（真实客户端尚未执行 Git 快照更新）
PCL config.v1.yml：只读锁定
旧环境变量：空
真实客户端最新上游（2026-12-09）：ce095560b2916a0886198d17342ea24a41591ebd
真实客户端尚未执行更新
```

真实客户端第一次 Git 更新时会因为没有 manifest 回退完整 Git 快照，约 2.3 GB / 数分钟；之后才会有 `.sweetpotato` 并走增量。

## 4. 已验证事实

1. **Git protocol v2 发现/ls-refs**：Forgejo 返回 v2，main ref 可解析。
2. **完整 Git 浅 fetch**：约 172–202 秒，tracked tree 约 6030–6035 文件，工作区约 2.3 GB。
3. **增量 Git fetch**：
   - `8e87926b...` → `ce095560...`
   - pack 对象 22 个
   - fetch + checkout 约 2.5 秒
4. **工作区结果**：
   - 新 mod 写入
   - 旧 mod 删除
   - `options.txt` 保留
   - manifest / version.txt 更新
5. **无 `.git`**：由 `.sweetpotato` 清单和 tree 缓存支持。
6. **安装包**：当前用户安装、启动成功；包含 Windows App SDK 运行时与 SharpZipLib。
7. **配置回退 / 首次启动 / 版本恢复 / 通知**：前序版本已验证，当前代码保留。
8. **发布目录不含 Config**：`publish.ps1` 已排除开发机运行期 Config。

## 5. 未完成/待办

1. 真实客户端尚未执行 Git 更新；第一次会完整 2.3 GB。
2. `C:\Program Files\神秘红薯管理器` 旧安装仍需管理员运行新安装包覆盖。
3. Manager 自更新仍需要 Release 提供 WinUI 目录 zip。
4. `version.txt` 损坏时的**完整 Git 恢复**尚未对真实客户端端到端执行；完整 Git 安装流程已验证。
5. 自签名证书在其他玩家电脑默认不受信任。
6. tag `v0.2.3-02202` 已创建并指向 `42ab257`。
7. 文档中的版本/产物信息需要在最终提交后复核。

## 6. 文档位置

```text
docs/
├─ README.md
├─ technical.md
├─ changelog.md
├─ development-rules.md
├─ handoff.md
└─ old-version/
   ├─ README.md
   ├─ technical.md
   ├─ changelog.md
   └─ development-rules.md
```

## 7. 下次会话建议

1. 先看本文件确认版本/产物/未完成项。
2. 再读 `docs/technical.md` 的 Git 协议、pack 解析、增量更新章节。
3. 修改协议/缓存时遵守 `docs/development-rules.md` 的 Git 流式协议约定。
4. 不要重新引入 Git 可执行文件、`.git` 对象库、Java、Gradle、WebUI、自解压启动器。
5. 不要提交 `signing/*.pfx`、`password.txt`、`dist/`、安装包 exe。
