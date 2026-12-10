using System.Buffers.Binary;
using System.Text;

namespace PstModSdk;

/// <summary>
/// Texture2D .uexp 解析器。
/// 格式结论（19 个资产逐一验证，DXT5/BC7/BC5 都成立）：
///   块数据偏移 = "PF_" 串位置 + 名字长度 + 28
///   PF_ 串前 16 字节: SizeX,SizeY (&lt;ii)；前 8 字节: mips (&lt;i)；前 4 字节: 名字长度 (&lt;i)
///   文件尾部恒有 12 字节元数据，末 4 字节 = c1 83 2a 9e
/// 块大小: BC1/DXT1/BC4=8B/块，其余(DXT5/BC3/BC5/BC6H/BC7)=16B/块。
/// </summary>
public static class TextureCodec
{
    /// <summary>每 4×4 块的字节数。</summary>
    public static readonly Dictionary<string, int> BlockBytes = new()
    {
        ["PF_BC1"] = 8, ["PF_DXT1"] = 8, ["PF_BC4"] = 8,
        ["PF_BC3"] = 16, ["PF_DXT5"] = 16, ["PF_BC5"] = 16, ["PF_BC6H"] = 16, ["PF_BC7"] = 16,
    };

    /// <summary>尾部魔数（最后 4 字节）。</summary>
    public static readonly byte[] TailMagic = { 0xc1, 0x83, 0x2a, 0x9e };

    /// <summary>解析结果。</summary>
    public sealed record TexInfo(string Format, int SizeX, int SizeY, int Mips, int DataOffset, int PayloadLength, int FileLength)
    {
        public override string ToString() => $"{Format} {SizeX}x{SizeY} mips={Mips} data@{DataOffset}";
    }

    /// <summary>解析 .uexp 字节，返回贴图信息；解析不出返回 null。</summary>
    public static TexInfo? Parse(ReadOnlySpan<byte> uexp)
    {
        // 尾部校验：末 4 字节必须等于 c1 83 2a 9e（头部无魔数，不校验）
        if (uexp.Length < 32) return null;
        if (!uexp[^4..].SequenceEqual(TailMagic)) return null;

        var head = uexp.Length <= 8192 ? uexp : uexp[..8192];
        int ns = FindFormatString(head, out var fmt);
        if (ns < 16 || fmt is null) return null;
        if (!BlockBytes.ContainsKey(fmt)) return null;

        int sx = BinaryPrimitives.ReadInt32LittleEndian(head[(ns - 16)..]);
        int sy = BinaryPrimitives.ReadInt32LittleEndian(head[(ns - 12)..]);
        int mips = BinaryPrimitives.ReadInt32LittleEndian(head[(ns - 8)..]);
        int namelen = BinaryPrimitives.ReadInt32LittleEndian(head[(ns - 4)..]);

        if (sx is <= 0 or > 16384 || sy is <= 0 or > 16384) return null;
        if (mips is <= 0 or > 20 || namelen is < 0 or > 64) return null;

        int off = ns + namelen + 28;
        int need = PayloadLength(fmt, sx, sy);
        if (off + need > uexp.Length)
        {
            off = uexp.Length - need;      // 头不合常规时退回反推
            if (off < 0) return null;
        }
        return new TexInfo(fmt, sx, sy, mips, off, need, uexp.Length);
    }

    /// <summary>提取块数据（裸 DXT/BC 字节）。</summary>
    public static byte[] ExtractBlocks(byte[] uexp, TexInfo info) =>
        uexp.AsSpan(info.DataOffset, info.PayloadLength).ToArray();

    /// <summary>把新块数据写回 uexp 字节数组（等长约束：payload 必须 == 原 payload）。</summary>
    public static void WriteBlocks(byte[] uexp, TexInfo info, byte[] newBlocks)
    {
        if (newBlocks.Length != info.PayloadLength)
            throw SdkException.InvalidArgument("blocks",
                $"块数据长度不符：需要 {info.PayloadLength} B（{info.SizeX}x{info.SizeY} {info.Format}），给了 {newBlocks.Length} B。尺寸绝对不能变。");
        Buffer.BlockCopy(newBlocks, 0, uexp, info.DataOffset, info.PayloadLength);
    }

    /// <summary>计算块数据长度。</summary>
    public static int PayloadLength(string fmt, int sx, int sy) =>
        ((sx + 3) / 4) * ((sy + 3) / 4) * BlockBytes[fmt];

    private static int FindFormatString(ReadOnlySpan<byte> head, out string? fmt)
    {
        fmt = null;
        foreach (var kv in BlockBytes)
        {
            var pat = Encoding.ASCII.GetBytes(kv.Key + "\0");
            int idx = head.IndexOf(pat);
            if (idx >= 0) { fmt = kv.Key; return idx; }
        }
        return -1;
    }
}
