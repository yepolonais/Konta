# Konta

Application de suivi des finances du foyer. L'espace Budget permet de créer un budget prévisionnel annuel distinct des opérations réelles, avec des postes de revenus, de dépenses (classées dans l'interface en charges fixes ou dépenses variables) et d'épargne planifiée. L'application fournit une API .NET 10, une base SQLite et une interface JavaScript avec Web Components.

## Prérequis

- .NET 10 SDK

## Démarrer en local

```bash
dotnet restore Konta.sln
dotnet run --project src/Konta.Api -- --initialize-admin
dotnet run --project src/Konta.Api
```

La commande d'initialisation est à exécuter une seule fois dans un terminal interactif. Elle demande l'identifiant et le mot de passe de l'administrateur, puis confirme l'attribution des comptes existants. N'envoyez pas le mot de passe dans une commande ou un fichier. Arrêtez toutes les instances de Konta utilisant cette base avant l'initialisation.

Ouvrir l'URL locale affichée par ASP.NET Core dans le terminal et se connecter avec le compte créé. L'API et le frontend sont servis par le même processus.

La base est créée automatiquement par les migrations EF Core, par défaut dans le répertoire de données local de l'utilisateur (`~/.local/share/Konta/konta.db` sous Linux). Le chemin peut être changé avec `Konta__DatabasePath` ; utilisez le même chemin pour l'initialisation et le démarrage. Avant toute mise à jour, arrêtez Konta et sauvegardez la base : les migrations sont appliquées au démarrage et ne remplacent pas une sauvegarde.

L'authentification est obligatoire pour les données. L'administrateur crée les autres utilisateurs et peut leur accorder, pour chacun des comptes qui lui appartiennent, un accès en lecture seule ou en lecture et écriture. Sans permission, le compte reste privé. Chaque utilisateur est propriétaire des comptes qu'il crée ou importe ; l'administrateur n'y a pas automatiquement accès. Les paramètres d'import existants sont copiés pour l'administrateur.

L'initialisation propose de rattacher les opérations sans compte au compte commun actif, après confirmation explicite qu'elles lui appartiennent toutes. Si cette attribution n'est pas correcte, refusez-la : aucune opération ne sera modifiée. En l'absence de compte commun actif ou en cas de rapprochement ou de virement incompatible, ces opérations doivent être résolues avant l'initialisation. Si un budget attend son rattachement et qu'aucun compte commun n'existe, l'administrateur peut en désigner un après connexion.

Pour une exposition réseau, configurez HTTPS, la persistance des clés de protection des cookies et la protection des fichiers de base de données et de sauvegarde. Ne considérez pas une connexion HTTP comme sécurisée sur un réseau.

## Vérifier

```bash
dotnet build Konta.sln
dotnet test Konta.sln
```

## Fonctionnalités disponibles

- `GET /api/health` : état de l'API.
- `PUT /api/accounts/{id}/balances/reference` et `GET /api/accounts/{id}/balances` : définir le solde constaté d'un compte juste après une opération (facultatif : l'import CSV le renseigne automatiquement depuis la ligne de résumé du relevé) et consulter le solde reconstitué.
- Les boutons sous le logo sélectionnent le compte actif pour le budget, le suivi, la projection, les synthèses et les opérations. Les catégories et leurs règles sont partagées, mais chaque compte possède ses postes, groupes et correspondances catégorie–poste.
- `PUT /api/users/{id}/accounts/{accountId}/access` permet à l'administrateur de gérer l'accès d'un utilisateur à l'un de ses comptes (`None`, `Read` ou `Write`).
- `PUT /api/accounts/{id}/common` désigne le compte par défaut (anciennement appelé compte commun), sans déplacer les budgets ni modifier les permissions existantes. Les routes de budget, de rapprochement et de projection acceptent l'en-tête `X-Konta-Account: {id}` ; sans cet en-tête elles utilisent ce compte s'il est accessible.
- Au premier démarrage, le budget existant est automatiquement rattaché au compte commun s'il existe. Sinon, il est rattaché lorsque l'administrateur désigne un compte commun. Les postes utilisés par des opérations d'autres comptes y sont copiés avec leurs correspondances, sans recopier les montants prévisionnels ; les affectations et libellés des opérations sont conservés. Les catégories anciennement multi-postes conservent ce mode pour les comptes existants.
- `GET /api/projection` : consulter la projection du mois courant pour le compte sélectionné, ou une réponse 404 si aucun compte n'est disponible.
- `GET /api/annual-budgets/{year}` : consulter les postes, montants mensuels, reports prévisionnels et totaux d'une année.
- `GET /api/categories/orphans` : lister les catégories normales sans poste rattaché, avec le nombre d'opérations et le montant.
- `GET /api/annual-budgets/{year}/months/{month}` : comparer le prévu au réalisé pour un mois, avec le report prévisionnel, le détail des opérations et les opérations non rapprochées.
- `POST /api/annual-budgets/posts/{id}/months/{month}/copy-forward` : recopier le montant d'un mois sur les mois suivants.
- `PUT /api/annual-budgets/{year}/posts/order` : définir l'ordre des postes actifs dans une même section.
- `POST /api/annual-budgets/posts` : ajouter un poste de revenu, dépense ou épargne planifiée.
- `PUT /api/annual-budgets/posts/{id}` et `DELETE /api/annual-budgets/posts/{id}` : modifier ou supprimer définitivement un poste (avec ses montants mensuels).
- `PUT /api/annual-budgets/posts/{id}/months/{month}` et `DELETE /api/annual-budgets/posts/{id}/months/{month}` : définir ou effacer la prévision d'un mois. Un montant nul explicite est différent d'une prévision absente.
- `PUT /api/annual-budgets/posts/{id}/categories` : associer des catégories normales à un poste ; les opérations existantes et futures de ces catégories sont affectées à ce poste.
- `PUT /api/categories/{id}/multi-post` : activer le mode multi-postes pour le compte sélectionné, supprimer son rattachement et remettre ses opérations de la catégorie à rapprocher individuellement.
- `DELETE /api/categories/{id}/multi-post` : revenir au mode normal pour le compte sélectionné et retirer les postes individuels, sans effacer les libellés personnels ; la catégorie redevient à rattacher pour ce compte.
- `PUT /api/transactions/{id}/budget-assignment` : enregistrer le poste facultatif et le libellé personnel d'une opération multi-postes.
- L’écran d’accueil propose une grille annuelle pour consulter et modifier les prévisions. Un onglet « Prévu vs réalisé » compare le prévu au réalisé et donne accès au « Rapprochement des opérations » : celui-ci rattache les catégories normales aux postes ou permet de passer une catégorie en multi-postes pour affecter chaque opération individuellement. Les enveloppes d'épargne ne comptent que les versements sortants, sans gonfler les dépenses.
- L'onglet « Projection » montre le solde reconstitué du compte sélectionné, son historique du mois et le solde de fin de mois estimé. Le graphique inclut le zéro, une grille tous les 200 € et des repères principaux exprimés en milliers d'euros ; les points historiques indiquent leur date et leur solde précis. Les montants restants par poste figurent à côté du graphique : le montant prévu moins le réalisé jusqu'à aujourd'hui, limité à zéro ; les revenus restants sont ajoutés, les dépenses et l'épargne restantes retranchées. La projection dépend de la complétude des relevés, d'un solde de référence et du rapprochement des opérations ; les postes sans prévision ou non rapprochés sont signalés et le réalisé des postes non rapprochés est supposé nul.
- Sous la création des postes du budget, le formulaire des groupes permet de regrouper des postes de revenus et de dépenses. Les mêmes groupes apparaissent dans le budget prévisionnel et dans « Prévu vs réalisé ». Leurs bandeaux affichent les totaux des postes ; un groupe mixte affiche le net (revenus moins dépenses). Une prévision partielle est signalée par un astérisque et, dans le suivi mensuel, le réalisé et l'écart ne sont pas totalisés si un poste reste à rapprocher. Les groupes sont communs à toutes les périodes et modifiables ou supprimables sans supprimer les postes ; ils ne changent ni le budget ni ses calculs. Un poste ne peut appartenir qu'à un groupe. Dans le budget prévisionnel, toutes les sections peuvent être repliées ; les groupes et l'épargne planifiée sont repliés par défaut.
- `GET/POST /api/budget-sections` et `GET/PUT/DELETE /api/budget-sections/{id}` : consulter et gérer les sections personnalisées du budget. L'ancienne route `/api/monthly-display-sections` reste prise en charge.
- L'onglet « Opérations » liste les opérations du compte sélectionné, filtrables par année et mois de date bancaire et catégorie, avec 25, 50 ou 100 opérations par page. La fiche permet de modifier la catégorie, le libellé personnel et le mois et l'année comptables. Par défaut, la période comptable est celle de la date bancaire ; sa modification déplace l'opération dans le suivi « Prévu vs réalisé », sans changer sa date bancaire ni la période des synthèses. Le poste budgétaire dépend du rapprochement ; les catégories multi-postes conservent leur affectation individuelle dans l'écran « Rapprochement ». Pour une opération à rapprocher, la fiche et le suivi mensuel permettent d'accéder directement à sa catégorie ou à son affectation multi-postes. Les opérations affichées dans les synthèses et le suivi mensuel donnent accès à cette fiche.
- `PUT /api/transactions/{id}/details` : modifier simultanément la catégorie, le libellé personnel et la période comptable d'une opération sans modifier directement son poste budgétaire. Les champs `budgetYear` et `budgetMonth` sont fournis ensemble ; s'ils sont omis, la période existante est conservée.
- Si un poste rapproché a des opérations mais aucune prévision pour le mois, son écart est calculé avec une prévision de zéro ; la prévision reste absente jusqu'à sa saisie ou son alignement sur le réalisé.
- Les opérations réelles restent distinctes du budget et sont consultables depuis les montants réalisés.
- L'import CSV Société Générale prend en charge la prévisualisation, la validation, la catégorisation et la détection des doublons. Depuis « Import CSV », le bouton « Catégorisation des opérations » donne accès aux catégories et aux associations de motifs. La catégorisation repose sur une clé extraite du libellé complet selon le type d'opération (carte, virement, prélèvement, prêt, frais bancaires) ; les règles associent un motif, éventuellement limité à un type, à une catégorie. Les chèques et formats non reconnus restent à catégoriser manuellement. L'onglet « Import CSV » enregistre automatiquement dans la base SQLite locale l'identifiant bancaire et l'adresse du portail lorsque l'utilisateur quitte chaque champ. « Go » ouvre le portail mais ne télécharge pas le CSV automatiquement.

## Limites métier connues

- Le plan est simple : modifier un montant écrase l'ancien, sans conserver le plan initial. Les mois passés ne sont jamais modifiés par un ajustement futur.
- Une catégorie normale alimente au plus un poste par compte ; une catégorie multi-postes permet de choisir un poste par opération, sans répartir une même opération entre plusieurs postes. Les postes budgétaires ne dépendent pas de l'année : seuls leurs montants mensuels en portent une.
- Dans le suivi budgétaire, les virements du compte sélectionné sont comptés selon leur sens et leur poste ; les autres comptes sont exclus. L'API de synthèse tous comptes continue d'exclure les virements internes. Pour l'épargne, seuls les versements sortants comptent comme épargne ; les entrées sont comptées comme revenus.
- Le disponible prévisionnel affiché est le net du mois (revenus − dépenses − épargne), hors report. Le report cumulé est affiché séparément, et la ligne « Résultat prévisionnel du mois » est calculée comme disponible mensuel plus report (qui peut être négatif). Le report reprend le disponible prévisionnel cumulé de décembre de l'année précédente en janvier.
- Les opérations sans poste sont listées comme « non rapprochées » et ne sont pas comptées dans les postes. Les calculs utilisent le poste enregistré sur chaque opération.
- L'historique du plan initial reste une évolution possible.

Le parseur reconnaît l'export échantillon (`;`, ISO-8859-1, dates `jj/MM/aaaa`, montants à virgule). Les références de compte et les libellés complets sont conservés dans l'aperçu. Les erreurs sont retournées par ligne.
