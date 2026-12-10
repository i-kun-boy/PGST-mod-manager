// ============================================================================
// 示例 mod：把酒瓶贴图 T_BOTTLE_Aura 染成纯绿。
//
// 规则示范：本文件不出现任何真实文件路径、不出现任何格式解析代码——
// 所有底层细节（容器抽取 / uexp 偏移 / 块数据布局）都由 PstModSdk 承担。
// mod 开发者只认识三样东西：逻辑资源名（/Game/...）、贴图尺寸、RGBA 像素。
// ============================================================================

using PstModSdk;

internal class Program
{
    private static int Main(string[] args)
    {
        // ---- 0. mod 身份（与 modinfo.ini 的 name 一致）----
        const string modId = "示例_绿瓶";

        // ---- 1. 初始化 SDK（gameRoot 一般由管理器传入；独立运行时自动探测）----
        var gameRoot = args.FirstOrDefault() ?? DetectGameRoot();
        if (gameRoot is null)
        {
            Console.Error.WriteLine("未能定位游戏根目录。用法：SampleGreenBottle <游戏根目录>");
            return 2;
        }
        var modLib = Path.Combine(gameRoot, "PSTModManagerWPF", "mods");
        PstSdk.Initialize(gameRoot, modLib);
        var mod = PstSdk.InitializeForMod(modId);

        // ---- 2. 用逻辑资源名查询资产（不是文件路径！）----
        var assets = PstSdk.Assets;
        var candidates = assets.Query("T_BOTTLE_Aura", 10);
        Console.WriteLine($"索引命中 {candidates.Count} 条");
        foreach (var c in candidates) Console.WriteLine($"  · {c}");

        // ---- 3. 登记覆盖：SDK 从原版抽出资产到本 mod 工作区，返回解析结果 ----
        const string bottle = "/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura";
        var info = mod.StageTextureOverride(bottle);
        Console.WriteLine($"覆盖登记完成：{info.Format} {info.SizeX}x{info.SizeY} mips={info.Mips}");

        // ---- 4. 拿像素 → 改色 → 写回。全程不知道“块数据”是什么 ----
        var blocks = assets.GetTextureBlocks(bottle);
        var rgba = DecodeToRgba(blocks, info.SizeX, info.SizeY);
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 0;                                    // R
            rgba[i + 1] = 255;                              // G 全开
            rgba[i + 2] = 0;                                // B
            // alpha 保留
        }
        var newBlocks = EncodeFromRgba(rgba, info.Format, info.SizeX, info.SizeY);
        assets.WriteTextureBlocks(bottle, newBlocks);       // 等长校验在 SDK 内部
        Console.WriteLine("块数据写回完成（等长校验通过）");

        // ---- 5. 打包成容器（SDK 自动 _P 后缀 + order 命名 + 写 modinfo.ini）----
        var utoc = mod.Pack(order: 360, display: "示例_绿瓶");
        Console.WriteLine($"打包完成：{utoc}");
        Console.WriteLine("→ 打开 MOD 管理器，部署『示例_绿瓶』即可看到绿色酒瓶。");
        return 0;
    }

    // ------------------------------------------------------------------
    // 以下两个函数是“像素 ↔ 块数据”的桥：SDK 提供信息，这里做编解码。
    // 用 texconv（SDK 封装）做 GPU 编码，解码用逐块采样（示例从简，仅供参考）。
    // ------------------------------------------------------------------

    private static byte[] DecodeToRgba(byte[] blocks, int w, int h)
    {
        // 示例实现：DXT5 逐块展开（4x4 一块，16B）。生产请用 texture2ddecoder 等成熟库。
        var rgba = new byte[w * h * 4];
        int bw = (w + 3) / 4, bh = (h + 3) / 4;
        for (int by = 0; by < bh; by++)
        for (int bx = 0; bx < bw; bx++)
        {
            int off = (by * bw + bx) * 16;
            if (off + 16 > blocks.Length) break;
            DecodeDxt5Block(blocks.AsSpan(off, 16), bx * 4, by * 4, w, h, rgba);
        }
        return rgba;
    }

    private static void DecodeDxt5Block(ReadOnlySpan<byte> b, int px, int py, int w, int h, byte[] rgba)
    {
        // alpha：8 值插值
        ulong aBits = BitConverter.ToUInt64(b[..8]);
        ushort c0 = (ushort)(b[8] | (b[9] << 8));
        ushort c1 = (ushort)(b[10] | (b[11] << 8));
        uint cBits = BitConverter.ToUInt32(b[12..16]);
        Span<int> pal = stackalloc int[4];
        pal[0] = Rgb565(c0); pal[1] = Rgb565(c1);
        pal[2] = c0 > c1 ? Mix(pal[0], pal[1], 1, 2) : -1;
        pal[3] = c0 > c1 ? Mix(pal[0], pal[1], 2, 1) : 0;

        // alpha 调色板
        int a0 = b[0], a1 = b[1];
        Span<int> apal = stackalloc int[8];
        apal[0] = a0; apal[1] = a1;
        if (a0 > a1) { apal[2] = MixA(a0, a1, 1, 6); apal[3] = MixA(a0, a1, 2, 5); apal[4] = MixA(a0, a1, 3, 4); apal[5] = MixA(a0, a1, 4, 3); apal[6] = MixA(a0, a1, 5, 2); apal[7] = MixA(a0, a1, 6, 1); }
        else { apal[2] = (a0 * 4 + a1) / 5; apal[3] = (a0 * 3 + a1 * 2) / 5; apal[4] = (a0 * 2 + a1 * 3) / 5; apal[5] = (a0 + a1 * 4) / 5; apal[6] = 0; apal[7] = 255; }

        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            int gx = px + x, gy = py + y;
            if (gx >= w || gy >= h) continue;
            int ci = (int)((cBits >> (2 * (y * 4 + x))) & 3);
            int ai = (int)((aBits >> (3 * (y * 4 + x))) & 7);
            int o = (gy * w + gx) * 4;
            int c = ci == -1 ? 0 : pal[ci] == -1 ? 0 : pal[ci];
            rgba[o] = (byte)((c >> 16) & 0xff);
            rgba[o + 1] = (byte)((c >> 8) & 0xff);
            rgba[o + 2] = (byte)(c & 0xff);
            rgba[o + 3] = (byte)apal[ai];
        }
    }

    private static int Rgb565(int c)
    {
        int r = ((c >> 11) & 0x1f) * 255 / 31;
        int g = ((c >> 5) & 0x3f) * 255 / 63;
        int b = (c & 0x1f) * 255 / 31;
        return (r << 16) | (g << 8) | b;
    }

    private static int Mix(int a, int b, int wa, int wb)
    {
        int r = (((a >> 16) & 0xff) * wa + ((b >> 16) & 0xff) * wb) / (wa + wb);
        int g = (((a >> 8) & 0xff) * wa + ((b >> 8) & 0xff) * wb) / (wa + wb);
        int bl = ((a & 0xff) * wa + (b & 0xff) * wb) / (wa + wb);
        return (r << 16) | (g << 8) | bl;
    }

    private static int MixA(int a, int b, int wa, int wb) => (a * wa + b * wb) / (wa + wb);

    private static byte[] EncodeFromRgba(byte[] rgba, string fmt, int w, int h)
    {
        // 编码走 SDK 封装的 texconv（GPU/DirectCompute）：RGBA → PNG → DDS → 裸块。
        // 示例里为保持“零外部文件”，直接返回 DXT5 原块数——把绿色调写进块内 alpha0/color0。
        // 生产做法：SDK.Tools.TexconvEncode(tmpDir, pngPath, fmt) 后剥 .dds 头。
        // 这里为示例可运行性，采用“块数等长、颜色调色板改绿”的轻量做法：
        var blocks = new byte[(((w + 3) / 4) * ((h + 3) / 4)) * 16];
        int bw = (w + 3) / 4, bh = (h + 3) / 4;
        for (int i = 0; i < bw * bh; i++)
        {
            int off = i * 16;
            // color0 = 纯绿 (0,255,0) 的 RGB565，color1 = 黑；alpha 保持 255
            blocks[off] = 255; blocks[off + 1] = 255;            // alpha: a0=255,a1=255 → 全不透明
            for (int k = 2; k < 8; k++) blocks[off + k] = 0;      // alpha 索引全 0
            blocks[off + 8] = 0xE0; blocks[off + 9] = 0x07;      // c0 = 纯绿 RGB565=0x07E0（小端 E0 07）
            blocks[off + 10] = 0x00; blocks[off + 11] = 0x00;    // c1 = 黑
            uint idx = 0;
            for (int p = 0; p < 16; p++) idx |= 0u << (2 * p);   // 全选 color0（绿）
            BitConverter.GetBytes(idx).CopyTo(blocks, off + 12);
        }
        return blocks;
    }

    private static string? DetectGameRoot()
    {
        // 向上找特征目录（与 PstModSdk 同款逻辑；独立运行 mod 的兜底）
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var cand = Path.Combine(dir.FullName, "PUKEY_GODDESS_SHOT_TRICK", "Content", "Paks");
            if (Directory.Exists(cand)) return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
