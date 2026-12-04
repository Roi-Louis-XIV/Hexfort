# Dimanche soir : première version jouable

Checklist pas à pas, de l'installation au premier test. Compter environ 1 h 30.

## 1. Installer les outils (30 min)

- [ ] **Git** : <https://git-scm.com/download/win> (options par défaut).
- [ ] **SDK .NET 8** : <https://dotnet.microsoft.com/download/dotnet/8.0>, colonne « SDK », Windows x64.
      Vérifier dans un terminal : `dotnet --version` doit afficher 8.x.
- [ ] **Godot 4, version .NET** : <https://godotengine.org/download>, bouton « Godot Engine – .NET ».
      C'est un zip sans installation : le décompresser dans `C:\Outils\Godot`. Noter le numéro de version (ex. 4.5.1).
- [ ] **Claude Code** : suivre l'installation officielle (docs.claude.com, rubrique Claude Code), puis se connecter avec son compte Claude.
- [ ] **Blender** (pour plus tard) : <https://www.blender.org/download/>.

## 2. Récupérer le projet (5 min)

```
cd C:\Projets
git clone https://github.com/Roi-Louis-XIV/Hexfort.git
cd Hexfort
git checkout prototype-v0.1
```

## 3. Lancer Claude Code et faire compiler (30 à 45 min)

Dans le dossier `Hexfort`, taper `claude`, puis coller ce message :

> Lis CLAUDE.md et README.md. Le code a été écrit sans compilateur : fais compiler le projet.
> 1. Godot installé : version X.Y.Z (.NET) dans C:\Outils\Godot. Mets Hexfort.csproj à cette version.
> 2. Lance `dotnet build` puis `dotnet run --project tests/Hexfort.SimTests -c Release`, corrige toutes les erreurs
>    jusqu'à ce que les tests passent, en respectant les règles de CLAUDE.md (déterminisme, entiers, pas de Godot dans src/Sim).
> 3. Donne-moi le résultat du test de 50 000 ennemis (ticks par seconde).
> 4. Explique-moi en français ce que tu as corrigé, puis fais un commit sur la branche prototype-v0.1.

Remplacer X.Y.Z par la version de Godot notée à l'étape 1.

## 4. Premier lancement dans Godot (15 min)

- [ ] Ouvrir Godot, **Importer**, choisir `project.godot`.
- [ ] Cliquer sur **Build** (marteau), puis **Lancer** (F5).
- [ ] S'il y a des erreurs : copier le texte du panneau « Sortie » et le donner à Claude Code.

À vérifier pendant le test :
- [ ] La caméra bouge (ZQSD, molette, A/E).
- [ ] Sélection au cadre et déplacement au clic droit.
- [ ] La première vague arrive au bout d'une minute ; les archers sur les murs tirent.
- [ ] Les paysans récoltent (sélection, clic droit sur un arbre).
- [ ] Construire des murs avec B.
- [ ] **F9** : test à 20 000 ennemis. Noter les images par seconde affichées.

## 5. Me faire le retour

Envoyer à Claude (ici ou dans Claude Code) :
- le résultat du test de 50 000 ennemis et les images par seconde du test F9 ;
- ce qui marche, ce qui ne marche pas, ce qui est désagréable à jouer ;
- une capture d'écran.

Ensuite : chargement des fichiers `data/`, bâtiments de production, puis les premiers modèles Blender (`blender/`).
