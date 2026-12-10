using PstModSdk;
using Xunit;

/// <summary>容器抽取集成测试：真实 retoc 调用链（需要本机游戏 + tools）。</summary>
public class VanillaReadTests
{
    [Fact]
    public void ReadVanilla_MediaSource_From_Container()
    {
        var gameRoot = @"D:\SteamLibrary\steamapps\common\PUKEY_GODDESS_SHOT_TRICK";
        var rt = new SdkRuntime();
        rt.Initialize(gameRoot, Path.Combine(gameRoot, "PSTModManagerWPF", "mods"), @"D:\PST_MODKIT\tools\retoc");
        Tools.ToolDir = @"D:\PST_MODKIT\tools\retoc"; // retoc 在这个目录，repak 同级也要有
        var h = rt.ReadVanilla("/Game/Bacchus/Movie/Logo/T_PRERENDER_OP_SC");
        Assert.NotNull(h);
        var path = FStringCodec.ParseMediaSource(h!.Bytes!);
        Assert.StartsWith("./Bacchus/Movie/Logo/", path);
        Assert.EndsWith(".mp4", path);
        // 打印Warnings辅助诊断
        foreach (var w in rt.Warnings) Console.WriteLine("WARN: " + w);
    }
}
