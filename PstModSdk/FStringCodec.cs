using System.Buffers.Binary;
using System.Text;

namespace PstModSdk;

/// <summary>
/// FString / FileMediaSource 解析器。
///
/// FString 格式（UE 序列化）：
///   int32 count + payload
///   count &gt; 0  → ANSI（含 \0），payload 长度 = count
///   count &lt; -1 → UTF-16LE（不含 \0），字符数 = -count
///
/// FileMediaSource 的 .uexp（65B）结构：
///   00 03 2b 00 00 00 2e 2f ... .mp4 00*8 c1 83 2a 9e
///   [0..3]  数组标记(0x00) + int32 字节数(0x2b=43 含 \0)
///   [5..]   "./Bacchus/Movie/Logo/T_PRERENDER_OP_SC.mp4\0"
///   尾部    8×00 + c1 83 2a 9e（12B 元数据）
/// 等长替换约束：新文件名字节数必须等于旧文件名字节数。
/// </summary>
public static class FStringCodec
{
    /// <summary>尾部魔数。</summary>
    public static readonly byte[] TailMagic = { 0xc1, 0x83, 0x2a, 0x9e };

    /// <summary>读一个 FString，返回 (字符串, 消费字节数)。流式解析用。</summary>
    public static (string Value, int Consumed) ReadOne(byte[] data, int offset)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        if (count > 0)
        {
            // ANSI，含 \0
            var bytes = data.AsSpan(offset + 4, count - 1);
            return (Encoding.Latin1.GetString(bytes), 4 + count);
        }
        if (count < 0)
        {
            int chars = -count - 1;           // 编码的是 -(字符数+1)，本体不含 \0，但按 UE 语义串尾有 \0
            var bytes = data.AsSpan(offset + 4, chars * 2);
            return (Encoding.Unicode.GetString(bytes), 4 + chars * 2 + 2);
        }
        return ("", 4);                       // count==0 → 空串
    }

    /// <summary>编码一个 FString（自动选 ANSI/UTF-16）。</summary>
    public static byte[] WriteOne(string value)
    {
        var latin = Encoding.Latin1;
        if (value.All(c => c < 128))
        {
            var bytes = latin.GetBytes(value);
            var buf = new byte[4 + bytes.Length + 1];
            BinaryPrimitives.WriteInt32LittleEndian(buf, bytes.Length + 1);
            Buffer.BlockCopy(bytes, 0, buf, 4, bytes.Length);
            buf[^1] = 0;
            return buf;
        }
        var uni = Encoding.Unicode.GetBytes(value);
        var buf2 = new byte[4 + uni.Length + 2];
        BinaryPrimitives.WriteInt32LittleEndian(buf2, -(value.Length + 1));
        Buffer.BlockCopy(uni, 0, buf2, 4, uni.Length);
        buf2[^2] = 0; buf2[^1] = 0;
        return buf2;
    }

    /// <summary>
    /// 解析 FileMediaSource 的 .uexp，返回引用的 mp4 相对路径（如 ./Bacchus/Movie/Logo/T_PRERENDER_OP_SC.mp4）。
    /// 实测布局（65B）：00 03 | 2b 00 00 00（int32=43 含 \0）| 2e 2f ... .mp4（42 字节文本 + \0）| 8×00 | c1 83 2a 9e
    /// 头部 2 字节标记（00 03 = 导出数组标记+串标记），长度字段从偏移 2 起。
    /// </summary>
    public static string ParseMediaSource(byte[] uexp)
    {
        if (uexp.Length < 20 || !uexp[^4..].SequenceEqual(TailMagic))
            throw SdkException.AssetCorrupted("media-source", "FileMediaSource .uexp 长度或尾部元数据不对。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(uexp.AsSpan(2));
        if (count <= 0 || 6 + count > uexp.Length - 12)
            throw SdkException.AssetCorrupted("media-source", $"FString 长度字段非法（{count}）。");
        return Encoding.Latin1.GetString(uexp, 6, count - 1);
    }

    /// <summary>等长替换 FileMediaSource 里的文件名。oldName/newName 均不带路径段前缀差异校验，只要求字节数一致。</summary>
    public static void ReplaceMediaTarget(byte[] uexp, string newFileName)
    {
        if (uexp.Length < 20 || !uexp[^4..].SequenceEqual(TailMagic))
            throw SdkException.AssetCorrupted("media-source", "FileMediaSource .uexp 尾部元数据不对。");
        var cur = ParseMediaSource(uexp);
        var oldName = cur[(cur.LastIndexOf('/') + 1)..];
        if (Encoding.Latin1.GetByteCount(newFileName) != Encoding.Latin1.GetByteCount(oldName))
            throw SdkException.InvalidArgument(newFileName,
                $"等长约束：新文件名必须 {Encoding.Latin1.GetByteCount(oldName)} 字节（旧名 '{oldName}'），当前 {Encoding.Latin1.GetByteCount(newFileName)} 字节。");
        var idx = IndexOf(uexp, Encoding.Latin1.GetBytes(oldName));
        if (idx < 0) throw SdkException.AssetCorrupted("media-source", "找不到旧文件名串（内部不一致）。");
        Encoding.Latin1.GetBytes(newFileName).CopyTo(uexp, idx);
    }

    /// <summary>在本地化/文本 uexp 里查找包含关键词的 FString 偏移表（texttool find 的等价物）。</summary>
    public static List<(int Offset, string Value)> FindFStrings(byte[] data, string keyword, bool utf16 = true)
    {
        var result = new List<(int, string)>();
        // 粗扫：找所有可能是 FString 头的位置（int32 正数 + 可打印 ANSI 串）
        for (int i = 0; i + 8 < data.Length; i += 1)
        {
            int count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i));
            if (count is > 1 and < 4096 && i + 4 + count <= data.Length)
            {
                var seg = data.AsSpan(i + 4, count - 1);
                bool printable = true;
                foreach (var b in seg) { if (b is < 0x20 or > 0x7e) { printable = false; break; } }
                if (printable)
                {
                    var s = Encoding.Latin1.GetString(seg);
                    if (s.Contains(keyword, StringComparison.Ordinal))
                        result.Add((i, s));
                }
            }
            // UTF-16LE 关键词扫描
            if (utf16 && keyword.Length >= 2)
            {
                var kw = Encoding.Unicode.GetBytes(keyword);
                int k = IndexOf(data, kw, i);
                if (k >= 0)
                {
                    // 向前找长度前缀（-（字符数+1)）
                    for (int back = 4; back <= 8 && i + 4 <= k - back + 4; back += 2)
                    {
                        if (k - back < 0) break;
                        int cnt = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(k - back));
                        int chars = -cnt - 1;
                        if (cnt < 0 && chars > 0 && chars < 4096)
                        {
                            try
                            {
                                var s = Encoding.Unicode.GetString(data, k, chars * 2);
                                if (s.Contains(keyword, StringComparison.Ordinal))
                                    result.Add((k - back, s));
                            }
                            catch { }
                            break;
                        }
                    }
                    i = k + kw.Length;
                }
            }
        }
        return result;
    }

    /// <summary>替换指定偏移的 FString（长度可变，后面字节整体平移）。返回新数据。</summary>
    public static byte[] ReplaceFStringAt(byte[] data, int offset, string newValue)
    {
        var (_, consumed) = ReadOne(data, offset);
        var head = data.AsSpan(0, offset).ToArray();
        var tail = data.AsSpan(offset + consumed).ToArray();
        var repl = WriteOne(newValue);
        var buf = new byte[head.Length + repl.Length + tail.Length];
        Buffer.BlockCopy(head, 0, buf, 0, head.Length);
        Buffer.BlockCopy(repl, 0, buf, head.Length, repl.Length);
        Buffer.BlockCopy(tail, 0, buf, head.Length + repl.Length, tail.Length);
        return buf;
    }

    private static int IndexOf(byte[] hay, byte[] needle, int start = 0)
    {
        for (int i = start; i <= hay.Length - needle.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++) { if (hay[i + j] != needle[j]) { ok = false; break; } }
            if (ok) return i;
        }
        return -1;
    }
}
