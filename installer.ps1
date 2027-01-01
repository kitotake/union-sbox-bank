# Copie le module Union Bank dans le projet inventaire. N'écrase aucun fichier de l'inventaire.
param([string]$Cible)
$ErrorActionPreference = 'Stop'
$module = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'union_sbox_bank')).ProviderPath
$defaut = 'D:\NEW\Gameplay\sbox\union-rp\resources\union-sbox-inventory'

function Echec($message) {
    Write-Host ""
    Write-Host "ERREUR : $message" -ForegroundColor Red
    Write-Host "Rien n'a été copié."
    exit 1
}

if (-not $Cible) {
    Write-Host "Dossier du projet inventaire (celui qui contient union_sbox_inventory.sbproj)."
    $saisie = Read-Host "Appuie sur Entrée pour utiliser $defaut"
    if ($saisie) { $Cible = $saisie.Trim().Trim('"') } else { $Cible = $defaut }
}
if (-not (Test-Path -LiteralPath $Cible -PathType Container)) { Echec "dossier introuvable : $Cible" }
$Cible = (Resolve-Path -LiteralPath $Cible).ProviderPath
if (-not (Test-Path -LiteralPath (Join-Path $Cible 'union_sbox_inventory.sbproj'))) {
    Echec "union_sbox_inventory.sbproj est absent de $Cible"
}

# Le module s'appuie sur ces membres de l'inventaire.
$requis = @{
    'Code\Game\InventoryComponent.cs'             = @('partial class InventoryComponent', 'void Push()', 'bool Give(')
    'Code\Game\InventoryComponent.Persistence.cs' = @('SwitchCharacter(', 'bool Commit(', 'CharacterIdFor(', 'EnsurePlayerCharacter(')
    'Code\Game\InventoryComponent.Backpack.cs'    = @('BackpackInstance Pack')
    'Code\Game\InventoryBackpackVisual.cs'        = @('NotifyHandIfChanged(')
}
foreach ($fichier in $requis.Keys) {
    $chemin = Join-Path $Cible $fichier
    if (-not (Test-Path -LiteralPath $chemin)) { Echec "$fichier est absent : ta version de l'inventaire est différente." }
    $texte = Get-Content -LiteralPath $chemin -Raw
    foreach ($membre in $requis[$fichier]) {
        if (-not $texte.Contains($membre)) { Echec "$fichier ne contient pas '$membre' : ta version de l'inventaire est différente." }
    }
}

# Deux objets avec le même Id se remplaceraient.
$objets = Get-ChildItem -LiteralPath (Join-Path $Cible 'Assets') -Recurse -File | Where-Object { $_.Extension -eq '.item' }
foreach ($objet in $objets) {
    $contenu = Get-Content -LiteralPath $objet.FullName -Raw
    foreach ($id in @('cash', 'dirty_money', 'bankcard')) {
        if ($objet.Name -ne "$id.item" -and $contenu -match ('"Id"\s*:\s*"' + $id + '"')) {
            Echec "l'Id '$id' existe déjà dans $($objet.FullName)"
        }
    }
}

$sauvegarde = Join-Path (Join-Path $Cible '_sauvegarde_union_bank') (Get-Date -Format 'yyyyMMdd-HHmmss')
$copies = 0
$remplaces = 0
foreach ($source in Get-ChildItem -LiteralPath $module -Recurse -File) {
    $relatif = $source.FullName.Substring($module.Length + 1)
    $destination = Join-Path $Cible $relatif
    if (Test-Path -LiteralPath $destination) {
        # Un .meta déjà présent garde son identifiant.
        if ($source.Extension -eq '.meta') { continue }
        if ((Get-FileHash -LiteralPath $destination).Hash -eq (Get-FileHash -LiteralPath $source.FullName).Hash) { continue }
        $ancien = Join-Path $sauvegarde $relatif
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $ancien) | Out-Null
        Copy-Item -LiteralPath $destination -Destination $ancien -Force
        $remplaces++
    }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath $source.FullName -Destination $destination -Force
    $copies++
}

Write-Host ""
Write-Host "Installation terminée : $copies fichier(s) copié(s) dans $Cible" -ForegroundColor Green
if ($remplaces -gt 0) { Write-Host "$remplaces ancien(s) fichier(s) de la banque sauvegardé(s) dans $sauvegarde" }
Write-Host "Ouvre maintenant le projet dans s&box et suis LISEZMOI.md, partie « Dans l'éditeur »."
