using System.Text;
using Xunit;
using PstModSdk;

/// <summary>
/// 解析用例：每类资产至少 1 个，全部与 modwork.py（Python 基线）结果比对。
/// 资产来源优先级：mod 库的 zen/tex 树（本机实测产物）→ extract_full 解包树 → 跳过（标记）。
/// </summary>
public class CodecTests
{
    const string GameRoot = @"D:\SteamLibrary\steamapps\common\PUKEY_GODDESS_SHOT_TRICK";
    const string Extracted = @"D:\PST_MODKIT\extract_full\PUKEY_GODDESS_SHOT_TRICK\Content";
    static string PaksDir => Path.Combine(GameRoot, "PUKEY_GODDESS_SHOT_TRICK", "Content", "Paks");

    /// <summary>按逻辑名在多个本地来源里找 .uexp；找不到跳过本机测试。</summary>
    static byte[]? TryReadLocal(string logical, string ext)
    {
        var rel = LogicalName.ToContentRelative(logical)["PUKEY_GODDESS_SHOT_TRICK/Content/".Length..];
        var relWin = rel.Replace('/', '\\');
        var name = Path.GetFileName(rel) + ext;
        var candidates = new[]
        {
            Path.Combine(Extracted, relWin + ext),
            Path.Combine(@"D:\PST_MODKIT\mods\_手册演示\tex\PUKEY_GODDESS_SHOT_TRICK\Content", relWin + ext),
            Path.Combine(@"D:\PST_MODKIT\mods\_手册演示\texts\PUKEY_GODDESS_SHOT_TRICK\Content", relWin + ext),
            Path.Combine(@"D:\PST_MODKIT\mods\小唐OP替换\zen\PUKEY_GODDESS_SHOT_TRICK\Content", relWin + ext),
            Path.Combine(@"D:\PST_MODKIT\mods\basebtn\zen\PUKEY_GODDESS_SHOT_TRICK\Content", relWin + ext),
            Path.Combine(@"D:\PST_MODKIT\mods\10_ZEN_饮酒资产\zen\Content", relWin + ext),
            Path.Combine(@"D:\PST_MODKIT\mods\10_ZEN_饮酒资产\zen\PUKEY_GODDESS_SHOT_TRICK\Content", relWin + ext),
        };
        foreach (var p in candidates)
            if (File.Exists(p)) return File.ReadAllBytes(p);
        // 全盘兜底：mods 下按文件名搜
        var hit = Directory.EnumerateFiles(@"D:\PST_MODKIT\mods", name, SearchOption.AllDirectories).FirstOrDefault();
        return hit is null ? null : File.ReadAllBytes(hit);
    }

    static byte[] ReadLocalOrSkip(string logical, string ext)
    {
        var data = TryReadLocal(logical, ext);
        Assert.True(data != null, $"本机缺少 {logical}{ext} 的解包样本（跳过条件不足）");
        return data!;
    }

    // ---------------------------------------------------------- 贴图

    [Fact]
    public void Texture_BC7_Parses_And_Matches_Python_Baseline()
    {
        // modwork.py 算法基线（Base_Button_Normal_）：PF_BC7 940x164 mips=1 ns=93 namelen=7 off=128
        var uexp = ReadLocalOrSkip("/Game/Bacchus/Art/UI/Common/Texture/Base_Button_Normal_", ".uexp");
        var info = TextureCodec.Parse(uexp);
        Assert.NotNull(info);
        Assert.Equal("PF_BC7", info!.Format);
        Assert.Equal(940, info.SizeX);
        Assert.Equal(164, info.SizeY);
        Assert.Equal(1, info.Mips);
        Assert.Equal(128, info.DataOffset);
    }

    [Fact]
    public void Texture_DXT5_OffsetMatches_PythonAlgorithm()
    {
        // T_BOTTLE_Aura：ns=90 namelen=8 → off=126（公式 ns+namelen+28 的实测样本；
        // 手册里的 129 是另一批 8 字符名、ns=93 的资产——公式同一，样本不同）
        var uexp = ReadLocalOrSkip("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura", ".uexp");
        var info = TextureCodec.Parse(uexp);
        Assert.NotNull(info);
        Assert.Equal("PF_DXT5", info!.Format);
        Assert.Equal(126, info.DataOffset);
    }

    [Fact]
    public void Texture_WriteBlocks_Rejects_Wrong_Size()
    {
        var uexp = ReadLocalOrSkip("/Game/Bacchus/Art/UI/Common/Texture/Base_Button_Normal_", ".uexp");
        var info = TextureCodec.Parse(uexp)!;
        var tooSmall = new byte[info.PayloadLength - 16];
        Assert.Throws<SdkException>(() => TextureCodec.WriteBlocks(uexp, info, tooSmall));
        // 等长写入后原样可读回
        var same = new byte[info.PayloadLength];
        TextureCodec.WriteBlocks(uexp, info, same);
        var re = TextureCodec.Parse(uexp);
        Assert.Equal(info, re);
    }

    [Fact]
    public void Texture_Corrupted_Tail_Detected()
    {
        var uexp = ReadLocalOrSkip("/Game/Bacchus/Art/UI/Common/Texture/Base_Button_Normal_", ".uexp");
        uexp[^1] = 0x00; // 破坏尾部魔数
        Assert.Null(TextureCodec.Parse(uexp));
    }

    // ---------------------------------------------------------- MediaSource / 文本

    [Fact]
    public void MediaSource_Parses_Path()
    {
        // 本机 zen 树里的 OP 资产已被 mod 打过补丁（指向 xiaotang_op_video.mp4，21 字符文件名）。
        // 解析器断言：./ 开头 + .mp4 结尾 + 总长 42 字节 —— 与 modwork.py 原始观察一致。
        var uexp = ReadLocalOrSkip("/Game/Bacchus/Movie/Logo/T_PRERENDER_OP_SC", ".uexp");
        var path = FStringCodec.ParseMediaSource(uexp);
        Assert.StartsWith("./Bacchus/Movie/Logo/", path);
        Assert.EndsWith(".mp4", path);
        Assert.Equal(42, path.Length);   // "./" + 36 字符 + ".mp4"
        // 未补丁名（T_PRERENDER_OP_SC.mp4 = 21 字符）与本补丁名（xiaotang_op_video.mp4 = 21 字符）等长
        var jp = ReadLocalOrSkip("/Game/Bacchus/Movie/Logo/T_PRERENDER_OP_JP", ".uexp");
        Assert.Equal(42, FStringCodec.ParseMediaSource(jp).Length);
    }

    [Fact]
    public void MediaSource_EqualLength_Replace_RoundTrip()
    {
        var uexp = ReadLocalOrSkip("/Game/Bacchus/Movie/Logo/T_PRERENDER_OP_SC", ".uexp");
        var originalLen = uexp.Length;
        FStringCodec.ReplaceMediaTarget(uexp, "xiaotang_op_video.mp4"); // 21 字符 = 21 字符
        Assert.Equal(originalLen, uexp.Length);                          // 等长
        var now = FStringCodec.ParseMediaSource(uexp);
        Assert.Equal("./Bacchus/Movie/Logo/xiaotang_op_video.mp4", now);
        // 不等长要抛
        Assert.Throws<SdkException>(() => FStringCodec.ReplaceMediaTarget(uexp, "short.mp4"));
    }

    [Fact]
    public void FString_ReadWrite_RoundTrip()
    {
        var bytes = FStringCodec.WriteOne("Hello\0World");
        var (v, consumed) = FStringCodec.ReadOne(bytes, 0);
        Assert.Equal("Hello\0World", v);
        Assert.Equal(bytes.Length, consumed);
        var uni = FStringCodec.WriteOne("酒鬼女神");
        var (v2, c2) = FStringCodec.ReadOne(uni, 0);
        Assert.Equal("酒鬼女神", v2);
        Assert.Equal(uni.Length, c2);
    }

    [Fact]
    public void FString_FindUtf16_Keyword()
    {
        // 本地化表 DA_LocalizeTextData_UI.uexp 里找 UTF-16 的「新游戏」
        var candidates = new[]
        {
            "/Game/Bacchus/Art/UI/Common/Texture/_dummy_never", // 占位，走下面的 extract_full 探测
        };
        var rel = Path.Combine(Extracted, "Bacchus");
        var ui = Directory.EnumerateFiles(rel, "DA_LocalizeTextData_UI.uexp", SearchOption.AllDirectories).FirstOrDefault();
        if (ui is null) return; // 解包树没有就跳过（容器测试单独覆盖）
        var data = File.ReadAllBytes(ui);
        var hits = FStringCodec.FindFStrings(data, "新游戏");
        Assert.NotEmpty(hits);
        Assert.Contains("新游戏", hits[0].Value);
    }

    // ---------------------------------------------------------- DataAsset

    [Fact]
    public void DataAsset_RawAccess_And_Size_Stable()
    {
        var uexp = ReadLocalOrSkip("/Game/Bacchus/Gameplay/MainGame/Drink/DA_Drink_0010", ".uexp");
        // modwork.py 的探测：DA_Drink_0010 uexp 101B（0x65）
        Assert.True(uexp.Length > 0);
        // DataAsset 无块数据；SDK 只提供原文视图，写入必须等长（在 ModContext 层校验）
        var before = uexp.Length;
        var info = TextureCodec.Parse(uexp);
        Assert.Null(info); // 不是贴图 → 返回 null，调用方转 GetDataRaw
        Assert.Equal(before, uexp.Length);
    }

    // ---------------------------------------------------------- LogicalName

    [Theory]
    [InlineData("/Game/Bacchus/Movie/Logo/T_PRERENDER_OP_SC", "PUKEY_GODDESS_SHOT_TRICK/Content/Bacchus/Movie/Logo/T_PRERENDER_OP_SC")]
    [InlineData("/Engine/EngineMaterials/DefaultTextMaterialOpaque", "Engine/Content/EngineMaterials/DefaultTextMaterialOpaque")]
    public void LogicalName_Maps_To_Content_Relative(string logical, string expected)
    {
        Assert.Equal(expected, LogicalName.ToContentRelative(logical));
        Assert.Equal(logical, LogicalName.FromContentRelative(expected));
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("/Game/../..")]
    [InlineData("C:\\Windows\\system32")]
    [InlineData("/Game//double//slash")]
    [InlineData("")]
    public void LogicalName_Rejects_Traversal(string bad)
    {
        Assert.False(LogicalName.IsValid(bad));
        Assert.Throws<SdkException>(() => LogicalName.Normalize(bad));
    }

    // ---------------------------------------------------------- 清单 / 加载器

    [Fact]
    public void Manifest_Parses_Depends_And_Overrides()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pstsdk_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "modinfo.ini"),
            "name: A\nversion: 1.2.0\norder: 310\ntarget: paks\ndepends: B>=1.0.0;C\noverrides: /Game/X/Y;T_Z\n", new UTF8Encoding(false));
        var m = ModManifest.Load(dir);
        Assert.Equal("A", m.Name);
        Assert.Equal(310, m.Order);
        Assert.Equal(2, m.Depends.Count);
        Assert.Equal("B", m.Depends[0].ModId);
        Assert.Equal("1.0.0", m.Depends[0].MinVersion);
        Assert.Equal(2, m.Overrides.Count);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Loader_Order_Wins_Override()
    {
        var base_ = Path.Combine(Path.GetTempPath(), "pstsdk_lib_" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var (id, order) in new[] { ("modA", 100), ("modB", 200) })
        {
            var d = Path.Combine(base_, id);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "modinfo.ini"),
                $"name: {id}\nversion: 1.0.0\norder: {order}\ntarget: paks\noverrides: /Game/Shared/Asset\n", new UTF8Encoding(false));
        }
        var plan = ModLoader.Resolve(base_);
        Assert.Equal(2, plan.LoadOrder.Count);
        Assert.Equal("modB", plan.AssetWinner["/Game/Shared/Asset"]); // order 大者胜
        Assert.Single(plan.Conflicts);
        Directory.Delete(base_, true);
    }

    [Fact]
    public void Loader_SameOrder_TieBreak_Deterministic()
    {
        var base_ = Path.Combine(Path.GetTempPath(), "pstsdk_lib2_" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var id in new[] { "alpha", "beta" })
        {
            var d = Path.Combine(base_, id);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "modinfo.ini"),
                $"name: {id}\nversion: 1.0.0\norder: 300\ntarget: paks\noverrides: /Game/Shared/Asset\n", new UTF8Encoding(false));
        }
        var plan = ModLoader.Resolve(base_);
        Assert.Equal("beta", plan.AssetWinner["/Game/Shared/Asset"]); // 字典序大者胜，可复现
        Assert.Contains(plan.Warnings, w => w.Contains("OverrideAmbiguous"));
        Directory.Delete(base_, true);
    }

    [Fact]
    public void Loader_DependencyCycle_Warns()
    {
        var base_ = Path.Combine(Path.GetTempPath(), "pstsdk_lib3_" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var (id, dep) in new[] { ("p", "q"), ("q", "p") })
        {
            var d = Path.Combine(base_, id);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "modinfo.ini"),
                $"name: {id}\nversion: 1.0.0\norder: 300\ntarget: paks\ndepends: {dep}\n", new UTF8Encoding(false));
        }
        var plan = ModLoader.Resolve(base_);
        Assert.Equal(2, plan.LoadOrder.Count); // 兜底仍给出顺序
        Assert.Contains(plan.Warnings, w => w.Contains("DependencyCycle"));
        Directory.Delete(base_, true);
    }

    // ---------------------------------------------------------- 索引

    [Fact]
    public void AssetIndex_Scans_Registry()
    {
        var reg = @"D:\PST_MODKIT\extract\AssetRegistry.bin";
        if (!File.Exists(reg)) return;
        var idx = AssetIndex.Scan(File.ReadAllBytes(reg));
        Assert.True(idx.Count > 4000, $"索引应超过 4000 条，实际 {idx.Count}");
        Assert.Contains(idx, p => p.StartsWith("/Game/Bacchus/"));
    }
}
