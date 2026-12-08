# Évolutions restantes

- [ ] Ajouter un cumul annuel prévu/réalisé sur les mois écoulés ([konta.md §4.2](./konta.md)).
- [ ] Faire évoluer le « Suivi mensuel » en « Suivi », avec le choix d'une vue au mois ou à l'année.
- [ ] Lors de la préparation du budget de l'année suivante, afficher pour chaque poste la moyenne mensuelle réalisée sur l'année précédente.
- [ ] Permettre à l'utilisateur d'ajouter et de gérer ses propres images d'ambiance. Les stocker dans IndexedDB pour les conserver dans le navigateur sans les envoyer au serveur ; elles ne seront donc pas synchronisées entre appareils. Prévoir des limites de taille et de formats, ainsi que la suppression des images ajoutées.
- [X] Permettre, dans le rapprochement, de gérer les catégories multi-postes : préciser le libellé et le poste budgétaire de chaque opération.
- [X] Permettre à chaque compte d'avoir son propre budget prévisionnel et son suivi prévu/réalisé isolé ; rattacher les postes, montants et correspondances de catégories au compte, puis migrer le budget actuel vers le compte commun.

Je veux pouvoir ouvrir au 18 novembre mon budget , voir quelles opérations sont passées, il nous reste à payer ca et ca et ca, ou est ce qu'on en est par rapport au budget ? Est ce que je peux sortir et manger des pops corn ?

JE veux pouvoir ajouter des barres de progression sur un poste budgétaire, qui indique le montant consommé actuellement vs le budget prévu.

## Mise en place de l'authentification

L'accès à Konta nécessitera une connexion. Il n'y aura pas d'accès anonyme, y compris au compte commun.

### Utilisateurs et permissions

- L'administrateur crée les utilisateurs et gère les permissions de chacun des comptes qui lui appartiennent.
- L'administrateur définit le mot de passe initial des utilisateurs ; ceux-ci peuvent ensuite le changer.
- Pour chaque utilisateur et chaque compte de l'administrateur, l'accès peut être absent, en lecture seule ou en lecture et écriture. L'écriture implique la lecture.
- Chaque compte privé est accessible en lecture et écriture à son propriétaire. Un nouveau compte créé lors d'un import CSV appartient à l'utilisateur connecté et est privé par défaut.
- Le compte commun et les autres comptes importés par l'administrateur lui appartiennent ; leurs permissions sont indépendantes.
- Le rôle d'administrateur ne donne pas automatiquement accès aux comptes privés des autres utilisateurs ; un accès nécessite une autorisation explicite.
- La désignation du compte par défaut (anciennement appelé compte commun) est réservée à l'administrateur et ne modifie aucune permission.
- L'administrateur ne peut désigner par défaut qu'un compte qui lui appartient ; les comptes des autres utilisateurs restent privés.
- Les catégories et les règles de catégorisation restent partagées et visibles de tous les utilisateurs connectés. Tout utilisateur ayant un droit d'écriture sur au moins un compte peut les modifier ; ces modifications affectent tous les comptes.
- Les paramètres d'import, notamment l'identifiant bancaire, deviennent personnels à chaque utilisateur.

### Solution technique envisagée

- Utiliser ASP.NET Core Identity avec SQLite pour gérer les utilisateurs et les mots de passe hachés, sans inscription publique ni service externe.
- Authentifier le navigateur par un cookie de session protégé et `HttpOnly`, sans stocker le mot de passe dans le navigateur. Prévoir la déconnexion, l'expiration des sessions et la protection contre les requêtes CSRF.
- Ajouter un propriétaire aux comptes et une table de permissions par compte. Créer le premier administrateur par une procédure locale sécurisée, sans mot de passe par défaut.
- Centraliser les règles d'autorisation côté serveur et les appliquer à toutes les lectures et modifications, y compris par identifiant direct, aux imports, aux virements et aux synthèses. L'en-tête `X-Konta-Account` reste un sélecteur de compte et ne constitue pas une preuve d'accès.
- Adapter l'interface : connexion, affichage des seuls comptes accessibles et gestion des utilisateurs et permissions par l'administrateur.
- Revoir les catégories, règles et paramètres d'import actuellement partagés pour éviter les fuites ou modifications inattendues entre utilisateurs.
- Sauvegarder la base avant migration et attribuer explicitement les comptes privés existants à leur propriétaire, notamment Yepo à l'administrateur. Tester les accès autorisés et refusés.
- Pour le futur serveur Linux, utiliser HTTPS, limiter les tentatives de connexion et conserver les clés nécessaires aux cookies. Protéger également la base et ses sauvegardes : une personne ayant accès aux fichiers du serveur peut lire les données.
