using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

// Banque et inventaire ensemble, avec les vrais scripts de l'inventaire. Seul DXRP est remplacé.

public class UbLinkFakeInventoryGame : UixGame
{
	public List<long> Online = new List<long>();
	public override List<long> Players() => Online;
	public override bool CanAct( long steamId ) => Online.Contains( steamId );
}

public static class UbLinkTests
{
	const long A = 76561198000000001;

	static void Check( bool value, string message ) { if ( !value ) throw new Exception( message ); }
	static async Task Keep( Task<UbReply> task, UbReply[] box ) { var reply = await task; box[0] = reply; }
	static UbReply Run( Task<UbReply> task )
	{
		var box = new UbReply[1];
		_ = Keep( task, box );
		return box[0];
	}
	static int Has( string id ) => UbLink.Count( A, id );

	/// <summary>Appelé par le banc dans une scène contenant un UixService dont l'hôte utilise ce faux jeu.</summary>
	public static void All( UixService service, UbLinkFakeInventoryGame inventoryGame )
	{
		var game = new UbFakeGame();
		game.Join( A, "Lina", 250000, 0 );
		game.Police = 2;
		Check( UbLink.Available(), "objets connus" );

		// Avant : mode autonome, carte et argent sale gardés par la banque.
		var alone = new UbBank( game, new UbPurse { Game = game }, new UbStore(), new UbSettings().Fix() );
		Check( Run( alone.BuyCard( A, 0 ) ).Ok && alone.PayRobber( A, 900 ).Ok && alone.Account( A ).Dirty == 900, "mode autonome" );

		var bank = new UbBank( game, new UbItemPurse { Game = game }, new UbStore(), new UbSettings().Fix() );
		Check( !Run( bank.Withdraw( A, 10 ) ).Ok && game.Calls == 0, "inventaire pas chargé : refus, sans toucher au portefeuille" );
		Check( bank.RobberyRefusal( A ) != null, "pas de braquage non plus" );

		inventoryGame.Online.Add( A );
		service.Host.Tick( 100 );
		Check( bank.View( A, null ).HasCard && Has( "bankcard" ) == 1 && Has( "dirty_money" ) == 900, "converti en objets" );
		Check( !bank.Account( A ).HasCard && bank.Account( A ).Dirty == 0, "plus rien côté banque" );
		bank.View( A, null );
		Check( Has( "bankcard" ) == 1 && Has( "dirty_money" ) == 900, "une seule fois" );

		Check( Run( bank.Withdraw( A, 150000 ) ).Ok && Has( "cash" ) == 150000 && game.Banks[A] == 100000 && game.Wallets[A] == 0, "retrait en objets, sur deux piles" );
		Check( !Run( bank.Deposit( A, 120000 ) ).Ok && Run( bank.BuyCard( A, 1 ) ).Ok && Has( "bankcard" ) == 1 && game.Banks[A] == 90000, "carte Iron : même objet, niveau supérieur" );
		game.Banks[A] = 100000;
		Check( Run( bank.Deposit( A, 120000 ) ).Ok && Has( "cash" ) == 30000 && game.Banks[A] == 220000, "dépôt" );
		Check( !Run( bank.Deposit( A, 30001 ) ).Ok && Has( "cash" ) == 30000, "jamais plus que les billets" );

		game.Refused.Add( game.Calls + 1 );
		Check( !Run( bank.Deposit( A, 1000 ) ).Ok && Has( "cash" ) == 30000 && game.Banks[A] == 220000, "crédit refusé : billets rendus" );

		// Recharge physique d'un blanchisseur avec des billets, puis blanchiment.
		game.Boss = A;
		Check( bank.Book.Create( bank.Settings, false, "carte", Vector3.Zero, 0, "test" ).Ok, "blanchisseur" );
		var dealer = bank.Book.Data.Dealers[0].Id;
		Check( Run( bank.Fund( A, dealer, 1000 ) ).Ok && Has( "cash" ) == 29000 && bank.Book.Find( dealer ).Reserve == 1000, "billets remis" );
		Check( Run( bank.TakeBack( A, dealer, 1000 ) ).Ok && Has( "cash" ) == 30000 && Run( bank.Fund( A, dealer, 1000 ) ).Ok, "repris, remis" );
		Check( Run( bank.Deposit( A, 1 ) ).Ok && Run( bank.Withdraw( A, 1001 ) ).Ok && Has( "cash" ) == 30000, "remise à niveau" );
		Check( Run( bank.Launder( A, dealer, 900, 0 ) ).Ok && Has( "dirty_money" ) == 0, "argent sale pris" );
		Check( Run( bank.Launder( A, dealer, 0, 300 ) ).Ok && Has( "cash" ) == 30630, "argent propre en billets" );

		// Inventaire plein d'objets : tout est refusé avant le débit.
		var save = service.Host.Find( A ).Save;
		foreach ( var slots in new[] { save.Hands, save.Pocket, save.Pack } )
			for ( int i = 0; i < slots.Length; i++ )
				if ( slots[i] == null ) slots[i] = new UixStack { Id = "keys", Label = "Clés" };
		long before = game.Banks[A];
		Check( !Run( bank.Withdraw( A, 100000 ) ).Ok && game.Banks[A] == before && Has( "cash" ) == 30630, "plus de place : rien débité" );
		Check( bank.RobberyRefusal( A ) != null, "pas de place pour le butin" );
		Check( Run( bank.Withdraw( A, 69370 ) ).Ok && Has( "cash" ) == 100000, "complète la pile existante" );

		// Relecture du disque.
		service.Host.Close( A );
		Check( !bank.Purse.Ready( A ) && !Run( bank.Withdraw( A, 1 ) ).Ok, "joueur parti" );
		service.Host.Tick( 200 );
		Check( Has( "cash" ) == 100000 && Has( "bankcard" ) == 1, "objets retrouvés" );

		// Carte perdue.
		Check( UbLink.Take( A, "bankcard", 1 ) && !Run( bank.Deposit( A, 1 ) ).Ok, "sans carte : refus" );
	}
}
