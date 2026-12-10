# PstModSdk API 规范 v1.0

> 面向 mod 开发者。**所有接口只接受逻辑资源名**（`/Game/...`、`/Engine/...`、`mod:/<modId>/...`），
> 真实文件路径、容器格式、字节偏移全部由 SDK 封装——你的代码里不应该出现它们。

---

## 0. 五分钟上手

```csharp
using PstModSdk;

// ① 初始化（管理器会替你做；独立工具需要手动）
PstSdk.Initialize(gameRoot, modLibDir);

// ② 以你的 mod 身份进入
var mod = PstSdk.InitializeForMod("我的mod");

// ③ 读资产（只给逻辑名）
var info = mod.Assets.GetTextureInfo("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura");
Console.WriteLine($"{info.Format} {info.SizeX}x{info.SizeY}");

// ④ 登记覆盖 + 改 + 写回 + 打包
mod.StageTextureOverride("/Game/Bacchus/.../T_BOTTLE_Aura");
var blocks = mod.Assets.GetTextureBlocks("/Game/Bacchus/.../T_BOTTLE_Aura");
// ...改块...
mod.Assets.WriteTextureBlocks("/Game/Bacchus/.../T_BOTTLE_Aura", newBlocks);
var utoc = mod.Pack(order: 360);
```

---

## 1. 逻辑资源名规范

| 形式 | 含义 | 示例 |
|---|---|---|
| `/Game/<项目>/<路径>` | 游戏 cook 资产 | `/Game/Bacchus/Movie/Logo/T_PRERENDER_OP_SC` |
| `/Engine/<路径>` | 引擎资产 | `/Engine/EngineMaterials/DefaultTextMaterialOpaque` |
| `mod:/<modId>/<相对路径>` | mod 自带资源（mod 目录内） | `mod:/我的mod/textures/bottle.png` |

非法名（SDK 直接拒绝，错误码 1004）：含 `\`、`..`、连续 `/`、不以三者之一开头。
资产不带扩展名（`T_BOTTLE_Aura` 而非 `T_BOTTLE_Aura.uexp`）。

---

## 2. 核心接口

### 2.1 PstSdk（静态入口）

| 成员 | 签名 | 说明 |
|---|---|---|
| `Initialize` | `void Initialize(string gameRoot, string modLibDir, string? toolDir = null)` | 初始化运行时。gameRoot 识别失败抛 3001 |
| `InitializeForMod` | `ModContext InitializeForMod(string modId)` | 以 mod 身份进入（写路径/打包需要） |
| `Assets` | `AssetApi Assets` | 全局资产 API |
| `Refresh` | `void Refresh()` | 部署/卸载后重解析覆盖关系 |
| `Version` | `const string "1.0"` | SDK 兼容层版本 |
| `ToolDir` | `string ToolDir` | 诊断：外部工具目录 |
| `Warnings` | `IReadOnlyList<string>` | 诊断：运行期警告 |

### 2.2 AssetApi —— load / get / query / subscribe / release

#### load

```csharp
AssetHandle Load(string logicalName);                    // 同步（带缓存）
Task<AssetHandle> LoadAsync(string s, CancellationToken ct = default);
```
回退序：**mod 覆盖层 → mod 内资源 → 原版容器**。全未命中抛 `1001 AssetNotFound`（资源名在异常里）。

#### get（类型化便捷视图）

| 方法 | 返回 | 失败行为 |
|---|---|---|
| `GetTextureInfo(string)` | `TexInfo{Format,SizeX,SizeY,Mips,DataOffset,PayloadLength}` | 解析不出 → `1002 AssetCorrupted` |
| `GetTextureBlocks(string)` | `byte[]`（裸 DXT/BC 块） | 同上 |
| `QueryText(string, string keyword)` | `List<(int Offset, string Value)>` | 空列表（合法） |
| `GetMediaTarget(string)` | `string`（mp4 相对路径） | 结构不符 → `1002` |
| `GetDataRaw(string)` | `byte[]`（uexp 原文，DataAsset 兜底） | — |
| `handle.As<T>()` | `byte[]`/`string`/`TexInfo` | `HandleReleased` 若已释放 |

#### query

```csharp
List<string> Query(string nameSubstring, int limit = 80);           // 资产索引搜索
(string? WinnerMod, AssetLayer Layer) QueryProvider(string name);   // 谁在提供这个资产
ModLoader.LoadPlan QueryPlan();                                     // 完整加载计划（调试）
```

#### subscribe（变更通知）

```csharp
IDisposable Subscribe(string logicalName, Action<AssetChangedEventArgs> onChange);
// AssetChangedEventArgs { LogicalName, ChangedByMod, NewLayer }
// 触发时机：InvalidateAll（部署/卸载后）、WriteTextureBlocks 成功后
```

#### release

```csharp
void Release(AssetHandle h);      // 句柄作废；缓存保留
void InvalidateAll(string? by = null);  // 清缓存 + 通知全部订阅者
```
已释放句柄再访问 → `5002 HandleReleased`。

### 2.3 写路径（mod 开发者的「改资产」）

```csharp
TextureCodec.TexInfo StageTextureOverride(string logicalName);
// 把原版资产抽进本 mod 的 zen\ 工作区（首次），并登记覆盖关系。幂等。

void WriteTextureBlocks(string logicalName, byte[] newBlocks);
// 等长写回（长度不符 → 1004）。只能写「已被某 mod 覆盖」的资产——
// 原版资产先 StageTextureOverride。写完自动失效缓存并通知订阅者。
```

### 2.4 ModContext —— 打包

```csharp
string Pack(int order = 300, string display = "");
// zen\ → zzz_<order>_<slug>_P.{utoc,ucas,pak}，返回 utoc 路径。
// slug 由 modId 转 ASCII（中文自动补 MD5 尾）。
// 没有.modinfo.ini 时自动写一份（api: 1.0）。
```

---

## 3. 模组清单（modinfo.ini v2）

```ini
name: 我的mod                ; 显示名（缺省 = 目录名）
description: 一句话说明
author: you
version: 1.2.0               ; semver
order: 300                   ; 部署顺序 0–999，覆盖裁决用
target: paks                 ; paks | game
screenshot: screenshot.png
api: 1.0                     ; 需要的 SDK 版本
depends: A>=1.0.0;B          ; 分号分隔；>= 最小版本约束
provides: my-textures        ; 可选覆盖命名空间
overrides: /Game/X/Y;T_Z     ; 显式覆盖声明（分号分隔）
```

旧版兼容：只有 `mod.json`（version/name/description/loadOrder）的 mod 照常识别，新字段按缺省。

---

## 4. 错误码

| 码 | 常量 | 场景 |
|---|---|---|
| 0 | Ok | 成功 |
| 1001 | AssetNotFound | 三层回退未命中；资源名在异常 `.Resource` |
| 1002 | AssetCorrupted | 尾魔数坏 / 头解析失败 / FString 长度非法 |
| 1003 | FormatUnsupported | texconv 不认识目标格式 |
| 1004 | InvalidArgument | 逻辑名非法 / 块数据长度不符 / 等长约束破坏 |
| 2001 | ManifestInvalid | modinfo.ini / mod.json 解析失败 |
| 2002 | DependencyMissing | 依赖不存在（警告级，不阻断） |
| 2003 | DependencyVersionMismatch | 版本不满足（警告级） |
| 2004 | DependencyCycle | 依赖环（兜底按 order 排序） |
| 2005 | OverrideAmbiguous | 同 order 双覆盖（按 modId 裁决 + 警告） |
| 3001 | GameRootNotFound | 游戏根不对 |
| 3002 | ToolFailed | retoc/repak 失败或超时 |
| 3003 | IoFailed | 部署 IO（游戏开着文件被锁） |
| 3004 | ContainerInvalid | retoc verify 不过 |
| 4001 | SubscriptionClosed | 订阅通道关闭 |
| 5001 | NotInitialized | 未 Initialize |
| 5002 | HandleReleased | 句柄已释放 |
| 5003 | HotReloadFailed | 热重载失败 |

异常类型统一 `SdkException`：`.Code`（int）+ `.Resource`（资源名/mod 名）+ `.Message`（中文说明）。

---

## 5. 覆盖与加载规则（可复现）

1. **显式 > 推断**：清单 `overrides:` 声明的资产直接归声明者；未声明则从 mod 的 zen/files 树推断。
2. **order 大者胜**：同资产多 mod → order 大的最终生效。
3. **同 order 平局**：modId 字典序大者胜，**同时产生 OverrideAmbiguous 警告**——结果确定但提示你调 order。
4. **依赖拓扑**：depends 先装、依赖者后装；环 → 警告 + order 兜底排序（仍可复现）。
5. **装载计划随时可查**：`Assets.QueryPlan()` 返回完整 LoadOrder/AssetWinner/Conflicts/Warnings。

---

## 6. 缓存 / 热重载 / 优先级

- **缓存**：`Load` 结果按逻辑名缓存（默认 256 条，FIFO 淘汰 1/8）；`WriteTextureBlocks` 自动失效对应条目。
- **热重载**：`InvalidateAll()` → 下次 `Load` 重新解析（覆盖层变化即刻生效）；订阅者收到 `AssetChangedEventArgs`。
- **优先级**：见 §5；`QueryProvider` 可随时问「这个资产现在谁说了算」。
- **回退**：mod 覆盖文件缺失时自动落回原版，并写 Warning（不静默）。

---

## 7. 示例 mod

见 `SampleMod\Program.cs`（示例_绿瓶）：150 行完成「查询 → 覆盖登记 → 改色 → 写回 → 打包」，
**全文没有一行真实文件路径或格式解析代码**。运行：

```
dotnet run --project SampleMod -- <游戏根目录>
```

## 8. 禁止事项（SDK 的护栏）

- 任何接口不接受绝对路径 / `..` 穿越（1004）
- `WriteTextureBlocks` 不等长必拒（1004）——**尺寸绝对不能变**
- 未 `StageTextureOverride` 就写原版资产必拒（1004）——覆盖必须显式登记
- MediaSource 等长约束（文件名字节数不变）——改长需要动序列化，v1 不开放
