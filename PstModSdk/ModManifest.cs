using System.Text;

namespace PstModSdk;

/// <summary>
/// mod 清单 v2。兼容旧版（只有 modinfo.ini 或只有 mod.json），新字段全部可选。
///
/// modinfo.ini（推荐）：
///   name: 我的mod
///   description: 说明
///   author: you
///   version: 1.0.0          ← semver
///   order: 300              ← 部署顺序（兼容旧版，覆盖裁决用）
///   target: paks | game
///   screenshot: screenshot.png
///   depends: OtherMod>=1.2.0;AnotherMod    ← 分号分隔，可带版本约束
///   provides: my-textures   ← 可选的覆盖命名空间（避免同名冲突）
///   overrides: /Game/Bacchus/Art/UI/Common/Texture/title03_Button_Normal;T_BOTTLE_Aura
///              ← 显式声明本 mod 覆盖的逻辑资源名（分号分隔；不写则按容器内容自动推断）
///   api: 1.0                ← 需要的 SDK 兼容层版本
///
/// mod.json（旧版兼容）：version/name/description/loadOrder/author/files_dir
/// </summary>
public sealed class ModManifest
{
    public string Id { get; set; } = "";          // 目录名（唯一键）
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public int Order { get; set; } = 300;
    public string Target { get; set; } = "paks";  // paks | game
    public string Screenshot { get; set; } = "";
    public List<DependencyRef> Depends { get; set; } = new();
    public string? Provides { get; set; }
    public List<string> Overrides { get; set; } = new();
    public string ApiVersion { get; set; } = "1.0";
    public string SourceDir { get; set; } = "";   // mod 库里的绝对目录
    public List<string> Warnings { get; set; } = new();

    public static ModManifest Load(string modDir)
    {
        var ini = Path.Combine(modDir, "modinfo.ini");
        var json = Path.Combine(modDir, "mod.json");
        if (File.Exists(ini)) return FromIni(ini, modDir);
        if (File.Exists(json)) return FromJson(json, modDir);
        throw SdkException.ManifestInvalid(Path.GetFileName(modDir), $"目录里既没有 modinfo.ini 也没有 mod.json：{modDir}");
    }

    private static ModManifest FromIni(string path, string modDir)
    {
        var m = new ModManifest { Id = Path.GetFileName(modDir.TrimEnd('\\', '/')), SourceDir = modDir };
        string[] lines;
        try { lines = File.ReadAllLines(path, Encoding.UTF8); }
        catch (Exception e) { throw SdkException.ManifestInvalid(m.Id, $"modinfo.ini 读取失败：{e.Message}"); }
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            int c = line.IndexOf(':');
            if (c <= 0) continue;
            var key = line[..c].Trim().ToLowerInvariant();
            var val = line[(c + 1)..].Trim();
            switch (key)
            {
                case "name": m.Name = val; break;
                case "description": m.Description = val; break;
                case "author": m.Author = val; break;
                case "version": m.Version = val; break;
                case "order": if (int.TryParse(val, out var o)) m.Order = o; break;
                case "target": m.Target = val.ToLowerInvariant(); break;
                case "screenshot": m.Screenshot = val; break;
                case "api": m.ApiVersion = val; break;
                case "provides": m.Provides = val; break;
                case "depends":
                    foreach (var part in val.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        m.Depends.Add(DependencyRef.Parse(part));
                    break;
                case "overrides":
                    foreach (var part in val.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        m.Overrides.Add(part);
                    break;
            }
        }
        if (m.Name.Length == 0) m.Name = m.Id;
        if (m.Target is not ("paks" or "game"))
            throw SdkException.ManifestInvalid(m.Id, $"target 只能是 paks|game，当前 '{m.Target}'。");
        return m;
    }

    private static ModManifest FromJson(string path, string modDir)
    {
        var m = new ModManifest { Id = Path.GetFileName(modDir.TrimEnd('\\', '/')), SourceDir = modDir };
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            m.Name = GetString(root, "name", m.Id);
            m.Description = GetString(root, "description", "");
            m.Author = GetString(root, "author", "");
            m.Version = GetString(root, "version", "1.0.0");
            if (root.TryGetProperty("loadOrder", out var lo) && lo.TryGetInt32(out var ord)) m.Order = ord;
            m.Target = GetString(root, "target", "paks").ToLowerInvariant();
            m.ApiVersion = GetString(root, "api", "1.0");
            if (root.TryGetProperty("depends", out var dep))
            {
                foreach (var d in dep.EnumerateArray())
                {
                    var s = d.GetString() ?? "";
                    if (s.Length > 0) m.Depends.Add(DependencyRef.Parse(s));
                }
            }
            if (root.TryGetProperty("overrides", out var ov))
                foreach (var o in ov.EnumerateArray()) m.Overrides.Add(o.GetString() ?? "");
        }
        catch (Exception e)
        {
            throw SdkException.ManifestInvalid(m.Id, $"mod.json 解析失败：{e.Message}");
        }
        if (m.Name.Length == 0) m.Name = m.Id;
        return m;
    }

    private static string GetString(System.Text.Json.JsonElement root, string key, string def)
    {
        if (root.TryGetProperty(key, out var v))
        {
            var s = v.ToString();
            if (!string.IsNullOrEmpty(s)) return s;
        }
        return def;
    }
}

/// <summary>依赖引用：OtherMod&gt;=1.2.0 之类。</summary>
public sealed class DependencyRef
{
    public string ModId { get; set; } = "";
    public string MinVersion { get; set; } = "";   // 空 = 任意

    public static DependencyRef Parse(string s)
    {
        s = s.Trim();
        var r = new DependencyRef();
        int i = s.IndexOf(">=", StringComparison.Ordinal);
        if (i > 0) { r.ModId = s[..i].Trim(); r.MinVersion = s[(i + 2)..].Trim(); }
        else if (s.Contains('>', StringComparison.Ordinal) || s.Contains('<', StringComparison.Ordinal))
            throw SdkException.ManifestInvalid(s, "依赖版本约束只支持 >=（最小版本）。");
        else r.ModId = s;
        if (r.ModId.Length == 0) throw SdkException.ManifestInvalid(s, "依赖的 mod 名为空。");
        return r;
    }

    public override string ToString() => MinVersion.Length > 0 ? $"{ModId}>={MinVersion}" : ModId;
}

/// <summary>semver 比较（忽略 build 元数据）。</summary>
public static class SemVer
{
    public static bool Satisfies(string version, string minVersion)
    {
        if (string.IsNullOrEmpty(minVersion)) return true;
        return Compare(version, minVersion) >= 0;
    }

    public static int Compare(string a, string b)
    {
        var pa = ParseCore(a);
        var pb = ParseCore(b);
        for (int i = 0; i < 3; i++)
        {
            if (pa[i] != pb[i]) return pa[i].CompareTo(pb[i]);
        }
        return 0;
    }

    private static int[] ParseCore(string v)
    {
        var core = v.Split('+')[0].Split('-')[0];
        var parts = core.Split('.');
        var nums = new int[3];
        for (int i = 0; i < 3 && i < parts.Length; i++)
            if (!int.TryParse(parts[i], out nums[i])) nums[i] = 0;
        return nums;
    }
}
