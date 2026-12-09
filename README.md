# 酒鬼女神的酒诡 · MOD 管理器（PST Mod Manager）

<p align="center">
  <img src="docs/images/main.png" alt="主界面" width="900"/>
</p>

**PST Mod Manager** 是一个为 Unreal Engine 5.8 IoStore 游戏《酒鬼女神的酒诡》（PUKEY GODDESS SHOT TRICK）定制的 Windows 桌面 MOD 管理器。WPF + .NET 8 单文件发布，零依赖开箱即用。

> 核心能力：识别本作唯一可用的 mod 载体（IoStore `_P` 补丁容器），一键部署 / 停用 / 启用 / 排序 / 冲突检测 / 卸载，全程写入账本可恢复。

---

## ✨ 功能特性

- **自动定位游戏**：从管理器所在目录向上查找 + Steam 库扫描双通道，游戏目录改名/搬家也能识别
- **mod 库管理**：扫描 mod 目录、读取 `modinfo.ini`、显示加载顺序 / 文件数 / 部署状态
- **一键部署**：容器三件套（`.utoc/.ucas/.pak`）自动按 `zzz_<order>_<key>_P` 规范重命名后复制进 `~mods`
- **启用 / 停用**：停用即加 `.off` 后缀（改名不删除），游戏启动时不再加载
- **顺序调整**：改 order 号自动重命名部署文件，order 大的覆盖优先
- **冲突检测**：同内容容器被多个 mod 覆盖时标出冲突链
- **压缩包导入**：zip / 7z / rar 直接拖入或导入（内置 SharpCompress）
- **备份还原**：原版容器基线 SHA256 记录，一键还原
- **自定义背景**：把图片丢进 `MyBg\` 目录点刷新即生效
- **无界面自检**：`--selftest` 跑全链路回归（识别→导入→部署→启停→排序→冲突→卸载）

## 📦 安装

### 方式一：exe 安装器（推荐）

1. 下载 `PSTModManager_v1.0.2_setup.exe`（见 Release 页）
2. 双击运行，选择安装目录（默认 `D:\PSTModManager`，贴着 Steam 库）
3. 勾选「创建桌面快捷方式」→ 安装 → 完成

卸载时程序会询问**是否保留用户数据**（mod 库 / 配置 / 自定义背景），选「是」只删程序本体。

### 方式二：绿色压缩包

1. 下载 `GameManager_v1.0.2_clean.zip`
2. 校验 SHA256（见 Release 说明）
3. 解压到任意目录（建议游戏目录旁边），运行 `PSTModManagerWPF.exe` 或 `启动 MOD 管理器.bat`

> 压缩包与安装器均为**纯净版**：不含任何 mod、用户配置、下载缓存。

### 系统要求

| 项 | 要求 |
|---|---|
| 系统 | Windows 10（1903+）/ Windows 11 |
| 运行时 | 无需安装（.NET 8 已内嵌进 exe） |
| 磁盘 | 约 80 MB |

## 📖 使用教程

1. **装好游戏**：Steam 正常安装《酒鬼女神的酒诡》
2. **放好管理器**：解压/安装到游戏目录旁（默认能自动识别；识别失败会弹目录选择器）
3. **导入 mod**：点「+ 安装 mod」选压缩包，或把 mod 文件夹直接放进 `mods\` 目录
4. **部署**：列表里选中 mod → 点「部署」→ 容器进 `Content\Paks\~mods\`
5. **启动游戏**：点左下「启动游戏」（走 `steam://rungameid/4150720`，不绕 Steam 校验）
6. **换 mod**：停用 = 点「停用」（文件加 `.off` 后缀）；卸载 = 点「卸载」（从 `~mods` 删除）

<p align="center">
  <img src="docs/images/mod-card.png" alt="mod 卡片与选中指示" width="480"/>
</p>

## 🧩 mod 管理说明

### mod 目录结构

```
mods\
└─ 我的mod\
   ├─ modinfo.ini          ← 必需，见下
   ├─ screenshot.png       ← 可选，管理器预览图
   └─ zzz_300_xxx_P.utoc / .ucas / .pak   ← IoStore 容器三件套
```

### modinfo.ini

```ini
name: 我的mod
description: 一句话说明这个 mod 改了什么
author: 你的名字
version: 1.0.0
order: 300        ; 加载顺序 0–999，越大越后加载、覆盖优先级越高
target: paks      ; paks = 部署到 ~mods；game = 按原相对路径部署到游戏根
```

### 命名规范（重要）

- 容器文件名**必须以 `_P` 结尾**（UE 只认 `_P` 后缀为补丁包，否则挂载了也不覆盖任何东西）
- `部署` 时管理器自动按 `zzz_<order>_<key>_P` 规范重命名，不用手打
- 手动打包请用 `modwork.py`（见 `docs/制作 MOD 指南.md`）

### 数据文件

| 文件 | 作用 |
|---|---|
| `Data\installed.ini` | 部署账本（与 Fluffy Manager 格式兼容，丢了会按文件名反查恢复） |
| `Data\config.json` | 窗口尺寸、游戏路径等用户配置 |
| `Data\Log.txt` | 操作日志 |
| `backups\` | 原版容器备份 |
| `MyBg\` | 自定义背景图（放图即生效） |

## ❓ FAQ

**Q：mod 装上了但游戏里没变化？**
A：99% 是容器名没带 `_P` 后缀。UE 只把 `_P` 结尾的容器当补丁包。用管理器部署会自动补，手动放文件就要自己检查。

**Q：部署时提示「文件被占用」？**
A：游戏开着呢。先关游戏再部署（引擎持有 `.ucas` 句柄）。

**Q：管理器放哪个目录都行吗？**
A：推荐放在游戏根目录旁边（能向上查找自动识别）。放别处首次启动会弹目录选择器。

**Q：支持其它 UE5 游戏吗？**
A：管理器逻辑通用（IoStore + `~mods` 规范），但路径识别特征是按本作定制的，其它游戏要改 `GamePaths` 的特征文件列表。

**Q：Steam 更新会删我的 mod 吗？**
A：不会。`~mods\` 不属于任何 depot 清单，Steam 更新/验证完整性都不动它。但游戏更新后旧 mod 可能需要按新资源重新打包。

**Q：影片（mp4）mod 怎么做？**
A：见 `docs/制作影片 MOD 指南.md`——本作 mp4 在 pak 里，直接放同名 loose file 无效，要走 FileMediaSource 路径重定向（指南里有实测流程）。

**Q：杀毒软件报毒？**
A：自包含单文件 exe（含内嵌运行时）容易被误报。可加白名单，或自行从源码构建（见下）。

## 🛠️ 从源码构建

```powershell
# 需求：.NET 8 SDK（8.0.400+）
cd PSTModManagerWPF
dotnet publish PSTModManagerWPF.csproj -c Release -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:EnableCompressionInSingleFile=true `
  -o publish
# 产物：publish\PSTModManagerWPF.exe（约 69 MB，零依赖）
```

完整构建/打包说明见 [docs/BUILDING.md](docs/BUILDING.md)。

## 📁 仓库结构

```
PSTModManagerWPF/
├─ PSTModManagerWPF.csproj   # 项目文件（发布优化已内置）
├─ app.manifest              # DPI/UTF-8/长路径/OS 声明
├─ App.xaml(.cs)             # 启动入口 + --selftest 分发 + 崩溃日志
├─ MainWindow.xaml(.cs)      # 主窗口（无边框自绘 + Win11 圆角）
├─ Core/Core.cs              # ModStore/GamePaths/Archive 全部核心逻辑
├── ViewModel/               # 列表 VM
├── Styles/Gothic.xaml       # 哥特主题样式字典（含全部图片资源键）
├── Assets/                  # UI 素材（编译进 exe）
├── SelfTest.cs              # 无界面全链路自检
├── docs/                    # 文档与截图
│   ├─ 制作 MOD 指南.md
│   ├─ 制作影片 MOD 指南.md
│   ├─ 兼容性测试清单.md
│   ├─ BUILDING.md           # 构建/打包说明
│   └─ images/               # README 截图
└── tools/                   # retoc / repak（运行时调用，随发布包分发）

# 打包用（可在仓库根或任意位置）
installer/PSTModManager.iss      # Inno Setup 安装器脚本
```

## 📄 许可证

本项目以 [MIT License](LICENSE) 开源。

随仓库分发的第三方组件：
- [retoc](https://github.com/trumank/retoc) / [repak](https://github.com/trumank/repak)（MIT）— IoStore/pak 读写工具，运行时由管理器调用
- [SharpCompress](https://github.com/adamhathcock/sharpcompress)（MIT）— 压缩包解析
- 游戏原版美术素材（`Assets\`）版权归原游戏所有，仅用于本管理器 UI 美化演示

## 📝 更新日志

### v1.0.2（2026-12-09）

- **体积**：发布配置固化（去 PDB、单文件压缩 143MB→69.5MB、卫星语言裁剪）
- **Win 适配**：app.manifest 加 `activeCodePage=UTF-8` + Win8.1 声明；Win11 原生圆角窗口（Win10 静默降级直角）
- **交付形态**：新增 Inno Setup 安装器（含卸载保留用户数据询问）、纯净版 zip
- 文档：新增兼容性测试清单、制作影片 MOD 指南

### v1.0.1（2026-12-09）

- 全幅自定义背景（中列+右列）、侧栏随机立绘 A/B、花体启动按钮、撕纸卡片、CHEERS 选中指示
- 修复：滤镜层序、CHEERS 附着选中卡、立绘居中放大

### v1.0.0（2026-12-09）

- 首版：游戏识别、mod 库、部署/启停/排序/冲突/卸载、压缩包导入、备份还原、--selftest
