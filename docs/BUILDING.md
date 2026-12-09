# 构建与打包说明

## 前置条件

| 工具 | 版本 | 用途 |
|---|---|---|
| .NET SDK | 8.0.400+ | 编译（`dotnet --version` 检查） |
| Inno Setup 6 | 6.3+（推荐 6.7.3） | 生成 .exe 安装器（`winget install JRSoftware.InnoSetup`） |
| PowerShell | 5.1+ / pwsh | 打包脚本 |

## 1. 编译主程序（自包含单文件）

```powershell
cd PSTModManagerWPF
dotnet publish PSTModManagerWPF.csproj -c Release -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:EnableCompressionInSingleFile=true `
  -o publish
```

产物：`publish\PSTModManagerWPF.exe`（约 69.5 MB，.NET 8 运行时已内嵌，目标机器零依赖）。

> 发布优化已固化在 csproj：`DebugType=none`（去 PDB）、`SatelliteResourceLanguages=zh-Hans;en`（裁语言包）、单文件压缩。WPF 不支持 IL 裁剪（`PublishTrimmed` 会报 NETSDK1168），勿开。

### 可选：依赖运行时的轻量版（约 4 MB）

```powershell
dotnet publish PSTModManagerWPF.csproj -c Release -r win-x64 `
  --self-contained false `
  -p:PublishSingleFile=true `
  -o publish_fd
# 目标机器必须先装 .NET Desktop Runtime 8：winget install Microsoft.DotNet.DesktopRuntime.8
```

## 2. 功能自检（发布后必跑）

```powershell
# 无界面跑全链路：识别→扫描→导入(zip/7z/rar)→部署→停用→启用→排序→冲突→卸载
.\publish\PSTModManagerWPF.exe --selftest
# exit=0 且输出里全 [OK] 即通过；报告同时写入 Data\selftest.log
```

## 3. 打纯净版 zip

```powershell
# 组装（只放：exe + bat + tools + docs + samples + mods 模板；不放 Data/mods 内容）
$stage = "D:\build\manager_clean_stage\PSTModManagerWPF"
New-Item -ItemType Directory -Force -Path $stage, "$stage\Data", "$stage\mods", "$stage\docs", "$stage\samples" | Out-Null
Copy-Item publish\PSTModManagerWPF.exe $stage
Copy-Item "启动 MOD 管理器.bat" $stage
Copy-Item tools $stage -Recurse
Copy-Item docs\制作*.md "$stage\docs"
Copy-Item samples\archives $stage\samples -Recurse

# 压缩 + 校验
Compress-Archive -Path $stage -DestinationPath GameManager_v1.0.2_clean.zip
Get-FileHash GameManager_v1.0.2_clean.zip -Algorithm SHA256
```

**纯净度验收**：解包清单里不得出现 `installed.ini`、`config.json`、`Log.txt`、`crash.log`、任何 `zzz_*_P.*` 容器、任何个人 mod 名。

## 4. 打 Inno Setup 安装器

```powershell
# 1) 组装 stage\（.iss 引用 stage\PSTModManagerWPF\...，内容同上）
# 2) 编译（ISCC 默认随 winget 安装在 %LOCALAPPDATA%\Programs\Inno Setup 6）
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\PSTModManager.iss
# 产物：installer\installer_out\PSTModManager_v1.0.2_setup.exe
Get-FileHash installer\installer_out\*.exe -Algorithm SHA256
```

`.iss` 要点：

- `PrivilegesRequired=lowest`：不需要管理员，默认装 `D:\PSTModManager`
- `Compression=lzma2/max`：安装器体积 ≈ zip
- 卸载时弹「是否保留用户数据」：保留 = 只删程序本体；全删 = 清 `mods\ Data\ MyBg\ backups\`
- 中文向导文案直接写在 `[Messages]` 覆写（官方简中 isl 需另装，默认 English 底）

## 5. 安装器静默测试

```powershell
# GUI 下点一遍最好；无桌面环境用静默：
.\PSTModManager_v1.0.2_setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
# 装到默认目录 D:\PSTModManager；exit=0 为成功
# /DIR 参数含空格必须整体引号：/DIR="C:\path with space"
```

## 6. GitHub 发布检查单

- [ ] `dotnet publish` 成功，`--selftest` 全 [OK]
- [ ] zip / 安装器 SHA256 已算并写进 Release 说明
- [ ] 两个产物搜不到任何个人 mod 关键词（`zzz_5`、mod 名、`installed.ini`…）
- [ ] README 图片路径 `docs/images/...` 全部存在
- [ ] `.gitignore` 生效：`git status` 里看不到 `Data/ mods/ bin/ obj/ publish/`
