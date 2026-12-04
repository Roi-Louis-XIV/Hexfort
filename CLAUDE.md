# Hexfort : instructions pour Claude

RTS coopératif de survie médiévale, jusqu'à 16 joueurs. Godot 4 (.NET) + C# (.NET 8).
**L'utilisateur est francophone** : réponses, commentaires de code, messages de commit et interface en français.
Projet personnel et **secret** (studio « Le Royaume ») : ne rien publier, ne rien partager.

---

## 1. L'objectif final

Un « Diplomacy is Not an Option » poussé à l'extrême, en multijoueur coopératif :

- **Jusqu'à 16 joueurs**, chacun avec sa cité fortifiée sur une grande carte, qui survivent ensemble à des **vagues infinies**.
- **La horde est toujours noire** : gobelins, loups géants, orques, archers orques, béliers, échelles, trolls, chefs de guerre,
  démons, et un Seigneur démon en boss toutes les 10 vagues (noms originaux, inspiration « sièges du Seigneur des anneaux »).
  Les vagues arrivent par les bords, jamais par le même côté deux fois de suite, parfois par plusieurs côtés,
  et deviennent de plus en plus organisées.
- **Moyen âge réaliste, sans magie ni pouvoirs divins** pour les joueurs.
- **Économie profonde** : 4 ressources (nourriture, bois, pierre, or), paysans, dépôts, fermes, ressources qui s'épuisent
  et se renouvellent (écosystème), commerce et caravanes entre joueurs.
- **205 technologies sur 10 âges**, avec des choix exclusifs (l'option non choisie coûte ×5), payées en **points de recherche**
  gagnés en tuant des ennemis.
- **48 unités** en 5 catégories (infanterie, tireurs, cavalerie, siège, soutien), avec des forces et faiblesses par les stats.
- **Fortifications très poussées** : murs par paliers, portes verrouillables, tours et murs avec emplacements (archers, trébuchets),
  douves, ponts et ponts-levis, fossés, pieux, pièges, talus ; utiliser le terrain (rivières, forêts, collines, montagnes).
- **Des dizaines de milliers d'unités** à l'écran : objectif 50 000 unités, 60 FPS, 20 ticks/s sur le PC de développement.
  Population sans plafond autre que les maisons. Avant le multijoueur, un **test de performance** mesure chaque PC ;
  en salon, le plus petit score fixe le plafond d'unités.
- **Modes** : coopératif d'abord (élimination quand on perd son centre-ville), puis modes Roi et Merveille, PvP plus tard.
- **Style visuel** : formes géométriques simples aujourd'hui, puis **modèles low-poly faits dans Blender** (.glb).
  Le style doit rester interchangeable (catalogue visuel). Bande-annonce plus tard, filmée dans le jeu (Movie Maker de Godot).
- **Publication** : Steam (relais pair-à-pair Steam pour le multijoueur).

Le document de conception complet (unités, bâtiments, technologies, vagues, interface, modélisation) est tenu à part ;
les fichiers `data/*.json` en sont la traduction chiffrée et font foi pour le code.

---

## 2. Règles non négociables

1. **La simulation (`src/Sim`) est 100 % déterministe**, car le multijoueur sera en lockstep
   (chaque PC calcule la même partie à partir des mêmes ordres).
   - Uniquement des entiers : positions en millimètres, temps en ticks (20 par seconde). Jamais de `float`/`double`
     dans l'état de la simulation. Seule exception : `SimMath.ISqrt`, qui corrige le résultat en entier.
     Les décimales des fichiers JSON sont converties une fois, au chargement, avec `decimal`.
   - Un seul générateur aléatoire : `DetRng`, initialisé par la graine de la partie. Jamais `System.Random`.
   - Toujours parcourir les unités et les bâtiments dans l'ordre de leur index. Pas de `Dictionary` ni de `HashSet`
     parcouru pour prendre une décision (leur ordre n'est pas garanti) ; ils ne servent qu'à des recherches par clé.
   - Les joueurs n'agissent que par des `Command`, mises en file puis appliquées au début d'un tick.
   - Toute nouvelle donnée d'état entre dans l'empreinte (`ComputeHash` / `KingdomHash`).
2. **`src/Sim` ne dépend pas de Godot** (aucun `using Godot`). Elle doit pouvoir tourner dans un test console.
3. **La simulation ignore l'apparence.** Une unité a un type, jamais une forme ou un modèle.
   Le rendu (`src/Game`) associe chaque type à son mesh : passer des formes géométriques aux modèles
   Blender (.glb) ne doit toucher que la couche de rendu.
4. **Performances** : objectif 50 000 unités, 60 FPS et 20 ticks/s (i7, 64 Go, RTX 4070 Ti).
   Données en tableaux parallèles, grille spatiale (cases de 4 m), champs de flux partagés, recherches de cibles étalées
   sur plusieurs ticks, rendu par MultiMesh. **Pas d'allocation par unité et par tick.**
5. **Jeu piloté par les données** : aucune stat, aucun nom et aucun texte d'interface en dur dans le code.
   Tout vient de `data/*.json` et `data/textes/fr.json` (`Textes.T("cle", valeurs)`), pour équilibrer et renommer sans recompiler.
6. **Bâtiments à niveaux** : chaque bâtiment a 3 niveaux (PV, coût, efficacité, unités formées en même temps).
   Les niveaux 2 et 3 se débloquent par la recherche, qui améliore **aussitôt et gratuitement tous** les bâtiments du type ;
   un bâtiment construit ensuite naît au niveau recherché.
7. Après chaque modification de `src/Sim` : `dotnet run --project tests/Hexfort.SimTests -c Release`.
   Le test de déterminisme doit toujours passer. Ajouter un test pour chaque nouvelle mécanique.

---

## 3. Décisions de conception prises avec l'utilisateur

- **Caserne et archerie disponibles dès le départ**, sans recherche (il faut pouvoir se défendre tout de suite).
- **Chaque bâtiment de production ne forme au départ que son unité de base** (`unite_de_base` : caserne → homme d'armes,
  archerie → archer, écurie → cavalier, atelier → baliste, centre-ville → paysan…). Les autres unités se débloquent
  par recherche (techs de type `unite`, dont les « Formation : … »). Les recherches d'amélioration du bâtiment
  augmentent sa capacité : 1, puis 2, puis 3 unités formées en même temps.
- **Les paysans construisent tout** : un bâtiment ou une fortification posé n'est qu'un chantier qui n'avance qu'avec des paysans
  (100 % pour le premier, +60 % par paysan suivant, 8 au plus). Ils réparent à moitié prix (au prorata des PV rendus).
- **Les paysans ne se battent pas** : un ennemi à moins de 12 cases les fait fuir au centre-ville ; ils reprennent leur travail 6 s après.
- **Unités payées à l'ajout dans la file**, une file de 20 au plus par bâtiment.
- **Population** : seules les maisons et le centre-ville la font monter (bonus de départ provisoire dans `partie.json`).
- **Recherche** : une à la fois, en points de recherche (PR) gagnés en tuant. Choix exclusif : l'autre option coûte ×5 (×2 avec Archives royales).
- **Les ennemis gagnent +2 % de PV et de dégâts par vague** ; vagues organisées dès la vague 10 ; boss toutes les 10 vagues.
- **Carte carrée**, de taille choisie à la création de la partie (petite 256 m à immense 768 m, dans `partie.json`) ;
  rochers, forêts, gisements et collines proportionnels à la surface.
- **Zoom à la R.U.S.E.** : on dézoome jusqu'à voir toute la carte ; la caméra se redresse et, au-delà de 150 m,
  la vue stratégique remplace les unités par des pions (un par groupe, taille selon l'effectif). Zoom vers le curseur.
- **Brouillard de guerre activable dans le menu de création de partie** : jamais vu (noir), déjà vu (assombri), visible.
  Il est calculé par l'affichage seulement (vision des unités et bâtiments dans les données) : la simulation reste
  identique pour tous ; la horde n'est dessinée que dans les zones visibles.
- **Tout se fait à la souris** : barre de commandes en bas de l'écran (fortifications, bâtiments, recherches, âge, portes,
  posture, formation, options, menu) et boutons du contexte (types à poser, unités à produire, recherches) avec coûts en infobulle.
  Les raccourcis clavier sont un plus, **tous modifiables dans Options** (défauts dans `data/touches.json`,
  choix du joueur dans `user://touches.json`). Ne jamais coder une touche en dur : passer par `Raccourcis`.
- **Douves** : le joueur ne les franchit que par un pont ; la horde peut y nager très lentement (sinon une base entourée serait imprenable).
- Un humain fait 1,8 m ; 1 case = 1 m. Tous les soldats humains partagent le même corps ; seuls l'équipement et le casque changent
  (archer : chapel de fer rond ; cavalerie : heaume à plumet). La horde est noire, seuls les yeux sont rouges.

---

## 4. Architecture

### Simulation (`src/Sim`, sans Godot)
- `SimMath.cs` : `ISqrt`, `Clamp`, `Abs`, générateur `DetRng`.
- `GameData.cs` / `GameData.Extra.cs` : chargement de tout `data/`. Types : `BuildingType`, `TechDef` (+ `Mods`), `AgeDef`,
  `FortType`, `Modifier`. Matrice des bonus de combat `BonusPercent[attaquant × N + cible]`.
  Les 6 premiers types d'unités gardent l'ordre de l'énumération `UnitKind` (homme d'armes, archer, gobelin, orque, troll, paysan) ;
  les autres types sont des index au-delà (`(UnitKind)index`).
- `UnitDefs.cs` : `UnitDef` (stats en entiers, étiquettes, bonus, charge, aura, soin, brûlure, zone…) et la table `UnitDefs.All`
  (remplie par `GameData` ; petite table intégrée seulement si les fichiers manquent).
- `Grid.cs` : grille (1 case = 1 m). Types de case : vide, rocher, mur, centre-ville, baies, arbre, pierre, or, bâtiment, porte,
  fossé, douve, pont, pont-levis, pieux, piège, eau, gué, chantier. Tableaux : PV des structures, PV max, type de fortification,
  porte ouverte, travail restant des chantiers, case sous un chantier, hauteur (collines, talus), ressource d'origine.
  `FlowField` : Dijkstra entier, un champ partagé par des milliers d'unités ; la horde peut traverser murs, portes et bâtiments
  en les détruisant (avec un coût).
- `Commands.cs` : tous les ordres (déplacement avec charge et formation, récolte, bâtiments, production, recherche, âge, chantiers,
  fortifications, amélioration des murs, portes, postures, tours, ralliement, outils de test).
- `Simulation.cs` : taille de carte variable (`MapSize`, choisie à la création), boucle de tick, unités en tableaux, grille spatiale, carte, apparitions, ordres de déplacement, récolte, empreinte.
- `Simulation.Combat.cs` : mise à jour d'une unité ; bonus contre étiquettes, charge, auras, soins, brûlure, zone, portée minimale,
  régénération, pièges et pieux, postures, attaque en mouvement, formations, unités postées dans les tours, déplacement selon le terrain.
- `Simulation.Kingdom.cs` : bâtiments (chantiers, production en parallèle, réparation, population), recherche, niveaux, passage d'âge.
- `Simulation.Fortif.cs` : fortifications en chantiers bâtis par les paysans (lots `SiteJob`), portes et ponts-levis,
  amélioration des murs par palier, terrain (rivière, gués, collines, portes de l'enceinte de départ).
- `Simulation.Economy.cs` : dépôts, fermes, repousse des forêts et des baies, production passive, bonus de récolte.
- `Simulation.Horde.cs` : composition des vagues selon `poids_vague`, rangs des vagues organisées, boss.
- `Simulation.Modifiers.cs` : effets chiffrés des technologies (`modificateurs` de `techs.json`), recalculés à chaque recherche.

### Jeu (`src/Game`, Godot)
- `MenuPartie.cs` : menu de création de partie (taille de carte, brouillard, graine, accès aux options) → `GameSettings`.
- `BarreCommandes.cs` : barre de boutons en bas de l'écran ; appelle les méthodes publiques de `Main` (`ToggleWallMode`, `Train`…).
- `Raccourcis.cs` / `MenuOptions.cs` : raccourcis configurables (positions physiques des touches, échange en cas de doublon).
- `Main.cs` : boucle à pas fixe (20 ticks/s) + interpolation, entrées clavier/souris → commandes, sélection, panneaux.
- `FogOfWar.cs` : brouillard du joueur local (zones de 2 m, voile transparent au-dessus du terrain).
- `RtsCamera.cs` : zoom vers le curseur, inclinaison qui se redresse en dézoomant, vue stratégique (`Strategic`).
- `UnitRenderer.cs` : un MultiMesh par type d'unité (forme par catégorie), flèches, pions de la vue stratégique.
- `WorldRenderer.cs` : sol, rochers, ressources, murs (couleur selon matériau et PV), cases spéciales, bâtiments, aperçu de construction.
- `RtsCamera.cs`, `Hud.cs`, `Textes.cs` : caméra RTS, zones de texte, textes de `data/textes/fr.json`.
- Les commandes du jeu sont décrites dans `README.md`.

### Tests (`tests/Hexfort.SimTests`)
ISqrt, déterminisme, graines différentes, vagues, économie, royaume (chantiers, production, réparation, recherche, âges, niveaux),
fortifications et technologies, test de performance à 50 000 ennemis.

### Données (`data/`)
- `units.json` (48 unités : stats, coûts, bâtiment, recherche requise, étiquettes, bonus, spécialités),
- `enemies.json` (10 ennemis : stats, PR rapportés, poids et rang dans les vagues, spécialités),
- `techs.json` (205 technologies + 11 « Formation » + 62 améliorations de bâtiment ; choix exclusifs, prérequis, `modificateurs`),
- `buildings.json` (bâtiments et leurs 3 niveaux, tours, fortifications et aménagements posables, règles générales),
- `ages.json`, `research.json`, `waves.json`, `partie.json` (départ, terrain, réglages), `textes/fr.json` (interface).

### Interface (`docs/concept/`)
`interface_jeu.png` est le concept validé de l'interface (généré avec ChatGPT) : bois sombre sculpté, fer forgé, laiton,
parchemin, titres gravés. Barre de ressources en haut, âge au centre, recherche en cours en haut à droite, alerte de vague,
mini-carte ornée en bas à droite, panneau du bas avec portrait, PV, stats, deux grands onglets « Construction » et « Armées »,
et grille d'actions à icônes. Les éléments séparés (panneaux, boutons, cadres, icônes) iront dans `assets/ui/`.
Le monde 3D de ce concept est plus détaillé que le style du jeu (low-poly, pensé pour 50 000 unités) : seule l'interface fait foi.

### Modèles 3D (`blender/`)
`modeles_p1.py` génère 9 modèles simples par script. **Codex** prend en charge les vrais modèles avec un générateur 3D local,
sur la branche `modeles-3d`, dans `blender/` uniquement (fichiers `blender/export/<id>.glb`, id = celui de `data/units.json`).
Conventions : 1 m = 1 case, base à z = 0, regard vers +Y dans Blender, matériau `Equipe` = couleur du joueur.

---

## 5. État d'avancement

**Tout le code a été écrit sans compilateur** (sur téléphone, avant que le PC soit disponible).
Il faut s'attendre à des erreurs de compilation et à des bugs de logique.

Fait (à vérifier) :
- Simulation déterministe, vagues, champs de flux, murs destructibles, combat, grille spatiale, rendu MultiMesh.
- Chargement des données, bâtiments, production, population, recherche, niveaux, âges, réparation, fuite des paysans.
- Effets de 64 technologies, bonus de combat, horde complète, siège, fortifications, tours, économie avancée,
  postures, charge, formations, ralliement, rivière et collines.

Partiel ou manquant :
- Technologies dont l'effet reste en texte seul (environ 150) : à traduire en `modificateurs` ou en mécaniques.
- Échelles de la horde (elles frappent les murs au lieu de les escalader), pavoisier (protection des tireurs derrière lui),
  herse, barbacane, rondins, barils de poix, tour posée sur un mur, emplacements d'engins sur les murs.
- Réparation des murs et du centre-ville ; amélioration des murs immédiate (sans paysans).
- Commerce, marché, caravanes, aide entre alliés (ressources et unités), modes Roi et Merveille.
- Multijoueur lockstep, test de performance au lancement, plafond d'unités.
- Icônes sur les boutons, panneaux plus jolis, mini-carte, sauvegarde, menus (au-delà du menu de création), sons, options.
- Une cité par joueur sur les grandes cartes (aujourd'hui un seul joueur au centre).
- Données embarquées dans le jeu exporté (aujourd'hui lues dans le dossier du projet via `res://data`).

---

## 6. Ce qu'il faut faire, dans l'ordre

1. **Faire compiler** : `dotnet build`, puis les tests (`dotnet run --project tests/Hexfort.SimTests -c Release`).
   Si Godot se plaint de la version de `Godot.NET.Sdk`, mettre la version de Godot installée dans `Hexfort.csproj`.
   Corriger sans changer les règles ci-dessus ; expliquer en français ce qui a été corrigé.
2. **Faire passer tous les tests**, puis lancer le jeu dans Godot (F5) et corriger ce qui plante.
3. **Mesurer les performances** : test à 50 000 ennemis (console) et touche F9 en jeu. Optimiser si on est sous 20 ticks/s ou 60 FPS
   (profilage, puis éventuellement simulation répartie sur plusieurs cœurs, sans casser le déterminisme).
4. **Jouer et corriger** avec l'utilisateur : équilibrage dans les JSON, ergonomie.
5. **Brancher les modèles Blender** de Codex à la place des formes géométriques (couche de rendu seulement).
6. Compléter les mécaniques partielles (section 5), puis **interface en boutons** et mini-carte.
7. **Multijoueur lockstep via Steam** (hôte, relais, échange des commandes par tick, vérification de l'empreinte,
   détection de désynchronisation), test de performance au lancement et plafond d'unités par le PC le plus lent.
8. Commerce et aide entre joueurs, modes de jeu, sauvegarde, menus, sons, puis bande-annonce filmée dans le jeu.

---

## 7. Méthode de travail

- Travailler sur la branche `prototype-v0.1` (ou une branche dédiée), jamais directement sur `main`.
- Petits commits en français qui disent ce qui change et pourquoi.
- Toute nouvelle stat, tout nouveau nom ou texte va dans `data/` ; mettre à jour ce fichier et `README.md` quand l'architecture
  ou les commandes changent.
- Le PC de développement : Intel i7, 64 Go de RAM, RTX 4070 Ti, SSD NVMe 2 To, Windows.
