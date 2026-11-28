# Modèles Blender

`modeles_p1.py` génère les 9 modèles prioritaires (homme d'armes, archer, paysan, gobelin, orque, troll,
palissade, mur de pierre, centre-ville) et les exporte en `.glb` dans `blender/export/`.

- Dans Blender : onglet **Scripting** > **Ouvrir** `modeles_p1.py` > **Exécuter** (▶).
- Ou : `blender --background --python blender/modeles_p1.py`

Conventions : 1 m = 1 case, base à z = 0, les unités regardent vers +Y (avant de Godot après export),
matériau `Equipe` = couleur du joueur (remplacée par le jeu), horde noire aux yeux rouges.
Chaque modèle est une fonction courte : modifier les dimensions ou les couleurs puis relancer le script.

`apercu_p1.png` est un aperçu approximatif calculé sans Blender (le rendu réel sera plus propre).
