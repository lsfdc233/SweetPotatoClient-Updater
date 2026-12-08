# SweetPotatoClient-Manager

SweetPotatoClient 的 Windows 原生 Manager，WinUI 3 / C#/.NET。

**不使用 Git，不依赖 Java，不再有 WebUI、Gradle 或自解压启动器。**

## 运行要求

- Windows 10 1809+，x64
- [Windows App Runtime 1.8 x64](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads)
- .NET 已自包含，无需安装 .NET

## 配置位置

优先使用程序目录：

```text
Config/config.yaml
```

如果程序安装在 `C:\Program Files\...` 等不可写目录，自动回退到：

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\Config\config.yaml
```

因此安装版可以正常保存玩家名，路径页面也不会因为 `Program Files` 权限失败。

示例：

```yaml
playerName: LiSFeDCo_
clientPath: D:\minecraft\.minecraft\versions\SweetPotatoClient
repository: https://git.lsfstudio.top:21619/api/v1/repos/LiSFeDCo/SweetPotatoClient
branch: main
```

## 客户端安装与更新

安装：

1. 请求仓库 API 获取最新提交哈希
2. 下载 archive zip
3. 解压到客户端目录
4. 写入 `version.txt`
5. 保存客户端路径到配置

更新：

1. 比较本地/远程哈希
2. compare API 获取落后提交和文件变更
3. 深色可滚动弹窗展示提交标题、消息、文件变更
4. 确认后下载 raw 文件、删除旧文件、写入新哈希
5. `options.txt` 备份/恢复，PCL 解锁/回锁

## 已移除 Git

- 客户端 `.git` 已删除
- `version.txt` 记录提交哈希
- 不再使用 Git/Java 环境变量
- 旧 Git 客户端会先读取 HEAD 哈希、写入 version.txt，再删除 `.git` 和环境变量

## 构建安装包

前置：

- Inno Setup 7：`D:\lsfdc\IDE\Inno Setup 7\ISCC.exe`
- Windows SDK signtool
- 本项目 `signing\create-cert.ps1` 生成的自签名 PFX（首次构建会自动生成）

```powershell
.\build-installer.ps1
```

输出：

```text
神秘红薯管理器.exe
```

安装目录：

```text
C:\Program Files\神秘红薯管理器
```

### 图标

- 应用/安装包图标：`icon.ico`
- Inno Setup 7 使用同一个图标

### 签名

- 自签名代码签名证书：`CN=LiSFeDCo_`
- 有效期：3 年
- 签名对象：应用 exe、安装包
- 时间戳：DigiCert
- PFX 和密码保存在 `signing/`，已被 `.gitignore` 排除

注意：这是**自签名证书**。本机已加入信任，但其他玩家的 Windows 默认仍会显示未知发布者；如果以后要消除 SmartScreen，需要购买 CA 代码签名证书。

## Inno Setup 文件清单

`[Files]` 已经改为目录通配：

```iss
Source: "...\dist\SweetPotatoClient-Manager\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
```

后续新增页面、DLL、子目录会自动打进安装包，不需要再手工追加几百行。

## 当前版本

```text
v0.2.0-03003
```

- 启动默认页：总览
- 更新弹窗：深色块、自动换行、垂直滚动
- 安装包：`神秘红薯管理器.exe`
- 安装版配置：自动回退到 `%LOCALAPPDATA%`
