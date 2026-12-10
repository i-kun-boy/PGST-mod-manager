# Python SDK for PST Mod Manager

用 Python 写 mod，不碰底层格式。

## 装依赖

```cmd
pip install -r requirements.txt
```

BC7/BC6H 贴图还需要 `texconv.exe`（DirectXTex），放在 `D:\PST_MODKIT\tools\directxtex\`。

## 四步做一个 mod

```python
from pst_sdk import PstMod
from PIL import Image

mod = PstMod("我的绿瓶")
img = mod.read_image("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura")
mod.write_image("/Game/Bacchus/Art/Prop/Drink/Texture/T_BOTTLE_Aura",
                Image.new("RGBA", img.size, (0, 255, 0, 255)))
mod.pack(order=360)
```

## 跑现成示例

```cmd
python example_gold_bottle.py
```

## 文档

完整教程：[../docs/Python模组开发教程.md](../docs/Python模组开发教程.md)
