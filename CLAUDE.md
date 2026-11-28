# Hexfort : instructions pour Claude

RTS coopératif de survie médiévale (jusqu'à 16 joueurs), Godot 4 + C# (.NET 8).
L'utilisateur est francophone : code commenté en français, messages et interface en français.

## Règles non négociables

1. **La simulation (`src/Sim`) est 100 % déterministe**, car le multijoueur sera en lockstep
   (chaque PC calcule la même partie à partir des mêmes ordres).
   - Uniquement des entiers : positions en millimètres, temps en ticks (20 par seconde). Jamais de `float`/`double`
     dans l'état de la simulation. Seule exception : `SimMath.ISqrt`, qui corrige le résultat en entier.
   - Un seul générateur aléatoire : `DetRng`, initialisé par la graine de la partie. Jamais `System.Random`.
   - Toujours parcourir les unités dans l'ordre de leur index. Pas de `Dictionary` ni de `HashSet` parcouru
     pour prendre une décision (leur ordre n'est pas garanti).
   - Les joueurs n'agissent que par des `Command`, mises en file puis appliquées au début d'un tick.
2. **`src/Sim` ne dépend pas de Godot** (aucun `using Godot`). Elle doit pouvoir tourner dans un test console.
3. **La simulation ignore l'apparence.** Une unité a un type (`UnitKind`), jamais une forme ou un modèle.
   Le rendu (`src/Game`) associe chaque type à son mesh : passer des formes géométriques aux modèles
   low-poly Blender (.glb) ne doit toucher que la couche de rendu.
4. **Performances** : objectif 50 000 unités, 60 FPS et 20 ticks/s sur le PC de développement
   (i7, 64 Go, RTX 4070 Ti). Données en tableaux parallèles, grille spatiale, champs de flux partagés,
   recherches de cibles étalées sur plusieurs ticks, rendu par MultiMesh. Pas d'allocation par unité et par tick.
5. **Jeu piloté par les données** : aucune stat ni aucun nom en dur dans le code. Stats, coûts, noms d'unités, de bâtiments,
   de technologies et d'âges, et textes d'interface viennent de `data/*.json` (textes à extraire dans `data/textes/fr.json`),
   pour équilibrer et renommer sans recompiler.
6. **Bâtiments à niveaux** : chaque bâtiment a 3 niveaux (PV, coût, efficacité) ; les niveaux 2 et 3 se débloquent par la recherche, qui améliore aussitôt et gratuitement tous les bâtiments du type ; un bâtiment construit ensuite naît au niveau recherché.

## Architecture actuelle

- `src/Sim/SimMath.cs` : `ISqrt`, `Clamp`, générateur `DetRng`.
- `src/Sim/UnitDefs.cs` : types d'unités et leurs stats (issues du doc de conception).
- `src/Sim/Grid.cs` : grille 1 case = 1 m (vide, rocher, mur, centre-ville, baies, arbre, pierre, or),
  points de vie des murs, quantités de ressources,
  `FlowField` (Dijkstra entier ; la horde peut traverser un mur en le détruisant, avec un coût).
- `src/Sim/Commands.cs` : ordres des joueurs (déplacement, murs, apparitions, vagues, test de performance).
- `src/Sim/Simulation.cs` : boucle de tick, unités en tableaux, grille spatiale, combat, vagues, économie
  (paysans : aller à la ressource, récolter, rapporter au centre-ville, se réaffecter), coûts, empreinte d'état.
- `tests/Hexfort.SimTests` : tests console (`dotnet run --project tests/Hexfort.SimTests -c Release`).
  À lancer après chaque modification de `src/Sim` : le test de déterminisme doit toujours passer.
- `src/Game/Main.cs` : boucle à pas fixe + interpolation, entrées, sélection, construction, interface.
- `src/Game/UnitRenderer.cs`, `WorldRenderer.cs` : rendu MultiMesh des unités, murs, rochers, flèches.
- `src/Game/RtsCamera.cs`, `Hud.cs` : caméra RTS, textes d'interface, cadre de sélection.

## Prochaines étapes prévues

1. Faire compiler le jeu et les tests (le code a été écrit sans compilateur), mesurer 50 000 unités.
2. Stats en fichiers de données ; bâtiments de production avec file d'attente (aujourd'hui l'achat est instantané) ;
   fermes ; maisons et population.
3. Emplacements sur les murs et tours, portes verrouillables, engins de siège.
4. Multijoueur lockstep via Steam (hôte, relais, vérification de l'empreinte), test de performance au lancement
   et plafond d'unités fixé par le PC le plus lent.

## Données (`data/`)

Fichiers JSON tirés du doc de conception, pas encore lus par le code :
`units.json` (48 unités), `enemies.json` (10 ennemis), `techs.json` (205 technologies, choix exclusifs reliés),
`research.json`, `waves.json`, `buildings.json` (bâtiments, fortifications, aménagements, règles) et `ages.json` (coûts de passage).
Prochaine étape : un chargeur dans `src/Sim` (sans Godot, valeurs converties en entiers : mm, ticks) qui remplace `UnitDefs`.
