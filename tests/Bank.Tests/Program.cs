using Sandbox;
using UnionBank;
using UnionInventory;

int failed = 0, total = 0;
void Check( string name, bool ok ) { total++; if ( !ok ) { failed++; Console.WriteLine( $"FAIL {name}" ); } else Console.WriteLine( $"OK   {name}" ); }

foreach ( var (itemId, max, weight) in new[] { (BankItems.Cash, 100_000, 0), (BankItems.DirtyMoney, 100_000, 0), (BankItems.Card, 1, 5), ("brick", 10, 1000) } )
	ResourceLibrary.Resources.Add( new ItemDefinition { Id = itemId, Label = itemId, MaxStack = max, Weight = weight } );
var disk = FileSystem.Data;
void Break() => disk.FailWrite = _ => true;
void Repair() => disk.FailWrite = _ => false;

InventoryComponent Player( out Guid id, bool backpack = true )
{
	foreach ( var go in GameObject.Created.ToArray() ) go.Destroy();
	GameObject.Created.Clear();
	Repair();
	id = Guid.NewGuid();
	var c = new GameObject().Add( new InventoryComponent { StartWithBackpack = backpack } );
	c.LoadCharacterInventory( id, true );
	return c;
}
// Relit la sauvegarde dans un composant neuf, comme après un redémarrage.
int Reloaded( InventoryComponent old, Guid id, string item )
{
	old.GameObject.Destroy();
	var c = new GameObject().Add( new InventoryComponent() );
	c.LoadCharacterInventory( id );
	return c.CountItem( item );
}

// ---------------------------------------------------------------- inventaire
var p = Player( out var pid );
Check( "ajout de billets", p.TryReceive( BankItems.Cash, 5000 ) && p.CountItem( BankItems.Cash ) == 5000 );
Check( "billets sauvegardés après redémarrage", Reloaded( p, pid, BankItems.Cash ) == 5000 );

p = Player( out pid );
int capacity = (6 + 6 + 9) * 100_000;
Check( "poches + sac + mains utilisés", p.CanReceive( BankItems.Cash, capacity ) && p.TryReceive( BankItems.Cash, capacity ) && p.CountItem( BankItems.Cash ) == capacity );
Check( "inventaire plein : refus sans changement", !p.TryReceive( BankItems.Cash, 1 ) && p.CountItem( BankItems.Cash ) == capacity );
Check( "retrait réparti sur les conteneurs", p.TryRemoveItem( BankItems.Cash, 1_000_000 ) && p.CountItem( BankItems.Cash ) == capacity - 1_000_000 );

p = Player( out pid, false );
Check( "sans sac : pas de place du sac", !p.CanReceive( BankItems.Cash, (6 + 9) * 100_000 + 1 ) && p.CanReceive( BankItems.Cash, (6 + 9) * 100_000 ) );
p.TryReceive( BankItems.Cash, 700 );
Check( "retrait excessif : rien n'est retiré", !p.TryRemoveItem( BankItems.Cash, 701 ) && p.CountItem( BankItems.Cash ) == 700 );
Break();
Check( "écriture impossible : ajout annulé", !p.TryReceive( BankItems.Cash, 100 ) && p.CountItem( BankItems.Cash ) == 700 );
Check( "écriture impossible : retrait annulé", !p.TryRemoveItem( BankItems.Cash, 100 ) && p.CountItem( BankItems.Cash ) == 700 );
Repair();
Check( "disque intact après les pannes", Reloaded( p, pid, BankItems.Cash ) == 700 );

p = Player( out pid, false );
Check( "poids partagé poches/mains respecté", p.CanReceive( "brick", 20 ) && !p.CanReceive( "brick", 21 ) );
var version = p.Version;
p.CanReceive( "brick", 20 );
Check( "CanReceive ne modifie rien", p.Version == version && p.CountItem( "brick" ) == 0 );

// ---------------------------------------------------------------- banque
var settings = new BankSettings();
var storage = new BankStorage( () => settings );
var bank = new BankService( storage, () => settings );
long next = 76561198000000000;
FakeAccount Account( long balance ) => new() { SteamId = ++next, Balance = balance };
(InventoryComponent, UnionMoneyInventory) Holder( int cash )
{
	var c = Player( out _ );
	if ( cash > 0 ) c.TryReceive( BankItems.Cash, cash );
	return (c, new UnionMoneyInventory( c ));
}
string LastStatus( FakeAccount a ) => storage.Recent( a.SteamId, 1 ).Single().Status;

var (inv, money) = Holder( 1000 );
var account = Account( 0 );
Check( "dépôt", await bank.DepositAsync( account, money, 600 ) == BankResult.Ok && account.Balance == 600 && money.Count( BankItems.Cash ) == 400 );
Check( "dépôt taxé", await bank.DepositAsync( account, money, 100, 10 ) == BankResult.Ok && account.Balance == 690 && money.Count( BankItems.Cash ) == 300 );
Check( "montant négatif refusé", await bank.DepositAsync( account, money, -5 ) == BankResult.InvalidAmount && await bank.WithdrawAsync( account, money, -5 ) == BankResult.InvalidAmount );
Check( "montant énorme refusé", await bank.WithdrawAsync( account, money, int.MaxValue ) == BankResult.InvalidAmount );
Check( "pas assez de liquide", await bank.DepositAsync( account, money, 301 ) == BankResult.NotEnoughCash && account.Balance == 690 );
Check( "retrait", await bank.WithdrawAsync( account, money, 690 ) == BankResult.Ok && account.Balance == 0 && money.Count( BankItems.Cash ) == 990 );
Check( "solde insuffisant", await bank.WithdrawAsync( account, money, 1 ) == BankResult.NotEnoughBank );

account.FailCredit = true;
Check( "banque en panne : billets rendus", await bank.DepositAsync( account, money, 500 ) == BankResult.Refunded && money.Count( BankItems.Cash ) == 990 && account.Balance == 0 && LastStatus( account ) == "refunded" );
account.OnCredit = () => money.TryAdd( "brick", 1 );
account.FailCredit = false; account.ThrowCredit = true;
Check( "issue inconnue : rien n'est rendu (pas de duplication)", await bank.DepositAsync( account, money, 500 ) == BankResult.NeedsAdmin && money.Count( BankItems.Cash ) == 490 && LastStatus( account ) == "A_VERIFIER" );
account.ThrowCredit = false; account.OnCredit = null;

(inv, money) = Holder( 200 );
account = Account( 0 );
account.FailCredit = true;
account.OnCredit = () => inv.GameObject.Destroy();
Check( "départ pendant un dépôt raté : remboursé au portefeuille", await bank.DepositAsync( account, money, 200 ) == BankResult.Refunded && account.Wallet == 200 );

(inv, money) = Holder( 1000 );
account = Account( 5000 );
var gate = new TaskCompletionSource();
account.Gate = gate.Task;
var first = bank.DepositAsync( account, money, 1000 );
Check( "double dépôt simultané refusé", await bank.DepositAsync( account, money, 1000 ) == BankResult.Busy );
Check( "retrait pendant un dépôt refusé", await bank.WithdrawAsync( account, money, 10 ) == BankResult.Busy );
gate.SetResult();
Check( "le premier dépôt aboutit une seule fois", await first == BankResult.Ok && account.Balance == 6000 && money.Count( BankItems.Cash ) == 0 );
account.Gate = null;

(inv, money) = Holder( 0 );
account = Account( 1000 );
account.FailDebit = true;
Check( "débit refusé : aucun billet", await bank.WithdrawAsync( account, money, 100 ) == BankResult.PaymentFailed && money.Count( BankItems.Cash ) == 0 );
account.FailDebit = false;
account.OnDebit = () => account.Connected = false;
Check( "déconnexion pendant un retrait : remboursé", await bank.WithdrawAsync( account, money, 100 ) == BankResult.Refunded && account.Balance == 1000 && money.Count( BankItems.Cash ) == 0 );
account.Connected = true;
account.OnDebit = () => Break();
Check( "sauvegarde impossible après débit : remboursé", await bank.WithdrawAsync( account, money, 100 ) == BankResult.Refunded && account.Balance == 1000 );
Repair(); account.OnDebit = null;
account.OnDebit = () => account.FailCredit = true;
account.OnDebit += () => account.Connected = false;
Check( "remboursement impossible : signalé à un admin", await bank.WithdrawAsync( account, money, 100 ) == BankResult.NeedsAdmin && LastStatus( account ) == "A_VERIFIER" );

(inv, money) = Holder( 0 );
account = Account( 100 );
Break();
Check( "journal impossible à écrire : aucune opération", await bank.WithdrawAsync( account, money, 50 ) != BankResult.Ok && account.Balance == 100 );
Repair();

var from = Account( 1000 );
var to = Account( 0 );
Check( "virement", await bank.TransferAsync( from, to, 400 ) == BankResult.Ok && from.Balance == 600 && to.Balance == 400 );
Check( "virement reçu dans l'historique", storage.Recent( to.SteamId, 1 ).Single().Kind == "received" );
Check( "virement vers soi refusé", await bank.TransferAsync( from, from, 10 ) == BankResult.SelfTransfer );
Check( "virement sans solde refusé", await bank.TransferAsync( from, to, 601 ) == BankResult.NotEnoughBank );
to.FailCredit = true;
Check( "destinataire non crédité : expéditeur remboursé", await bank.TransferAsync( from, to, 100 ) == BankResult.Refunded && from.Balance == 600 && to.Balance == 400 );

(inv, money) = Holder( 0 );
account = Account( 100 );
Check( "carte payante", await bank.BuyCardAsync( account, money, 40 ) == BankResult.Ok && account.Balance == 60 && money.Count( BankItems.Card ) == 1 );
Check( "seconde carte non facturée", await bank.BuyCardAsync( account, money, 40 ) == BankResult.Ok && account.Balance == 60 && money.Count( BankItems.Card ) == 1 );

var unbound = new GameObject().Add( new InventoryComponent { RequireCharacter = false } );
Check( "inventaire non sauvegardé : retrait refusé", await bank.WithdrawAsync( Account( 100 ), new UnionMoneyInventory( unbound ), 10 ) == BankResult.NotReady );

// ---------------------------------------------------------------- blanchiment
(inv, money) = Holder( 0 );
inv.TryReceive( BankItems.DirtyMoney, 60_000 );
var launder = new LaunderService( storage );
long id = ++next;
Check( "blanchiment plafonné et taxé", launder.Use( id, money, settings, 1000, out var job ) == LaunderResult.Started && job.Dirty == 50_000 && job.Payout == 35_000 && money.Count( BankItems.DirtyMoney ) == 10_000 );
Check( "trop tôt", launder.Use( id, money, settings, 1299, out _ ) == LaunderResult.Waiting );
launder = new LaunderService( new BankStorage( () => settings ) );
Check( "récupération après redémarrage", launder.Use( id, money, settings, 1300, out _ ) == LaunderResult.Collected && money.Count( BankItems.Cash ) == 35_000 );
Check( "pas de seconde récupération", launder.Use( id, money, settings, 1300, out _ ) == LaunderResult.Started && money.Count( BankItems.Cash ) == 35_000 );
Check( "minimum exigé", launder.Use( ++next, money, settings, 0, out _ ) == LaunderResult.NotEnoughDirty );
(inv, money) = Holder( 0 );
inv.TryReceive( BankItems.DirtyMoney, 500 );
disk.FailWrite = path => path.Contains( "laundering" );
Check( "dossier impossible à écrire : argent sale rendu", launder.Use( ++next, money, settings, 0, out _ ) == LaunderResult.Failed && money.Count( BankItems.DirtyMoney ) == 500 );
Repair();
disk.FailWrite = path => path.EndsWith( ".bak" );
long noBackup = ++next;
Check( "copie de secours impossible : pas de duplication", launder.Use( noBackup, money, settings, 0, out _ ) == LaunderResult.Started && money.Count( BankItems.DirtyMoney ) == 0 && launder.Use( noBackup, money, settings, 300, out _ ) == LaunderResult.Collected && money.Count( BankItems.Cash ) == 350 );
Repair();
(inv, money) = Holder( 0 );
inv.TryReceive( BankItems.DirtyMoney, 500 );
// L'inventaire lie lui-même sa sauvegarde au SteamID : la banque doit retrouver les mêmes billets.
var linked = new GameObject().Add( new InventoryComponent() );
RealTime.Now = 100;
linked.EnsurePlayerCharacter( 76561198000000001 );
var linkedMoney = new UnionMoneyInventory( linked );
Check( "inventaire lié par son propre SteamID", linkedMoney.Ready && linkedMoney.TryAdd( BankItems.Cash, 250 ) && Reloaded( linked, InventoryComponent.CharacterIdFor( 76561198000000001 ), BankItems.Cash ) == 250 );
var corrupt = ++next;
disk.Files[$"union-bank/laundering/{corrupt}.json"] = "{";
disk.Files[$"union-bank/laundering/{corrupt}.json.bak"] = "{";
Check( "dossier illisible : rien n'est écrasé", launder.Use( corrupt, money, settings, 0, out _ ) == LaunderResult.Failed && money.Count( BankItems.DirtyMoney ) == 500 );

// ---------------------------------------------------------------- braquage, historique, réglages
var clock = new RobberyClock();
Check( "départ", clock.TryStart( 100, 60, 0 ) && clock.State( 100, 0 ) == RobberyState.InProgress );
Check( "pas de second départ", !clock.TryStart( 101, 60, 0 ) );
Check( "progression", clock.Progress( 130 ) == 0.5f && clock.Remaining( 130, 0 ) == 30 && !clock.IsDone( 159 ) && clock.IsDone( 160 ) );
clock.Stop( 160, 100 );
Check( "attente puis disponible", clock.State( 259, 0 ) == RobberyState.Cooldown && clock.State( 260, 0 ) == RobberyState.Available );
Check( "attente globale", clock.State( 300, 400 ) == RobberyState.Cooldown && !clock.TryStart( 300, 60, 400 ) );

settings.HistorySize = 3;
long h = ++next;
storage.Save( h, new BankEntry { Id = "keep", Status = "A_VERIFIER" } );
for ( int i = 0; i < 10; i++ ) storage.Save( h, new BankEntry { Id = $"{i}", Status = "done" } );
var entries = storage.Recent( h, 20 );
Check( "historique borné, litiges conservés", entries.Count == 3 && entries.Any( e => e.Id == "keep" ) && entries[0].Id == "9" );
disk.Files[$"union-bank/history/{h}.json"] = "cassé";
Check( "copie .bak utilisée", storage.Recent( h, 20 ).Count == 3 );

var wild = new BankSettings { LaunderFeePercent = -50, RewardMinimum = 100, RewardMaximum = 1, LaunderMinimum = 0, OperationCooldownSeconds = float.NaN }.Normalize();
Check( "réglages impossibles corrigés", wild.LaunderFeePercent == 0 && wild.RewardMaximum == 100 && wild.LaunderMinimum == 1 && wild.OperationCooldownSeconds == 1f );

Console.WriteLine( $"\n{total} vérifications, {failed} échec(s)" );
return failed == 0 ? 0 : 1;

sealed class FakeAccount : IBankAccount
{
	public long SteamId { get; init; }
	public bool Connected { get; set; } = true;
	public long Balance { get; set; }
	public long Wallet;
	public bool FailDebit, FailCredit, ThrowCredit;
	public Action OnDebit, OnCredit;
	public Task Gate;

	public async Task<bool> DebitAsync( int amount, string reason )
	{
		if ( Gate != null ) await Gate;
		if ( FailDebit ) return false;
		Balance -= amount;
		OnDebit?.Invoke();
		return true;
	}

	public async Task<bool> CreditAsync( int amount, string reason )
	{
		if ( Gate != null ) await Gate;
		OnCredit?.Invoke();
		if ( ThrowCredit ) throw new IOException( "réseau" );
		if ( FailCredit ) return false;
		Balance += amount;
		return true;
	}

	public Task<bool> CreditWalletAsync( int amount, string reason )
	{
		Wallet += amount;
		return Task.FromResult( true );
	}
}
