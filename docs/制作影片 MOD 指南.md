# 影片（mp4）替换 mod 指南 — 实测版

> 补充《制作 MOD 指南.md》§9 第 4 条"影片没有被验证可行的覆盖方式"——**现在已经验证通了**。
> 样例 mod：把简中/英文/日文三路进场 PV 替换为一段自备视频（示例源文件名 `xiaotang.mp4`，可换成任意视频）。
> 日期：2026-12-09，游戏 buildid 27229662。

---

## 0. 结论（三条实测）

| 路线 | 结果 | 证据 |
|---|---|---|
| loose file 直接覆盖 pak 内同名路径 `Content\Bacchus\Movie\Logo\T_PRERENDER_OP_SC.mp4` | ❌ **无效**，OP 仍是原版 | 启动实测，游戏里播的还是粉发少女 OP（`out\op_burst_*.png`） |
| FileMediaSource 路径重定向 + loose file（**本指南方案**） | ✅ **生效**，OP 播放新视频 | 启动实测，8 连拍全是金甲骑士画面（`out\op_v2_burst_*.png`，docs\16/17） |
| legacy pak 覆盖 | ❌ 本作不挂载 legacy pak（REPORT.md §4.2 已证） | — |

## 1. 原理

游戏里的每部 mp4 对应一个 **`FileMediaSource` 资产**（IoStore 容器里，.uexp 只有 65 字节）：

```
0000 03 2b 00 00 00 2e 2f ...  ← FString: "./Bacchus/Movie/Logo/T_PRERENDER_OP_SC.mp4"
（字符串） .mp4 00 00 00 00 00 00 00 00 c1 83 2a 9e  ← 尾部 12B 元数据
```

Electra 播放器按这条路径找视频：**先查已挂载容器**（pak 里的原版赢，所以直接放同名 loose file 没用），
查不到才落到真实磁盘。所以只需两步：

1. **容器里改路径**：把 `./Bacchus/Movie/Logo/T_PRERENDER_OP_SC.mp4` 等长改成
   `xiaotang_op_video.mp4`（21 字符 → 21 字符，.uexp 长度不变，不用动序列化头部）
2. **磁盘上放文件**：`Content\Bacchus\Movie\Logo\xiaotang_op_video.mp4`（loose file）

引擎按新路径在容器里查不到 → 落磁盘 → 播放你的视频。

**为什么必须等长**：FString 是「int32 长度 + 字符串」。路径在 uexp 里是内联存储，
改长度就要同时改长度前缀并确认序列化器容忍——没必要冒险。新文件名凑成和旧的
`T_PRERENDER_OP_SC.mp4`（21 字符）一样长即可（.EN/.JP 同理）。

## 2. 素材准备（ffmpeg）

原版 OP 参数：`1920×1080 / 24fps / h264 yuv420p / AAC 48kHz 立体声`。
你的视频按这个规格转码（比如 2560×1440/60fps 无音轨的源）：

```powershell
ffmpeg -y -i "C:\Users\我的电脑\Videos\xiaotang.mp4" `
  -f lavfi -i anullsrc=channel_layout=stereo:sample_rate=48000 `
  -vf "scale=1920:1080" -r 24 `
  -c:v libx264 -pix_fmt yuv420p -profile:v high -level 4.1 -b:v 10M -maxrate 12M -bufsize 20M `
  -c:a aac -b:a 128k -shortest -movflags +faststart `
  "D:\PST_MODKIT\build\xiaotang_mod\xiaotang_op.mp4"
```

- **没有音轨也要合成一条静音轨**（`anullsrc`）：资产声明带音频，缺音轨可能播不出
- `+faststart` 让 moov 前置，流式读取更快
- 时长不限制（原版 40.5s，测试用的 20s 正常播放、播完进标题）

## 3. 改 FileMediaSource（三个语言一起改）

```powershell
# 3.1 抽资产（--filter 名字片段；必须传 Paks 目录，要读 global 的 scriptobjects）
retoc to-legacy --version UE5_7 --filter T_PRERENDER_OP_SC ^
  "D:\SteamLibrary\...\Content\Paks" "D:\PST_MODKIT\work\op_probe"
# EN / JP 同理，各一次

# 3.2 等长替换文件名（Python 一行式，见 mods\小唐OP替换 的 zen 树）
#     SC: T_PRERENDER_OP_SC.mp4  -> xiaotang_op_video.mp4
#     EN: T_PRERENDER_OP_EN.mp4  -> xiaotang_op_video.mp4
#     JP: T_PRERENDER_OP_JP.mp4  -> xiaotang_op_video.mp4

# 3.3 摆进 zen 树（scriptobjects.bin 必须带着）
mods\小唐OP替换\zen\
├─ scriptobjects.bin
└─ PUKEY_GODDESS_SHOT_TRICK\Content\Bacchus\Movie\Logo\
   ├─ T_PRERENDER_OP_SC.uasset / .uexp   （已 patch）
   ├─ T_PRERENDER_OP_EN.uasset / .uexp
   └─ T_PRERENDER_OP_JP.uasset / .uexp

# 3.4 打包（modwork.py 自动加 _P 后缀）
python modwork.py pack 小唐OP替换 --order 540 --display "小唐OP替换"
# → zzz_540_mod_<hash>_P.{pak,ucas,utoc}，自动进管理器 mod 库
```

## 4. 部署（两件套，缺一不可）

| 件 | 位置 | 部署方式 |
|---|---|---|
| 容器 3 件 | `Content\Paks\~mods\zzz_540_mod_1e615b_P.{pak,ucas,utoc}` | 管理器「部署」或手动 copy |
| 视频 loose file | `Content\Bacchus\Movie\Logo\xiaotang_op_video.mp4` | 管理器 `target: game` 的 mod（files\ 树按原相对路径部署），或手动放 |

> 注意：`modwork.py pack` 写进管理器的 modinfo.ini 是 `target: paks`（只管容器）。
> loose mp4 那一半目前要手动放，或者把 `modinfo.ini` 改成 `target: game` 并把 mp4
> 放进 mod 库目录的 `files\` 子树（`files\PUKEY_GODDESS_SHOT_TRICK\Content\...`）。
> 本样例两种都验证过，`D:\PST_MODKIT\mods\小唐OP替换\files\` 里留了完整 files 树。

## 5. 验证

```
启动游戏 → 警告页按两次回车 → OP 播放
金甲骑士画面 = 成功（截图 docs/images/movie-mod-verified.png / movie-mod-verified-2.png）
黑红制作人员字幕 = 还是原版 = 容器没挂载或路径没改对
```

批量验证技巧：隔 1.4s 连拍 8 张，看亮度直方图（原版黑红 avg≈(60,40,45)，
新视频亮金 avg≈(182,155,115)），不用人眼盯。

## 6. 推广到其它影片

85 部 mp4 全部同构（`Movie\{Event,Fam,Player,Logo}\T_*.mp4`）。换哪部就抽哪个
FileMediaSource，同名 mp4 在 `extract_full` 里有原版可对照参数。注意：

- **Fam/Player 下的战斗影片是 ChromaKey 绿幕合成**（`MI_Boot_Fam_ChromaKey`、
  `MP_Comic_Movie` 等），替换时视频内容要自带绿幕背景或做好透明，否则画面会穿帮
- Event 下的剧情影片是全屏直播，最安全
- 同一部片可能有多个语言/尺寸版本（`STANDBY_A_TYPEA_20261014` 目录下的备份），
  抽资产时用 `--filter` 精确到文件名

## 7. 已知限制

1. **删 mod 要两处一起删**：管理器「卸载」只清 ~mods 容器，loose mp4 要手动删
   （或把 mp4 也纳入 `target: game` 的 mod，由管理器一起卸载——样例 mod 已这样做）
2. **文件名改了 21 字符上限**：想用更长文件名就得放弃等长改法，要同步改 uexp
   长度前缀 + uasset 里可能存在的溢出表——没验证，别碰
3. **buildid 27229662 验证通过**；游戏更新后如果 OP 资产结构变了需要重新抽改
4. 转码峰值码率给到 12M 与原版 10.6M 同档，1080p24 下画面质量无损感
