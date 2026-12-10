namespace PstModSdk;

/// <summary>SDK 统一错误码。所有 API 通过 <see cref="SdkException"/> 抛出，或以 <c>SdkResult</c> 返回。</summary>
public static class SdkError
{
    /// <summary>成功。</summary>
    public const int Ok = 0;

    /// <summary>资源不存在：逻辑名打错，或资产确实不在游戏里。</summary>
    public const int AssetNotFound = 1001;

    /// <summary>资源已损坏：文件头/长度校验不过（如尾部 12B 元数据缺失）。</summary>
    public const int AssetCorrupted = 1002;

    /// <summary>格式不支持：解析器不认识这个资产的子格式。</summary>
    public const int FormatUnsupported = 1003;

    /// <summary>参数非法：逻辑资源名格式错（必须以 /Game/ 开头或为 mod 内相对路径）。</summary>
    public const int InvalidArgument = 1004;

    /// <summary>mod 清单缺失或字段非法（modinfo.ini / mod.json 解析失败）。</summary>
    public const int ManifestInvalid = 2001;

    /// <summary>依赖的 mod 不存在。</summary>
    public const int DependencyMissing = 2002;

    /// <summary>依赖版本不满足（<c>&gt;=x.y.z</c> 之类）。</summary>
    public const int DependencyVersionMismatch = 2003;

    /// <summary>依赖成环，无可用拓扑序。</summary>
    public const int DependencyCycle = 2004;

    /// <summary>两个及以上 mod 覆盖同一资产且 order 相同，无法判定胜者。</summary>
    public const int OverrideAmbiguous = 2005;

    /// <summary>游戏根目录未识别（Shipping.exe / utoc 缺失）。</summary>
    public const int GameRootNotFound = 3001;

    /// <summary>外部工具（retoc/repak/texconv）执行失败。</summary>
    public const int ToolFailed = 3002;

    /// <summary>打包/部署 IO 失败（磁盘满、句柄占用——游戏开着时 .ucas 会被锁）。</summary>
    public const int IoFailed = 3003;

    /// <summary>容器校验失败（retoc verify 不过）。</summary>
    public const int ContainerInvalid = 3004;

    /// <summary>订阅的变更通知通道已关闭（多见于 mod 卸载后仍持有 handle）。</summary>
    public const int SubscriptionClosed = 4001;

    /// <summary>SDK 尚未初始化（未调用 <c>PstSdk.Initialize</c>）。</summary>
    public const int NotInitialized = 5001;

    /// <summary>句柄已释放（release 后继续 get）。</summary>
    public const int HandleReleased = 5002;

    /// <summary>热重载失败（资产被占用或临时文件冲突）。</summary>
    public const int HotReloadFailed = 5003;
}

/// <summary>SDK 异常：带错误码 + 出错资源名 + 人话说明。</summary>
public class SdkException : Exception
{
    public int Code { get; }
    public string Resource { get; }

    public SdkException(int code, string resource, string message) : base($"[{code}] {resource}: {message}")
    {
        Code = code;
        Resource = resource;
    }

    public static SdkException AssetNotFound(string name, string detail = "") =>
        new(SdkError.AssetNotFound, name, $"资源不存在。{detail}");

    public static SdkException AssetCorrupted(string name, string detail = "") =>
        new(SdkError.AssetCorrupted, name, $"资产损坏。{detail}");

    public static SdkException InvalidArgument(string name, string detail = "") =>
        new(SdkError.InvalidArgument, name, $"参数非法。{detail}");

    public static SdkException ManifestInvalid(string name, string detail = "") =>
        new(SdkError.ManifestInvalid, name, $"清单非法。{detail}");

    public static SdkException IoFailed(string name, string detail) =>
        new(SdkError.IoFailed, name, detail);
}
