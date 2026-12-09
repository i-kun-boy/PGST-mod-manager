using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PstModManager.Core;

// --------------------------------------------------------------------------- 模型
public class ModItem : INotifyPropertyChanged
{
    private int _order;
    private bool _enabled = true;   // 新导入的模组默认视为启用
    private bool _deployed;
    private List<string> _deployedFiles = new();

    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public string Screenshot { get; set; } = "";
    public string Target { get; set; } = "paks";
    public string Kind { get; set; } = "dir";
    public string SourcePath { get; set; } = "";
    public List<string> Files { get; set; } = new();

    public string SourceName => string.IsNullOrEmpty(SourcePath) ? "-" : Path.GetFileName(SourcePath);

    public int Order
    {
        get => _order;
        set { if (_order != value) { _order = value; Raise(); Raise(nameof(OrderText)); } }
    }

    public string OrderText => _order.ToString("000");

    public bool Enabled
    {
        get => _enabled;
        set { if (_enabled != value) { _enabled = value; Raise(); Raise(nameof(StateText)); Raise(nameof(StateGlyph)); } }
    }

    public bool Deployed
    {
        get => _deployed;
        set
        {
            if (_deployed == value) return;
            _deployed = value;
            Raise();
            Raise(nameof(StateText));
            Raise(nameof(StateGlyph));
        }
    }

    public List<string> DeployedFiles
    {
        get => _deployedFiles;
        set { _deployedFiles = value; Raise(); Raise(nameof(DeployedText)); Raise(nameof(FileCount)); }
    }

    public string DeployedText => _deployedFiles.Count == 0 ? "（尚未部署）" : string.Join("\n", _deployedFiles);

    public int FileCount => _deployedFiles.Count > 0 ? _deployedFiles.Count : Files.Count;

    public string StateText => !Deployed ? "未部署" : Enabled ? "已启用" : "已停用";

    public string StateGlyph => !Deployed ? "○" : Enabled ? "◆" : "◇";

    public string MetaLine
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Version)) parts.Add("v" + Version);
            if (!string.IsNullOrWhiteSpace(Author)) parts.Add(Author);
            parts.Add(Kind == "archive" ? "压缩包" : "文件夹");
            return string.Join("  ·  ", parts);
        }
    }

    private System.Windows.Media.ImageSource? _preview;

    /// <summary>预览图；没有就为 null，XAML 用 NoPreview 控制占位文字。</summary>
    public System.Windows.Media.ImageSource? PreviewImage
    {
        get => _preview;
        set { _preview = value; Raise(); Raise(nameof(NoPreview)); }
    }

    public bool NoPreview => _preview == null;

    public void LoadPreview()
    {
        try
        {
            string? shot = null;
            if (Kind == "dir" && Directory.Exists(SourcePath))
            {
                if (!string.IsNullOrWhiteSpace(Screenshot))
                {
                    var cand = Path.Combine(SourcePath, Screenshot);
                    if (File.Exists(cand)) shot = cand;
                }
                if (shot == null)
                {
                    foreach (var n in new[] { "screenshot.png", "preview.png", "screenshot.jpg", "preview.jpg" })
                    {
                        var cand = Path.Combine(SourcePath, n);
                        if (File.Exists(cand)) { shot = cand; break; }
                    }
                }
            }
            if (shot == null) { PreviewImage = null; return; }
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(shot);
            bmp.EndInit();
            bmp.Freeze();
            PreviewImage = bmp;
        }
        catch
        {
            PreviewImage = null;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>列表项的无障碍名 / 自动化名用模组名，而不是类名。</summary>
    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Key : Name;

    public void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void RefreshAll()
    {
        Raise(nameof(StateText));
        Raise(nameof(StateGlyph));
        Raise(nameof(DeployedText));
        Raise(nameof(FileCount));
        Raise(nameof(OrderText));
        Raise(nameof(MetaLine));
    }
}

// --------------------------------------------------------------------------- 配置
public class AppConfig
{
    public string game_root { get; set; } = "";
    public string game_root_rel { get; set; } = "";
    public int win_width { get; set; } = 1280;
    public int win_height { get; set; } = 780;
    public int win_posX { get; set; } = -1;
    public int win_posY { get; set; } = -1;
    public int borderlessMaximized { get; set; }
    public int sound_enabled { get; set; } = 1;
    public double sound_volume { get; set; } = 0.5;
    public string deploy_target { get; set; } = "paks";
    public string disabled_suffix { get; set; } = ".off";
    public string order_prefix { get; set; } = "zzz_";
    public string patch_suffix { get; set; } = "_P";
    public int ModUninstallPrompts { get; set; } = 1;
    public int AutoDeleteBackupFiles { get; set; }
    public string theme { get; set; } = "gothic";

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

// --------------------------------------------------------------------------- 路径识别
public class GamePaths
{
    public const string Project = "PUKEY_GODDESS_SHOT_TRICK";
    public const string AppId = "4150720";
    public static readonly string ShippingRel = $@"{Project}\Binaries\Win64\{Project}-Win64-Shipping.exe";
    public static readonly string PaksRel = $@"{Project}\Content\Paks";
    public static readonly string DeployRel = $@"{Project}\Content\Paks\~mods";

    public string ManagerDir { get; }
    public string GameRoot { get; private set; } = "";
    public string How { get; private set; } = "未识别";
    public string DataDir => Path.Combine(ManagerDir, "Data");
    public string ModLibDir => Path.Combine(ManagerDir, "mods");
    public string BackupDir => Path.Combine(ManagerDir, "backups");
    public string BinDir => Path.Combine(ManagerDir, "tools");
    public string DeployDir => Path.Combine(GameRoot, DeployRel);
    public string PaksDir => Path.Combine(GameRoot, PaksRel);
    public string LogPath => Path.Combine(DataDir, "Log.txt");

    public GamePaths(string managerDir)
    {
        ManagerDir = managerDir;
        foreach (var d in new[] { DataDir, ModLibDir, BackupDir, BinDir })
            Directory.CreateDirectory(d);
    }

    public static bool LooksLikeGameRoot(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            if (File.Exists(Path.Combine(dir, ShippingRel))) return true;
            var paks = Path.Combine(dir, PaksRel);
            return Directory.Exists(paks) && Directory.EnumerateFiles(paks, "*.utoc").Any();
        }
        catch { return false; }
    }

    /// <summary>按顺序尝试：相对配置 → 绝对配置 → 向上查找 → Steam → 盘符穷举。</summary>
    public bool Detect(AppConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.game_root_rel))
        {
            var cand = Path.GetFullPath(Path.Combine(ManagerDir, cfg.game_root_rel));
            if (LooksLikeGameRoot(cand)) { GameRoot = cand; How = $"配置中的相对路径（{cfg.game_root_rel}）"; return true; }
        }
        if (!string.IsNullOrWhiteSpace(cfg.game_root) && LooksLikeGameRoot(cfg.game_root))
        {
            GameRoot = cfg.game_root; How = "配置中的绝对路径"; return true;
        }
        var up = WalkUp(ManagerDir, 8);
        if (up != null) { GameRoot = up; How = "从管理器目录向上查找特征文件命中"; return true; }

        var steam = FromSteam();
        if (steam != null) { GameRoot = steam; How = "Steam 库 / appmanifest 扫描命中"; return true; }

        How = "未识别到游戏目录";
        return false;
    }

    public void Bind(string root, string how, AppConfig cfg)
    {
        GameRoot = root;
        How = how;
        cfg.game_root = root;
        cfg.game_root_rel = RelOrEmpty(root, ManagerDir);
        Directory.CreateDirectory(DeployDir);
    }

    private static string? WalkUp(string start, int levels)
    {
        var cur = new DirectoryInfo(start);
        for (int i = 0; i < levels && cur != null; i++)
        {
            if (LooksLikeGameRoot(cur.FullName)) return cur.FullName;
            cur = cur.Parent;
        }
        return null;
    }

    private static string RelOrEmpty(string path, string baseDir)
    {
        try
        {
            var rel = Path.GetRelativePath(baseDir, path);
            return rel.StartsWith("..") ? rel : rel;
        }
        catch { return ""; }
    }

    private static IEnumerable<string> SteamLibraries()
    {
        var roots = new List<string>();
        foreach (var (hive, key, name) in new[]
                 {
                     ("HKCU", @"Software\Valve\Steam", "SteamPath"),
                     ("HKLM", @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                 })
        {
            try
            {
                var val = hive == "HKCU"
                    ? Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)?.GetValue(name) as string
                    : Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key)?.GetValue(name) as string;
                if (!string.IsNullOrEmpty(val)) roots.Add(val!);
            }
            catch { /* 注册表读不到就跳过 */ }
        }
        roots.Add(@"C:\Program Files (x86)\Steam");
        roots.Add(@"C:\Program Files\Steam");

        var libs = new List<string>();
        foreach (var r in roots)
        {
            libs.Add(r);
            var vdf = Path.Combine(r, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            var txt = File.ReadAllText(vdf);
            foreach (Match m in Regex.Matches(txt, "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
        }
        for (char c = 'C'; c <= 'Z'; c++) libs.Add($@"{c}:\SteamLibrary");
        return libs.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string? FromSteam()
    {
        foreach (var lib in SteamLibraries())
        {
            var common = Path.Combine(lib, "steamapps", "common", Project);
            if (LooksLikeGameRoot(common)) return common;

            var acf = Path.Combine(lib, "steamapps", $"appmanifest_{AppId}.acf");
            if (!File.Exists(acf)) continue;
            var m = Regex.Match(File.ReadAllText(acf), "\"installdir\"\\s+\"([^\"]+)\"");
            if (!m.Success) continue;
            var cand = Path.Combine(lib, "steamapps", "common", m.Groups[1].Value);
            if (LooksLikeGameRoot(cand)) return cand;
        }
        return null;
    }
}

// --------------------------------------------------------------------------- 配置读写
public static class ConfigStore
{
    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppConfig Load(string dataDir)
    {
        var path = Path.Combine(dataDir, "config.json");
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Opt) ?? new AppConfig();
        }
        catch { /* 坏了就用默认值重建 */ }
        return new AppConfig();
    }

    public static void Save(string dataDir, AppConfig cfg)
    {
        Directory.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, "config.json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, Opt), new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    public static void Log(string dataDir, string message)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            var path = Path.Combine(dataDir, "Log.txt");
            var fi = new FileInfo(path);
            if (fi.Exists && fi.Length > 512 * 1024) File.Move(path, path + ".1", true);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n", Encoding.UTF8);
        }
        catch { /* 日志失败不影响主流程 */ }
    }
}

// --------------------------------------------------------------------------- mod 库
public class ModStore
{
    private readonly GamePaths _paths;
    private readonly AppConfig _cfg;
    private readonly Action<string> _log;
    public Dictionary<string, Dictionary<string, string>> Ledger { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ModStore(GamePaths paths, AppConfig cfg, Action<string> log)
    {
        _paths = paths;
        _cfg = cfg;
        _log = log;
        LoadLedger();
    }

    public string LedgerPath => Path.Combine(_paths.DataDir, "installed.ini");

    // ---------------------------------------------------------------- 账本
    private void LoadLedger()
    {
        Ledger.Clear();
        if (!File.Exists(LedgerPath)) return;
        string? section = null;
        foreach (var raw in File.ReadAllLines(LedgerPath, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
            if (line.StartsWith("[") && line.EndsWith("]"))
            {
                section = line[1..^1];
                Ledger[section] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            if (section == null) continue;
            var idx = line.IndexOf('=');
            if (idx <= 0) continue;
            Ledger[section][line[..idx].Trim()] = line[(idx + 1)..].Trim();
        }
    }

    private void SaveLedger()
    {
        var sb = new StringBuilder();
        sb.AppendLine("; 由 PST Mod Manager (WPF) 自动生成，格式与 Fluffy Manager 的 installed.ini 相同");
        foreach (var (key, d) in Ledger.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine($"[{key}]");
            foreach (var k in new[] { "ModName", "version", "author", "order", "enabled", "installtype", "target" })
                if (d.TryGetValue(k, out var v)) sb.AppendLine($"{k}={v}");
            var i = 0;
            foreach (var (k, v) in d.Where(kv => kv.Key.StartsWith("file")).OrderBy(kv => kv.Key))
                sb.AppendLine($"file{i++:000}={v}");
            foreach (var (k, v) in d.Where(kv => kv.Key.StartsWith("backup:")))
                sb.AppendLine($"{k}={v}");
            sb.AppendLine();
        }
        File.WriteAllText(LedgerPath, sb.ToString(), new UTF8Encoding(false));
    }

    private Dictionary<string, string> Entry(string key)
    {
        if (!Ledger.TryGetValue(key, out var d))
            Ledger[key] = d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return d;
    }

    private static List<string> FilesOf(Dictionary<string, string> d) =>
        d.Where(kv => kv.Key.StartsWith("file") && !kv.Key.StartsWith("backup"))
         .OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();

    // ---------------------------------------------------------------- 扫描
    public List<ModItem> Scan()
    {
        var result = new List<ModItem>();
        if (!Directory.Exists(_paths.ModLibDir)) return result;

        foreach (var item in Directory.EnumerateFileSystemEntries(_paths.ModLibDir).OrderBy(x => x))
        {
            try
            {
                if (Directory.Exists(item))
                {
                    var files = Directory.EnumerateFiles(item, "*", SearchOption.AllDirectories)
                        .Select(p => Path.GetRelativePath(item, p).Replace('\\', '/')).ToList();
                    if (files.Count == 0) continue;
                    var mod = Build(item, files, "dir");
                    result.Add(mod);
                }
                else
                {
                    var ext = Path.GetExtension(item).ToLowerInvariant();
                    if (ext is not (".zip" or ".7z" or ".rar")) continue;
                    var mod = Build(item, new List<string>(), "archive");
                    result.Add(mod);
                }
            }
            catch (Exception e)
            {
                _log($"[scan] 跳过 {Path.GetFileName(item)}: {e.Message}");
            }
        }
        return result;
    }

    private ModItem Build(string source, List<string> files, string kind)
    {
        var key = kind == "dir" ? Path.GetFileName(source) : Path.GetFileNameWithoutExtension(source);
        var meta = ReadModInfo(source, kind);
        var order = 50;
        if (meta.TryGetValue("order", out var os) && int.TryParse(os, out var parsed)) order = parsed;

        var mod = new ModItem
        {
            Key = key,
            Name = meta.TryGetValue("name", out var n) && !string.IsNullOrWhiteSpace(n) ? n : key,
            Author = meta.GetValueOrDefault("author", ""),
            Version = meta.GetValueOrDefault("version", ""),
            Description = meta.GetValueOrDefault("description", ""),
            Screenshot = meta.GetValueOrDefault("screenshot", ""),
            Target = (meta.GetValueOrDefault("target", "paks") ?? "paks").ToLowerInvariant(),
            Kind = kind,
            SourcePath = source,
            Order = order,
            Files = files.Where(f => !IsMetadata(f)).ToList(),
        };

        if (Ledger.TryGetValue(key, out var d))
        {
            if (int.TryParse(d.GetValueOrDefault("order"), out var lo)) mod.Order = lo;
            mod.Enabled = d.GetValueOrDefault("enabled", "1") == "1";
            var dir = TargetDir(mod);
            var suffix = _cfg.disabled_suffix;
            // 停用只是改名加后缀，文件仍在；两种存在形式都算“已部署”
            var deployed = FilesOf(d)
                .Where(f => File.Exists(Path.Combine(dir, f)) || File.Exists(Path.Combine(dir, f + suffix)))
                .ToList();

            // 账本损坏/缺失时按部署前缀回收：zzz_<任意序号>_<key>.*
            if (deployed.Count == 0 && Directory.Exists(dir))
            {
                var safe = Regex.Escape(Sanitize(key));
                var ps = Regex.Escape(_cfg.patch_suffix);
                var rx = new Regex(@"^[A-Za-z0-9_]+_\d{3}_" + safe + ps + @"?\.[A-Za-z0-9]+$",
                                   RegexOptions.IgnoreCase);
                deployed = Directory.EnumerateFiles(dir)
                    .Select(f => Path.GetFileName(f))
                    .Select(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? n[..^suffix.Length] : n)
                    .Where(n => rx.IsMatch(n))
                    .ToList();
                if (deployed.Count > 0)
                {
                    d["adopted"] = "1";
                    foreach (var k in d.Keys.Where(k => k.StartsWith("file")).ToList()) d.Remove(k);
                    for (int i = 0; i < deployed.Count; i++) d[$"file{i:000}"] = deployed[i];
                }
            }

            mod.DeployedFiles = deployed;
            mod.Deployed = deployed.Count > 0;
        }
        return mod;
    }

    private static bool IsMetadata(string rel)
    {
        var name = Path.GetFileName(rel).ToLowerInvariant();
        if (name is "modinfo.ini" or "readme.txt" or "readme.md" or "changelog.txt" or "license.txt") return true;
        var stem = Path.GetFileNameWithoutExtension(name);
        return stem.StartsWith("screenshot") || stem.StartsWith("preview");
    }

    private Dictionary<string, string> ReadModInfo(string source, string kind)
    {
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> lines = Array.Empty<string>();
        try
        {
            if (kind == "dir")
            {
                var path = Path.Combine(source, "modinfo.ini");
                if (!File.Exists(path))
                {
                    var nested = Directory.EnumerateFiles(source, "modinfo.ini", SearchOption.AllDirectories).FirstOrDefault();
                    if (nested != null) path = nested;
                }
                if (File.Exists(path)) lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            else
            {
                // 压缩包里的 modinfo.ini 直接从流里读，不落盘
                using var archive = SharpCompress.Archives.ArchiveFactory.Open(source);
                foreach (var entry in archive.Entries)
                {
                    if (entry.IsDirectory) continue;
                    var key = (entry.Key ?? "").Replace('\\', '/');
                    if (!key.EndsWith("modinfo.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    using var stream = entry.OpenEntryStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8, true);
                    lines = reader.ReadToEnd().Split('\n');
                    break;
                }
            }
        }
        catch (Exception e) { _log($"[modinfo] {Path.GetFileName(source)}: {e.Message}"); }

        foreach (var raw in lines)
        {
            var idx = raw.IndexOf(':');
            if (idx <= 0) continue;
            meta[raw[..idx].Trim()] = raw[(idx + 1)..].Trim();
        }
        return meta;
    }

    // ---------------------------------------------------------------- 导入
    /// <summary>把压缩包或文件夹复制进 mod 库（不动原文件），返回库内路径。</summary>
    public string ImportSource(string source)
    {
        Directory.CreateDirectory(_paths.ModLibDir);

        if (Directory.Exists(source))
        {
            var name = Path.GetFileName(source.TrimEnd('\\', '/'));
            var dst = Path.Combine(_paths.ModLibDir, name);
            var n = 1;
            while (Directory.Exists(dst))
                dst = Path.Combine(_paths.ModLibDir, $"{name}_{n++}");
            CopyDirectory(source, dst);
            _log($"[import] 目录 {source} -> {dst}");
            return dst;
        }

        if (!File.Exists(source))
            throw new FileNotFoundException("找不到要导入的文件", source);
        if (!Archive.Supported(source))
            throw new InvalidOperationException($"不支持的格式 {Path.GetExtension(source)}（支持 .zip / .7z / .rar）");

        // 先验证能读，避免把一个用不了的包收进库里
        var entries = Archive.List(source, _log);
        if (entries.Count == 0)
            throw new InvalidOperationException("压缩包里没有文件");

        var stem = Path.GetFileNameWithoutExtension(source);
        var ext = Path.GetExtension(source);
        var target = Path.Combine(_paths.ModLibDir, stem + ext);
        var k = 1;
        while (File.Exists(target) || Directory.Exists(target))
            target = Path.Combine(_paths.ModLibDir, $"{stem}_{k++}{ext}");
        File.Copy(source, target, true);
        _log($"[import] 压缩包 {source} -> {target}（{entries.Count} 个文件）");
        return target;
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var dir in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dst, Path.GetRelativePath(src, dir)));
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(dst, Path.GetRelativePath(src, file)), true);
    }

    // ---------------------------------------------------------------- 部署
    public string TargetDir(ModItem mod) =>
        mod.Target == "game" ? _paths.GameRoot : _paths.DeployDir;

    private static string Sanitize(string s)
    {
        var cleaned = Regex.Replace(s, "[^0-9A-Za-z_\\-]+", "_").Trim('_');
        // 纯中文名过一遍正则只剩 "_"，直接兜底成 "mod" 会让所有中文 mod 撞同一个
        // 部署名（互相覆盖）。按原名的哈希补尾巴，保证唯一且稳定。
        var ascii = Regex.Replace(s, "[^0-9A-Za-z\\-]", "");
        if (cleaned.Length == 0 || ascii.Length < 3)
        {
            using var md5 = MD5.Create();
            var h = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
            var tail = Convert.ToHexString(h, 0, 3).ToLowerInvariant();
            var head = cleaned.Length > 0 && cleaned != "mod" ? cleaned + "_" : "mod_";
            cleaned = head + tail;
        }
        return cleaned.Length > 42 ? cleaned[..42] : cleaned;
    }

    private string DeployName(ModItem mod, string rel)
    {
        if (mod.Target == "game") return rel.Replace('\\', '/');
        var ext = Path.GetExtension(rel).ToLowerInvariant();
        if (ext is ".utoc" or ".ucas" or ".pak")
            return $"{_cfg.order_prefix}{mod.Order:000}_{Sanitize(mod.Key)}{_cfg.patch_suffix}{ext}";
        return Path.GetFileName(rel);
    }

    public void Deploy(ModItem mod)
    {
        if (mod.Deployed) { _log($"[deploy] {mod.Name} 已部署，先卸载"); return; }

        string? tempRoot = null;
        var plan = new List<(string src, string dst)>();
        try
        {
            if (mod.Kind == "archive")
            {
                tempRoot = Path.Combine(Path.GetTempPath(), "pstmod_" + Guid.NewGuid().ToString("N"));
                Archive.Extract(mod.SourcePath, tempRoot, _log);
                var rels = Archive.List(mod.SourcePath, _log);
                var prefix = Archive.SingleRoot(rels);
                foreach (var rel in rels)
                {
                    var trimmed = prefix.Length > 0 ? rel[prefix.Length..] : rel;
                    if (IsMetadata(trimmed)) continue;
                    plan.Add((Path.Combine(tempRoot, rel.Replace('/', '\\')), Path.Combine(TargetDir(mod), DeployName(mod, trimmed))));
                }
            }
            else
            {
                foreach (var rel in mod.Files)
                    plan.Add((Path.Combine(mod.SourcePath, rel.Replace('/', '\\')),
                              Path.Combine(TargetDir(mod), DeployName(mod, rel))));
            }

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + Sanitize(mod.Key);
            var backupDir = Path.Combine(_paths.BackupDir, stamp);
            var deployed = new List<string>();
            var entry = Entry(mod.Key);
            entry["ModName"] = mod.Name;
            entry["version"] = mod.Version;
            entry["author"] = mod.Author;
            entry["order"] = mod.Order.ToString();
            entry["enabled"] = mod.Enabled ? "1" : "0";
            entry["installtype"] = "copy";
            entry["target"] = mod.Target;

            foreach (var (src, dst) in plan)
            {
                if (!File.Exists(src)) { _log($"[deploy] 缺文件，跳过 {src}"); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                if (File.Exists(dst))
                {
                    Directory.CreateDirectory(backupDir);
                    var bak = Path.Combine(backupDir, Path.GetFileName(dst));
                    File.Copy(dst, bak, true);
                    entry["backup:" + Path.GetFileName(dst)] = Path.GetRelativePath(_paths.ManagerDir, bak);
                }
                File.Copy(src, dst, true);
                deployed.Add(mod.Target == "game"
                    ? Path.GetRelativePath(_paths.GameRoot, dst)
                    : Path.GetFileName(dst));
                _log($"[deploy] {Path.GetFileName(src)} -> {dst}");
            }

            // 清掉旧的文件键，写入新的
            foreach (var k in entry.Keys.Where(k => k.StartsWith("file")).ToList()) entry.Remove(k);
            for (int i = 0; i < deployed.Count; i++) entry[$"file{i:000}"] = deployed[i];

            SaveLedger();
            mod.DeployedFiles = deployed;
            mod.Deployed = deployed.Count > 0;
        }
        finally
        {
            if (tempRoot != null) try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    public void Undeploy(ModItem mod)
    {
        var dir = TargetDir(mod);
        var suffix = _cfg.disabled_suffix;
        if (Ledger.TryGetValue(mod.Key, out var entry))
        {
            foreach (var f in FilesOf(entry))
            {
                var p = Path.Combine(dir, f);
                foreach (var cand in new[] { p, p + suffix })
                    if (File.Exists(cand)) { File.Delete(cand); _log($"[undeploy] 删除 {cand}"); }

                var bakRel = entry.GetValueOrDefault("backup:" + Path.GetFileName(f));
                if (bakRel != null)
                {
                    var bak = Path.Combine(_paths.ManagerDir, bakRel);
                    if (File.Exists(bak)) { Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.Copy(bak, p, true); _log($"[undeploy] 还原 {p}"); }
                }
            }
            Ledger.Remove(mod.Key);
            SaveLedger();
        }
        mod.DeployedFiles = new List<string>();
        mod.Deployed = false;
    }

    public void SetEnabled(ModItem mod, bool enabled)
    {
        var dir = TargetDir(mod);
        var suffix = _cfg.disabled_suffix;
        foreach (var f in mod.DeployedFiles)
        {
            var p = Path.Combine(dir, f);
            if (enabled && File.Exists(p + suffix)) File.Move(p + suffix, p, true);
            else if (!enabled && File.Exists(p)) File.Move(p, p + suffix, true);
        }
        mod.Enabled = enabled;
        var entry = Entry(mod.Key);
        entry["enabled"] = enabled ? "1" : "0";
        // 停用后文件名带 .off，账本里仍记原文件名，重启后按两者之一判断存在性
        SaveLedger();
    }

    public void SetOrder(ModItem mod, int order)
    {
        order = Math.Clamp(order, 0, 999);
        mod.Order = order;              // 先改序号，_deploy_name 才会用新序号
        var dir = TargetDir(mod);
        var renamed = new List<string>();
        foreach (var f in mod.DeployedFiles.ToList())
        {
            var oldPath = Path.Combine(dir, f);
            var disabled = !File.Exists(oldPath) && File.Exists(oldPath + _cfg.disabled_suffix);
            if (!File.Exists(oldPath) && !disabled) continue;

            var newName = DeployName(mod, f);
            var newPath = Path.Combine(dir, newName);
            if (!string.Equals(newName, f, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (File.Exists(newPath)) { _log($"[order] 目标已存在，跳过 {newName}"); renamed.Add(f); continue; }
                    if (disabled) File.Move(oldPath + _cfg.disabled_suffix, newPath + _cfg.disabled_suffix, true);
                    else File.Move(oldPath, newPath, true);
                    _log($"[order] {f} -> {newName}");
                }
                catch (Exception e) { _log($"[order] 改名失败 {f}: {e.Message}"); renamed.Add(f); continue; }
            }
            renamed.Add(newName);
        }
        mod.Order = order;
        mod.DeployedFiles = renamed.Count > 0 ? renamed : mod.DeployedFiles;
        var entry = Entry(mod.Key);
        entry["order"] = order.ToString();
        if (renamed.Count > 0)
        {
            foreach (var k in entry.Keys.Where(k => k.StartsWith("file")).ToList()) entry.Remove(k);
            for (int i = 0; i < renamed.Count; i++) entry[$"file{i:000}"] = renamed[i];
        }
        SaveLedger();
    }

    // ---------------------------------------------------------------- 冲突
    public List<(string key, string a, string b)> Conflicts(IEnumerable<ModItem> mods)
    {
        var hits = new List<(string, string, string)>();
        var owners = new Dictionary<string, (string key, string name)>(StringComparer.OrdinalIgnoreCase);

        foreach (var mod in mods.Where(m => m.Deployed))
        {
            foreach (var f in mod.DeployedFiles)
            {
                var keys = ContainerKeys(Path.Combine(TargetDir(mod), f));
                if (keys.Count == 0) keys.Add("file:" + f);
                foreach (var ck in keys)
                {
                    if (owners.TryGetValue(ck, out var owner) && owner.key != mod.Key)
                        hits.Add((ck, owner.name, mod.Name));
                    else owners[ck] = (mod.Key, mod.Name);
                }
            }
        }
        return hits;
    }

    private HashSet<string> ContainerKeys(string file)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file)) return result;
        var ext = Path.GetExtension(file).ToLowerInvariant();
        try
        {
            if (ext == ".utoc")
            {
                var exe = Path.Combine(_paths.BinDir, "retoc.exe");
                if (!File.Exists(exe)) return result;
                foreach (var line in Run(exe, $"list \"{file}\""))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2) result.Add(parts[1]);
                }
            }
            else if (ext == ".pak")
            {
                var exe = Path.Combine(_paths.BinDir, "repak.exe");
                if (!File.Exists(exe)) return result;
                foreach (var line in Run(exe, $"list \"{file}\""))
                    if (line.Trim().Length > 0) result.Add(line.Trim());
            }
        }
        catch (Exception e) { _log($"[conflict] {Path.GetFileName(file)}: {e.Message}"); }
        return result;
    }

    private static IEnumerable<string> Run(string exe, string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(exe, args)
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = System.Diagnostics.Process.Start(psi);
        if (p == null) yield break;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit(8000);
        foreach (var line in output.Split('\n')) yield return line.TrimEnd('\r');
    }

    // ---------------------------------------------------------------- 备份
    public List<(string path, string time, int count)> Backups()
    {
        var list = new List<(string, string, int)>();
        if (!Directory.Exists(_paths.BackupDir)) return list;
        foreach (var d in Directory.EnumerateDirectories(_paths.BackupDir).OrderByDescending(x => x))
            list.Add((d, Path.GetFileName(d), Directory.EnumerateFiles(d).Count()));
        return list;
    }

    public int RestoreBackup(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        int n = 0;
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            File.Copy(f, Path.Combine(_paths.DeployDir, Path.GetFileName(f)), true);
            n++;
        }
        return n;
    }

    public void LaunchGame()
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"steam://rungameid/{GamePaths.AppId}")
        { UseShellExecute = true });
    }
}

// --------------------------------------------------------------------------- 压缩包
/// <summary>
/// 解包统一走 SharpCompress（纯托管，支持 zip/7z/rar，无需外部 exe）。
/// 这样分发时只要一个 exe，不用让玩家额外装 7-Zip / WinRAR。
/// </summary>
public static class Archive
{
    public static readonly string[] Exts = { ".zip", ".7z", ".rar" };

    public static bool Supported(string path) => Exts.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>列出包内文件（相对路径，已排除目录项）。</summary>
    public static List<string> List(string path, Action<string> log)
    {
        var result = new List<string>();
        try
        {
            using var archive = SharpCompress.Archives.ArchiveFactory.Open(path);
            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory) continue;
                var key = (entry.Key ?? "").Replace('\\', '/');
                if (key.Length > 0) result.Add(key);
            }
        }
        catch (Exception e)
        {
            throw new InvalidOperationException($"读取压缩包失败：{e.Message}");
        }
        if (result.Count == 0) throw new InvalidOperationException("压缩包是空的，或者格式不受支持");
        return result;
    }

    /// <summary>解压到目录（保持包内相对结构，且阻断越界路径）。</summary>
    public static void Extract(string path, string dest, Action<string> log)
    {
        Directory.CreateDirectory(dest);
        var destFull = Path.GetFullPath(dest);
        using var archive = SharpCompress.Archives.ArchiveFactory.Open(path);
        foreach (var entry in archive.Entries)
        {
            if (entry.IsDirectory) continue;
            var rel = (entry.Key ?? "").Replace('\\', '/');
            if (rel.Length == 0) continue;
            var target = Path.GetFullPath(Path.Combine(destFull, rel));
            if (!target.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
            {
                log($"[archive] 跳过越界条目 {rel}");
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.OpenEntryStream();
            using var output = File.Create(target);
            input.CopyTo(output);
        }
    }

    public static string SingleRoot(List<string> entries)
    {
        if (entries.Count == 0) return "";
        var tops = entries.Select(e => e.Split('/')[0]).Distinct().ToList();
        if (tops.Count == 1 && entries.All(e => e.Contains('/'))) return tops[0] + "/";
        return "";
    }
}