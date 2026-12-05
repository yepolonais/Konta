# Évolutions restantes

- [ ] Ajouter un cumul annuel prévu/réalisé sur les mois écoulés ([konta.md §4.2](./konta.md)).
- [ ] Faire évoluer le « Suivi mensuel » en « Suivi », avec le choix d'une vue au mois ou à l'année.
- [ ] Lors de la préparation du budget de l'année suivante, afficher pour chaque poste la moyenne mensuelle réalisée sur l'année précédente.
- [ ] Permettre à l'utilisateur d'ajouter et de gérer ses propres images d'ambiance. Les stocker dans IndexedDB pour les conserver dans le navigateur sans les envoyer au serveur ; elles ne seront donc pas synchronisées entre appareils. Prévoir des limites de taille et de formats, ainsi que la suppression des images ajoutées.
- [X] Permettre, dans le rapprochement, de gérer les catégories multi-postes : préciser le libellé et le poste budgétaire de chaque opération.
- [X] Permettre à chaque compte d'avoir son propre budget prévisionnel et son suivi prévu/réalisé isolé ; rattacher les postes, montants et correspondances de catégories au compte, puis migrer le budget actuel vers le compte commun.

Je veux pouvoir ouvrir au 18 novembre mon budget , voir quelles opérations sont passées, il nous reste à payer ca et ca et ca, ou est ce qu'on en est par rapport au budget ? Est ce que je peux sortir et manger des pops corn ?

JE veux une nouvelle section Dépense diverses dans le budget, avec les dépenses qui n'arrivent pas forcément tous les mois.
On conserve une section Dépenses varibles "récurrentes"

## Mise en place de l'authentification

L'accès à Konta nécessitera une connexion. Il n'y aura pas d'accès anonyme, y compris au compte commun.

### Utilisateurs et permissions

- L'administrateur crée les utilisateurs et gère les permissions du compte commun.
- Pour chaque utilisateur, le compte commun peut être inaccessible, accessible en lecture seule ou accessible en lecture et écriture. L'écriture implique la lecture.
- Chaque compte privé est accessible en lecture et écriture à son propriétaire. Un nouveau compte créé lors d'un import CSV appartient à l'utilisateur connecté et est privé par défaut.
- Le rôle d'administrateur ne donne pas automatiquement accès aux comptes privés des autres utilisateurs ; un accès nécessite une autorisation explicite.
- La désignation ou le changement du compte commun est réservé à l'administrateur, afin de ne pas rendre un compte privé accessible par accident.

### Solution technique envisagée

- Utiliser ASP.NET Core Identity avec SQLite pour gérer les utilisateurs et les mots de passe hachés, sans inscription publique ni service externe.
- Authentifier le navigateur par un cookie de session protégé et `HttpOnly`, sans stocker le mot de passe dans le navigateur. Prévoir la déconnexion, l'expiration des sessions et la protection contre les requêtes CSRF.
- Ajouter un propriétaire aux comptes privés et une table de permissions pour le compte commun. Créer le premier administrateur par une procédure locale sécurisée, sans mot de passe par défaut.
- Centraliser les règles d'autorisation côté serveur et les appliquer à toutes les lectures et modifications, y compris par identifiant direct, aux imports, aux virements et aux synthèses. L'en-tête `X-Konta-Account` reste un sélecteur de compte et ne constitue pas une preuve d'accès.
- Adapter l'interface : connexion, affichage des seuls comptes accessibles et gestion des utilisateurs et permissions par l'administrateur.
- Revoir les catégories, règles et paramètres d'import actuellement partagés pour éviter les fuites ou modifications inattendues entre utilisateurs.
- Sauvegarder la base avant migration et attribuer explicitement les comptes privés existants à leur propriétaire, notamment Yepo à l'administrateur. Tester les accès autorisés et refusés.
- Pour le futur serveur Linux, utiliser HTTPS, limiter les tentatives de connexion et conserver les clés nécessaires aux cookies. Protéger également la base et ses sauvegardes : une personne ayant accès aux fichiers du serveur peut lire les données.
