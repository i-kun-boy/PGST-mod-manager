using System.Text;

namespace PstModSdk;

/// <summary>
/// 模组开发者唯一入口。
/// <code>
///   // mod 初始化（在 mod 的入口调用一次）
///   var mod = PstSdk.InitializeForMod("我的mod");
///   var info = mod.Assets.GetTextureInfo("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura");
///   var blocks = mod.Assets.GetTextureBlocks("/Game/.../T_BOTTLE_Aura");
///   // ... 改块数据 ...
///   mod.Assets.WriteTextureBlocks("/Game/.../T_BOTTLE_Aura", newBlocks);
///   mod.Pack();   // 打容器 + 入管理器库
/// </code>
/// </summary>
public static class PstSdk
{
    private static SdkRuntime? _rt;
    private static AssetApi? _api;
    private static readonly object Gate = new();

    /// <summary>SDK 兼容层版本。</summary>
    public const string ApiVersion = "1.0";

    /// <summary>初始化 SDK（管理器启动时或独立工具里调用一次）。</summary>
    public static void Initialize(string gameRoot, string modLibDir, string? toolDir = null)
    {
        lock (Gate)
        {
            if (_rt?.IsReady == true) return;
            var rt = new SdkRuntime();
            rt.Initialize(gameRoot, modLibDir, toolDir);
            if (!rt.Warnings.All(w => !w.Contains("DependencyMissing")))
                rt.Warn("存在未满足依赖（见 QueryPlan().Warnings）");
            _rt = rt;
            _api = new AssetApi(rt);
        }
    }

    /// <summary>当前 SDK 版本。</summary>
    public static string Version => ApiVersion;

    /// <summary>诊断：当前工具目录（Initialize 后有效）。</summary>
    public static string ToolDir => _rt?.Tools.ToolDir ?? "";

    /// <summary>诊断：运行期警告（ReadVanilla 失败原因等）。</summary>
    public static IReadOnlyList<string> Warnings => _rt?.Warnings ?? Array.Empty<string>();

    /// <summary>资产管理 API（全局视图；mod 内资源请用 <see cref="InitializeForMod"/> 返回的实例）。</summary>
    public static AssetApi Assets =>
        _api ?? throw new SdkException(SdkError.NotInitialized, "PstSdk", "先 Initialize。");

    /// <summary>以某个 mod 的身份初始化（收 mod:/ 资源与写路径的上下文）。</summary>
    public static ModContext InitializeForMod(string modId)
    {
        Assets.Query(""); // 确保 ready
        return new ModContext(_rt!, _api!, modId);
    }

    /// <summary>重新解析加载计划（部署/卸载后管理器调用）。</summary>
    public static void Refresh()
    {
        lock (Gate)
        {
            _rt?.RefreshPlan();
            _api?.InvalidateAll();
        }
    }
}

/// <summary>单个 mod 的上下文：API 全走这个（mod 内资源 + 覆盖登记 + 打包）。</summary>
public sealed class ModContext
{
    private readonly SdkRuntime _rt;
    private readonly AssetApi _api;
    public string ModId { get; }
    public AssetApi Assets => _api;

    internal ModContext(SdkRuntime rt, AssetApi api, string modId)
    {
        _rt = rt; _api = api; ModId = modId;
    }

    /// <summary>登记贴图覆盖（从原版抽到本 mod 的工作目录），返回解析信息。</summary>
    public TextureCodec.TexInfo StageTextureOverride(string logicalName) => _rt.StageAsset(ModId, logicalName);

    /// <summary>把本 mod 的 zen 树打包成 IoStore 容器并放入管理器 mod 库（返回 utoc 路径）。</summary>
    public string Pack(int order = 300, string display = "")
    {
        var modDir = Path.Combine(_rt.ModLibDir, ModId);
        var zen = Path.Combine(modDir, "zen");
        if (!Directory.Exists(zen))
            throw SdkException.InvalidArgument(ModId, "zen 目录为空——先 StageTextureOverride 或自己放资产。");

        var slug = Sanitize(ModId);
        var stem = $"zzz_{order:000}_{slug}_P";
        var buildDir = Path.Combine(modDir, "build");
        Directory.CreateDirectory(buildDir);
        var utoc = Path.Combine(buildDir, stem + ".utoc");
        _rt.Tools.RetocToZen(zen, utoc);

        // 三个文件齐备性
        var ucas = utoc[..^".utoc".Length] + ".ucas";
        var pak = utoc[..^".utoc".Length] + ".pak";
        if (!File.Exists(ucas)) throw SdkException.AssetCorrupted(stem, "打包后没有 .ucas，容器不完整。");

        // 写 modinfo.ini（如没有）
        var ini = Path.Combine(modDir, "modinfo.ini");
        if (!File.Exists(ini))
            File.WriteAllText(ini,
                $"name: {(display.Length > 0 ? display : ModId)}\n" +
                $"description: 由 PstModSdk 打包\nauthor: {Environment.UserName}\n" +
                $"version: 1.0.0\norder: {order}\ntarget: paks\napi: {PstSdk.Version}\n",
                new UTF8Encoding(false));
        return utoc;
    }

    private static string Sanitize(string s)
    {
        var ascii = new string(s.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (ascii.Length >= 3) return ascii;
        using var md5 = System.Security.Cryptography.MD5.Create();
        var hash = Convert.ToHexString(md5.ComputeHash(Encoding.UTF8.GetBytes(s)), 0, 3).ToLowerInvariant();
        return "mod_" + hash;
    }
}
