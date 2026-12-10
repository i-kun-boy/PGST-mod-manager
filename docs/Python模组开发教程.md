# 用 Python 写 mod —— 零基础版

> 不用管 C#、不用管字节、不用管容器格式。会 Python 就能改游戏资产。
> 全部代码在 `PSTModManagerWPF\python_sdk\`。

---

## 0. 先看效果

```python
from pst_sdk import PstMod
from PIL import Image

mod = PstMod("我的绿瓶")                                    # ① 建 mod
img = mod.read_image("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura")  # ② 读成图片
green = Image.new("RGBA", img.size, (0, 255, 0, 255))
mod.write_image("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura", green) # ③ 写回
mod.pack(order=360)                                          # ④ 打包
```

四步，完了。打开管理器点「部署」，进游戏就是绿瓶子。

## 1. 装依赖（只需一次）

```cmd
pip install Pillow texture2ddecoder
```

| 包 | 干什么 |
|---|---|
| Pillow | 图片读写（`Image.open`、`Image.blend`、改像素都靠它） |
| texture2ddecoder | 把游戏里的 DXT5/BC7 数据解成普通图片 |

BC7/BC6H 格式的贴图还需要 `texconv.exe`（DirectXTex），已在 `D:\PST_MODKIT\tools\directxtex\` 里。DXT5 不需要。

## 2. 认识三样东西

写 mod 只需要认识这些，别的都不用管：

### ① 逻辑资源名

游戏资产的名字，长这样：

```
/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura
```

**不是文件路径**。不知道名字就搜：

```python
from pst_sdk import PstMod
mod = PstMod("随便起个名")
for name in mod.query("BOTTLE", limit=10):
    print(name)
```

### ② PIL 图片对象

`mod.read_image()` 给你的就是普通 `PIL.Image`。所有 Pillow 玩法都能用：

```python
img = mod.read_image("/Game/.../T_BOTTLE_Aura")
print(img.size, img.mode)          # (1500, 1500) RGBA
img.rotate(90)                      # 转
img.filter(ImageFilter.GaussianBlur(5))   # 模糊
img.getpixel((100, 100))            # 读单个像素
```

### ③ 打包

`mod.pack()` 一条命令搞定，产物自动进管理器 mod 库。

## 3. 完整 API 速查

### 创建

```python
mod = PstMod("我的mod")                                  # 自动找游戏目录
mod = PstMod("我的mod", game_root=r"D:\SteamLibrary\...")  # 显式指定
```

### 查

```python
mod.query("关键词", limit=30)      # → 逻辑名列表
mod.texture_info(逻辑名)           # → AssetInfo(format='PF_DXT5', width=1500, height=1500, ...)
mod.media_target(逻辑名)           # → './Bacchus/Movie/Logo/T_PRERENDER_OP_SC.mp4'
```

### 读

```python
img  = mod.read_image(逻辑名)      # → PIL.Image（最常用）
data = mod.read_bytes(逻辑名)      # → bytes（DataAsset 等非贴图资产）
```

### 写

```python
mod.write_image(逻辑名, img)                  # 贴图。尺寸不一致会自动缩放
mod.replace_text(逻辑名, "旧文字", "新文字")   # 本地化表里的文本
```

### 打包

```python
mod.pack(order=300, display="显示名", description="说明")
```

`order` 是部署顺序 0–999。两个 mod 改同一个资产时，order 大的赢。

## 4. 三种常见 mod 怎么写

### 4.1 换贴图（最简单）

```python
from pst_sdk import PstMod
from PIL import Image

mod = PstMod("我的皮肤")

# 用你自己的图替换
my_image = Image.open("我的图.png")
mod.write_image("/Game/Bacchus/Art/Character/Player/Texture/T_Player_Body", my_image)

mod.pack(order=400)
```

**注意**：尺寸必须和原资产一致（SDK 会自动缩放，但缩放会损失清晰度）。先 `texture_info()` 看原尺寸：

```python
info = mod.texture_info("/Game/.../T_Player_Body")
print(info.width, info.height)          # 按这个尺寸准备你的图
```

### 4.2 调色 / 加滤镜

```python
from PIL import Image, ImageEnhance

mod = PstMod("金色酒瓶")
t = "/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura"

img = mod.read_image(t)

# 法一：整体染金色
gold = Image.new("RGBA", img.size, (212, 175, 55, 255))
img = Image.blend(img, gold, 0.75)

# 法二：只调亮度和饱和度
img = ImageEnhance.Brightness(img).enhance(1.3)
img = ImageEnhance.Color(img).enhance(1.5)

mod.write_image(t, img)
mod.pack(order=361)
```

### 4.3 改文字

```python
mod = PstMod("菜单文字")
mod.replace_text("/Game/Bacchus/Text/DA_LocalizeTextData_UI", "新游戏", "开始游戏")
mod.pack(order=500)
```

先搜一下要改的字在不在：

```python
data = mod.read_bytes("/Game/Bacchus/Text/DA_LocalizeTextData_UI")
print("新游戏".encode("utf-16-le") in data)     # True 说明存在
```

### 4.4 换影片（OP/PV）

```python
mod = PstMod("我的开场PV")
# 看看现在指向哪个视频
print(mod.media_target("/Game/Bacchus/Movie/Logo/T_PRERENDER_OP_SC"))
# → ./Bacchus/Movie/Logo/T_PRERENDER_OP_SC.mp4
```

影片替换要改 FileMediaSource 路径 + 放视频文件两件事，比贴图复杂。详细流程见 `docs/制作影片 MOD 指南.md`。

## 5. 打包之后怎么进游戏

`mod.pack()` 跑完，产物在：

```
PSTModManagerWPF\mods\你的mod名\
├── modinfo.ini          ← 清单（自动生成）
├── zen\                 ← 改过的资产
└── build\
    └── zzz_360_xxx_P.{utoc,ucas,pak}   ← 容器
```

然后：

1. 打开 **MOD 管理器**（`PSTModManagerWPF.exe`）
2. 列表里找到你的 mod（管理器自动扫描 `mods\`）
3. 选中 → 点 **部署**
4. 点 **启动游戏** 验证

不想开管理器就直接把 `build\` 里三个文件复制到
`PUKEY_GODDESS_SHOT_TRICK\Content\Paks\~mods\`，效果一样。

## 6. 错误处理

所有错误都抛 `PstError`，带错误码和资源名：

```python
from pst_sdk import PstMod, PstError

try:
    mod = PstMod("我的mod")
    img = mod.read_image("/Game/Bacchus/拼/错/的/名字")
except PstError as e:
    print(f"错误码 {e.code}，资源 {e.resource}：{e}")
```

| 错误码 | 含义 | 怎么办 |
|---|---|---|
| 1001 | 资源不存在 | 逻辑名拼错，用 `query()` 搜 |
| 1002 | 资产损坏/不是贴图 | 确认这个资产真是 Texture2D |
| 1003 | 格式不支持 | 该格式没有解码器 |
| 1004 | 参数非法 | 逻辑名格式不对（要以 /Game/ 开头） |
| 3001 | 找不到游戏目录 | 显式传 `game_root=` |
| 3002 | 工具执行失败 | 检查 tools 目录里的 retoc/texconv |
| 3003 | 文件被占用 | 游戏开着，关掉再部署 |

## 7. 现成示例

`python_sdk\example_gold_bottle.py` 是个能跑的完整示例（把酒瓶染成金色）：

```cmd
cd PSTModManagerWPF\python_sdk
python example_gold_bottle.py
```

跑完会打印每一步在干什么，产物直接进管理器 mod 库。

## 8. 常见问题

**Q：我的图尺寸和原资产不一样怎么办？**
A：SDK 会自动缩放到原尺寸（因为引擎按原尺寸读数据）。先 `texture_info()` 看原尺寸，按那个尺寸做图最清晰。

**Q：改了没效果？**
A：检查 `build\` 里的文件名是不是 `zzz_<order>_..._P.utoc`——`_P` 后缀必须有。用 `pack()` 不会漏。

**Q：能不能加新资产（游戏里本来没有的）？**
A：不行。本作 AssetRegistry 不刷新，新增资产蓝图引用不到。只能替换已有的。

**Q：蓝图/模型能改吗？**
A：v1 不支持结构化解析（需要 UE5.8 编辑器 cook）。贴图、文本、DataAsset 的字节可以拿，但蓝图逻辑改不了。

**Q：部署说文件被占用？**
A：游戏开着。关游戏再部署。

**Q：能不能不用管理器，纯命令行？**
A：可以。`pack()` 之后把 `build\` 三个文件拷进 `~mods\` 就完事，管理器只是帮你省这几步。

## 9. 想深入

- `docs/资产解析报告.md` —— 每类资产的二进制格式细节
- `docs/API 规范.md` —— C# 版完整接口（Python 版是它的等价物）
- `docs/模组开发教程.md` —— C# 版教程（如果你以后要写 C#）
