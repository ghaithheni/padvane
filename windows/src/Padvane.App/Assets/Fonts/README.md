# Rubik

The interface font. Rubik is by Hubert and Fischer, under the SIL Open Font License 1.1 (see `Rubik-OFL.txt`).

Source: https://github.com/googlefonts/rubik (`fonts/variable/Rubik[wght].ttf`). WPF reads variable fonts
unreliably, so the Regular (400), Medium (500) and SemiBold (600) weights were cut from it with fontTools:

```python
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
inst = instantiateVariableFont(TTFont("Rubik[wght].ttf"), {"wght": 500}, updateFontNames=True)
inst["OS/2"].usWeightClass = 500
inst.save("Rubik-Medium.ttf")
```
