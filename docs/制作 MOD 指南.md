# 制作 MOD 指南

> 面向《酒鬼女神的酒诡》+ PST Mod Manager (WPF)。
> 本文每一条结论都有命令和截图支撑，不是推测。照着做就能出可用的 mod。

---

## 0. 先记住这一条：容器名必须以 `_P` 结尾

这是整个流程里唯一一个「做错了就完全不生效、而且没有任何报错」的地方。

UE 只把文件名以 `_P` 结尾的容器识别为**补丁包（patch pak）**，才会用它去覆盖本体容器里的同名资产。
名字不带 `_P` 的容器照样会被挂载（`retoc verify` 通过、文件句柄 `LOCKED`），但它只是个「同级的普通包」，
不覆盖任何东西 —— 你会看到 mod「装上了、加载了、但画面完全没变」。

实测对照（同一个容器内容，只改文件名）：

| `~mods\` 里的容器名 | 游戏内表现 |
|---|---|
| `zzz_520_mod_9b39c5.utoc` | 菜单还是「新游戏」 |
| `000_520_test.utoc` | 菜单还是「新游戏」 |
| `zzz_520_test_P.utoc` | **菜单变成「红色字」** |
| `zzz_510_redbutton_P.utoc` | **按钮变成红色块** |

端到端（管理器 → 游戏）也验证过：

1. 管理器里选中「菜单文字变色测试」→ 点「部署」
2. `~mods\` 出现 `zzz_520_mod_9b39c5_P.{pak,ucas,utoc}`
3. 账本 `Data\installed.ini` 记录 `file002=zzz_520_mod_9b39c5_P.utoc`
4. 启动游戏 → 主菜单第一项显示「红色字」

截图：`docs\07-manager-deploy-verified.png`（游戏内）。

所以命名规则是：

```
zzz_<三位序号>_<ASCII 标识>_P.utoc / .ucas / .pak
```

- `zzz_` 前缀让容器排在 `PUKEY_GODDESS_SHOT_TRICK-Windows` 之后（顺序大的后加载）
- `_P` 后缀让它成为补丁包，能覆盖本体资产

`modwork.py pack` 和管理器（1.0.1 起）都会自动加 `_P`，不用手打。

---

## 1. 能改什么、不能改什么

### 能改

| 类型 | 做法 | 风险 |
|---|---|---|
| **贴图**（Texture2D） | 换像素，尺寸保持不变 | 安全，不需要重新 cook |
| **本地化文本** | 改 `DA_LocalizeTextData_*.uexp` 里的 UTF-16 串 | 安全 |
| **数据资产**（DataAsset / DataTable） | 改序列化字段值 | 安全（字段类型/长度要对） |
| 蓝图默认值 | 改 CDO 里的属性 | 中等，字段布局要完全对齐 |

### 不能改 / 改了没用

- **改贴图尺寸**：引擎按原尺寸读块数据，一定要保持 `SizeX × SizeY` 不变
- **加新资产**：本作没有 Editor 构建的 cook 流程，新增资产不会进 AssetRegistry，蓝图里引用不到
- **换压缩格式**：`PF_BC7` 的资产换成 DXT5 数据会让引擎按 BC7 解码，出来是花屏
- **改 `.uasset` 头部结构**：名字表/导入表偏移一变就整体失效

---

## 2. 工具链

```
D:\PST_MODKIT\
├── tools\
│   ├── retoc\retoc.exe          # IoStore 容器打包/解包（声明 UE5_7，对 5.8 往返可用）
│   └── directxtex\texconv.exe   # BC7/BC6H/BC4 编码（DirectCompute，走 GPU）
├── modkit\
│   ├── modwork.py               # 主流程：index/extract/png/put-png/put-text/pack/verify
│   ├── texttool.py              # 本地化文本表编辑器
│   ├── solid.py                 # 纯色探针（判断某贴图是否真的被用到）
│   ├── decode_tree.py           # 批量解码 + 极值报告
│   └── sendkey.ps1 / capwin.ps1 # 无桌面环境的按键注入 / 截图
├── mods\<mod名>\                # 工作目录（zen 源 + png + mod.json）
└── build\<mod名>\               # 打包产物
```

`modwork.py` 已经内置：
- 纹理块数据偏移的结构化推导（见 §5）
- DXT1/DXT5/BC3/BC5 走 Pillow，BC7/BC6H/BC4 走 texconv
- 中文 mod 名自动补哈希尾巴，避免容器名撞车

---

## 3. 五分钟做出第一个 mod（贴图替换）

以「把标题界面的按钮改成纯绿」为例，全流程 6 步。

### 3.1 找资产

```powershell
cd D:\PST_MODKIT\modkit
python modwork.py index title03
```

输出里能看到 `/Game/Bacchus/Art/UI/Common/Texture/title03_Button_Normal` 这类路径。
`index` 只吃名字片段，不吃整条路径。

### 3.2 抽出来

```powershell
python modwork.py extract 绿色按钮 --filter title03_Button
```

产物在 `mods\绿色按钮\zen\PUKEY_GODDESS_SHOT_TRICK\Content\Bacchus\Art\UI\Common\Texture\`。

> `--filter` 支持前缀匹配，`title03_Button` 会同时抽到 Normal / Hovered / Pressed 三个。

### 3.3 导出成 PNG

```powershell
python modwork.py png 绿色按钮 Bacchus/Art/UI/Common/Texture/title03_Button_Normal
python modwork.py png 绿色按钮 Bacchus/Art/UI/Common/Texture/title03_Button_Hovered
python modwork.py png 绿色按钮 Bacchus/Art/UI/Common/Texture/title03_Button_Pressed
```

工具会打印真实格式和尺寸，例如：

```
[png] PF_BC7 532x112 mips=1 块数据偏移=128
[png] PF_DXT5 532x108 mips=1 块数据偏移=126
```

**Hovered/Pressed 比 Normal 矮 4 像素**，这是原始素材就这样的，不是 bug。

### 3.4 改图

打开 `mods\绿色按钮\png\*.png`，随便改。**尺寸绝对不能变**。
想批量填纯色验证管道是否通：

```powershell
python solid.py 'D:\PST_MODKIT\mods\绿色按钮\png' green
```

### 3.5 写回去

```powershell
python modwork.py put-png 绿色按钮 Bacchus/Art/UI/Common/Texture/title03_Button_Normal `
       "D:\PST_MODKIT\mods\绿色按钮\png\solid_title03_Button_Normal.png"
```

（三个文件各跑一次。）

成功输出：

```
[put-png] 已原地替换 title03_Button_Normal_.uexp   PF_BC7 532x112  块数据@128  文件仍 59724 B
[put-png] 尺寸没变 → 引擎不需要重新 cook，直接 pack 就能用
```

### 3.6 打包 + 部署

```powershell
python modwork.py pack 绿色按钮 --order 530 --display '标题按钮绿'
```

产物：

```
zzz_530_绿色按钮_P.utoc   （实际是 zzz_530_mod_<hash>_P，中文名会补哈希）
zzz_530_绿色按钮_P.ucas
zzz_530_绿色按钮_P.pak
```

同时自动写进管理器 mod 库：`<游戏目录>\PSTModManagerWPF\mods\绿色按钮\`，
带 `modinfo.ini` 和 `screenshot.png`（如果 `mods\绿色按钮\` 下有的话）。

然后在管理器里选中它 → 点「部署」→ 启动游戏。

**手动部署**（不进管理器）：

```powershell
Copy-Item 'D:\PST_MODKIT\build\绿色按钮\*' `
  'D:\SteamLibrary\steamapps\common\PUKEY_GODDESS_SHOT_TRICK\PUKEY_GODDESS_SHOT_TRICK\Content\Paks\~mods\' -Force
```

---

## 4. 做文字 mod

本地化表是 `DA_LocalizeTextData_UI` / `_System`，格式是平铺的 FString 序列：

```
FString key       int32 正数（字节数含 \0）+ ANSI 文本
FString value[ja] int32 负数（-(字符数+1)）+ UTF-16LE + \0\0
FString value[en] ...
FString value[zh-hans] ...
```

### 4.1 抽表

```powershell
python modwork.py extract 文字mod --filter DA_LocalizeTextData_UI
```

### 4.2 找到要改的那句

```powershell
python texttool.py find "...\DA_LocalizeTextData_UI.uexp" 新游戏
```

```
@17266     '新游戏'
命中 1 条
```

### 4.3 改

```powershell
python texttool.py set "...\DA_LocalizeTextData_UI.uexp" 新游戏 红色字
```

```
  改 @17266: '新游戏' -> '红色字'（3 -> 3 字）
写入 ...：100,438 -> 100,438 B（+0）
```

改完长度可以不同，工具会同时修正长度前缀，后面字节整体平移。

### 4.4 打包

```powershell
python modwork.py pack 文字mod --order 520 --display '菜单文字替换'
```

验证过的效果见 `docs\05-mod-text-verified.png`（「新游戏」→「红色字」）。

---

## 5. 贴图偏移的正确算法（这一条最容易踩坑）

`.uexp` 里 Texture2D 的块数据偏移是：

```
块数据偏移 = "PF_" 字符串位置 + 名字长度 + 28
```

- `PF_` 串位置（绝大多数资产是 **93**）
- 它前面 16 字节是 `SizeX, SizeY`（`<ii`），再前 8 字节一个整数是 mip 数，再前 4 字节是名字长度
- 文件**尾部恒有 12 字节元数据**（末尾 4 字节是 `c1 83 2a 9e`）

所以 `len(d) - payload_len` 会比真值大 **12 字节**。用那个偏移写块数据，整块图会平移，
解出来是彩虹噪声，游戏里贴图不变 —— 这是早期所有「mod 装上但画面没变」的第二个原因（第一个是 §0 的 `_P`）。

已验证的偏移值：

| 资产 | 格式 | 尺寸 | 偏移 |
|---|---|---|---|
| `T_BOTTLE_*` | DXT5 | — | 129 |
| `Bacchus_GUI_16_*`（7 字符名） | BC7 | 748×172 | 128 |
| `title03_Button_Normal` | BC7 | 532×112 | 128 |
| `title03_Button_Hovered/Pressed` | DXT5 | 532×108 | 126 |

`modwork.py` 的 `tex_header()` 就是这么算的，不用自己动手。

---

## 6. `modinfo.ini` 格式

管理器识别一个 mod 目录里的 `modinfo.ini`：

```ini
name: 标题按钮绿
description: 把标题界面按钮换成纯绿
author: you
version: 1.0.0
order: 530
screenshot: screenshot.png
target: paks
```

| 键 | 说明 |
|---|---|
| `name` | 显示名，缺省用目录名 |
| `order` | 加载顺序 0–999，越大越后加载、越优先覆盖。默认 50 |
| `target` | `paks` → 部署到 `Content\Paks\~mods\`；`game` → 按原相对路径部署到游戏根 |
| `screenshot` | 预览图文件名，可选 |

`order` 的实际作用：文件名 `zzz_<order>_...`，UE 按文件名顺序挂载容器。
两个 mod 改同一个资产时，**order 大的赢**。

---

## 7. 部署 / 停用 / 卸载 的实际行为

管理器三个按钮对应的文件操作（`Core.cs`）：

| 操作 | 效果 |
|---|---|
| **部署** | 把 mod 库里的 `zzz_*_P.{utoc,ucas,pak}` 复制到 `Content\Paks\~mods\`，写进 `Data\installed.ini` 账本 |
| **停用** | 给 `~mods\` 里的文件加 `.off` 后缀（改名，不删除）→ 游戏启动时不加载 |
| **卸载** | 删除 `~mods\` 里登记的文件，清账本条目 |
| **改顺序** | 按新 order 重命名 `~mods\` 里的文件（`zzz_530_x_P.utoc` → `zzz_535_x_P.utoc`） |

账本是 `PSTModManagerWPF\Data\installed.ini`，格式和 Fluffy Manager 一样：

```ini
[按钮验证]
ModName=新游戏按钮纯绿
order=530
enabled=1
installtype=copy
target=paks
file000=zzz_530_mod_b38973_P.pak
```

账本丢了也能恢复：管理器会按 `zzz_<序号>_<key>_P.*` 正则从 `~mods\` 里反查。

---

## 8. 验证你的 mod

### 8.1 容器本身

```powershell
python modwork.py verify 绿色按钮
```

应当看到 `verified`，`retoc list` 输出里有你改的那几个资产。

### 8.2 内容真的改对了

```powershell
python -c "..."   # 或用 decode_tree.py
python modkit\decode_tree.py 'D:\PST_MODKIT\mods\绿色按钮\zen'
```

会打印每个贴图的格式、尺寸和 RGB 极值。纯绿的话应当是
`extrema=((0,0),(255,255),(0,0))`。

### 8.3 游戏内

改完部署、启动游戏看画面。文字 mod 的验证截图在
`docs\05-mod-text-verified.png`，贴图 mod 在 `docs\06-mod-texture-verified.png`。

> 无桌面环境下截图：`capwin.ps1 -ProcLike '*PUKEY*Shipping*' -Out out.png`
> 过开场：`sendkey.ps1 -ProcLike '*PUKEY*Shipping*' -Count 18 -Delay 1300`（约 18 次回车）

---

## 9. 已知限制

1. **`mips=1`** —— 本作 UI 贴图全是单 mip，改图时不用担心 mip 链不一致。
2. **BC7 需要 GPU** —— `texconv` 走 DirectCompute。没有可用显卡时会编码失败（报 `[fail] texconv 没有产出 DDS`）。纯 CPU 环境先改用 DXT5 资产练手。
3. **容器必须进 `~mods`** —— 放在 `Content\Paks` 根目录会崩游戏（实测 3 次 UECC crash dump）。
4. **`PUKEY_GODDESS_SHOT_TRICK-Windows.pak`** 那份 592MB 的 legacy pak 里只有 `.res/.png/.svg/.mp4` 等非 UE 资产，不要往里塞 `.uasset`。
5. **游戏开着时部署会失败** —— 引擎持有 `.ucas` 句柄，`File.Copy` 报 `being used by another process`。先关游戏再部署。
6. **Mod 之间改同一资产** —— 只有 order 最大的那个生效，管理器「冲突」页会标出来。

---

## 10. 完整命令速查

```powershell
cd D:\PST_MODKIT\modkit

# 找资产
python modwork.py index <关键字>

# 抽出
python modwork.py extract <mod名> --filter <资产名前缀>

# 看抽到了什么
python modwork.py files <mod名>

# 贴图 → PNG
python modwork.py png <mod名> <Content 下的相对路径>

# PNG → 贴图（尺寸必须一致）
python modwork.py put-png <mod名> <相对路径> <你的png>

# 文字替换
python texttool.py find <uexp 路径> <关键词>
python texttool.py set  <uexp 路径> <原文> <新文>

# 打包 + 入库
python modwork.py pack <mod名> --order 530 --display '显示名'

# 校验
python modwork.py verify <mod名>

# 清工作目录（产物不动）
python modwork.py clean <mod名>
```