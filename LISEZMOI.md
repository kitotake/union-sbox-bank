# Union Bank pour DXRP (version scripts `.csx`)

Banque : distributeur utilisé sur la machine 3D, 4 cartes, dépôts, retraits, virements, terminaux de paiement, intérêts, blanchisseurs, braquage du coffre et des distributeurs avec alerte police, console `/bankadmin`.
**Elle n'a pas besoin de l'inventaire**, et utilise ses objets quand il est là. L'ancienne version C# est gardée dans `Code.desactive/` et
`union_sbox_bank/` : DXRP ne charge pas le C# d'un addon publié, seulement les `.csx`.

## Ce qui est vérifié, et ce qui ne l'est pas

Hors jeu, avec le moteur de scripts de s&box (26.12.26) et le vrai `package.dxura.rp.dll` : les 15 scripts compilent avec et sans
l'inventaire, et 46 tests passent (45 pour la banque, 1 avec les vrais scripts de l'inventaire). Les tests T41 à T45 font vraiment attendre
les réponses de DXRP, comme sur un serveur avec une clé. L'éditeur, sans clé, répond tout de suite : il ne montre pas ces cas.

En partie dans l'éditeur, joueur seul et hôte, actions lancées par script, avec l'inventaire puis sans :
- achat des cartes, passage à un niveau supérieur, solde insuffisant, dépôt au-dessus de la limite refusé ;
- blanchisseur : réserve vide, billets remis et repris, dépôt d'argent sale, récupération, réserve trop petite ;
- console : ouverture par `/bankadmin` dans le tchat, création, déplacement, réglages, suppression refusée puis acceptée,
  carte bloquée, distributeur hors service, journaux ;
- personnages, réserve, réglages et argent en attente retrouvés après relance, sans doublon ;
- distributeur : retrait, dépôt, historique, touches du modèle, carte et billets animés.

Avec l'inventaire seulement :
- terminal : montant tapé sur les touches du modèle, demande, annulation, écran du client (données simulées), demande périmée refusée ;
- braquage d'un distributeur : alarme, butin, hors service, toujours fermé après une relance, remis en service par la console ;
- intérêts versés sur le compte.

**Pas encore vérifié** : paiement réel entre deux joueurs sur un terminal (testé hors jeu seulement), touche Échap, virement vers un autre joueur, distributeur déjà occupé, second joueur connecté, refus de la
console à un joueur sans droits en partie réelle, alerte reçue par un policier, serveur dédié, pose avec l'outil Fixture.

## Essayer dans l'éditeur

1. Ouvrir `union_sbox_bank.sbproj`, puis la scène `scenes/union_bank_csx.scene`, et lancer la partie.
   La console doit afficher `[Union Bank] banque active`.
2. Taper `/bankadmin`, page Personnages : ajouter un conseiller et un blanchisseur. Ils apparaissent devant vous.
3. Conseiller : E, prendre la carte Normale. Distributeur : E, retirer des billets.
4. Blanchisseur : E, remettre des billets dans sa réserve (administrateurs seulement), puis déposer de l'argent sale.
5. Coffre (cube doré provisoire) : il faut 2 policiers connectés. Pour un essai seul, mettre `PoliceMinimum` à 0.

## Les 4 cartes

| Carte | Dépôt maximum | Prix par défaut | Intérêts par heure | Réglages |
|---|---|---|---|---|
| Normale | 100 000 $ | gratuite | aucun | `NormalLimit`, `CardPrice`, `NormalInterest` |
| Iron | 150 000 $ | 10 000 $ | 0,2 % | `IronLimit`, `IronPrice`, `IronInterest` |
| Gold | 450 000 $ | 50 000 $ | 0,5 % | `GoldLimit`, `GoldPrice`, `GoldInterest` |
| Diamant | 1 500 000 $ | 200 000 $ | 1 % | `DiamondLimit`, `DiamondPrice`, `DiamondInterest` |

- La carte vue en main, dans le distributeur et sur le terminal est celle du niveau du joueur (`models/union_bank/union_card_*.vmdl`).
- La limite vaut **pour chaque dépôt**. Avec `LimitIsBalance` à `true`, elle devient le solde maximum du compte, aussi pour les virements, les ventes et les intérêts.
- `MaxTransaction` limite aussi les retraits et virements.
- Les cartes s'achètent au conseiller. Le distributeur ne vend la carte Normale que s'il n'y a aucun conseiller ouvert sur la carte.
- Le niveau est gardé par la banque. Carte perdue : elle se refait au prix de la Normale, au même niveau.
- Avec l'inventaire, la carte est l'objet `bankcard`, le même pour les 4 niveaux. Sans inventaire, la banque garde tout.

- **Intérêts** : versés toutes les `InterestMinutes`, seulement aux joueurs restés connectés avec leur carte, sur le plus petit solde de la
  période, et `InterestMaximum` au plus. C'est de l'argent créé : `InterestEnabled` à `false` les coupe.

## Terminal de paiement

Modèle `models/union_bank/noma_tpe.vmdl` (fourni avec l'addon, sources dans `model/`), à poser sur un comptoir. Il s'utilise comme le distributeur, sur ses propres touches ou au clavier.
1. Le vendeur appuie sur E, tape le montant, puis la touche verte. L'écran affiche le montant à tout le monde.
2. Le client appuie sur E, vérifie le vendeur et le montant, puis touche verte pour payer ou rouge pour refuser. Il lui faut une carte.
3. L'argent passe du compte du client à celui du vendeur. La demande expire après `TerminalSeconds`, ou si le vendeur s'éloigne.

N'importe quel joueur peut encaisser. L'argent va toujours au joueur affiché à l'écran.

## Braquage d'un distributeur

S'accroupir devant la machine et appuyer sur E. L'alarme sonne, la police est prévenue, et le joueur doit rester sur place. Butin en argent sale.
La machine est ensuite hors service pour tous pendant `AtmDownSeconds`, même si le braquage échoue ou si le serveur redémarre. Un administrateur
peut la remettre en service dans `/bankadmin`, page Distributeurs. Un autre distributeur n'est braquable qu'après `AtmWaitSeconds`.

## Blanchisseurs

- La réserve se remplit seulement avec les billets qu'un administrateur a sur lui, en parlant au personnage. Aucun bouton ne crée d'argent.
- Réserve trop basse : dépôt refusé, le joueur garde son argent sale.
- Déplacer un blanchisseur garde sa réserve, ses réglages et son historique.
- Suppression impossible tant qu'il a une réserve ou doit de l'argent à un joueur. Le fermer en attendant.

## Console /bankadmin

Réservée à la permission DXRP `ManageEconomy` et à l'hôte ; le serveur revérifie à chaque action. DXRP garde les soldes : les totaux ne
comptent donc que les joueurs connectés. La page Réglages est en lecture seule, les valeurs se changent sur le portail DXRP.

## Mettre sur un serveur

1. Publier l'addon depuis l'éditeur, puis l'ajouter au mode de jeu sur le portail DXRP avec sa définition
   `Assets/addons/union/union-bank/union-bank.dxaddon`.
2. Poser « Union Bank - Distributeur », « Terminal de paiement » et « Coffre » avec l'outil Fixture de DXRP.
3. Créer le conseiller et les blanchisseurs en jeu avec `/bankadmin`.

Ne pas lier le même coffre au braquage officiel de DXRP : les deux systèmes sont indépendants.

## Où est l'argent

| | Mode autonome | Mode inventaire |
|---|---|---|
| Liquide | portefeuille DXRP | objet `cash` |
| Argent sale | sauvegardé par la banque | objet `dirty_money` |
| Carte | sauvegardée par la banque | objet `bankcard` |
| Compte | solde bancaire DXRP | solde bancaire DXRP |

Le mode est choisi à la première utilisation de la banque, puis reste fixe jusqu'au redémarrage. La console l'affiche :
`[Union Bank] mode inventaire` ou `mode autonome`.

- Le mode inventaire demande que l'inventaire `.csx` soit là **et** déclare les trois objets (ci-dessous). Sinon : mode autonome.
- Inventaire pas encore chargé pour un joueur : la banque refuse et demande de réessayer. Elle ne prend jamais dans le portefeuille à la place.
- Inventaire ajouté plus tard : la carte et l'argent sale gardés par la banque deviennent des objets, une seule fois.
- Inventaire retiré : les objets restent dans sa sauvegarde. La banque ne les voit plus jusqu'à son retour.
- En mode inventaire, les billets `cash` et le portefeuille DXRP sont deux choses différentes : les magasins DXRP prennent
  dans le portefeuille ou le compte, pas dans les billets.

### Les trois objets dans l'inventaire

L'inventaire `.csx` les déclare depuis le 1er janvier 2027. S'ils disparaissent, la banque repasse en mode autonome. À garder dans `csx/Assets/scripts/uix_model.csx`, constructeur `UixCatalog()`, après la ligne `"water"` :

```csharp
Add( "cash", "Argent liquide", "Billets utilisés pour les paiements et les dépôts à la banque.", "Argent", 100000, 0, false ).Usable = false;
Add( "dirty_money", "Argent sale", "Butin illégal. À faire blanchir avant de pouvoir l’utiliser à la banque.", "Argent", 100000, 0, false ).Usable = false;
Add( "bankcard", "Carte bancaire", "Nécessaire pour utiliser les distributeurs Union Bank.", "Banque", 1, 5, false ).Usable = false;
```

Les trois icônes sont déjà dans `Assets/icons/` de la banque, qui les publie avec elle.

## Réglages

Dans la configuration globale de l'addon (portail, ou `GlobalBaseConfig` du `.dxaddon`) :
`MaxTransaction`, `CardPrice`, `IronPrice`, `GoldPrice`, `DiamondPrice`, `NormalLimit`, `IronLimit`, `GoldLimit`, `DiamondLimit`, `LimitIsBalance`, `ApplyGovernmentTax`, `HistorySize`, `LaunderingEnabled`, `LaunderFeePercent`, `LaunderDelaySeconds`, `LaunderMinimum`, `LaunderMaximum`, `LaunderCapacity`, `LaunderCooldownSeconds`, `AlertAmount`, `RobberyEnabled`, `PoliceMinimum`, `RobberyDurationSeconds`, `RobberyRadius`, `GlobalCooldownSeconds`, `VaultCooldownSeconds`, `RewardMinimum`, `RewardMaximum`, `AutoWanted`, `AtmRobberyEnabled`, `AtmPoliceMinimum`, `AtmRobberySeconds`, `AtmRewardMinimum`, `AtmRewardMaximum`, `AtmDownSeconds`, `AtmWaitSeconds`, `TerminalSeconds`, `InterestEnabled`, `InterestMinutes`, `InterestMaximum`, `NormalInterest`, `IronInterest`, `GoldInterest`, `DiamondInterest`.
Les valeurs `Launder...` servent aux nouveaux blanchisseurs ; chacun se règle ensuite dans la console.
Une valeur impossible est ramenée à une valeur sûre.

## Sécurité et litiges

- Le joueur envoie seulement une demande. Le serveur retrouve qui il est par le réseau et revérifie distance, état, solde,
  montant et carte. Une seule opération à la fois par joueur.
- Sauvegardes : `data/dxura/rp/union-bank-csx/accounts/` dans l'éditeur, deux copies avec somme de contrôle. Un fichier illisible bloque
  le compte du joueur et n'est jamais écrasé.
- Si DXRP refuse un versement, l'argent est rendu. Si l'issue est inconnue, rien n'est recréé : l'opération est marquée
  `A_VERIFIER` dans l'historique et dans les logs, à trancher par un administrateur. Une opération coupée par un arrêt du serveur est marquée
  de la même façon au retour du joueur. Dans `/bankadmin`, page Aperçu, « À vérifier : réglé » la retire des alertes, sans déplacer d'argent.

## Fichiers

`ub_model` données, réglages et cartes, `ub_store` sauvegarde, `ub_game` liaison DXRP, `ub_purse` rangement de l'argent, `ub_link` liaison avec l'inventaire,
`ub_bank` règles, `ub_book` registre des personnages et journaux, `ub_trade` braquages et demandes de paiement, `ub_terminal` terminal de paiement, `ub_service` réseau, `ub_entities` distributeur et coffre, `ub_screen` et `ub_session` écran et
caméra du distributeur, `ub_npc` personnages et commande, `ub_window` guichet, blanchisseur et console.
Tests des règles : `tests/scripts/ub_tests.csx`. Tests avec l'inventaire : `tests/scripts_inventaire/ub_link_tests.csx`.
Les lancer tous : `sh tests/lancer.sh` (.NET 11 et s&box installés).

Attendre dans un script : Breen refuse `GameTask` (erreur seulement à l'exécution) et `Task.Delay`. Utiliser `UbTasks.Finish`.

`Assets/prefabs/union_bank/`, `Assets/items/` et `scenes/union_bank.scene` appartiennent à l'ancienne version C# et ne servent pas ici.
