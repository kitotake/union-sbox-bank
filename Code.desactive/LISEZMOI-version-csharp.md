# Union Bank pour DXRP

Module bancaire pour ton serveur : billets dans Union Inventory, distributeur, virements, blanchiment et braquage.

**Ne fonctionne pas encore en jeu sous DXRP.** Le module compile dans s&box (26.12.26) sans erreur, mais s&box ne charge pas le C# du dossier `Code/` d'un projet de type addon. Vérifié en partie le 1er janvier 2027 : le joueur apparaît sans `InventoryComponent`, et `UnionAtm` est introuvable. Ton inventaire C# est bloqué de la même façon.

Un projet de type `game` ne convient pas non plus : le code de DXRP n'y est pas accessible. DXRP charge les scripts `.csx`. La banque devra donc être portée en `.csx`, une fois que l'inventaire `.csx` saura stocker des objets (aujourd'hui : 9 cases d'armes seulement).

Les parties « Dans l'éditeur » et « Tester » décrivent le fonctionnement prévu ; l'interaction en jeu n'est pas possible pour l'instant.

## Installation (Windows)

1. Décompresse le ZIP.
2. Ferme s&box, puis double-clique sur `INSTALLER.bat`.
3. Appuie sur Entrée si ton inventaire est dans `D:\NEW\Gameplay\sbox\union-rp\resources\union-sbox-inventory`, sinon colle son chemin.

L'installateur ajoute `Code\UnionBank\`, les objets, les icônes, les préfabriqués et une scène. Il ne modifie aucun fichier de l'inventaire.

**Pourquoi dans le projet inventaire ?** Je n'ai pas trouvé, dans le code du moteur, de moyen fiable pour qu'un addon local utilise le code d'un autre addon local. La banque est donc compilée avec l'inventaire. Ton ancien projet `union-sbox-bank` reste intact.

## Dans l'éditeur

1. Ouvre `union_sbox_inventory.sbproj` et attends la compilation. S'il y a des erreurs rouges dans la console, copie-les moi en entier.
2. Ouvre `Assets/scenes/union_dxrp.scene`.
3. Glisse dans la scène, depuis `Assets/prefabs/union_bank/` :
   - `union_atm` (le distributeur)
   - `union_coffre` (le coffre à braquer)
   - `union_blanchisseur` (le point de blanchiment)
4. Place-les sur la carte, au ras du sol, puis enregistre.
5. Si le distributeur est invisible ou en erreur : Asset Browser, onglet Cloud, installe `master.atm`.
6. Si l'écran 3D est mal placé ou tourné : sur le composant `Union Bank - Distributeur`, règle `Screen Position`, `Screen Angles` et `Screen Size`. Les valeurs fournies sont estimées d'après le repère `face atm` de ta scène.

Le coffre et le blanchisseur sont des blocs colorés : tu peux remplacer leur modèle. Garde un Collider et, pour le coffre, le mode réseau `Object`.

### Ta scène `bank.scene`

Elle contenait le modèle du distributeur, un collider et le repère `face atm`, mais aucun composant bancaire, aucun WorldPanel et aucune caméra. La copie `union_bank.scene` ajoute les composants et sert **à vérifier le placement**. Elle n'a pas le mode de jeu DXRP, donc la touche E n'y fait rien.

## Tester

Seul sur le serveur, il faut d'abord assouplir les réglages. Lance une fois le jeu, puis ouvre `union-bank/config.json` dans le dossier `data` de s&box (à côté de `union-inventory/`). Mets `PoliceMinimum` à `0`, `RobberyDurationSeconds` à `20`, `LaunderDelaySeconds` à `30`, puis relance.

1. E sur le distributeur, « Obtenir une carte ».
2. Retirer 500, vérifier les billets dans l'inventaire, les déposer.
3. E sur le coffre, rester à côté jusqu'à la fin.
4. E sur le blanchisseur, attendre, E de nouveau.
5. Quitter puis revenir : les billets doivent toujours être là.
6. À deux joueurs : un virement, et un braquage avec un policier connecté.

Commande admin DXRP pour donner des objets : `/giveitem <joueur> dirty_money 1000`.

## Comment ça marche

| Argent | Où il est |
|---|---|
| Compte Union Bank | Le solde bancaire DXRP, déjà sauvegardé par le mode de jeu |
| `cash` | Billets dans ton inventaire |
| `dirty_money` | Butin du coffre, à blanchir en `cash` |
| Portefeuille DXRP | Inchangé ; il rejoint la banque par le distributeur DXRP |

- La carte est exigée pour déposer, retirer et virer. Elle n'est pas consommée.
- Les virements vont à un joueur **connecté** : clique son nom, ou saisis son SteamID ou son nom exact.
- Les dépôts paient la taxe du gouvernement DXRP si elle est active (`ApplyGovernmentTax`).
- Les policiers reçoivent l'alerte et le repère DXRP. Le braqueur devient recherché (`AutoWanted`).
- La police et les métiers du gouvernement ne peuvent pas braquer.

## À savoir avant d'installer

- **Les billets suivent la sauvegarde de ton inventaire**, qui lie lui-même chaque joueur à son SteamID. La banque refuse toute opération tant que cet inventaire n'est pas chargé.
- **Tes coffres de stockage ont besoin d'un `PersistenceKey`** (un GUID unique par coffre), sinon les transferts sont refusés. C'est la règle existante de ton inventaire.
- DXRP a son propre braquage (addon `bankheist`). N'active pas les deux au même endroit.
- Si l'argent est désactivé dans la configuration DXRP, la banque refuse tout.

## Réglages (`config.json`)

| Clé | Défaut | Rôle |
|---|---|---|
| `MaxTransaction` | 1000000 | Montant maximum par opération |
| `OperationCooldownSeconds` | 1 | Anti-spam par joueur |
| `CardPrice` | 0 | Prix de la carte, pris en banque |
| `HistorySize` | 30 | Opérations gardées par joueur |
| `LaunderFeePercent` | 30 | Part perdue au blanchiment |
| `LaunderDelaySeconds` | 300 | Attente |
| `LaunderMinimum` / `LaunderMaximum` | 100 / 50000 | Montant par dossier |
| `PoliceMinimum` | 2 | Policiers requis |
| `RobberyDurationSeconds` | 180 | Durée du braquage |
| `RobberyRadius` | 250 | Distance maximale du braqueur |
| `GlobalCooldownSeconds` | 900 | Attente commune aux coffres |
| `VaultCooldownSeconds` | 1800 | Attente du coffre braqué |
| `RewardMinimum` / `RewardMaximum` | 5000 / 15000 | Butin |
| `RewardDirtyMoney` | true | Butin en argent sale |

Il y a aussi `LaunderingEnabled`, `RobberyEnabled`, `AutoWanted` et `ApplyGovernmentTax`. Les montants et délais sont lus au démarrage.

## Sécurité et litiges

Le serveur identifie le joueur lui-même, vérifie la distance et les montants, et refuse deux opérations simultanées. Le client n'envoie que des demandes.

En cas de doute (panne ou arrêt au milieu d'une opération), le module ne crée jamais d'argent. L'historique du joueur (`union-bank/history/<steamid>.json`) garde alors l'entrée en `pending` ou `A_VERIFIER` : rembourse à la main après vérification.

## Ce qui est vérifié

Fait :

- Compilation par l'éditeur s&box 26.12.26, module installé dans une copie de ton inventaire : 0 erreur, 0 avertissement.
- 55 contrôles automatiques de la logique et de ton vrai code d'inventaire (pannes disque, déconnexions, double dépôt, remboursements).
- Installateur essayé avec Windows PowerShell 5.1, deux fois de suite, sur une copie.

**Pas fait :** tout ce qui se passe en jeu (distributeur, interface, virement, blanchiment, braquage, alerte police), le multijoueur, l'apparence de l'interface et le placement de l'écran 3D. Le chargement du code est bloqué, voir en haut.

Pour relancer les contrôles (SDK .NET 11), depuis `tests\Bank.Tests` :

```
dotnet run -p:Inventaire=D:\NEW\Gameplay\sbox\union-rp\resources\union-sbox-inventory
```

## Désinstaller

Supprime `Code\UnionBank\`, les trois `.item` (`cash`, `dirty_money`, `bankcard`), leurs icônes, `Assets\prefabs\union_bank\` et `Assets\scenes\union_bank.scene`.
