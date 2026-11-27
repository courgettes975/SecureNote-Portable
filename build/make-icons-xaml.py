"""Génère src/SecureNote.App/Styles/Icons.axaml : les icônes vectorielles en couleur de l'interface.

Chaque icône est un DrawingImage sur une grille de 24 x 24 (un carré transparent fixe la taille).
Les couleurs suivent la palette système d'Apple (bleu, orange, jaune, vert, rouge, violet, indigo, turquoise).
Usage : python build/make-icons-xaml.py   (le résultat est versionné ; ce script ne sert qu'à le modifier)
"""
import io
import math
import os

OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "src", "SecureNote.App", "Styles", "Icons.axaml")


def n(v):
    s = f"{v:.2f}".rstrip("0").rstrip(".")
    return s if s else "0"


def rr(x, y, w, h, r):
    """Rectangle arrondi."""
    return (f"M{n(x + r)},{n(y)} H{n(x + w - r)} A{n(r)},{n(r)} 0 0 1 {n(x + w)},{n(y + r)} V{n(y + h - r)} "
            f"A{n(r)},{n(r)} 0 0 1 {n(x + w - r)},{n(y + h)} H{n(x + r)} A{n(r)},{n(r)} 0 0 1 {n(x)},{n(y + h - r)} "
            f"V{n(y + r)} A{n(r)},{n(r)} 0 0 1 {n(x + r)},{n(y)} Z")


def circle(cx, cy, r):
    return f"M{n(cx - r)},{n(cy)} A{n(r)},{n(r)} 0 1 1 {n(cx + r)},{n(cy)} A{n(r)},{n(r)} 0 1 1 {n(cx - r)},{n(cy)} Z"


def fill(color, geo):
    return f'      <GeometryDrawing Brush="{color}" Geometry="{geo}" />'


def stroke(color, geo, width, closed_fill=None):
    brush = f' Brush="{closed_fill}"' if closed_fill else ""
    return (f'      <GeometryDrawing{brush} Geometry="{geo}">\n'
            f'        <GeometryDrawing.Pen><Pen Brush="{color}" Thickness="{n(width)}" LineCap="Round" LineJoin="Round" /></GeometryDrawing.Pen>\n'
            f'      </GeometryDrawing>')


BLUE, BLUE_DARK, BLUE_LIGHT = "#0A84FF", "#2F6FD6", "#5AB0FF"
ORANGE, ORANGE_DARK = "#FF9F0A", "#D9780A"
YELLOW = "#FFD60A"
GREEN = "#34C759"
RED, RED_LIGHT = "#FF453A", "#FF6B61"
PURPLE = "#AF52DE"
INDIGO = "#5E5CE6"
TEAL = "#30B0C7"
GRAY = "#8E8E93"
GOLD, GOLD_DARK = "#FFB300", "#8A5A00"
WHITE = "#FFFFFF"

icons = {}

# Dossier : onglet foncé derrière, face claire devant
icons["Folder"] = [
    fill(BLUE_DARK, "M3,6.5 A2,2 0 0 1 5,4.5 H9.3 A2,2 0 0 1 10.8,5.2 L12,6.5 H19 A2,2 0 0 1 21,8.5 V17.5 A2,2 0 0 1 19,19.5 H5 A2,2 0 0 1 3,17.5 Z"),
    fill(BLUE_LIGHT, "M3,10 A2,2 0 0 1 5,8 H19 A2,2 0 0 1 21,10 V17.5 A2,2 0 0 1 19,19.5 H5 A2,2 0 0 1 3,17.5 Z"),
]

# Carnet : couverture orange, dos plus foncé, étiquette blanche
icons["Notebook"] = [
    fill(ORANGE, rr(4, 3, 16, 18, 2.5)),
    fill(ORANGE_DARK, "M6.5,3 H8.5 V21 H6.5 A2.5,2.5 0 0 1 4,18.5 V5.5 A2.5,2.5 0 0 1 6.5,3 Z"),
    fill("#E6FFFFFF", rr(11, 7, 6.5, 5, 1.2)),
]

# Note : feuille blanche, bandeau jaune
icons["Note"] = [
    fill(WHITE, rr(5, 3, 14, 18, 2.2)),
    stroke("#C7C9D1", rr(5, 3, 14, 18, 2.2), 0.9),
    fill(YELLOW, "M7.2,3 H16.8 A2.2,2.2 0 0 1 19,5.2 V8 H5 V5.2 A2.2,2.2 0 0 1 7.2,3 Z"),
    fill("#B9BDC8", rr(8, 10.5, 8, 1.3, 0.65)),
    fill("#B9BDC8", rr(8, 13.5, 8, 1.3, 0.65)),
    fill("#B9BDC8", rr(8, 16.5, 5, 1.3, 0.65)),
]

# Enregistrer : disquette bleue
icons["Save"] = [
    fill(BLUE, rr(4, 4, 16, 16, 2.6)),
    fill(WHITE, rr(7, 4, 9.5, 5.5, 1)),
    fill(BLUE, rr(13, 5.2, 2, 3, 0.5)),
    fill(WHITE, rr(7, 13, 10, 7, 1.4)),
]

# Corbeille : couvercle et corps rouges, fentes blanches
icons["Trash"] = [
    fill(RED, rr(9.5, 3.2, 5, 3, 1.2)),
    fill(RED, rr(4.5, 5.5, 15, 2.4, 1.2)),
    fill(RED_LIGHT, "M6.3,9 H17.7 L17,18.6 A2.2,2.2 0 0 1 14.8,20.8 H9.2 A2.2,2.2 0 0 1 7,18.6 Z"),
    fill("#CCFFFFFF", rr(9.2, 11, 1.2, 7, 0.6)),
    fill("#CCFFFFFF", rr(11.4, 11, 1.2, 7, 0.6)),
    fill("#CCFFFFFF", rr(13.6, 11, 1.2, 7, 0.6)),
]

# Cadenas fermé (or) et ouvert (vert)
icons["Lock"] = [
    stroke(GRAY, "M8,11 V8 A4,4 0 0 1 16,8 V11", 2),
    fill(GOLD, rr(5, 10.5, 14, 10.5, 2.6)),
    fill(GOLD_DARK, circle(12, 14.9, 1.6)),
    fill(GOLD_DARK, rr(11.4, 15.6, 1.2, 3, 0.6)),
]
icons["Unlock"] = [
    stroke(GRAY, "M8,11 V8 A4,4 0 0 1 15.4,6", 2),
    fill(GREEN, rr(5, 10.5, 14, 10.5, 2.6)),
    fill("#1E6B33", circle(12, 14.9, 1.6)),
    fill("#1E6B33", rr(11.4, 15.6, 1.2, 3, 0.6)),
]

# Ajouter : pastille verte et plus blanc
icons["Plus"] = [
    fill(GREEN, circle(12, 12, 10)),
    fill(WHITE, rr(11, 6.5, 2, 11, 1)),
    fill(WHITE, rr(6.5, 11, 11, 2, 1)),
]

# Image : carré violet, soleil et montagnes blancs
icons["Image"] = [
    fill(PURPLE, rr(3, 4, 18, 16, 3.2)),
    fill(WHITE, circle(8, 9, 1.9)),
    fill("#F2FFFFFF", "M3,17.2 L9,11.2 L13,15.4 L15.6,12.8 L21,18.2 V17 A3.2,3.2 0 0 1 17.8,20 H6.2 A3.2,3.2 0 0 1 3,16.8 Z"),
]

# Trombone : pièces jointes
icons["Paperclip"] = [
    stroke(INDIGO, "M16.6,8.2 L9.6,15.2 A2.1,2.1 0 0 1 6.6,12.2 L13.8,5 A3.6,3.6 0 0 1 18.9,10.1 L11.4,17.6 A5,5 0 0 1 4.3,10.5 L10.6,4.2", 1.9),
]

# Loupe
icons["Search"] = [
    stroke(GRAY, circle(10.5, 10.5, 6.2), 2.2),
    stroke(GRAY, "M15.2,15.2 L20.2,20.2", 2.4),
]

# Œil : aperçu
icons["Eye"] = [
    stroke(BLUE, "M2.2,12 C5,6.8 8.6,5.2 12,5.2 C15.4,5.2 19,6.8 21.8,12 C19,17.2 15.4,18.8 12,18.8 C8.6,18.8 5,17.2 2.2,12 Z", 1.9),
    fill(BLUE, circle(12, 12, 3.3)),
    fill(WHITE, circle(13.1, 10.9, 0.9)),
]

# Tableau : grille turquoise
icons["Table"] = [
    fill(TEAL, rr(3, 4, 18, 16, 3.2)),
    fill("#40FFFFFF", "M3,7.2 A3.2,3.2 0 0 1 6.2,4 H17.8 A3.2,3.2 0 0 1 21,7.2 V9.4 H3 Z"),
    fill("#E6FFFFFF", rr(3, 13.6, 18, 1.1, 0.5)),
    fill("#E6FFFFFF", rr(9.2, 9.4, 1.1, 10.6, 0.5)),
    fill("#E6FFFFFF", rr(14.2, 9.4, 1.1, 10.6, 0.5)),
]

# Clé de sécurité : anneau et tige dorés
icons["Key"] = [
    stroke(GOLD, circle(8, 12, 4.4), 2.5),
    stroke(GOLD, "M12.4,12 H21 M17.6,12 V15.2 M20.8,12 V14.4", 2.5),
]

# Avertissement : triangle orange
icons["Warning"] = [
    stroke(ORANGE, "M12,4 L21.6,19.6 H2.4 Z", 2.4, ORANGE),
    fill(WHITE, rr(11, 9.4, 2, 5.6, 1)),
    fill(WHITE, circle(12, 17.1, 1.15)),
]

# Déplacer : flèche blanche dans une pastille bleue
icons["Move"] = [
    fill(BLUE, circle(12, 12, 10)),
    stroke(WHITE, "M7,12 H17 M13,8 L17,12 L13,16", 2.1),
]

# Dupliquer : deux feuilles
icons["Copy"] = [
    fill("#8CB8FF", rr(8.5, 3, 12, 14, 2.6)),
    fill(BLUE, rr(3.5, 7, 12, 14, 2.6)),
    fill("#E6FFFFFF", rr(6.4, 11.2, 6.2, 1.3, 0.65)),
    fill("#E6FFFFFF", rr(6.4, 14.2, 6.2, 1.3, 0.65)),
]

# Coche : pastille verte
icons["Check"] = [
    fill(GREEN, circle(12, 12, 10)),
    stroke(WHITE, "M7.2,12.4 L10.6,15.8 L16.8,8.8", 2.3),
]

# Réglages : roue dentée grise
teeth = []
for i in range(8):
    a = math.radians(i * 45)
    x1, y1 = 12 + 7.6 * math.cos(a), 12 + 7.6 * math.sin(a)
    x2, y2 = 12 + 10.2 * math.cos(a), 12 + 10.2 * math.sin(a)
    teeth.append(f"M{n(x1)},{n(y1)} L{n(x2)},{n(y2)}")
icons["Gear"] = [
    stroke(GRAY, " ".join(teeth), 3),
    stroke(GRAY, circle(12, 12, 6.2), 2.4),
    fill(GRAY, circle(12, 12, 2.4)),
]

# Export (flèche vers le haut hors d'un plateau)
icons["Export"] = [
    stroke(BLUE, "M12,15 V4 M8,8 L12,4 L16,8", 2.1),
    stroke(BLUE, "M7.5,11 H6.5 A2,2 0 0 0 4.5,13 V18.5 A2,2 0 0 0 6.5,20.5 H17.5 A2,2 0 0 0 19.5,18.5 V13 A2,2 0 0 0 17.5,11 H16.5", 2),
]

# Édition (crayon)
icons["Pencil"] = [
    fill(ORANGE, "M5,19 L6,15 L15.5,5.5 A1.8,1.8 0 0 1 18,5.5 L18.5,6 A1.8,1.8 0 0 1 18.5,8.5 L9,18 Z"),
    fill("#FFE0B0", "M5,19 L6,15 L9,18 Z"),
    fill(RED_LIGHT, "M15.5,5.5 L18.5,8.5 L17.2,9.8 L14.2,6.8 Z"),
]

out = ['<ResourceDictionary xmlns="https://github.com/avaloniaui"',
       '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
       "  <!-- Généré par build/make-icons-xaml.py : ne pas modifier à la main. Grille 24 x 24, couleurs système d'Apple. -->"]
for name, parts in icons.items():
    out.append(f'  <DrawingImage x:Key="Icon.{name}">')
    out.append("    <DrawingGroup>")
    out.append('      <GeometryDrawing Brush="Transparent" Geometry="M0,0 H24 V24 H0 Z" />')
    out.extend(parts)
    out.append("    </DrawingGroup>")
    out.append("  </DrawingImage>")
out.append("</ResourceDictionary>")

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with io.open(OUT, "w", encoding="utf-8", newline="\n") as f:
    f.write("\n".join(out) + "\n")
print(f"{len(icons)} icônes écrites : {OUT}")
