# Unistall

Unistall est un centre de maintenance Windows qui regroupe la désinstallation d’applications, un explorateur de fichiers en lecture seule, le nettoyage ciblé de caches et des analyses antivirus avec Microsoft Defender.

## Applications

- Scanne les entrées de désinstallation du Registre Windows en 32 et 64 bits, pour l’utilisateur actuel et l’ordinateur.
- Ajoute les applications Microsoft Store du profil Windows actuel.
- Recherche, filtre et affiche une recommandation pour chaque application.
- Lance le désinstalleur enregistré par Windows après confirmation.
- Protège les composants système, mises à jour Windows, runtimes partagés et packages Store non supprimables.
- Recherche les dossiers résiduels après une désinstallation et demande une seconde confirmation avant tout nettoyage.

La recommandation « désinstallable » signifie que Windows fournit une méthode de désinstallation reconnue. Elle ne signifie pas que l’application est inutile pour l’utilisateur.

## Mise à jour intégrée

- Le bouton **Vérifier la MAJ** consulte la dernière release publique du dépôt GitHub et compare son numéro à celui de l’application.
- Après confirmation, il télécharge l’asset `Unistall.exe` en HTTPS, vérifie qu’il s’agit d’un exécutable Windows puis ferme et relance automatiquement Unistall.
- Le hash SHA-256 fourni par l’API GitHub pour l’asset est vérifié lorsqu’il est disponible. À défaut, si l’asset optionnel `Unistall.exe.sha256` ou `SHA256SUMS.txt` est présent, son hash est également obligatoirement vérifié avant installation.
- L’ancien exécutable est sauvegardé pendant le remplacement et restauré en cas d’échec. Une élévation Windows peut être demandée si le dossier d’installation n’est pas accessible en écriture.

Pour publier une mise à jour, augmente la version dans `UnistallApp.csproj`, crée une release GitHub avec l’exécutable `Unistall.exe` et, recommandé, son fichier de hash :

```powershell
dotnet publish src/UnistallApp.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
(Get-FileHash .\publish\Unistall.exe -Algorithm SHA256).Hash + "  Unistall.exe" | Set-Content .\publish\Unistall.exe.sha256
```

## Explorateur

- Parcourt les lecteurs fixes et amovibles accessibles, ainsi que tout chemin saisi manuellement.
- Affiche fichiers, dossiers, tailles, dates et une estimation de leur importance : critique Windows, données personnelles, application, données d’application, cache ou élément à vérifier.
- Fonctionne en lecture seule : aucun bouton de suppression n’est proposé dans l’explorateur.
- Envoie le fichier ou dossier sélectionné vers une analyse Microsoft Defender.

Les dossiers refusés par Windows restent inaccessibles. L’application ne contourne pas les permissions et ne prétend pas déterminer avec certitude l’utilité de chaque fichier.

## Nettoyage du cache

- Mesure la taille des caches connus avant toute suppression.
- Cible notamment les fichiers temporaires, miniatures, caches DirectX, rapports de plantage et caches HTTP/code/graphique de Chrome et Edge.
- Ne cible pas les documents, mots de passe, cookies, favoris, historique, registre, pilotes, services ou mises à jour Windows.
- Ignore les fichiers verrouillés et les liens de type reparse point plutôt que de forcer leur suppression.
- Exige une confirmation avant un nettoyage définitif et fournit un rapport d’espace libéré.

Certains emplacements Windows peuvent nécessiter une exécution en tant qu’administrateur. Ils sont décochés par défaut. Ferme les applications concernées avant le nettoyage.

## Sécurité — Microsoft Defender

- Affiche l’état du moteur, de la protection en temps réel et des signatures.
- Analyse un fichier ou dossier choisi, lance une analyse rapide ou une analyse complète du PC.
- Propose par défaut un mode « analyse seule » pour les cibles précises, sans mise en quarantaine automatique. Les analyses rapides et complètes suivent la configuration de Defender.
- Met à jour les signatures et affiche le journal renvoyé par Defender.
- Permet d’arrêter l’opération en cours.

Unistall n’embarque pas un faux moteur antivirus : il pilote Microsoft Defender. Defender ou une solution équivalente doit être installé. Aucune analyse ne garantit la détection de toutes les menaces.

## Limites de sécurité

- Le scan des applications et l’explorateur sont en lecture seule.
- Si Windows ne fournit pas de désinstalleur reconnu, le bouton de désinstallation reste désactivé.
- Les préférences et données utilisateur sont décochées par défaut lors du nettoyage des restes d’une application.
- Un dossier résiduel contenant un lien vers un autre emplacement n’est pas proposé à la suppression.
- Les chemins de cache supprimables proviennent d’une liste intégrée ; l’utilisateur ne peut pas transformer un dossier arbitraire en cible de nettoyage.

## Compilation Windows

```powershell
dotnet publish src/UnistallApp.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Le site de téléchargement est à la racine du dépôt (`index.html`). Il pointe vers le fichier `Unistall.exe` de la dernière release GitHub.
