# Konta

Application de suivi des finances du foyer. L'espace Budget permet de créer un budget prévisionnel annuel distinct des opérations réelles, avec des postes de revenus, de dépenses (classées dans l'interface en charges fixes ou dépenses variables) et d'épargne planifiée. L'application fournit une API .NET 8, une base SQLite et une interface JavaScript avec Web Components.

## Prérequis

- .NET 8 SDK

## Démarrer en local

```bash
dotnet restore Konta.sln
dotnet run --project src/Konta.Api
```

Ouvrir l'URL locale affichée par ASP.NET Core dans le terminal. L'API et le frontend sont servis par le même processus.

La base est créée automatiquement par les migrations EF Core, par défaut dans le répertoire de données local de l'utilisateur (`~/.local/share/Konta/konta.db` sous Linux). Le chemin peut être changé avec `Konta__DatabasePath`. Ne pas exposer le serveur sur le réseau sans ajouter authentification et HTTPS.

## Vérifier

```bash
dotnet build Konta.sln
dotnet test Konta.sln
```

## Fonctionnalités disponibles

- `GET /api/health` : état de l'API.
- `PUT /api/accounts/{id}/balances/reference` et `GET /api/accounts/{id}/balances` : définir le solde constaté d'un compte juste après une opération (facultatif : l'import CSV le renseigne automatiquement depuis la ligne de résumé du relevé) et consulter le solde reconstitué.
- `PUT /api/accounts/{id}/common` désigne le compte commun ; le budget existant et son suivi concernent ce seul compte. En changer applique le même budget au nouveau compte. Sans compte désigné, le suivi mensuel demande sa configuration.
- `GET /api/projection` : consulter la projection du mois courant pour le compte commun, ou une réponse 404 si aucun compte n'est désigné.
- `GET /api/annual-budgets/{year}` : consulter les postes, montants mensuels, reports prévisionnels et totaux d'une année.
- `GET /api/categories/orphans` : lister les catégories normales sans poste rattaché, avec le nombre d'opérations et le montant.
- `GET /api/annual-budgets/{year}/months/{month}` : comparer le prévu au réalisé pour un mois, avec le report prévisionnel, le détail des opérations et les opérations non rapprochées.
- `POST /api/annual-budgets/posts/{id}/months/{month}/copy-forward` : recopier le montant d'un mois sur les mois suivants.
- `PUT /api/annual-budgets/{year}/posts/order` : définir l'ordre des postes actifs dans une même section.
- `POST /api/annual-budgets/{year}/posts` : ajouter un poste de revenu, dépense ou épargne planifiée.
- `PUT /api/annual-budgets/posts/{id}` et `DELETE /api/annual-budgets/posts/{id}` : modifier ou supprimer définitivement un poste (avec ses montants mensuels).
- `PUT /api/annual-budgets/posts/{id}/months/{month}` et `DELETE /api/annual-budgets/posts/{id}/months/{month}` : définir ou effacer la prévision d'un mois. Un montant nul explicite est différent d'une prévision absente.
- `PUT /api/annual-budgets/posts/{id}/categories` : associer des catégories normales à un poste ; les opérations existantes et futures de ces catégories sont affectées à ce poste.
- `PUT /api/categories/{id}/multi-post` : activer le mode multi-postes, supprimer le rattachement général et remettre les opérations de la catégorie à rapprocher individuellement.
- `DELETE /api/categories/{id}/multi-post` : revenir au mode normal et retirer les postes individuels, sans effacer les libellés personnels ; la catégorie redevient à rattacher.
- `PUT /api/transactions/{id}/budget-assignment` : enregistrer le poste facultatif et le libellé personnel d'une opération multi-postes.
- L’écran d’accueil propose une grille annuelle pour consulter et modifier les prévisions. Un onglet « Prévu vs réalisé » compare le prévu au réalisé et donne accès au « Rapprochement des opérations » : celui-ci rattache les catégories normales aux postes ou permet de passer une catégorie en multi-postes pour affecter chaque opération individuellement. Les enveloppes d'épargne ne comptent que les versements sortants, sans gonfler les dépenses.
- L'onglet « Projection » permet de désigner le compte commun et montre son solde reconstitué, son historique du mois et le solde de fin de mois estimé. Le graphique inclut le zéro, une grille tous les 200 € et des repères principaux tous les 1 000 € ; les points historiques indiquent leur date et leur solde précis. Pour chaque poste, le restant est le montant prévu moins le réalisé jusqu'à aujourd'hui, limité à zéro ; les revenus restants sont ajoutés, les dépenses et l'épargne restantes retranchées. Les bandes ne prédisent pas de dates d'opérations. La projection dépend de la complétude des relevés, d'un solde de référence et du rapprochement des opérations ; les postes sans prévision ou non rapprochés sont signalés et le réalisé des postes non rapprochés est supposé nul.
- Sous la création des postes du budget, le formulaire des groupes permet de regrouper des postes de revenus et de dépenses. Les mêmes groupes apparaissent dans le budget prévisionnel et dans « Prévu vs réalisé ». Leurs bandeaux affichent les totaux des postes ; un groupe mixte affiche le net (revenus moins dépenses). Une prévision partielle est signalée par un astérisque et, dans le suivi mensuel, le réalisé et l'écart ne sont pas totalisés si un poste reste à rapprocher. Les groupes sont communs à toutes les périodes et modifiables ou supprimables sans supprimer les postes ; ils ne changent ni le budget ni ses calculs. Un poste ne peut appartenir qu'à un groupe. Dans le budget prévisionnel, toutes les sections peuvent être repliées ; les groupes et l'épargne planifiée sont repliés par défaut.
- `GET/POST /api/budget-sections` et `GET/PUT/DELETE /api/budget-sections/{id}` : consulter et gérer les sections personnalisées du budget. L'ancienne route `/api/monthly-display-sections` reste prise en charge.
- L'onglet « Opérations » liste toutes les opérations enregistrées, filtrables par année et mois de date bancaire, compte et catégorie, avec 25, 50 ou 100 opérations par page. La fiche permet de modifier la catégorie, le libellé personnel et le mois et l'année comptables. Par défaut, la période comptable est celle de la date bancaire ; sa modification déplace l'opération dans le suivi « Prévu vs réalisé », sans changer sa date bancaire ni la période des synthèses. Le poste budgétaire dépend du rapprochement ; les catégories multi-postes conservent leur affectation individuelle dans l'écran « Rapprochement ». Les opérations affichées dans les synthèses et le suivi mensuel donnent accès à cette fiche.
- `PUT /api/transactions/{id}/details` : modifier simultanément la catégorie, le libellé personnel et la période comptable d'une opération sans modifier directement son poste budgétaire. Les champs `budgetYear` et `budgetMonth` sont fournis ensemble ; s'ils sont omis, la période existante est conservée.
- Si un poste rapproché a des opérations mais aucune prévision pour le mois, son écart est calculé avec une prévision de zéro ; la prévision reste absente jusqu'à sa saisie ou son alignement sur le réalisé.
- Les opérations réelles restent distinctes du budget et sont consultables depuis les montants réalisés.
- L'import CSV Société Générale prend en charge la prévisualisation, la validation, la catégorisation et la détection des doublons. Depuis « Import CSV », le bouton « Catégorisation des opérations » donne accès aux catégories et aux associations de motifs. La catégorisation repose sur une clé extraite du libellé complet selon le type d'opération (carte, virement, prélèvement, prêt, frais bancaires) ; les règles associent un motif, éventuellement limité à un type, à une catégorie. Les chèques et formats non reconnus restent à catégoriser manuellement. L'onglet « Import CSV » enregistre automatiquement dans la base SQLite locale l'identifiant bancaire et l'adresse du portail lorsque l'utilisateur quitte chaque champ. « Go » ouvre le portail mais ne télécharge pas le CSV automatiquement.

## Limites métier connues

- Le plan est simple : modifier un montant écrase l'ancien, sans conserver le plan initial. Les mois passés ne sont jamais modifiés par un ajustement futur.
- Une catégorie normale alimente au plus un poste ; une catégorie multi-postes permet de choisir un poste par opération, sans répartir une même opération entre plusieurs postes. Les postes budgétaires ne dépendent pas de l'année : seuls leurs montants mensuels en portent une.
- Dans le suivi budgétaire, les virements du compte commun sont comptés selon leur sens et leur poste ; les autres comptes sont exclus. Les synthèses tous comptes continuent d'exclure les virements internes. Pour l'épargne, seuls les versements sortants comptent comme épargne ; les entrées sont comptées comme revenus.
- Le disponible prévisionnel affiché est le net du mois (revenus − dépenses − épargne), hors report. Le report cumulé est affiché séparément, et la ligne « Résultat prévisionnel du mois » est calculée comme disponible mensuel plus report (qui peut être négatif). Le report reprend le disponible prévisionnel cumulé de décembre de l'année précédente en janvier.
- Les opérations sans poste sont listées comme « non rapprochées » et ne sont pas comptées dans les postes. Les calculs utilisent le poste enregistré sur chaque opération.
- L'historique du plan initial reste une évolution possible.

Le parseur reconnaît l'export échantillon (`;`, ISO-8859-1, dates `jj/MM/aaaa`, montants à virgule). Les références de compte et les libellés complets sont conservés dans l'aperçu. Les erreurs sont retournées par ligne.
