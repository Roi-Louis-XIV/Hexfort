# Hexfort

Jeu de stratégie en temps réel coopératif, jusqu'à 16 joueurs : chaque joueur bâtit sa cité fortifiée,
et tous survivent ensemble à des vagues infinies de gobelins, orques, trolls et démons.
Moyen âge réaliste, des milliers d'unités à l'écran, multijoueur en lockstep.

> Projet personnel, Le Royaume. Le document de conception complet (unités, technologies, vagues, interface)
> est tenu à part et sert de référence.

## Version actuelle : prototype technique 0.1

Objectif : vérifier les fondations avant tout le reste.

- Simulation **déterministe** en entiers, séparée du moteur (`src/Sim`), prête pour le multijoueur lockstep.
- Carte de 256 × 256 cases, rochers, centre-ville entouré d'une enceinte de murs.
- **Vagues** qui grossissent de 7 % à chaque fois et arrivent par 1 à 3 bords, jamais le même côté deux fois de suite.
- Ennemis : gobelins, orques (dès la vague 4), trolls (dès la vague 8) ; ils contournent les rochers et
  **défoncent les murs** quand c'est le chemin le plus court (champs de flux).
- Unités du joueur : hommes d'armes et archers ; les archers postés **sur un mur** gagnent 2 m de portée.
- **Économie** : baies, arbres, pierre et or sur la carte ; les **paysans** récoltent, rapportent au centre-ville
  et repartent tout seuls vers la ressource la plus proche. Les unités et les murs coûtent des ressources.
- Contrôle RTS : sélection au cadre, ordres de déplacement, groupes Ctrl+1..9, construction de murs à la souris.
- Rendu en formes géométriques simples par **MultiMesh** (des dizaines de milliers d'unités).
- Mesure des performances en direct, et un **test à 20 000 ennemis** (touche F9).

## Installer et lancer

1. Installer le **SDK .NET 8** : <https://dotnet.microsoft.com/download/dotnet/8.0>
2. Installer **Godot 4, version .NET** (« Godot Engine – .NET », pas la version standard) : <https://godotengine.org/download>
3. Ouvrir Godot, cliquer sur **Importer**, choisir le fichier `project.godot` de ce dossier.
4. Cliquer sur **Build** (marteau en haut à droite), puis **Lancer** (F5).

Si la compilation se plaint de la version de `Godot.NET.Sdk`, remplacer `4.4.1` dans `Hexfort.csproj`
par la version exacte de Godot installée (par exemple `4.5.1`).

## Commandes

Toutes les actions sont aussi dans la **barre de boutons en bas de l'écran**. Les touches ci-dessous sont celles par défaut :
elles se changent dans **Options** (menu de création de partie ou F11).

| Action | Touches |
| --- | --- |
| Déplacer la caméra | ZQSD (AZERTY) / WASD (QWERTY) ou flèches |
| Zoom | Molette |
| Rotation de la caméra | A / E (AZERTY), Q / E (QWERTY) |
| Sélectionner | Clic gauche, ou clic gauche + glisser |
| Déplacer la sélection | Clic droit |
| Créer / rappeler un groupe | Ctrl + 1..9 / 1..9 |
| Construire des murs | B, puis glisser au sol ; Échap pour sortir |
| Récolter | Sélectionner des paysans, clic droit sur un arbre, des baies, de la pierre ou de l'or |
| Sélectionner les paysans inactifs | Tab |
| Poser un bâtiment | Sélectionner des paysans, V, F1 / F2 pour choisir, clic gauche pour poser : les paysans vont construire. Échap pour sortir |
| Envoyer des paysans sur un chantier | Clic droit sur le chantier |
| Sélectionner un bâtiment | Clic gauche dessus (sans unité dessous) |
| Produire dans le bâtiment sélectionné | Alt + 1..9 (avec Maj : ×5) |
| Recherches | G pour ouvrir, Alt + 1..9 pour lancer, F3 / F4 pour changer de page |
| Passer à l'âge suivant | X |
| Zoom (vers le curseur) ; dézoomer loin = vue stratégique avec des pions | Molette |
| Revenir au menu de création de partie | F10 |
| Fortifications (mur, porte, fossé, douve, pont, pont-levis, pieux, pièges, talus) | B, F5 / F6 pour le type, glisser pour tracer (les paysans sélectionnés construisent) ; Ctrl + glisser = améliorer des murs |
| Ouvrir / fermer les portes et ponts-levis | L |
| Charger (attaque en mouvement) | Ctrl + clic droit |
| Formation des prochains ordres (libre, ligne, colonne, carré) | F |
| Posture de la sélection (agressive, défensive, tenir la position) | T |
| Poster des soldats dans une tour | Clic droit sur la tour |
| Cultiver une ferme | Paysans + clic droit sur la ferme |
| Point de ralliement | Sélectionner le bâtiment, puis clic droit au sol |
| Achat direct de test : 10 hommes d'armes / 10 archers / 5 paysans | H / J / K (avec Maj : ×5) |
| +1 000 de chaque ressource et 1 000 points de recherche (test) | F8 |
| Lancer la vague suivante | N |
| Vagues deux fois plus grosses / plus petites | Page précédente / Page suivante |
| Test de performance (20 000 ennemis) | F9 |
| Recommencer | Ctrl + R (ou R en fin de partie) |

## Tests de la simulation (sans Godot)

```
dotnet run --project tests/Hexfort.SimTests -c Release
```

Vérifie la racine carrée entière, le **déterminisme** (deux simulations avec les mêmes ordres donnent exactement
la même empreinte), les vagues, l'économie, et mesure les performances avec 50 000 ennemis.

## Organisation du code

```
src/Sim/    Simulation pure C#, sans Godot : grille, champs de flux, unités, combat, vagues, commandes.
src/Game/   Couche Godot : rendu MultiMesh, caméra, entrées, interface.
scenes/     Scène principale (presque vide : tout est créé par le code).
tests/      Tests console de la simulation (déterminisme, économie, performances).
```

Les règles d'architecture (déterminisme, données, rendu) sont détaillées dans [CLAUDE.md](CLAUDE.md).
