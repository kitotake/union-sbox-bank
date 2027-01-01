# Reprise (1er janvier 2027)

Les lots 1 à 4 sont faits : distributeur 3D, 4 cartes, conseiller, blanchisseurs, console `/bankadmin`, terminal de paiement, braquage des distributeurs, intérêts. Le ZIP est à jour. Rien n'est commité.

## Demandé par l'utilisateur
- ATM utilisé directement sur la machine 3D : plus aucune fenêtre flottante. Écran, 8 boutons gris et pavé du modèle, caméra qui
  se rapproche, joueur immobile, sortie par une touche, retour à l'accueil après chaque opération, animation des billets et de la carte.
- Une carte bancaire tenue dans la main du joueur.
- Console admin séparée, ouverte par `/bankadmin` : aperçu, comptes, cartes (bloquer), transactions, distributeurs, braquages,
  blanchisseurs, journaux, réglages.
- Blanchisseurs PNJ : plusieurs, déplaçables (réserve, réglages et journal gardés), réserve remplie seulement par les billets qu'un admin apporte.
- Lots suivants : 2 terminal de paiement, 3 piratage d'ATM (butin en argent sale), 4 niveaux et intérêts.

## Fait
- `ub_book.csx` : registre des blanchisseurs, journal, données de la console (`UbViews.Admin`, `UbViews.Dealer`), tenues (`UbLooks`).
- `ub_bank.csx` : `Launder( joueur, contact, montant, date )`, `Fund`, `TakeBack`, `BlockCard`. `ub_game.csx` : `IsAdmin` (permission DXRP ManageEconomy, ou hôte).
- Tests T12, T13, T20 à T25, et L01 avec l'inventaire.
- ATM sur la machine : `ub_screen.csx` (pages `UbFlow`, touches du modèle `UbAtmModel`, affichage), `ub_session.csx` (caméra, souris, clavier,
  carte et billets), `UbAtm` (un seul joueur à la fois, hors service). `ub_ui.csx` (ancienne fenêtre) n'existe plus. Tests T26 à T28.

- `ub_npc.csx` (personnages, `/bankadmin`), `ub_window.csx` (guichet, blanchisseur, console). Tests T29 à T31.
- Cartes 3D par niveau : `UbCards.Model`, montrées par `UbAtmProps.MakeCard( niveau )`. Le serveur envoie le niveau (`UbAtm.CardTier`, `UbTerminal.ShowCard`).
- Ancien cube blanchisseur retiré du `.dxaddon`, de la scène et des fixtures.

## Reste
- Pas essayé : voir « Pas encore vérifié » dans `LISEZMOI.md`.

## Mesures du modèle `atm/atm.vmdl` (repère de l'objet, face avant vers +X, droite du joueur vers +Y)
- Écran : centre (-4.3, 0.17, 54.8), 19.5 x 12.5, normale (0.976, 0, 0.217).
- Boutons gris : y -11.7 et +12.1, hauteurs z 58.4 / 56.1 / 53.7 / 51.3.
- Pavé, normale (0.15, 0, 0.99), z environ 43 : rangées x 1.26 / 2.66 / 4.07 / 5.35 ; colonnes y -7.3 / -5.4 / -3.85, puis -1.05 pour CANCEL, CLEAR, ENTER.
  Le 0 est en rangée 4, colonne 2.
- Fente à carte (-1.26, 6.1, 45.5), sans contact (3.05, 6.2, 42.7), sortie des billets (11.85, 0.2, 36).

## Mesures du modèle `models/union_bank/noma_tpe.vmdl` (bas du clavier vers +X, droite du joueur vers +Y)
- Agrandi 1,3 fois (`import_scale` 0.013 ; 0.01 = taille réelle) pour garder la place de l'ancien modèle. Changer l'échelle oblige à refaire ces mesures.
- Écran : centre (-0.905, -0.095, 1.805), 3.11 x 2.23. Écran et touches ont la même normale (0.1045, 0, 0.9945).
- Touches, point (1.883, 0, 1.627) : rangées x 1.12 / 1.88 / 2.65 / 3.41 ; colonnes y -1.32 / -0.53 / 0.26 / 1.11. Colonne 4 : menu (sans effet), rouge, jaune, vert. Rangée 4 : virgule (sans effet), 0, 00.
- L'écran « Bienvenue » du modèle (groupe `ecran`, choix `vide` pour l'enlever) est caché derrière le panneau, qui affiche le sien : un reflet de lampe rendait celui du modèle illisible.
- `UbSession` est la base commune du distributeur et du terminal. Breen refuse les classes `abstract` et `await` dans un `foreach`.

## API vérifiées dans des addons DXRP publiés
- Écran 3D : `Sandbox.WorldPanel` (20 pixels par unité) + `PanelComponent`. Immobiliser : `Player.Controller.UseInputControls = false`,
  `WishVelocity = Vector3.Zero`, `LockCamera`, `CantSwitch` (l'inventaire laisse alors les chiffres libres), `HideHud`.
- Main : `SkinnedModelRenderer.GetBoneObject( "hold_R" )`, bras levé par `Renderer.SetIk( "hand_right", ... )` (DXRP réécrit `HoldType` à chaque image).
- Un `WorldPanel` affiche ses styles à l'échelle 2 : `PanelSize` double, échelle de l'objet divisée par 2.
- Ne pas remplacer les scripts pendant une partie : les clics des panneaux déjà ouverts cessent de répondre.
- `ClothingContainer` n'est pas disponible dans les scripts : habiller avec `SkinnedModelRenderer.BoneMergeTarget` et `SetBodyGroup( ..., 1 )`.
- La classe CSS `label` est posée par s&box sur tous les textes : ne pas s'en servir.
