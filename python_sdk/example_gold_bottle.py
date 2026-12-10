#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
示例 mod：把酒瓶贴图染成金色。
================================

这个文件里没有一行真实文件路径，也没有任何格式解析代码——
你只需要「查名字 → 读图 → 改图 → 写图 → 打包」五步。

运行：
    python example_gold_bottle.py
或指定游戏目录：
    python example_gold_bottle.py "D:\\SteamLibrary\\steamapps\\common\\PUKEY_GODDESS_SHOT_TRICK"
"""

import sys
from PIL import Image

from pst_sdk import PstMod, PstError

MOD_NAME = "示例_金瓶"
TARGET = "/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura"


def main():
    game_root = sys.argv[1] if len(sys.argv) > 1 else None

    # ① 建一个 mod（自动定位游戏目录 + 工具）
    mod = PstMod(MOD_NAME, game_root=game_root)

    # ② 不知道名字就先搜
    hits = mod.query("T_BOTTLE_Aura", limit=5)
    print(f"\n搜到 {len(hits)} 条：")
    for h in hits:
        print("   ", h)

    # ③ 读成图片（SDK 自动从游戏容器抽出并解码）
    info = mod.texture_info(TARGET)
    print(f"\n贴图信息：{info}")

    img = mod.read_image(TARGET)
    print(f"读到的图：{img.size} {img.mode}")

    # ④ 改图 —— 用 Pillow 随便玩，这里做个金色调
    gold = Image.new("RGBA", img.size, (212, 175, 55, 255))
    blended = Image.blend(img, gold, alpha=0.75)
    mod.write_image(TARGET, blended)
    print("改色完成（金色 75% 混合）")

    # ⑤ 打包，产物自动进管理器 mod 库
    utoc = mod.pack(order=361, display="示例_金瓶",
                    description="把酒瓶贴图染成金色（pst_sdk 示例）")
    print(f"\n打包产物：{utoc}")
    print("→ 打开 MOD 管理器，选中『示例_金瓶』，点『部署』")


if __name__ == "__main__":
    try:
        main()
    except PstError as e:
        print(f"\n[错误 {e.code}] {e.resource}\n{e}", file=sys.stderr)
        sys.exit(1)
