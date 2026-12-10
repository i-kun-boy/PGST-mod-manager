#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
pst_sdk.py —— PstModSdk 的 Python 版
=====================================

给不想写 C# 的人用的同一套 API。你只认识三样东西：

    · 逻辑资源名     /Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura
    · PIL 图片对象   Image.open(...) 得到的东西
    · 文本字符串

底层（容器抽取 / uexp 偏移 / DXT5 编码 / 打包命名）全部由这里处理。

最小示例（把酒瓶染绿）：

    from pst_sdk import PstMod
    from PIL import Image

    mod = PstMod("我的绿瓶")
    img = mod.read_image("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura")
    green = Image.new("RGBA", img.size, (0, 255, 0, 255))
    mod.write_image("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura", green)
    mod.pack(order=360)
    # 打开 MOD 管理器 → 部署 → 进游戏

依赖：Pillow、texture2ddecoder（BC/DXT 解码）、texconv.exe（BC7/BC6H 编码）。
"""

from __future__ import annotations

import hashlib
import io
import json
import re
import shutil
import struct
import subprocess
import sys
from pathlib import Path

# Windows 控制台默认 GBK，中文会乱码；统一切到 UTF-8
try:
    if sys.stdout and hasattr(sys.stdout, "buffer"):
        sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8", errors="replace")
    if sys.stderr and hasattr(sys.stderr, "buffer"):
        sys.stderr = io.TextIOWrapper(sys.stderr.buffer, encoding="utf-8", errors="replace")
except Exception:
    pass

__all__ = ["PstMod", "PstError", "AssetInfo"]


# ---------------------------------------------------------------------------
# 错误码（与 C# SDK 对齐）
# ---------------------------------------------------------------------------
class PstError(Exception):
    """统一异常。.code 是数字错误码，.resource 是出错的资源名。"""

    def __init__(self, code: int, resource: str, message: str):
        self.code = code
        self.resource = resource
        super().__init__(f"[{code}] {resource}: {message}")

    # 常用错误码常量
    ASSET_NOT_FOUND = 1001
    ASSET_CORRUPTED = 1002
    FORMAT_UNSUPPORTED = 1003
    INVALID_ARGUMENT = 1004
    MANIFEST_INVALID = 2001
    GAME_ROOT_NOT_FOUND = 3001
    TOOL_FAILED = 3002
    IO_FAILED = 3003


class AssetInfo:
    """贴图信息。"""

    __slots__ = ("name", "format", "width", "height", "mips", "offset", "payload_len")

    def __init__(self, name, fmt, width, height, mips, offset, payload_len):
        self.name = name
        self.format = fmt          # "PF_DXT5" / "PF_BC7" ...
        self.width = width
        self.height = height
        self.mips = mips
        self.offset = offset
        self.payload_len = payload_len

    def __repr__(self):
        return f"<{self.format} {self.width}x{self.height} mips={self.mips}>"


# ---------------------------------------------------------------------------
# 块压缩常量
# ---------------------------------------------------------------------------
BLOCK = {"PF_BC1": 8, "PF_DXT1": 8, "PF_BC4": 8,
         "PF_BC3": 16, "PF_DXT5": 16, "PF_BC5": 16,
         "PF_BC6H": 16, "PF_BC7": 16}

PILLOW_ENCODE = {"PF_DXT1": "DXT1", "PF_BC1": "DXT1",
                 "PF_DXT5": "DXT5", "PF_BC3": "DXT5", "PF_BC5": "BC5"}

TEXCONV_FMT = {"PF_BC7": "BC7_UNORM", "PF_BC6H": "BC6H_UF16",
               "PF_BC4": "BC4_UNORM", "PF_BC5": "BC5_UNORM",
               "PF_BC1": "BC1_UNORM", "PF_DXT1": "BC1_UNORM",
               "PF_BC3": "BC3_UNORM", "PF_DXT5": "BC3_UNORM"}


def _payload_len(fmt: str, sx: int, sy: int) -> int:
    return ((sx + 3) // 4) * ((sy + 3) // 4) * BLOCK[fmt]


def _tex_header(data: bytes):
    """从 .uexp 里解析 (格式, 宽, 高, mips, 块数据偏移)。不是贴图返回 None。

    偏移公式：块数据起点 = "PF_XXX" 串位置 + 名字长度 + 28
    这条规律在 19 个 Texture2D 上验证过；文件尾部恒有 12 字节元数据，
    末尾 4 字节是 c1 83 2a 9e。
    """
    for m in re.finditer(rb"PF_(BC[0-9A-Z]+|DXT[0-9]+)\x00", data[:8192]):
        fmt = "PF_" + m.group(1).decode()
        if fmt not in BLOCK:
            continue
        ns = m.start()
        if ns < 16:
            continue
        try:
            sx, sy = struct.unpack_from("<ii", data, ns - 16)
            mips = struct.unpack_from("<i", data, ns - 8)[0]
            namelen = struct.unpack_from("<i", data, ns - 4)[0]
        except struct.error:
            continue
        if not (0 < sx <= 16384 and 0 < sy <= 16384 and 0 < mips <= 20):
            continue
        if not (0 <= namelen <= 64):
            continue
        off = ns + namelen + 28
        need = _payload_len(fmt, sx, sy)
        if off + need > len(data):
            off = len(data) - need      # 头不合常规时反推，仍保证不越界
            if off < 0:
                continue
        return fmt, sx, sy, mips, off
    return None


class PstMod:
    """一个 mod 的全部操作入口。"""

    # ------------------------------------------------------------------
    # 初始化
    # ------------------------------------------------------------------
    def __init__(self, mod_name: str, game_root: str | None = None,
                 tool_dir: str | None = None, quiet: bool = False):
        """
        mod_name  : 你的 mod 名（中文可以）。会作为 mods\\<mod_name>\\ 目录名。
        game_root : 游戏根目录；不传就自动向上找。
        tool_dir  : retoc/repak/texconv 所在目录；不传就自动找。
        """
        self.mod_name = mod_name
        self.quiet = quiet

        self.game_root = Path(game_root) if game_root else self._detect_game_root()
        if not (self.game_root / "PUKEY_GODDESS_SHOT_TRICK" / "Content" / "Paks").exists():
            raise PstError(PstError.GAME_ROOT_NOT_FOUND, str(self.game_root),
                           "不是游戏根目录（需要 <root>\\PUKEY_GODDESS_SHOT_TRICK\\Content\\Paks）")

        self.paks = self.game_root / "PUKEY_GODDESS_SHOT_TRICK" / "Content" / "Paks"
        self.mgr_dir = self.game_root / "PSTModManagerWPF"
        self.mod_lib = self.mgr_dir / "mods"
        self.mod_dir = self.mod_lib / mod_name
        self.zen = self.mod_dir / "zen"

        self.tools = Path(tool_dir) if tool_dir else self._detect_tools()
        self.retoc = self.tools / "retoc.exe"
        self.texconv = self._find_texconv()

        self.mod_dir.mkdir(parents=True, exist_ok=True)
        self._log(f"[PstMod] {mod_name}  game={self.game_root}")

    def _log(self, msg: str):
        if not self.quiet:
            print(msg, flush=True)

    @staticmethod
    def _detect_game_root() -> Path:
        # 从当前脚本往上找特征目录
        for base in (Path.cwd(), Path(__file__).resolve().parent):
            cur = base
            for _ in range(8):
                if (cur / "PUKEY_GODDESS_SHOT_TRICK" / "Content" / "Paks").exists():
                    return cur
                if cur.parent == cur:
                    break
                cur = cur.parent
        raise PstError(PstError.GAME_ROOT_NOT_FOUND, ".",
                       "自动找不到游戏目录，请显式传 game_root=...")

    def _detect_tools(self) -> Path:
        for cand in (self.mgr_dir / "tools",
                     Path(r"D:\PST_MODKIT\tools\retoc"),
                     Path(__file__).resolve().parent / "tools"):
            if (cand / "retoc.exe").exists():
                return cand
        raise PstError(PstError.TOOL_FAILED, "tools",
                       "找不到 retoc.exe。把 tools 目录（retoc/repak/texconv）准备好，或传 tool_dir=...")

    def _find_texconv(self):
        for cand in (self.tools / "texconv.exe",
                     Path(r"D:\PST_MODKIT\tools\directxtex\texconv.exe")):
            if cand.exists():
                return cand
        return None

    # ------------------------------------------------------------------
    # 内部：跑工具
    # ------------------------------------------------------------------
    def _run(self, exe: Path, args: list[str], timeout=180):
        if not exe.exists():
            raise PstError(PstError.TOOL_FAILED, exe.name, f"工具不存在：{exe}")
        try:
            cp = subprocess.run([str(exe), *args], capture_output=True, timeout=timeout)
        except subprocess.TimeoutExpired:
            raise PstError(PstError.TOOL_FAILED, exe.name, f"超时：{exe.name} {' '.join(args)}")
        out = (cp.stdout or b"").decode("utf-8", "replace")
        err = (cp.stderr or b"").decode("utf-8", "replace")
        if cp.returncode != 0:
            raise PstError(PstError.TOOL_FAILED, exe.name,
                           f"exit={cp.returncode}: {(err or out).strip()[:300]}")
        return out

    # ------------------------------------------------------------------
    # 逻辑名 ↔ 路径
    # ------------------------------------------------------------------
    @staticmethod
    def _check_name(logical: str) -> str:
        if not logical or not logical.startswith(("/Game/", "/Engine/")):
            raise PstError(PstError.INVALID_ARGUMENT, str(logical),
                           "逻辑名必须以 /Game/ 或 /Engine/ 开头，例如 "
                           "/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura")
        if ".." in logical or "\\" in logical or "//" in logical:
            raise PstError(PstError.INVALID_ARGUMENT, logical, "逻辑名不能含 .. \\ 或连续 /")
        return logical.rstrip("/")

    def _content_rel(self, logical: str) -> str:
        """逻辑名 → Content 下的相对路径（不含扩展名）。"""
        n = self._check_name(logical)
        if n.startswith("/Game/"):
            return "Bacchus/" + n[len("/Game/Bacchus/"):] if n.startswith("/Game/Bacchus/") \
                else n[len("/Game/"):]
        # /Engine/... → 引擎侧
        return "Engine/" + n[len("/Engine/"):]

    def _zen_path(self, logical: str) -> Path:
        """逻辑名 → mod 的 zen 树里的文件基路径（不含扩展名）。"""
        rel = self._content_rel(logical)
        if logical.startswith("/Engine/"):
            return self.zen / "Engine" / "Content" / rel[len("Engine/"):]
        return self.zen / "PUKEY_GODDESS_SHOT_TRICK" / "Content" / rel

    # ------------------------------------------------------------------
    # ① 查询
    # ------------------------------------------------------------------
    def query(self, keyword: str, limit: int = 30) -> list[str]:
        """在资产索引里按子串搜，返回逻辑名列表。"""
        idx = self._load_index()
        kw = keyword.lower()
        hits = [ln for ln in idx if kw in ln.lower()]
        return hits[:limit]

    def _load_index(self) -> list[str]:
        for cand in (Path(r"D:\PST_MODKIT\extract\asset_index.txt"),
                     self.mgr_dir / "Data" / "asset_index.txt",
                     Path(__file__).resolve().parent / "asset_index.txt"):
            if cand.exists():
                return [ln.strip() for ln in
                        cand.read_text(encoding="utf-8", errors="ignore").splitlines()
                        if ln.strip().startswith(("/Game/", "/Engine/"))]
        return []

    # ------------------------------------------------------------------
    # ② 读资产
    # ------------------------------------------------------------------
    def texture_info(self, logical: str) -> AssetInfo:
        """拿贴图信息（格式/尺寸/偏移）。资产不在 mod 工作区时会先自动抽取登记。"""
        base = self._ensure_in_zen(logical)
        uexp = base.with_suffix(".uexp")
        data = uexp.read_bytes()
        h = _tex_header(data)
        if not h:
            raise PstError(PstError.ASSET_CORRUPTED, logical,
                           "不是块压缩纹理（可能是不压缩格式，或不是贴图资产）")
        fmt, sx, sy, mips, off = h
        return AssetInfo(logical, fmt, sx, sy, mips, off, _payload_len(fmt, sx, sy))

    def read_image(self, logical: str):
        """读成 PIL.Image（RGBA）。这是最直观的读法——直接给你一张图。"""
        from PIL import Image
        info = self.texture_info(logical)
        base = self._zen_path(logical)
        data = base.with_suffix(".uexp").read_bytes()
        blocks = data[info.offset: info.offset + info.payload_len]

        decoder = self._get_decoder(info.format)
        px = decoder(blocks, info.width, info.height)   # BGRA bytes
        return Image.frombuffer("RGBA", (info.width, info.height), px, "raw", "BGRA", 0, 1).copy()

    def read_bytes(self, logical: str) -> bytes:
        """拿资产 .uexp 原始字节（DataAsset 等非贴图资产用）。"""
        base = self._ensure_in_zen(logical)
        return base.with_suffix(".uexp").read_bytes()

    def media_target(self, logical: str) -> str:
        """拿 FileMediaSource 引用的影片相对路径（如 ./Bacchus/Movie/Logo/xxx.mp4）。"""
        base = self._ensure_in_zen(logical)
        data = base.with_suffix(".uexp").read_bytes()
        if len(data) < 20 or data[-4:] != b"\xc1\x83\x2a\x9e":
            raise PstError(PstError.ASSET_CORRUPTED, logical, "不是 FileMediaSource（尾部元数据不对）")
        count = struct.unpack_from("<i", data, 2)[0]
        if count <= 0 or 6 + count > len(data) - 12:
            raise PstError(PstError.ASSET_CORRUPTED, logical, f"FString 长度非法（{count}）")
        return data[6:6 + count - 1].decode("latin-1")

    # ------------------------------------------------------------------
    # ③ 写资产
    # ------------------------------------------------------------------
    def write_image(self, logical: str, image):
        """把 PIL.Image 写回贴图。尺寸必须与原资产一致（自动缩放）。"""
        from PIL import Image
        info = self.texture_info(logical)
        base = self._zen_path(logical)
        uexp = base.with_suffix(".uexp")
        data = bytearray(uexp.read_bytes())

        im = image.convert("RGBA")
        if im.size != (info.width, info.height):
            self._log(f"[warn] 图 {im.size} 已缩放到 {info.width}x{info.height}（引擎只认原尺寸）")
            im = im.resize((info.width, info.height), Image.LANCZOS)

        body = self._encode_blocks(info.format, im, info.width, info.height)
        if len(body) != info.payload_len:
            raise PstError(PstError.ASSET_CORRUPTED, logical,
                           f"编码 {len(body)} B 与预期 {info.payload_len} B 不符")
        data[info.offset: info.offset + info.payload_len] = body
        uexp.write_bytes(bytes(data))
        self._log(f"[write] {logical}  {info} 块数据@{info.offset}")

    def replace_text(self, logical: str, old: str, new: str) -> int:
        """替换本地化文本表里的一条字符串（长度可变，自动修长度前缀）。返回命中数。"""
        base = self._ensure_in_zen(logical)
        total = 0
        for ext in (".uexp", ".uasset"):
            f = base.with_suffix(ext)
            if not f.exists():
                continue
            d = f.read_bytes()
            for enc in ("utf-16-le", "utf-8"):
                pat = old.encode(enc)
                start = 0
                while True:
                    i = d.find(pat, start)
                    if i < 0:
                        break
                    if i >= 4:
                        ln = struct.unpack_from("<i", d, i - 4)[0]
                        is_match = (enc == "utf-16-le" and ln == -(len(old) + 1)) or \
                                   (enc == "utf-8" and ln == len(pat) + 1)
                        if is_match:
                            body = new.encode(enc) + (b"\x00\x00" if enc == "utf-16-le" else b"\x00")
                            newln = -(len(new) + 1) if enc == "utf-16-le" else len(body)
                            d = d[:i - 4] + struct.pack("<i", newln) + body + \
                                d[i + len(pat) + (2 if enc == "utf-16-le" else 1):]
                            total += 1
                            start = i - 4 + 4 + len(body)
                            continue
                    start = i + 1
            if total:
                f.write_bytes(d)
        if total == 0:
            raise PstError(PstError.ASSET_NOT_FOUND, logical, f"没找到文本 {old!r}")
        self._log(f"[text] {logical}: {old!r} -> {new!r}（{total} 处）")
        return total

    # ------------------------------------------------------------------
    # ④ 打包
    # ------------------------------------------------------------------
    def pack(self, order: int = 300, display: str | None = None,
             description: str = "", author: str | None = None) -> Path:
        """把 zen 树打成 IoStore 容器，写进管理器 mod 库。返回 utoc 路径。"""
        if not self.zen.exists() or not any(self.zen.rglob("*.uasset")):
            raise PstError(PstError.INVALID_ARGUMENT, self.mod_name,
                           "zen 树是空的——先 read_image / read_bytes 登记过覆盖再打包")

        slug = self._slug(self.mod_name)
        stem = f"zzz_{order:03d}_{slug}_P"
        build = self.mod_dir / "build"
        build.mkdir(parents=True, exist_ok=True)
        utoc = build / (stem + ".utoc")

        self._log(f"[pack] to-zen -> {utoc.name}")
        self._run(self.retoc, ["to-zen", "--version", "UE5_7", str(self.zen), str(utoc)], timeout=300)
        ucas = utoc.with_suffix(".ucas")
        if not ucas.exists():
            raise PstError(PstError.TOOL_FAILED, stem, "打包后没有 .ucas，容器不完整")

        for p in sorted(build.glob(stem + ".*")):
            self._log(f"   {p.name:44s} {p.stat().st_size:>12,} B")

        # 写 modinfo.ini
        ini = self.mod_dir / "modinfo.ini"
        ini.write_text(
            f"name: {display or self.mod_name}\n"
            f"description: {description or '由 pst_sdk.py 打包'}\n"
            f"author: {author or 'you'}\n"
            "version: 1.0.0\n"
            f"order: {order}\n"
            "target: paks\n"
            "api: 1.0\n", encoding="utf-8")
        self._log(f"[pack] modinfo.ini 已写")
        self._log(f"[pack] 完成：{self.mod_dir}")
        self._log("[pack] → 打开 MOD 管理器，选中『%s』点『部署』" % (display or self.mod_name))
        return utoc

    @staticmethod
    def _slug(name: str) -> str:
        ascii_part = re.sub(r"[^0-9A-Za-z\-]", "", name)
        if len(ascii_part) >= 3:
            return re.sub(r"[^0-9A-Za-z_\-]+", "_", name).strip("_") or "mod"
        return "mod_" + hashlib.md5(name.encode("utf-8")).hexdigest()[:6]

    # ------------------------------------------------------------------
    # 内部：确保资产在 zen 树（覆盖登记）
    # ------------------------------------------------------------------
    def _ensure_in_zen(self, logical: str) -> Path:
        base = self._zen_path(logical)
        if base.with_suffix(".uexp").exists():
            return base

        # 从原版容器抽出这一对（uasset+uexp）
        name = base.name
        tmp = self.mod_dir / "_tmp_extract"
        if tmp.exists():
            shutil.rmtree(tmp, ignore_errors=True)
        tmp.mkdir(parents=True, exist_ok=True)
        try:
            self._run(self.retoc, ["to-legacy", "--filter", name, "--version", "UE5_7",
                                   str(self.paks), str(tmp)], timeout=300)
            src_uexp = next(iter(tmp.rglob(name + ".uexp")), None)
            src_uasset = next(iter(tmp.rglob(name + ".uasset")), None)
            if src_uexp is None:
                raise PstError(PstError.ASSET_NOT_FOUND, logical,
                               f"容器里没有 {name}。用 query() 确认资源名")
            base.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src_uexp, base.with_suffix(".uexp"))
            if src_uasset is not None:
                shutil.copy2(src_uasset, base.with_suffix(".uasset"))
            self._log(f"[stage] {logical} → zen 树")
            return base
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    # ------------------------------------------------------------------
    # 内部：块数据解码 / 编码
    # ------------------------------------------------------------------
    @staticmethod
    def _get_decoder(fmt: str):
        try:
            import texture2ddecoder as t2d
        except ImportError:
            raise PstError(PstError.FORMAT_UNSUPPORTED, fmt,
                           "缺 texture2ddecoder。装：pip install texture2ddecoder")
        table = {
            "PF_BC1": t2d.decode_bc1, "PF_DXT1": t2d.decode_bc1,
            "PF_BC3": t2d.decode_bc3, "PF_DXT5": t2d.decode_bc3,
            "PF_BC4": t2d.decode_bc4, "PF_BC5": t2d.decode_bc5,
            "PF_BC6H": t2d.decode_bc6, "PF_BC7": t2d.decode_bc7,
        }
        fn = table.get(fmt)
        if fn is None:
            raise PstError(PstError.FORMAT_UNSUPPORTED, fmt, f"没有 {fmt} 的解码器")
        return fn

    def _encode_blocks(self, fmt: str, im, sx: int, sy: int) -> bytes:
        need = _payload_len(fmt, sx, sy)
        # DXT1/DXT5/BC5 走 Pillow 内置编码器
        if fmt in PILLOW_ENCODE:
            tmp = self.mod_dir / "_tmp.dds"
            im.save(tmp, pixel_format=PILLOW_ENCODE[fmt])
            raw = tmp.read_bytes()
            tmp.unlink(missing_ok=True)
            return raw[128:]                      # Pillow DDS 头固定 128 字节
        # BC7/BC6H/BC4 走 texconv
        if fmt in TEXCONV_FMT:
            if self.texconv is None:
                raise PstError(PstError.TOOL_FAILED, "texconv.exe",
                               "BC7/BC6H 编码需要 texconv.exe（DirectXTex）")
            tmpdir = self.mod_dir / "_tmp_texconv"
            shutil.rmtree(tmpdir, ignore_errors=True)
            tmpdir.mkdir(parents=True, exist_ok=True)
            src = tmpdir / "in.png"
            im.save(src)
            subprocess.run([str(self.texconv), "-f", TEXCONV_FMT[fmt], "-m", "1", "-y",
                            "-o", str(tmpdir), str(src)],
                           capture_output=True, cwd=str(tmpdir), timeout=120)
            dds = tmpdir / "in.dds"
            if not dds.exists():
                raise PstError(PstError.TOOL_FAILED, "texconv.exe",
                               f"没产出 DDS（{fmt}），检查显卡是否支持 DirectCompute")
            raw = dds.read_bytes()
            shutil.rmtree(tmpdir, ignore_errors=True)
            for cut in (148, 128):                # DX10 扩展头 148 / 普通 128
                body = raw[cut:]
                if len(body) == need:
                    return body
            raise PstError(PstError.ASSET_CORRUPTED, fmt,
                           f"texconv 产出对不上 {need} B")
        raise PstError(PstError.FORMAT_UNSUPPORTED, fmt, f"{fmt} 没有编码器")
