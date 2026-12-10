using System.Collections.Concurrent;
using System.Text;

namespace PstModSdk;

/// <summary>资产句柄：get 拿到的对象。release 后再访问抛 HandleReleased。</summary>
public sealed class AssetHandle
{
    internal string LogicalName { get; }
    internal AssetKind Kind { get; }
    internal byte[]? RawBytes { get; }
    /// <summary>原始字节（测试与高级用户可读）。</summary>
    public byte[]? Bytes => RawBytes;
    internal AssetLayer Source { get; set; }   // 本数据来自哪一层
    public string SourceModId { get; internal set; } = "";
    private int _released;

    internal AssetHandle(string name, AssetKind kind, byte[]? raw, AssetLayer layer)
    {
        LogicalName = name; Kind = kind; RawBytes = raw; Source = layer;
    }

    /// <summary>本资产当前由哪一层提供。</summary>
    public string Layer => Source.ToString();

    /// <summary>提供本资产的 mod id（原版资产为空串）。</summary>
    public string ProviderMod => SourceModId;

    public bool IsReleased => Volatile.Read(ref _released) != 0;

    /// <summary>释放句柄（缓存不删，只解除订阅资格）。</summary>
    public void Release() => Interlocked.Exchange(ref _released, 1);

    internal void ThrowIfReleased()
    {
        if (IsReleased) throw new SdkException(SdkError.HandleReleased, LogicalName, "句柄已释放，不能再访问。");
    }

    /// <summary>按当前种类的强类型视图。</summary>
    public T? As<T>() where T : class
    {
        ThrowIfReleased();
        if (RawBytes is null) return null;
        if (typeof(T) == typeof(byte[])) return (T)(object)RawBytes;
        if (typeof(T) == typeof(string)) return (T)(object)Encoding.UTF8.GetString(RawBytes);
        if (typeof(T) == typeof(TextureCodec.TexInfo) && Kind == AssetKind.Texture)
            return (T)(object)TextureCodec.Parse(RawBytes)!;
        return null;
    }
}

/// <summary>数据来自哪一层（回退机制）。</summary>
public enum AssetLayer
{
    /// <summary>mod 覆盖层（胜出的 mod）。</summary>
    ModOverride,
    /// <summary>游戏原版容器/文件。</summary>
    Vanilla,
    /// <summary>mod 内自有资源（mod:/ 名）。</summary>
    ModInternal,
}

/// <summary>资产变更事件。</summary>
public sealed class AssetChangedEventArgs : EventArgs
{
    public string LogicalName { get; init; } = "";
    public string ChangedByMod { get; init; } = "";
    public AssetLayer NewLayer { get; init; }
}

/// <summary>
/// 核心 API：资产读写门面。
///   load / get / query / subscribe / release —— 全部只收逻辑资源名。
///   内部：三层回退（mod 覆盖层 → mod 内资源 → 原版）+ LRU 缓存 + 变更通知。
/// </summary>
public sealed class AssetApi
{
    private readonly SdkRuntime _rt;
    private readonly ConcurrentDictionary<string, AssetHandle> _cache = new();
    private readonly ConcurrentDictionary<string, List<IObserver<AssetChangedEventArgs>>> _subs = new();
    private readonly int _cacheCapacity;

    internal AssetApi(SdkRuntime rt, int cacheCapacity = 256)
    {
        _rt = rt;
        _cacheCapacity = cacheCapacity;
    }

    // ------------------------------------------------------------ load

    /// <summary>
    /// 加载资产（带缓存）。命中缓存直接返回；未命中按回退序解析。
    /// </summary>
    /// <param name="logicalName">逻辑资源名：/Game/... 或 mod:/&lt;modId&gt;/relative/path</param>
    /// <exception cref="SdkException">AssetNotFound / AssetCorrupted / InvalidArgument</exception>
    public AssetHandle Load(string logicalName)
    {
        _rt.ThrowIfNotReady();
        var name = LogicalName.Normalize(logicalName);
        if (_cache.TryGetValue(name, out var hit) && !hit.IsReleased) return hit;
        var h = Resolve(name);
        CachePut(name, h);
        return h;
    }

    /// <summary>异步加载。</summary>
    public Task<AssetHandle> LoadAsync(string logicalName, CancellationToken ct = default) =>
        Task.Run(() => Load(logicalName), ct);

    // ------------------------------------------------------------ get（类型化便捷）

    /// <summary>取贴图信息（格式/尺寸/块数据）。</summary>
    public TextureCodec.TexInfo GetTextureInfo(string logicalName)
    {
        var h = Load(logicalName);
        h.ThrowIfReleased();
        var info = TextureCodec.Parse(h.RawBytes!);
        if (info is null)
            throw SdkException.AssetCorrupted(logicalName, "Texture2D 头解析失败（PF_ 串或尺寸字段非法）。");
        return info;
    }

    /// <summary>取贴图块数据（裸 DXT/BC 字节）。</summary>
    public byte[] GetTextureBlocks(string logicalName)
    {
        var info = GetTextureInfo(logicalName);
        return TextureCodec.ExtractBlocks(Load(logicalName).RawBytes!, info);
    }

    /// <summary>取文本资产里全部 FString（按关键词过滤）。</summary>
    public List<(int Offset, string Value)> QueryText(string logicalName, string keyword) =>
        FStringCodec.FindFStrings(Load(logicalName).RawBytes ?? Array.Empty<byte>(), keyword);

    /// <summary>取 FileMediaSource 引用的影片相对路径。</summary>
    public string GetMediaTarget(string logicalName) => FStringCodec.ParseMediaSource(Load(logicalName).RawBytes!);

    /// <summary>取 DataAsset 的原始 uexp 字节（无结构化解析的兜底）。</summary>
    public byte[] GetDataRaw(string logicalName) => Load(logicalName).RawBytes ?? Array.Empty<byte>();

    // ------------------------------------------------------------ query

    /// <summary>按子串查资产（在资产索引里搜，返回逻辑名列表）。</summary>
    public List<string> Query(string nameSubstring, int limit = 80)
    {
        _rt.ThrowIfNotReady();
        return _rt.Index
            .Where(p => p.Contains(nameSubstring, StringComparison.OrdinalIgnoreCase))
            .Take(limit)
            .ToList();
    }

    /// <summary>查询某资产当前被谁提供。</summary>
    public (string? WinnerMod, AssetLayer Layer) QueryProvider(string logicalName)
    {
        var name = LogicalName.Normalize(logicalName);
        if (_rt.Plan.AssetWinner.TryGetValue(name, out var mod))
            return (mod, AssetLayer.ModOverride);
        return (null, AssetLayer.Vanilla);
    }

    /// <summary>查询加载计划（给管理器 UI / 调试）。</summary>
    public ModLoader.LoadPlan QueryPlan() => _rt.Plan;

    // ------------------------------------------------------------ subscribe

    /// <summary>订阅资产变更（mod 被部署/停用/卸载导致覆盖关系变化时触发）。</summary>
    public IDisposable Subscribe(string logicalName, Action<AssetChangedEventArgs> onChange)
    {
        _rt.ThrowIfNotReady();
        var name = LogicalName.Normalize(logicalName);
        var obs = new Observer(onChange);
        _subs.AddOrUpdate(name, _ => new List<IObserver<AssetChangedEventArgs>> { obs },
            (_, list) => { list.Add(obs); return list; });
        return new Unsubscriber(this, name, obs);
    }

    internal void NotifyChanged(string logicalName, string modId, AssetLayer layer)
    {
        if (!_subs.TryGetValue(logicalName, out var list)) return;
        var ev = new AssetChangedEventArgs { LogicalName = logicalName, ChangedByMod = modId, NewLayer = layer };
        foreach (var o in list.ToList()) o.OnNext(ev);
    }

    // ------------------------------------------------------------ release

    /// <summary>释放句柄（内存缓存保留；release 后再访问该句柄抛 HandleReleased）。</summary>
    public void Release(AssetHandle handle) => handle.Release();

    /// <summary>清空缓存（部署/卸载 mod 后由管理器调用；同时触发订阅通知）。</summary>
    public void InvalidateAll(string? changedByMod = null)
    {
        foreach (var key in _cache.Keys.ToList())
        {
            if (_cache.TryRemove(key, out var h)) h.Release();
            NotifyChanged(key, changedByMod ?? "", AssetLayer.ModOverride);
        }
    }

    // ------------------------------------------------------------ 写路径

    /// <summary>
    /// 写回贴图块数据（等长约束）。落到当前胜出层的源文件；本方法只对「由 mod 提供的资产」开放——
    /// 修改原版资产请走 <see cref="StageTextureOverride"/> 生成覆盖层，再由管理器打包部署。
    /// </summary>
    public void WriteTextureBlocks(string logicalName, byte[] newBlocks)
    {
        _rt.ThrowIfNotReady();
        var name = LogicalName.Normalize(logicalName);
        if (!_rt.Plan.AssetWinner.TryGetValue(name, out var modId))
            throw new SdkException(SdkError.InvalidArgument, name,
                "该资产当前由原版提供。请先用 StageTextureOverride 声明覆盖，再写块数据。");
        _rt.WriteTextureBlocksForMod(modId, name, newBlocks);
        _cache.TryRemove(name, out _);
        NotifyChanged(name, modId, AssetLayer.ModOverride);
    }

    /// <summary>
    /// 为「我的 mod」登记一个贴图覆盖：从原版抽出资产 → 放进 mod 的工作目录 → 返回句柄。
    /// 后续 <see cref="WriteTextureBlocks"/> 即可修改它，<c>ModSdk.Pack</c> 时打进容器。
    /// </summary>
    public TextureCodec.TexInfo StageTextureOverride(string modId, string logicalName)
    {
        _rt.ThrowIfNotReady();
        var name = LogicalName.Normalize(logicalName);
        return _rt.StageAsset(modId, name);
    }

    // ------------------------------------------------------------ internals

    private AssetHandle Resolve(string name)
    {
        // mod:/ 前缀 → mod 内资源
        if (name.StartsWith("mod:/"))
        {
            var modId = name["mod:/".Length..].Split('/')[0];
            var rel = LogicalName.ToModRelative(name, modId);
            var modDir = Path.Combine(_rt.ModLibDir, modId);
            if (!Directory.Exists(modDir))
                throw SdkException.AssetNotFound(name, $"mod '{modId}' 不在库中。");
            var file = Path.Combine(modDir, rel.Replace('/', '\\'));
            if (!File.Exists(file))
                throw SdkException.AssetNotFound(name, $"mod '{modId}' 内没有 {rel}。");
            var bytes = File.ReadAllBytes(file);
            return new AssetHandle(name, AssetKindOf.Infer(name), bytes, AssetLayer.ModInternal) { SourceModId = modId };
        }

        // 覆盖层：胜出 mod 的 zen 树 / files 树
        if (_rt.Plan.AssetWinner.TryGetValue(name, out var winner))
        {
            var h = _rt.TryReadFromMod(winner, name);
            if (h != null) return h;
            // 声明了覆盖但文件还没生成 → 落回原版并给警告
            _rt.Warn($"[{winner}] 声明覆盖 {name} 但文件缺失，回退原版。");
        }

        // 原版层
        var vanilla = _rt.ReadVanilla(name);
        if (vanilla != null) return vanilla;

        throw SdkException.AssetNotFound(name, "三层回退都未命中：mod 覆盖层、mod 内资源、原版容器。用 Query() 确认资源名。");
    }

    private void CachePut(string name, AssetHandle h)
    {
        if (_cache.Count >= _cacheCapacity)
        {
            // 简单 LRU：清掉最早放入的 1/8（先进先出近似，够用）
            var oldest = _cache.Keys.OrderBy(k => k).Take(_cacheCapacity / 8).ToList();
            foreach (var k in oldest) _cache.TryRemove(k, out _);
        }
        _cache[name] = h;
    }

    private sealed class Observer(Action<AssetChangedEventArgs> a) : IObserver<AssetChangedEventArgs>
    {
        public void OnNext(AssetChangedEventArgs e) => a(e);
        public void OnError(Exception error) { }
        public void OnCompleted() { }
    }

    private sealed class Unsubscriber(AssetApi api, string name, IObserver<AssetChangedEventArgs> obs) : IDisposable
    {
        public void Dispose()
        {
            if (api._subs.TryGetValue(name, out var list))
            {
                list.Remove(obs);
                if (list.Count == 0) api._subs.TryRemove(name, out _);
            }
        }
    }
}
