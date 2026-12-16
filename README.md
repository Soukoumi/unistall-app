# Unistall

Unistall est un gestionnaire Windows pour repérer les applications installées, lancer leur désinstalleur et examiner les dossiers qui restent ensuite.

## Ce que fait l’application

- Scanne les entrées de désinstallation enregistrées dans le Registre Windows, en 32 et 64 bits, pour l’utilisateur actuel et l’ordinateur.
- Ajoute les applications Microsoft Store du profil Windows actuel.
- Permet de rechercher et filtrer les résultats.
- Lance le désinstalleur enregistré par Windows, une application à la fois, après confirmation.
- Après la désinstallation, recherche jusqu’à trois niveaux dans Program Files, ProgramData et les dossiers de profil Windows (Local, Roaming et LocalLow) pour retrouver les dossiers portant le nom exact de l’application, son package ou le dossier d’installation déclaré.
- Demande une seconde confirmation avant de supprimer des dossiers résiduels.

## Limites de sécurité

- Le scan est en lecture seule. Il ne supprime pas de fichiers.
- Les composants système, mises à jour Windows, runtimes partagés et packages Store déclarés non supprimables sont protégés.
- Si Windows ne fournit pas de désinstalleur reconnu, le bouton reste désactivé.
- Les préférences et données utilisateur sont décochées par défaut dans la fenêtre de nettoyage. Elles peuvent contenir des sauvegardes ou des réglages personnels.
- Un dossier qui contient un lien vers un autre emplacement n’est pas proposé à la suppression.
- Unistall ne nettoie pas le Registre, les pilotes, les services Windows ni tout le disque.

Le nettoyage recherche des dossiers d’application connus, puis affiche leur chemin, leur taille et leur catégorie avant toute suppression. Il ne peut pas garantir la détection de chaque fichier créé sous un nom différent ou rangé dans un dossier partagé. Les données utilisateur restent à confirmer explicitement.

## Compilation Windows

```powershell
dotnet publish src/UnistallApp.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Le site de téléchargement est à la racine du dépôt (`index.html`). Il pointe vers le fichier `Unistall.exe` de la dernière release GitHub.

