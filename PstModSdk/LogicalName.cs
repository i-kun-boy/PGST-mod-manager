using System.Text;

namespace PstModSdk;

/// <summary>
/// 逻辑资源名解析。SDK 全部接口只收「逻辑名」，内部映射到真实路径：
///   /Game/Bacchus/Art/UI/Common/Texture/title03_Button_Normal
///     → &lt;gameRoot&gt;/PUKEY_GODDESS_SHOT_TRICK/Content/Bacchus/Art/UI/Common/Texture/title03_Button_Normal.{uasset,uexp,...}
///     → 容器内条目（IoStore）/ pak 内条目（legacy）
///   /Engine/... → 引擎资产。
/// 禁止接受任何绝对路径或含 .. 的相对路径（穿越防护）。
/// </summary>
public static class LogicalName
{
    /// <summary>逻辑名是否合法。</summary>
    public static bool IsValid(string logicalName)
    {
        if (string.IsNullOrWhiteSpace(logicalName)) return false;
        if (!logicalName.StartsWith("/Game/") && !logicalName.StartsWith("/Engine/")
            && !logicalName.StartsWith("mod:/")) return false;
        if (logicalName.Contains("..") || logicalName.Contains('\\')) return false;
        if (logicalName.EndsWith("/") || logicalName.Contains("//")) return false;
        return true;
    }

    /// <summary>校验并规范化（去尾部点、去重复段）。</summary>
    public static string Normalize(string logicalName)
    {
        if (!IsValid(logicalName))
            throw SdkException.InvalidArgument(logicalName, "必须以 /Game/ 或 /Engine/ 或 mod:/ 开头，不能含 \\ 或 ..，不能有连续 /。");
        var parts = logicalName.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var clean = parts.Select(p => p.TrimEnd('.')).Where(p => p.Length > 0);
        return "/" + string.Join("/", clean);
    }

    /// <summary>逻辑名 → 游戏侧磁盘相对路径（不含扩展名）。如 /Game/X → PUKEY_GODDESS_SHOT_TRICK/Content/X</summary>
    public static string ToContentRelative(string logicalName)
    {
        var n = Normalize(logicalName);
        if (n.StartsWith("/Game/"))
        {
            var rest = n["/Game/".Length..];
            // /Game/Bacchus/... → PUKEY_GODDESS_SHOT_TRICK/Content/Bacchus/...
            return $"PUKEY_GODDESS_SHOT_TRICK/Content/{rest}";
        }
        if (n.StartsWith("/Engine/"))
            return $"Engine/Content/{n["/Engine/".Length..]}";
        throw SdkException.InvalidArgument(logicalName, "该逻辑名没有对应的游戏内磁盘路径。");
    }

    /// <summary>磁盘相对路径 → 逻辑名（资产索引反查用）。</summary>
    public static string FromContentRelative(string contentRel)
    {
        var rel = contentRel.Replace('\\', '/').TrimStart('/');
        const string proj = "PUKEY_GODDESS_SHOT_TRICK/Content/";
        if (rel.StartsWith(proj, StringComparison.OrdinalIgnoreCase))
            return "/Game/" + rel[proj.Length..];
        if (rel.StartsWith("Engine/Content/", StringComparison.OrdinalIgnoreCase))
            return "/Engine/" + rel["Engine/Content/".Length..];
        return "";
    }

    /// <summary>mod:/ 前缀名 → mod 内相对路径（校验不越界）。</summary>
    public static string ToModRelative(string logicalName, string modId)
    {
        var n = Normalize(logicalName);
        if (!n.StartsWith("mod:/"))
            throw SdkException.InvalidArgument(logicalName, "mod 内资源必须以 mod:/ 开头。");
        var rest = n["mod:/".Length..];
        if (rest.StartsWith(modId + "/", StringComparison.OrdinalIgnoreCase))
            rest = rest[(modId.Length + 1)..];
        if (rest.Contains("..") || rest.EndsWith("/") || rest.Length == 0)
            throw SdkException.InvalidArgument(logicalName, "mod 内相对路径越界或为空。");
        return rest;
    }
}

/// <summary>资产种类。</summary>
public enum AssetKind
{
    /// <summary>贴图 Texture2D（uexp 内块数据，DXT/BC 压缩）。</summary>
    Texture,

    /// <summary>本地化/文本类：FileMediaSource 路径串、FString 表。</summary>
    Text,

    /// <summary>DataAsset / DataTable / Curve（uexp 内序列化字段）。</summary>
    Data,

    /// <summary>影片等外部引用文件（mp4 等，经 FileMediaSource 重定向）。</summary>
    Media,

    /// <summary>配置 ini。</summary>
    Config,

    /// <summary>未识别/通用二进制（只提供原文读写）。</summary>
    Raw,
}

/// <summary>按逻辑名推断资产种类（命名约定 + 扩展名）。</summary>
public static class AssetKindOf
{
    public static AssetKind Infer(string logicalName)
    {
        var name = logicalName[(logicalName.LastIndexOf('/') + 1)..];
        if (name.StartsWith("T_") && !name.Contains("PRERENDER", StringComparison.Ordinal)) return AssetKind.Texture;
        if (name.StartsWith("DA_") || name.StartsWith("DT_") || name.Contains("Curve")) return AssetKind.Data;
        if (name.StartsWith("MP_") || name.StartsWith("MT_") || name.StartsWith("M_")) return AssetKind.Media;
        if (name.EndsWith(".ini")) return AssetKind.Config;
        if (name.Contains("LocalizeText") || name.Contains("locres")) return AssetKind.Text;
        return AssetKind.Raw;
    }
}
