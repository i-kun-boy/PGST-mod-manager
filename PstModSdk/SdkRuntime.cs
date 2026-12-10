using System.Text;

namespace PstModSdk;

/// <summary>
/// 外部工具门面的实例包装（SdkRuntime 持有；静态 Tools 供全局直接调用）。
/// 实例方法优先用实例 ToolDir，空则回退静态。
/// </summary>
public sealed class ToolHost
{
    public string ToolDir { get; set; } = Tools.ToolDir;

    private string Resolve(string exeName)
    {
        var dir = Directory.Exists(ToolDir) ? ToolDir
                : Directory.Exists(Tools.ToolDir) ? Tools.ToolDir
                : ToolDir;
        return Path.Combine(dir, exeName);
    }

    public List<string> RetocList(string utoc) => Tools.Run(Resolve("retoc.exe"), $"list \"{utoc}\"")
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    public void RetocToLegacy(string paksDir, string outDir, string? filter = null, string version = "UE5_7")
    {
        var filterArg = filter is null ? "" : $" --filter \"{filter}\"";
        Tools.Run(Resolve("retoc.exe"), $"to-legacy --version {version}{filterArg} \"{paksDir}\" \"{outDir}\"");
    }
    public string RetocToZen(string legacyDir, string outUtoc, string version = "UE5_7")
    {
        Tools.Run(Resolve("retoc.exe"), $"to-zen --version {version} \"{legacyDir}\" \"{outUtoc}\"");
        return outUtoc;
    }
    public bool RetocVerify(string utoc) => Tools.RetocVerify(utoc);
    public List<string> RepakList(string pak) => Tools.RepakList(pak);
    public void RepakUnpack(string pak, string outDir) => Tools.RepakUnpack(pak, outDir);
    public void RepakPack(string dir, string outPak) => Tools.RepakPack(dir, outPak);
    public string TexconvEncode(string workDir, string inputFile, string targetFmt, int width = 0) =>
        Tools.TexconvEncode(workDir, inputFile, targetFmt, width);
}

/// <summary>
/// SDK 运行时（内部）。Initialize 一次，全进程共享：
///   游戏路径 / mod 库 / 加载计划 / 资产索引 / 原版读取 / mod 层读写。
/// </summary>
public sealed class SdkRuntime
{
    public string GameRoot { get; private set; } = "";
    public string ProjectRoot => Path.Combine(GameRoot, "PUKEY_GODDESS_SHOT_TRICK");
    public string PaksDir => Path.Combine(ProjectRoot, "Content", "Paks");
    public string ModLibDir { get; private set; } = "";
    public ModLoader.LoadPlan Plan { get; private set; } = new();
    public List<string> Index { get; private set; } = new();
    public ToolHost Tools { get; } = new();
    private readonly List<string> _warnings = new();
    public IReadOnlyList<string> Warnings => _warnings;
    private bool _ready;

    public bool IsReady => _ready;

    public void ThrowIfNotReady()
    {
        if (!_ready) throw new SdkException(SdkError.NotInitialized, "PstSdk", "先调用 PstSdk.Initialize(gameRoot, modLibDir)。");
    }

    public void Warn(string msg) => _warnings.Add(msg);

    /// <summary>初始化。游戏根识别失败抛 GameRootNotFound。</summary>
    public void Initialize(string gameRoot, string modLibDir, string? toolDir = null)
    {
        if (!Directory.Exists(gameRoot) || !Directory.Exists(Path.Combine(gameRoot, "PUKEY_GODDESS_SHOT_TRICK", "Content", "Paks")))
            throw new SdkException(SdkError.GameRootNotFound, gameRoot,
                $"不是合法的游戏根目录（需要 {gameRoot}\\PUKEY_GODDESS_SHOT_TRICK\\Content\\Paks）。");
        GameRoot = gameRoot;
        ModLibDir = modLibDir;
        // 工具目录解析序：显式参数 → modLibDir 同级 tools → 管理器目录（modLibDir 的父级若是 PSTModManagerWPF）→ BaseDirectory\tools
        string[] toolCandidates =
        {
            toolDir ?? "",
            Path.Combine(Path.GetDirectoryName(modLibDir) ?? "", "tools"),
            Path.Combine(modLibDir, "tools"),
            Path.Combine(AppContext.BaseDirectory, "tools"),
        };
        Tools.ToolDir = toolCandidates.FirstOrDefault(Directory.Exists) ?? toolCandidates[^1];

        // 加载计划
        Plan = ModLoader.Resolve(ModLibDir, m => ModLoader.ProbeOverridesFromContainers(m, Tools));

        // 资产索引：AssetRegistry 优先，退化到内置 4500 条
        Index = AssetIndex.Load(Path.Combine(PaksDir));
        if (Index.Count == 0) Index = AssetIndex.BuiltInFallback();
        _ready = true;
    }

    /// <summary>重新解析（部署/卸载后调用）。</summary>
    public void RefreshPlan()
    {
        ThrowIfNotReady();
        Plan = ModLoader.Resolve(ModLibDir, m => ModLoader.ProbeOverridesFromContainers(m, Tools));
    }

    // ---------------------------------------------------------- 原版读取

    /// <summary>读原版资产（uasset + uexp 拼接；.uexp 优先，因为解析都在这）。</summary>
    public AssetHandle? ReadVanilla(string logicalName)
    {
        var contentRel = LogicalName.ToContentRelative(logicalName);
        // 1) 直接磁盘（解包树/loose）——开发调试用，一般没有
        var uexpPath = Path.Combine(ProjectRoot, "Content", contentRel["PUKEY_GODDESS_SHOT_TRICK/Content/".Length..] + ".uexp");
        // 修正：ToContentRelative 已含项目段，Content 后面就是相对路径
        var relInside = contentRel["PUKEY_GODDESS_SHOT_TRICK/Content/".Length..];
        uexpPath = Path.Combine(ProjectRoot, "Content", relInside.Replace('/', '\\') + ".uexp");
        if (File.Exists(uexpPath))
        {
            var uexp = File.ReadAllBytes(uexpPath);
            var kind = AssetKindOf.Infer(logicalName);
            return new AssetHandle(logicalName, kind, uexp, AssetLayer.Vanilla);
        }

        // 2) IoStore 容器：整树抽（带 --filter），然后读 legacy uexp
        //    单资产 filter 抽取是最快的路径；scriptobjects.bin 会一起落盘
        var tmp = Path.Combine(Path.GetTempPath(), "pstsdk_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var assetName = logicalName[(logicalName.LastIndexOf('/') + 1)..];
            this.Tools.RetocToLegacy(PaksDir, tmp, assetName);
            var legacyUexp = Path.Combine(tmp, "PUKEY_GODDESS_SHOT_TRICK", "Content",
                relInside.Replace('/', '\\') + ".uexp");
            if (!File.Exists(legacyUexp))
            {
                // filter 可能命中多个同名（不同目录）——按全路径再找一次
                var any = Directory.EnumerateFiles(tmp, assetName + ".uexp", SearchOption.AllDirectories).FirstOrDefault();
                if (any is null) return null;
                legacyUexp = any;
            }
            var bytes = File.ReadAllBytes(legacyUexp);
            return new AssetHandle(logicalName, AssetKindOf.Infer(logicalName), bytes, AssetLayer.Vanilla);
        }
        catch (Exception e)
        {
            Warn($"ReadVanilla {logicalName}: {e.Message}");
            return null; // 容器抽取失败（工具缺失/资产不在容器）→ 调用方决定 AssetNotFound
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ---------------------------------------------------------- mod 层读写

    /// <summary>从胜出 mod 的 zen/files 树读资产。</summary>
    public AssetHandle? TryReadFromMod(string modId, string logicalName)
    {
        var modDir = Path.Combine(ModLibDir, modId);
        var relInside = LogicalName.ToContentRelative(logicalName)["PUKEY_GODDESS_SHOT_TRICK/Content/".Length..];

        // zen 树：mod/zen/PUKEY_.../Content/<rel>.uexp（覆盖层主形态）
        var zenUexp = Path.Combine(modDir, "zen", "PUKEY_GODDESS_SHOT_TRICK", "Content",
            relInside.Replace('/', '\\') + ".uexp");
        if (File.Exists(zenUexp))
        {
            var bytes = File.ReadAllBytes(zenUexp);
            return new AssetHandle(logicalName, AssetKindOf.Infer(logicalName), bytes, AssetLayer.ModOverride) { SourceModId = modId };
        }

        // files 树（target:game 的 loose 覆盖）
        var filesRoot = Path.Combine(modDir, "files");
        if (Directory.Exists(filesRoot))
        {
            var full = Path.Combine(filesRoot, LogicalName.ToContentRelative(logicalName).Replace('/', '\\'));
            if (File.Exists(full))
                return new AssetHandle(logicalName, AssetKindOf.Infer(logicalName), File.ReadAllBytes(full), AssetLayer.ModOverride) { SourceModId = modId };
        }
        return null;
    }

    /// <summary>写贴图块到指定 mod 的 zen 树（等长；目录不存在则先抽原版补齐）。</summary>
    public void WriteTextureBlocksForMod(string modId, string logicalName, byte[] newBlocks)
    {
        var relInside = LogicalName.ToContentRelative(logicalName)["PUKEY_GODDESS_SHOT_TRICK/Content/".Length..];
        var dir = Path.Combine(ModLibDir, modId, "zen", "PUKEY_GODDESS_SHOT_TRICK", "Content",
            Path.GetDirectoryName(relInside.Replace('/', '\\')) ?? "");
        Directory.CreateDirectory(dir);
        var uexpPath = Path.Combine(dir, Path.GetFileName(relInside) + ".uexp");

        if (!File.Exists(uexpPath))
        {
            // 从原版抽完整对（uasset+uexp）到 mod zen 树
            StageAsset(modId, logicalName);
        }
        var data = File.ReadAllBytes(uexpPath);
        var info = TextureCodec.Parse(data) ?? throw SdkException.AssetCorrupted(logicalName, "mod 层 uexp 解析失败。");
        TextureCodec.WriteBlocks(data, info, newBlocks);
        File.WriteAllBytes(uexpPath, data);
    }

    /// <summary>为 mod 登记覆盖：抽原版资产对（uasset+uexp）放进 zen 树，返回解析信息。</summary>
    public TextureCodec.TexInfo StageAsset(string modId, string logicalName)
    {
        var relInside = LogicalName.ToContentRelative(logicalName)["PUKEY_GODDESS_SHOT_TRICK/Content/".Length..];
        var dir = Path.Combine(ModLibDir, modId, "zen", "PUKEY_GODDESS_SHOT_TRICK", "Content",
            Path.GetDirectoryName(relInside.Replace('/', '\\')) ?? "");
        Directory.CreateDirectory(dir);
        var name = Path.GetFileName(relInside);

        // 已有就解析返回（并确保登记为覆盖者）
        var existUexp = Path.Combine(dir, name + ".uexp");
        if (File.Exists(existUexp))
        {
            var info0 = TextureCodec.Parse(File.ReadAllBytes(existUexp));
            if (info0 != null)
            {
                Plan.AssetWinner[logicalName] = modId;
                return info0;
            }
        }

        var tmp = Path.Combine(Path.GetTempPath(), "pstsdk_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            this.Tools.RetocToLegacy(PaksDir, tmp, name);
            var srcUasset = Directory.EnumerateFiles(tmp, name + ".uasset", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw SdkException.AssetNotFound(logicalName, "容器抽取后没有 .uasset。");
            var srcUexp = Directory.EnumerateFiles(tmp, name + ".uexp", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw SdkException.AssetNotFound(logicalName, "容器抽取后没有 .uexp。");
            File.Copy(srcUasset, Path.Combine(dir, name + ".uasset"), true);
            File.Copy(srcUexp, Path.Combine(dir, name + ".uexp"), true);
            var info = TextureCodec.Parse(File.ReadAllBytes(existUexp))
                ?? throw SdkException.AssetCorrupted(logicalName, "抽取出的 uexp 不是可解析的 Texture2D（可能是其它类型资产，用 GetDataRaw 访问）。");
            // 登记：让 Resolve() 知道这个资产现在归本 mod 覆盖
            Plan.AssetWinner[logicalName] = modId;
            return info;
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}

/// <summary>
/// 资产索引：优先解析游戏自带 AssetRegistry.bin（4500 条 /Game/ 路径），
/// 解析不了时用内置精简索引（打包在 SDK 里，随构建更新）。
/// </summary>
public static class AssetIndex
{
    /// <summary>从 AssetRegistry.bin 抽 /Game/ 路径（UTF-16LE 与 ASCII 两种存法都扫）。</summary>
    public static List<string> Load(string paksDir)
    {
        // AssetRegistry 在 pak 里，不在磁盘。找缓存副本（asset_index.txt 是 modwork 提取的现成文本索引）
        foreach (var cand in new[]
                 {
                     "D:\\PST_MODKIT\\extract\\asset_index.txt",
                     Path.Combine(AppContext.BaseDirectory, "Data", "asset_index.txt"),
                     Path.Combine(AppContext.BaseDirectory, "asset_index.txt"),
                 })
            if (File.Exists(cand))
                return File.ReadAllLines(cand, Encoding.UTF8)
                    .Select(l => l.Trim())
                    .Where(l => l.StartsWith("/Game/") || l.StartsWith("/Engine/"))
                    .Distinct()
                    .ToList();
        return new List<string>();
    }

    public static List<string> Scan(byte[] data)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        // UTF-16LE：/Game/ = 2F 00 47 00 41 00 4D 00 45 00 2F 00
        var utf16Needle = Encoding.Unicode.GetBytes("/Game/");
        int i = 0;
        while ((i = IndexOf(data, utf16Needle, i)) >= 0)
        {
            var s = ReadUtf16(data, i);
            if (s.Length > 0 && s.Length < 512) set.Add(CleanTail(s));
            i += utf16Needle.Length;
        }
        var asciiNeedle = Encoding.ASCII.GetBytes("/Game/");
        i = 0;
        while ((i = IndexOf(data, asciiNeedle, i)) >= 0)
        {
            int end = i + 6;
            while (end < data.Length && data[end] is >= 0x20 and < 0x7f) end++;
            var s = Encoding.ASCII.GetString(data, i, end - i);
            if (s.Length > 6 && s.Length < 512) set.Add(CleanTail(s));
            i += asciiNeedle.Length;
        }
        return set.ToList();
    }

    private static string CleanTail(string s)
    {
        int cut = s.IndexOf("..", StringComparison.Ordinal);
        if (cut > 0) s = s[..cut];
        return s;
    }

    private static string ReadUtf16(byte[] data, int start)
    {
        var sb = new StringBuilder();
        for (int i = start; i + 1 < data.Length; i += 2)
        {
            char c = (char)(data[i] | (data[i + 1] << 8));
            if (c == '\0') break;
            if (c < 0x20 || c > 0x7e) break;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static int IndexOf(byte[] hay, byte[] needle, int start)
    {
        for (int i = start; i <= hay.Length - needle.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++) { if (hay[i + j] != needle[j]) { ok = false; break; } }
            if (ok) return i;
        }
        return -1;
    }

    /// <summary>内置兜底索引（AssetRegistry 缺失时的最小可用集）。</summary>
    public static List<string> BuiltInFallback()
    {
        // 从 SDK 程序集内嵌资源读；没有就用空表（Query 功能降级）
        try
        {
            var asm = typeof(AssetIndex).Assembly;
            var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("asset_index.txt"));
            if (res != null)
                using (var s = asm.GetManifestResourceStream(res)!)
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        return r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .ToList();
        }
        catch { }
        return new List<string>();
    }
}
