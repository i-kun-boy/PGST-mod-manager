using System.Diagnostics;
using System.Text;

namespace PstModSdk;

/// <summary>
/// 外部工具封装：retoc（IoStore 读写）/ repak（legacy pak）/ texconv（BC 编码）。
/// 所有调用走 watchdog：超时自动 kill 并抛 SdkError.ToolFailed。
/// </summary>
public static class Tools
{
    /// <summary>工具目录（管理器根/tools）。Initialize 时设置。</summary>
    public static string ToolDir { get; set; } = "";

    private static string Retoc => Path.Combine(ToolDir, "retoc.exe");
    private static string Repak => Path.Combine(ToolDir, "repak.exe");
    private static string Texconv => Path.Combine(ToolDir, "texconv.exe");

    /// <summary>运行一个工具命令并拿 stdout。exit != 0 时抛 ToolFailed。</summary>
    public static string Run(string exe, string args, int timeoutMs = 180_000)
    {
        if (!File.Exists(exe))
            throw new SdkException(SdkError.ToolFailed, exe, $"工具不存在：{exe}。请确认 tools\\ 目录完整。");
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi)!;
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderrTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch { }
            throw new SdkException(SdkError.ToolFailed, Path.GetFileName(exe), $"超时（{timeoutMs}ms）：{Path.GetFileName(exe)} {args}");
        }
        var stdout = stdoutTask.Result;
        var stderr = stderrTask.Result;
        if (p.ExitCode != 0)
            throw new SdkException(SdkError.ToolFailed, Path.GetFileName(exe),
                $"exit={p.ExitCode}: {FirstLines(stderr is "" ? stdout : stderr, 6)}");
        return stdout;
    }

    /// <summary>retoc list：列出容器内全部条目。</summary>
    public static List<string> RetocList(string utoc) =>
        Run(Retoc, $"list \"{utoc}\"").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    /// <summary>retoc to-legacy：抽资产到 legacy 树。filter 可选。</summary>
    public static void RetocToLegacy(string paksDir, string outDir, string? filter = null, string version = "UE5_7")
    {
        var filterArg = filter is null ? "" : $" --filter \"{filter}\"";
        Run(Retoc, $"to-legacy --version {version}{filterArg} \"{paksDir}\" \"{outDir}\"");
    }

    /// <summary>retoc to-zen：legacy 树打回 IoStore 容器。返回 utoc 路径。</summary>
    public static string RetocToZen(string legacyDir, string outUtoc, string version = "UE5_7")
    {
        Run(Retoc, $"to-zen --version {version} \"{legacyDir}\" \"{outUtoc}\"");
        return outUtoc;
    }

    /// <summary>retoc verify。</summary>
    public static bool RetocVerify(string utoc)
    {
        var outp = Run(Retoc, $"verify \"{utoc}\"");
        return outp.Contains("verified", StringComparison.OrdinalIgnoreCase) || outp.Contains("OK");
    }

    /// <summary>repak list（legacy pak 条目）。</summary>
    public static List<string> RepakList(string pak) =>
        Run(Repak, $"list \"{pak}\"").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    /// <summary>repak unpack。</summary>
    public static void RepakUnpack(string pak, string outDir) => Run(Repak, $"unpack \"{pak}\" \"{outDir}\"");

    /// <summary>repak pack（V11 + 本作 seed）。</summary>
    public static void RepakPack(string dir, string outPak) =>
        Run(Repak, $"pack -m ../../../ --version V11 -p 202203542 \"{dir}\" \"{outPak}\"");

    /// <summary>texconv：把裸 DXT/BC 块或 PNG 编成目标格式的 .dds。</summary>
    public static string TexconvEncode(string workDir, string inputFile, string targetFmt, int width = 0)
    {
        var fmtArg = targetFmt switch
        {
            "PF_BC7" => "-f BC7_UNORM",
            "PF_BC6H" => "-f BC6H_UF16",
            "PF_BC5" => "-f BC5_UNORM",
            "PF_BC4" => "-f BC4_UNORM",
            "PF_BC3" or "PF_DXT5" => "-f BC3_UNORM",
            "PF_BC1" or "PF_DXT1" => "-f BC1_UNORM",
            _ => throw new SdkException(SdkError.FormatUnsupported, targetFmt, "texconv 不认识这个目标格式。"),
        };
        var wArg = width > 0 ? $" -w {width}" : "";
        Run(Texconv, $"{fmtArg} -o \"{workDir}\"{wArg} \"{inputFile}\"", 120_000);
        var outName = Path.GetFileNameWithoutExtension(inputFile) + ".dds";
        var outPath = Path.Combine(workDir, outName);
        if (!File.Exists(outPath))
            throw new SdkException(SdkError.ToolFailed, "texconv", $"没有产出 {outPath}（GPU/DirectCompute 不可用？）");
        return outPath;
    }

    private static string FirstLines(string s, int n) =>
        string.Join(" | ", s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(n));
}
