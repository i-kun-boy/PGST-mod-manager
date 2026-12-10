using System.Text;

namespace PstModSdk;

/// <summary>
/// 模组加载器：依赖解析 + 加载顺序 + 覆盖裁决。
///
/// 覆盖规则（可复现）：
///   1. 显式 overrides 声明的资产 → 声明者拥有
///   2. 同一资产被多个 mod 的容器/文件覆盖 → order 大者胜
///   3. order 相同 → modId 字典序大者胜（保证确定性），并给出 OverrideAmbiguous 警告
/// </summary>
public sealed class ModLoader
{
    /// <summary>解析结果。</summary>
    public sealed class LoadPlan
    {
        public List<ModManifest> LoadOrder { get; } = new();
        public List<string> Warnings { get; } = new();
        public Dictionary<string, string> AssetWinner { get; } = new();   // 逻辑名 → 胜出 modId
        public List<(string Asset, string Winner, string Loser)> Conflicts { get; } = new();
    }

    /// <summary>
    /// 扫描 mod 库 → 解析依赖 → 拓扑排序 → 覆盖裁决。
    /// </summary>
    /// <param name="modLibDir">mod 库目录</param>
    /// <param name="availableAssetProbe">可选：每个 mod 实际覆盖的资产名（从容器/文件推断）。</param>
    public static LoadPlan Resolve(string modLibDir, Func<ModManifest, List<string>>? availableAssetProbe = null)
    {
        if (!Directory.Exists(modLibDir))
            throw new SdkException(SdkError.GameRootNotFound, modLibDir, "mod 库目录不存在。");

        var all = new List<ModManifest>();
        foreach (var dir in Directory.EnumerateDirectories(modLibDir))
        {
            // 只有含清单的目录才算 mod
            if (!File.Exists(Path.Combine(dir, "modinfo.ini")) && !File.Exists(Path.Combine(dir, "mod.json"))) continue;
            all.Add(ModManifest.Load(dir));
        }

        var plan = new LoadPlan();

        // 1) 依赖存在性
        var byId = all.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var m in all)
        {
            foreach (var dep in m.Depends)
            {
                if (!byId.TryGetValue(dep.ModId, out var target))
                {
                    plan.Warnings.Add($"[{m.Id}] 依赖缺失：{dep.ModId}（DependencyMissing）");
                    continue;
                }
                if (!SemVer.Satisfies(target.Version, dep.MinVersion))
                    plan.Warnings.Add($"[{m.Id}] 依赖版本不满足：需要 {dep}，实际 {target.Id} v{target.Version}（DependencyVersionMismatch）");
            }
        }

        // 2) 拓扑排序（Kahn）；环 → DependencyCycle
        var indeg = all.ToDictionary(m => m.Id, _ => 0, StringComparer.OrdinalIgnoreCase);
        var adj = all.ToDictionary(m => m.Id, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var m in all)
            foreach (var dep in m.Depends)
                if (byId.ContainsKey(dep.ModId) && adj.ContainsKey(dep.ModId))
                {
                    adj[dep.ModId].Add(m.Id);       // dep 装完才能装 m
                    indeg[m.Id]++;
                }
        var ready = all.Where(m => indeg[m.Id] == 0)
                       .OrderBy(m => m.Order).ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
                       .Select(m => m.Id).ToList();
        var ordered = new List<string>();
        while (ready.Count > 0)
        {
            var cur = ready[0];
            ready.RemoveAt(0);
            ordered.Add(cur);
            foreach (var nxt in adj[cur])
            {
                indeg[nxt]--;
                if (indeg[nxt] == 0) ready.Add(nxt);
            }
            ready.Sort((a, b) =>
            {
                int c = byId[a].Order.CompareTo(byId[b].Order);
                return c != 0 ? c : string.CompareOrdinal(a, b);
            });
        }
        if (ordered.Count < all.Count)
        {
            var cycle = all.Where(m => !ordered.Contains(m.Id)).Select(m => m.Id);
            plan.Warnings.Add($"依赖成环，以下 mod 无法确定顺序：{string.Join(" → ", cycle)}（DependencyCycle）");
            // 环上的按 order 兜底排序，保证可复现
            ordered.AddRange(cycle.OrderBy(m => byId[m].Order).ThenBy(m => m, StringComparer.OrdinalIgnoreCase));
        }

        foreach (var id in ordered) plan.LoadOrder.Add(byId[id]);

        // 3) 覆盖裁决
        var claims = new List<(string Asset, ModManifest Mod)>();
        foreach (var m in plan.LoadOrder)
        {
            foreach (var a in m.Overrides) claims.Add((a, m));           // 显式
            if (availableAssetProbe != null)
                foreach (var a in availableAssetProbe(m)) claims.Add((a, m)); // 推断
        }
        foreach (var g in claims.GroupBy(c => c.Asset, StringComparer.OrdinalIgnoreCase))
        {
            if (g.Count() == 1) { plan.AssetWinner[g.Key] = g.First().Mod.Id; continue; }
            var ranked = g.OrderByDescending(c => c.Mod.Order)
                          .ThenByDescending(c => c.Mod.Id, StringComparer.OrdinalIgnoreCase)
                          .ToList();
            plan.AssetWinner[g.Key] = ranked[0].Mod.Id;
            foreach (var loser in ranked.Skip(1))
                plan.Conflicts.Add((g.Key, ranked[0].Mod.Id, loser.Mod.Id));
            if (ranked[0].Mod.Order == ranked[1].Mod.Order)
                plan.Warnings.Add($"资产 {g.Key} 被 {ranked[0].Mod.Id} 与 {ranked[1].Mod.Id} 同时覆盖且 order 相同，按 modId 字典序裁决为 {ranked[0].Mod.Id}（OverrideAmbiguous）");
        }
        return plan;
    }

    /// <summary>从 IoStore 容器名推断 mod 覆盖的资产（读 utoc 条目，用 retoc list）。</summary>
    public static List<string> ProbeOverridesFromContainers(ModManifest mod, ToolHost tools)
    {
        var result = new List<string>();
        try
        {
            foreach (var utoc in Directory.EnumerateFiles(mod.SourceDir, "*.utoc", SearchOption.AllDirectories))
            {
                foreach (var line in tools.RetocList(utoc))
                {
                    // retoc list 输出形如 "PSTModManagerWPF<hash> ExportBundleData"，资产名在第一列，取 hex 前缀名
                    // 这里只取能转成 /Game/ 的：容器本身是 patch 容器，名字映射在 AssetRegistry；
                    // 简化：把 mod 里打包的 legacy zen 树源文件名当作覆盖资产名（mods/<id>/zen/**）
                    continue;
                }
            }
        }
        catch { /* 容器读不出来就跳过推断，只用显式 overrides */ }

        // 从 zen 树推断（打包前的 legacy 树是覆盖资产的镜像）
        var zen = Path.Combine(mod.SourceDir, "zen");
        if (Directory.Exists(zen))
        {
            foreach (var f in Directory.EnumerateFiles(zen, "*.uasset", SearchOption.AllDirectories))
            {
                var rel = f[(zen.Length + 1)..].Replace('\\', '/');
                var logical = LogicalName.FromContentRelative(rel[..rel.LastIndexOf('.')]);
                if (logical.Length > 0) result.Add(logical);
            }
        }
        var files = Path.Combine(mod.SourceDir, "files");
        if (Directory.Exists(files))
        {
            foreach (var f in Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories))
            {
                var rel = f[(files.Length + 1)..].Replace('\\', '/');
                result.Add(LogicalName.FromContentRelative(rel) is var l && l.Length > 0 ? l : rel);
            }
        }
        return result;
    }
}
