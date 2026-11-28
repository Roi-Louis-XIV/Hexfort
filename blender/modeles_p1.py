# Hexfort : génère les modèles low-poly prioritaires (P1) et les exporte en .glb pour Godot.
#
# Utilisation :
#   - dans Blender : onglet Scripting > Ouvrir ce fichier > Exécuter (▶) ;
#   - ou en ligne de commande : blender --background --python blender/modeles_p1.py
# Les fichiers .glb sont écrits dans blender/export/.
#
# Conventions :
#   - 1 unité Blender = 1 mètre = 1 case de la grille du jeu ; les pieds (ou la base) sont à z = 0.
#   - Les unités regardent vers +Y dans Blender (c'est l'avant -Z dans Godot après l'export glTF).
#   - Le matériau « Equipe » est la couleur du joueur : le jeu la remplace pour chaque joueur.
#   - La horde est noire ; seuls les yeux rouges ressortent.
#   - Tous les soldats humains partagent le même corps ; seuls l'équipement et le casque changent.

import bpy
import math
import os

try:
    DOSSIER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "export")
except NameError:
    DOSSIER = os.path.join(os.path.expanduser("~"), "hexfort_export")
os.makedirs(DOSSIER, exist_ok=True)


# ---------------------------------------------------------------- matériaux

def materiau(nom, rgb, rugosite=0.85, metal=0.0):
    m = bpy.data.materials.get(nom) or bpy.data.materials.new(nom)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (*rgb, 1.0)
        bsdf.inputs["Roughness"].default_value = rugosite
        bsdf.inputs["Metallic"].default_value = metal
    m.diffuse_color = (*rgb, 1.0)  # couleur dans la vue 3D
    return m


EQUIPE = materiau("Equipe", (0.10, 0.25, 0.80))
PEAU = materiau("Peau", (0.80, 0.58, 0.45))
METAL = materiau("Metal", (0.55, 0.56, 0.58), 0.4, 0.9)
CUIR = materiau("Cuir", (0.30, 0.18, 0.09))
CHAUSSES = materiau("Chausses", (0.18, 0.16, 0.14))
LIN = materiau("Lin", (0.62, 0.52, 0.36))
PAILLE = materiau("Paille", (0.80, 0.68, 0.30))
BOIS = materiau("Bois", (0.36, 0.23, 0.12))
BOIS_SOMBRE = materiau("BoisSombre", (0.20, 0.12, 0.06))
PLUME = materiau("Plume", (0.90, 0.90, 0.88))
PIERRE = materiau("Pierre", (0.50, 0.49, 0.46))
PIERRE_SOMBRE = materiau("PierreSombre", (0.33, 0.32, 0.30))
TORCHIS = materiau("Torchis", (0.78, 0.72, 0.60))
TUILE = materiau("Tuile", (0.48, 0.18, 0.12))
HORDE = materiau("Horde", (0.02, 0.02, 0.02))
HORDE_DETAIL = materiau("HordeDetail", (0.07, 0.07, 0.08))
FER_NOIR = materiau("FerNoir", (0.12, 0.12, 0.13), 0.5, 0.8)
OS = materiau("Os", (0.60, 0.55, 0.45))
YEUX = materiau("Yeux", (0.90, 0.05, 0.02), 0.3)


# ---------------------------------------------------------------- pièces

def piece(pieces, forme, pos, taille, mat, rot=(0, 0, 0), sommets=8):
    """Ajoute une primitive centrée en pos, mise à l'échelle et tournée (degrés)."""
    if forme == "cube":
        bpy.ops.mesh.primitive_cube_add(size=1, location=pos)
    elif forme == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(vertices=sommets, radius=0.5, depth=1, location=pos)
    elif forme == "cone":
        bpy.ops.mesh.primitive_cone_add(vertices=sommets, radius1=0.5, radius2=0, depth=1, location=pos)
    elif forme == "tronc":  # cône tronqué (massue, colonne)
        bpy.ops.mesh.primitive_cone_add(vertices=sommets, radius1=0.5, radius2=0.3, depth=1, location=pos)
    elif forme == "sphere":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=0.5, location=pos)
    else:
        raise ValueError(forme)
    o = bpy.context.active_object
    o.scale = taille
    o.rotation_euler = [math.radians(a) for a in rot]
    o.data.materials.append(mat)
    pieces.append(o)


def assembler(nom, pieces, x_apercu):
    """Fusionne les pièces, pose l'origine au sol, ombrage plat, exporte en .glb, puis range le modèle dans la scène."""
    bpy.ops.object.select_all(action="DESELECT")
    for p in pieces:
        p.select_set(True)
    bpy.context.view_layer.objects.active = pieces[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = nom
    o.data.name = nom
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    bpy.context.scene.cursor.location = (0.0, 0.0, 0.0)
    bpy.ops.object.origin_set(type="ORIGIN_CURSOR")
    for poly in o.data.polygons:
        poly.use_smooth = False
    bpy.ops.object.select_all(action="DESELECT")
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.export_scene.gltf(filepath=os.path.join(DOSSIER, nom + ".glb"), export_format="GLB", use_selection=True)
    o.location.x = x_apercu  # aperçu côte à côte (après l'export, qui reste centré)
    print("Exporté :", nom)


# ---------------------------------------------------------------- humains

def corps_humain(p, tunique, bras):
    """Corps commun à tous les humains (1,8 m)."""
    for s in (-1, 1):
        piece(p, "cube", (0.12 * s, 0, 0.42), (0.16, 0.18, 0.84), CHAUSSES)       # jambes
        piece(p, "cube", (0.31 * s, 0, 1.15), (0.13, 0.15, 0.60), bras)           # bras
        piece(p, "cube", (0.31 * s, 0, 0.82), (0.11, 0.12, 0.08), PEAU)           # mains
    piece(p, "cube", (0, 0, 1.17), (0.46, 0.26, 0.66), tunique)                   # torse
    piece(p, "cube", (0, 0, 0.90), (0.48, 0.28, 0.06), CUIR)                      # ceinture
    piece(p, "sphere", (0, 0, 1.63), (0.24, 0.24, 0.27), PEAU)                    # tête


def homme_d_armes():
    p = []
    corps_humain(p, EQUIPE, METAL)
    piece(p, "cyl", (0, 0, 1.72), (0.27, 0.27, 0.14), METAL)                      # casque à nasal
    piece(p, "cone", (0, 0, 1.87), (0.27, 0.27, 0.16), METAL)
    piece(p, "cube", (0, 0.13, 1.63), (0.03, 0.02, 0.12), METAL)                  # nasal
    piece(p, "cube", (-0.30, 0.20, 1.10), (0.42, 0.05, 0.55), EQUIPE)             # bouclier (bras gauche)
    piece(p, "sphere", (-0.30, 0.24, 1.10), (0.10, 0.06, 0.10), METAL)            # umbo
    piece(p, "cube", (0.31, 0.10, 0.76), (0.03, 0.03, 0.12), CUIR)                # épée : poignée
    piece(p, "cube", (0.31, 0.10, 0.85), (0.18, 0.04, 0.03), METAL)               # garde
    piece(p, "cube", (0.31, 0.10, 1.21), (0.04, 0.02, 0.70), METAL)               # lame
    return p


def archer():
    p = []
    corps_humain(p, EQUIPE, CUIR)
    piece(p, "cyl", (0, 0, 1.74), (0.44, 0.44, 0.03), METAL, sommets=12)          # chapel de fer : bord
    piece(p, "sphere", (0, 0, 1.78), (0.30, 0.30, 0.24), METAL)                   # calotte ronde
    piece(p, "cube", (-0.32, 0.12, 1.15), (0.04, 0.04, 0.50), BOIS)               # arc : poignée
    piece(p, "cube", (-0.32, 0.06, 1.50), (0.035, 0.035, 0.35), BOIS, rot=(20, 0, 0))   # branche haute
    piece(p, "cube", (-0.32, 0.06, 0.80), (0.035, 0.035, 0.35), BOIS, rot=(-20, 0, 0))  # branche basse
    piece(p, "cube", (-0.32, 0.00, 1.15), (0.008, 0.008, 1.02), LIN)              # corde
    piece(p, "cyl", (0.12, -0.18, 1.25), (0.10, 0.10, 0.50), CUIR, rot=(0, 15, 0))  # carquois
    piece(p, "cube", (0.18, -0.18, 1.53), (0.10, 0.06, 0.08), PLUME)              # empennages
    return p


def paysan():
    p = []
    corps_humain(p, LIN, LIN)
    piece(p, "cube", (0, 0, 0.90), (0.49, 0.29, 0.07), EQUIPE)                    # ceinture aux couleurs du joueur
    piece(p, "cone", (0, 0, 1.82), (0.62, 0.62, 0.20), PAILLE, sommets=10)        # chapeau de paille
    piece(p, "cyl", (0, 0, 1.76), (0.30, 0.30, 0.10), PAILLE, sommets=10)
    piece(p, "cyl", (0.31, 0.10, 1.05), (0.04, 0.04, 0.80), BOIS, sommets=6)      # hache : manche
    piece(p, "cube", (0.31, 0.18, 1.40), (0.03, 0.14, 0.10), METAL)               # fer
    return p


# ---------------------------------------------------------------- horde

def yeux(p, x, y, z, taille=0.05):
    for s in (-1, 1):
        piece(p, "cube", (x * s, y, z), (taille, 0.02, taille * 0.6), YEUX)


def gobelin():
    p = []  # petit et voûté (1,1 m)
    for s in (-1, 1):
        piece(p, "cube", (0.09 * s, 0, 0.20), (0.11, 0.13, 0.40), HORDE)                 # jambes
        piece(p, "cube", (0.22 * s, 0.08, 0.55), (0.08, 0.08, 0.40), HORDE)              # bras
        piece(p, "cone", (0.20 * s, 0.14, 0.92), (0.07, 0.07, 0.22), HORDE, rot=(0, 70 * s, 0))  # oreilles pointues
    piece(p, "cube", (0, 0.05, 0.58), (0.34, 0.24, 0.40), HORDE, rot=(-15, 0, 0))        # torse penché en avant
    piece(p, "sphere", (0, 0.16, 0.90), (0.30, 0.30, 0.24), HORDE)                       # grosse tête
    yeux(p, 0.07, 0.29, 0.92)
    piece(p, "cube", (0.22, 0.20, 0.45), (0.03, 0.02, 0.25), FER_NOIR)                   # dague
    return p


def orque():
    p = []  # massif (2 m), épaulières à pointes, hache
    for s in (-1, 1):
        piece(p, "cube", (0.15 * s, 0, 0.45), (0.20, 0.22, 0.90), HORDE)                 # jambes
        piece(p, "cube", (0.45 * s, 0, 1.20), (0.18, 0.20, 0.70), HORDE)                 # bras
        piece(p, "cube", (0.42 * s, 0, 1.62), (0.26, 0.36, 0.14), FER_NOIR)              # épaulières
        piece(p, "cone", (0.40 * s, 0, 1.80), (0.12, 0.12, 0.28), FER_NOIR, sommets=6)   # pointes
        piece(p, "cone", (0.09 * s, 0.22, 1.86), (0.04, 0.04, 0.10), OS, sommets=4)      # défenses
    piece(p, "cube", (0, 0, 1.30), (0.70, 0.40, 0.80), HORDE)                            # torse
    piece(p, "cube", (0, 0, 0.92), (0.72, 0.42, 0.10), HORDE_DETAIL)                     # ceinture
    piece(p, "sphere", (0, 0.05, 1.88), (0.32, 0.32, 0.32), HORDE)                       # tête
    piece(p, "cube", (0, 0.15, 1.78), (0.26, 0.12, 0.12), HORDE_DETAIL)                  # mâchoire
    yeux(p, 0.08, 0.21, 1.93)
    piece(p, "cyl", (0.45, 0.15, 1.00), (0.05, 0.05, 1.10), BOIS_SOMBRE, sommets=6)      # hache : manche
    piece(p, "cube", (0.45, 0.28, 1.45), (0.04, 0.26, 0.30), FER_NOIR)                   # fer
    return p


def troll():
    p = []  # géant (3,4 m), bloc irrégulier, massue
    for s in (-1, 1):
        piece(p, "cube", (0.35 * s, 0, 0.60), (0.50, 0.50, 1.20), HORDE, rot=(0, 0, 8 * s))      # jambes
        piece(p, "cube", (0.85 * s, 0.20, 1.60), (0.40, 0.40, 1.60), HORDE, rot=(-10, 0, 0))     # bras longs
        piece(p, "cube", (0.85 * s, 0.35, 0.75), (0.50, 0.50, 0.45), HORDE_DETAIL)               # poings
    piece(p, "cube", (0, 0.10, 1.90), (1.40, 0.90, 1.40), HORDE, rot=(-10, 0, 5))        # torse
    piece(p, "sphere", (0, 0.25, 1.60), (1.10, 0.80, 1.00), HORDE)                       # ventre
    piece(p, "cube", (0, 0.55, 2.75), (0.55, 0.55, 0.45), HORDE, rot=(-15, 0, 0))        # tête basse, penchée en avant
    yeux(p, 0.12, 0.83, 2.80, 0.08)
    for i, (x, z) in enumerate(((-0.35, 2.45), (0.25, 2.30), (0.0, 1.85))):              # pierres sur le dos
        piece(p, "cube", (x, -0.40, z), (0.35, 0.30, 0.35), HORDE_DETAIL, rot=(30, 45, 20 * i))
    piece(p, "tronc", (0.95, 0.60, 0.85), (0.50, 0.50, 1.60), BOIS_SOMBRE)  # massue (gros bout en bas)
    return p


# ---------------------------------------------------------------- structures

def palissade():
    p = []  # segment d'une case : 4 rondins taillés en pointe
    for x in (-0.25, 0.25):
        for y in (-0.25, 0.25):
            piece(p, "cyl", (x, y, 1.30), (0.48, 0.48, 2.60), BOIS, sommets=7)
            piece(p, "cone", (x, y, 2.75), (0.48, 0.48, 0.30), BOIS, sommets=7)
    piece(p, "cube", (0, 0, 1.90), (1.02, 1.02, 0.10), BOIS_SOMBRE)              # traverse
    return p


def mur_pierre():
    p = []  # segment d'une case, 3 m de haut, créneaux aux coins
    piece(p, "cube", (0, 0, 0.25), (1.0, 1.0, 0.50), PIERRE_SOMBRE)              # soubassement
    piece(p, "cube", (0, 0, 1.75), (1.0, 1.0, 2.50), PIERRE)
    for x in (-0.35, 0.35):
        for y in (-0.35, 0.35):
            piece(p, "cube", (x, y, 3.20), (0.30, 0.30, 0.40), PIERRE)            # merlons
    return p


def centre_ville():
    p = []  # 6 x 6 cases : halle à colombages, toit de tuiles, beffroi et bannière
    piece(p, "cube", (0, 0, 0.25), (6.0, 6.0, 0.50), PIERRE)                     # socle
    piece(p, "cube", (0, 0, 1.75), (5.0, 5.0, 2.50), TORCHIS)                    # halle
    for x in (-2.45, 2.45):
        for y in (-2.45, 2.45):
            piece(p, "cube", (x, y, 1.75), (0.25, 0.25, 2.50), BOIS)             # poteaux d'angle
    piece(p, "cube", (0, 0, 2.95), (5.1, 5.1, 0.15), BOIS)                       # sablière
    piece(p, "cone", (0, 0, 4.25), (7.8, 7.8, 2.50), TUILE, rot=(0, 0, 45), sommets=4)  # toit à 4 pans
    piece(p, "cube", (0, 2.51, 1.00), (1.20, 0.05, 1.50), BOIS_SOMBRE)           # porte (face avant)
    piece(p, "cube", (0, 0, 5.30), (1.20, 1.20, 1.20), BOIS)                     # beffroi
    piece(p, "cone", (0, 0, 6.40), (2.0, 2.0, 1.0), TUILE, rot=(0, 0, 45), sommets=4)
    piece(p, "cyl", (0, 0, 7.50), (0.06, 0.06, 1.60), BOIS, sommets=6)           # mât
    piece(p, "cube", (0.33, 0, 8.00), (0.60, 0.03, 0.40), EQUIPE)                # bannière du joueur
    return p


# ---------------------------------------------------------------- génération

def tout_generer():
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    modeles = [
        ("homme_d_armes", homme_d_armes), ("archer", archer), ("paysan", paysan),
        ("gobelin", gobelin), ("orque", orque), ("troll", troll),
        ("palissade", palissade), ("mur_pierre", mur_pierre), ("centre_ville", centre_ville),
    ]
    x = 0.0
    for nom, fabrique in modeles:
        largeur = 7.0 if nom == "centre_ville" else (3.0 if nom == "troll" else 1.5)
        x += largeur / 2
        assembler(nom, fabrique(), x)
        x += largeur / 2
    print("Terminé :", len(modeles), "modèles dans", DOSSIER)


tout_generer()
