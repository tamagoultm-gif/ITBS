# ITBS – Gestion des Inscriptions et des Formations

Application de bureau Windows (WPF) + API ASP.NET Core pour la gestion des inscriptions
des étudiants et de la planification des formations de l'ITBS.

| Projet | Rôle |
|---|---|
| `src/ITBS.API` | API REST (ASP.NET Core 8, JWT, EF Core) |
| `src/ITBS.Desktop` | Application de bureau WPF (MVVM, Material Design) |
| `src/ITBS.Application` | Règles métier (services, validations) |
| `src/ITBS.Domain` | Entités et énumérations |
| `src/ITBS.Infrastructure` | EF Core, stockage chiffré des pièces, PDF, e-mails |
| `src/ITBS.Contracts` | DTO partagés entre l'API et le client |
| `tests/` | Tests unitaires et d'intégration (xUnit) |

---

## 1. Prérequis

- **Visual Studio 2022 (17.8 ou plus récent) ou Visual Studio 2026**, avec les charges de travail :
  - **Développement .NET Desktop** (WPF) ;
  - **Développement web et ASP.NET** (installe aussi *SQL Server Express LocalDB*).
- Windows 10 version 1809 ou plus récent.

Les projets ciblent **.NET 8 (LTS)**. Si seul un runtime plus récent est installé
(par exemple .NET 10 avec Visual Studio 2026), l'exécution bascule automatiquement sur celui-ci
(`RollForward=Major` dans `Directory.Build.props`).

## 2. Lancer le projet dans Visual Studio

1. Ouvrir **`ITBS.sln`** (double-clic ou *Fichier › Ouvrir › Projet/Solution*).
2. Attendre la fin de la restauration NuGet (barre d'état en bas).
3. Dans la liste déroulante de démarrage (à côté du bouton ▶), choisir le profil :
   - **ITBS – API + Desktop (SQLite, sans installation)** : recommandé pour un premier essai,
     aucune base de données à installer ;
   - **ITBS – API + Desktop (SQL Server LocalDB)** : base cible SQL Server.
4. Appuyer sur **F5**. Deux fenêtres s'ouvrent : la console de l'API et l'application ITBS.
5. Attendre que la console de l'API affiche `Now listening on: http://localhost:5180`,
   puis se connecter avec un des comptes de démonstration (§ 4).

La base est créée et remplie automatiquement au premier lancement.

### Si la liste déroulante ne propose pas ces profils (Visual Studio antérieur à 17.11)

Clic droit sur la solution › **Configurer les projets de démarrage…** ›
**Plusieurs projets de démarrage** :

| Projet | Action |
|---|---|
| `ITBS.API` | Démarrer |
| `ITBS.Desktop` | Démarrer |

Placer `ITBS.API` en premier (flèches à droite), valider, puis choisir le profil de lancement
de l'API dans la liste déroulante (clic droit sur `ITBS.API` › *Propriétés › Déboguer*) :
`http-sqlite` (sans installation) ou `http` (SQL Server LocalDB).

### Tests

*Test › Explorateur de tests* puis **Exécuter tous les tests** (93 tests : 73 unitaires, 20 d'intégration).
Les tests utilisent SQLite en mémoire : aucune base n'est nécessaire.

## 3. Bases de données

| Profil API | Base | Emplacement |
|---|---|---|
| `http-sqlite` | SQLite | `src/ITBS.API/storage/itbs-dev.db` |
| `http` / `https` | SQL Server LocalDB | `(localdb)\MSSQLLocalDB`, base `ITBS` |

- **Réinitialiser les données de démonstration** : arrêter l'API, supprimer le dossier
  `src/ITBS.API/storage/` (SQLite, pièces chiffrées, clés de développement), relancer.
  Pour LocalDB : *Affichage › Explorateur d'objets SQL Server*, supprimer la base `ITBS`.
- Si LocalDB n'est pas installé, l'API s'arrête avec un message explicite :
  utiliser le profil SQLite ou ajouter le composant *SQL Server Express LocalDB* via Visual Studio Installer.
- Migrations EF Core (SQL Server) : *Outils › Gestionnaire de package NuGet › Console du Gestionnaire de package*,
  projet par défaut `ITBS.Infrastructure`, puis `Add-Migration NomDeLaMigration -StartupProject ITBS.API`.
  En ligne de commande : `dotnet tool restore` puis `dotnet ef migrations add Nom -p src/ITBS.Infrastructure -s src/ITBS.API`.

## 4. Comptes de démonstration

Toutes les données sont **fictives**.

| Rôle | Identifiant | Mot de passe |
|---|---|---|
| Super administrateur | `superadmin@itbs.tn` | `SuperAdmin@2026` |
| Administrateur (scolarité) | `admin@itbs.tn` | `Admin@2026` |
| Enseignant | `enseignant@itbs.tn` | `Enseignant@2026` |
| Étudiant – dossier soumis | CIN `22222222` | `Etudiant@2026` |
| Étudiant – dossier en vérification | CIN `33333333` | `Etudiant@2026` |
| Étudiant – complément demandé | CIN `44444444` | `Etudiant@2026` |
| Étudiant – inscrit, séances planifiées | CIN `55555555` | `Etudiant@2026` |

Les étudiants se connectent avec leur CIN ou leur e-mail.

## 5. Configuration et secrets

Aucun secret n'est stocké dans le code source.

| Paramètre | Développement | Production |
|---|---|---|
| `Jwt:SigningKey` | généré automatiquement dans `storage/keys/jwt.key` | variable d'environnement `Jwt__SigningKey` (≥ 32 caractères) |
| `Storage:EncryptionKey` (AES-GCM des pièces) | généré automatiquement dans `storage/keys/` | variable `Storage__EncryptionKey` |
| `Smtp:*` | vide : les e-mails sont écrits dans `storage/dev-outbox/` (fichiers `.eml`) | renseigner `Smtp__Host`, `Smtp__UserName`, `Smtp__Password`… |
| `ConnectionStrings:Default` | LocalDB ou SQLite selon le profil | chaîne SQL Server |

Les valeurs locales peuvent aussi être placées dans `src/ITBS.API/appsettings.Local.json`
(ignoré par Git) ou dans les *secrets utilisateur* (clic droit sur `ITBS.API` › **Gérer les secrets utilisateur**).

L'adresse de l'API utilisée par le client se règle dans `src/ITBS.Desktop/appsettings.json` (`Api:BaseUrl`).

> **E-mails** : l'envoi SMTP réel est implémenté (MailKit) mais n'a pas été testé avec un serveur
> réel ; sans configuration SMTP, les messages sont uniquement déposés dans `storage/dev-outbox/`.

## 6. Ligne de commande (sans Visual Studio)

```powershell
dotnet build ITBS.sln
dotnet run --project src/ITBS.API --launch-profile http-sqlite
dotnet run --project src/ITBS.Desktop
dotnet test ITBS.sln
```

## 7. Dépannage

| Symptôme | Solution |
|---|---|
| « Impossible de joindre le serveur » à la connexion | L'API n'est pas encore prête : attendre `Now listening on` dans sa console, ou vérifier qu'elle est bien démarrée (§ 2). |
| L'API s'arrête : « Impossible de se connecter à SQL Server » | LocalDB absent : utiliser le profil SQLite. |
| « You must install or update .NET » | Installer le *.NET Desktop Runtime* et l'*ASP.NET Core Runtime* 8 (ou plus récent). |
| Port 5180 déjà utilisé | Une ancienne instance de l'API tourne encore : la fermer (Gestionnaire des tâches › `ITBS.API`). |
| Avertissement NuGet ou erreur de restauration | *Outils › Options › Gestionnaire de package NuGet* : vérifier que la source `nuget.org` est activée, puis *Restaurer les packages NuGet*. |
