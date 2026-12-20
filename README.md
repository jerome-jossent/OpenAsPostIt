# OpenAsPostIt

Ouvre une image en "post-it" (fenêtre sans bordure, toujours au-dessus) depuis le clic droit de l'Explorateur.

## Compiler
Double-cliquer sur `publish.bat` (ou lancer `dotnet publish` depuis un terminal développeur).
Les 3 exécutables sont générés dans `dist\` :
- `OpenAsPostIt.exe` : le programme
- `InstallOpenAsPostIt.exe` : ajoute l'entrée au menu contextuel
- `UninstallOpenAsPostIt.exe` : la retire

## Installer
1. Copier le contenu de `dist\` dans un dossier stable (ex. `C:\Outils\OpenAsPostIt\`).
2. Lancer `InstallOpenAsPostIt.exe`.
   Windows 11 : pour l'entrée dans le menu moderne, activer le mode développeur
   (Paramètres > Système > Pour les développeurs) avant l'installation.

## Utiliser
- Glisser : déplacer — Molette : zoom (min. 32 px) — Ctrl + molette : opacité — Échap : fermer
- Clic droit : toujours au-dessus, zoom (curseur), opacité (curseur), taille d'origine, mode traversant, fermer
- Mode traversant : une icône apparaît dans la zone de notification ; double-clic dessus pour le désactiver.
