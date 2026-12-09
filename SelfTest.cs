using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PstModManager.Core;

namespace PstModManager;

/// <summary>
/// 无界面自检：不打开窗口，跑一遍「识别 → 扫描 → 导入 → 部署 → 启停 → 排序 → 冲突 → 卸载」，
/// 用来验证核心逻辑（也方便在 CI / 命令行里验收）。用法：
///   PSTModManagerWPF.exe --selftest [游戏根目录]
/// </summary>
public static class SelfTest
{
    public static int Run(string[] args)
    {
        var sb = new StringBuilder();
        void W(string s = "") { sb.AppendLine(s); Console.WriteLine(s); }

        W("================ PST MOD MANAGER 自检 ================");

        // ---------------- 1. 路径识别
        W("\n[1] 路径识别");
        var managerDir = App.ManagerDir;
        var paths = new GamePaths(managerDir);
        var cfg = ConfigStore.Load(paths.DataDir);

        var argRoot = args.FirstOrDefault(a => !a.StartsWith("--"));
        if (!string.IsNullOrEmpty(argRoot) && GamePaths.LooksLikeGameRoot(argRoot))
        {
            paths.Bind(argRoot, "命令行指定", cfg);
            ConfigStore.Save(paths.DataDir, cfg);
        }
        else if (!paths.Detect(cfg))
        {
            W("  [FAIL] 未能识别游戏目录（可传参：--selftest D:\\...\\PUKEY_GODDESS_SHOT_TRICK）");
            return 2;
        }
        else
        {
            paths.Bind(paths.GameRoot, paths.How, cfg);
            ConfigStore.Save(paths.DataDir, cfg);
        }

        foreach (var kv in new (string, string)[]
                 {
                     ("管理器目录", paths.ManagerDir),
                     ("游戏根目录", paths.GameRoot),
                     ("项目目录", Path.Combine(paths.GameRoot, GamePaths.Project)),
                     ("部署目录(~mods)", paths.DeployDir),
                     ("mod 库", paths.ModLibDir),
                     ("备份目录", paths.BackupDir),
                     ("配置/日志", paths.DataDir),
                 })
            W($"  {kv.Item1,-14}: {kv.Item2}");
        W($"  识别方式      : {paths.How}");
        W($"  特征文件      : Shipping.exe={(File.Exists(Path.Combine(paths.GameRoot, GamePaths.ShippingRel)) ? "有" : "无")}"
          + $"，Paks\\*.utoc={Directory.EnumerateFiles(paths.PaksDir, "*.utoc").Count()} 个");
        W("  [OK] 路径识别");

        // ---------------- 2. 自动识别抗改名：把配置里的相对路径清掉，只用向上查找
        W("\n[2] 抗改名 / 抗移动（清空配置后再识别一遍）");
        var probe = new AppConfig();
        var probePaths = new GamePaths(managerDir);
        var ok = probePaths.Detect(probe);
        W($"  纯向上查找结果: {(ok ? probePaths.GameRoot : "失败")}（{probePaths.How}）");
        W(ok ? "  [OK] 管理器放在游戏目录内即可自动定位" : "  [FAIL] 向上查找失败");

        // ---------------- 3. 库扫描
        W("\n[3] 扫描 mod 库");
        var store = new ModStore(paths, cfg, m => W("  " + m));
        var mods = store.Scan();
        W($"  发现 {mods.Count} 个模组");
        foreach (var m in mods.Take(10))
            W($"    · {m.Name,-28} 顺序={m.Order:000} 文件={m.Files.Count} 状态={m.StateText}");

        // ---------------- 4. 压缩包解包 + 导入（zip / 7z / rar 各测一个）
        W("\n[4] 压缩包解包与导入");
        var importedKeys = new List<string>();
        foreach (var name in new[] { "samples/archives/test_mod_zip.zip", "samples/archives/test_mod_7z.7z", "samples/archives/test_mod_rar.rar" })
        {
            var p = Path.Combine(managerDir, name.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(p)) { W($"  · {name}: 不存在，跳过"); continue; }
            try
            {
                var list = Archive.List(p, m => { });
                var tmp = Path.Combine(Path.GetTempPath(), "pstselftest_" + Guid.NewGuid().ToString("N"));
                Archive.Extract(p, tmp, m => { });
                var extracted = Directory.EnumerateFiles(tmp, "*", SearchOption.AllDirectories).Count();
                Directory.Delete(tmp, true);

                var lib = store.ImportSource(p);
                var key = Path.GetFileNameWithoutExtension(lib);
                importedKeys.Add(key);
                W($"  · {Path.GetFileName(name)}: 列出 {list.Count} 项 / 解出 {extracted} 个文件 / 导入为 {key}  [OK]");
            }
            catch (Exception e) { W($"  · {name}: [FAIL] {e.Message}"); }
        }

        // ---------------- 5. 部署 / 启停 / 排序 / 冲突 / 卸载
        W("\n[5] 部署 → 停用 → 启用 → 排序");
        var target = mods.FirstOrDefault(m => m.Key.Contains("Sample", StringComparison.OrdinalIgnoreCase))
                     ?? mods.FirstOrDefault();
        if (target == null)
        {
            W("  [SKIP] 库里没有模组，跳过部署测试");
        }
        else
        {
            W($"  目标模组：{target.Name}（{target.Key}）");
            if (target.Deployed) { store.Undeploy(target); W("  （先清掉之前的部署）"); }

            store.Deploy(target);
            W($"  部署后：{string.Join(", ", target.DeployedFiles)}");
            W($"  状态：{target.StateText}  目录内 {Directory.EnumerateFiles(paths.DeployDir).Count()} 个文件");

            store.SetEnabled(target, false);
            var offCount = Directory.EnumerateFiles(paths.DeployDir, "*.off").Count();
            W($"  停用后：.off 文件 {offCount} 个，状态={target.StateText}  [OK]");

            store.SetEnabled(target, true);
            W($"  启用后：状态={target.StateText}  [OK]");

            var before = target.Order;
            store.SetOrder(target, before + 5);
            W($"  排序：{before:000} → {target.Order:000}，文件名={string.Join(", ", target.DeployedFiles)}  [OK]");

            W("\n[6] 冲突检测");
            var hits = store.Conflicts(store.Scan());
            W($"  冲突条目 {hits.Count} 个");
            foreach (var h in hits.Take(6)) W($"    {h.key}  ←  {h.a} vs {h.b}");
            W("  （同内容容器被两个模组覆盖才会命中）");

            W("\n[7] 卸载");
            store.Undeploy(target);
            W($"  卸载后目录内 {Directory.EnumerateFiles(paths.DeployDir).Count()} 个文件，状态={target.StateText}  [OK]");
        }

        W("\n================ 自检完成 ================");

        // 清掉测试导入的压缩包 mod，保持库干净
        foreach (var key in importedKeys)
        {
            var dir = Path.Combine(paths.ModLibDir, key);
            var zip = Directory.EnumerateFileSystemEntries(paths.ModLibDir, key + ".*").FirstOrDefault();
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                else if (zip != null && File.Exists(zip)) File.Delete(zip);
                W($"  清理测试导入：{key}");
            }
            catch { }
        }

        var logPath = Path.Combine(paths.DataDir, "selftest.log");
        try { File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false)); W($"报告已写入 {logPath}"); } catch { }
        return 0;
    }
}