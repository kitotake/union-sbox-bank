using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sandbox;

// Tests des règles, exécutés par Breen (le moteur de scripts de s&box). DXRP est remplacé par UbFakeGame.

public class UbFakeGame : UbGame
{
	public Dictionary<long, long> Banks = new Dictionary<long, long>();
	public Dictionary<long, long> Wallets = new Dictionary<long, long>();
	public Dictionary<long, string> Names = new Dictionary<long, string>();
	public bool Open = true;
	public int Police;
	public long Officer;
	public int Tax;
	public int Collected;
	/// <summary>Numéros des appels d'argent (à partir de 1) refusés, ou interrompus par une exception.</summary>
	public List<int> Refused = new List<int>();
	public List<int> Crash = new List<int>();
	public int Calls;
	public Action During;
	/// <summary>Secondes d'attente réelle avant chaque réponse, comme DXRP quand il appelle son API. 0 : réponse immédiate.</summary>
	public float Slow;

	public static async Task Pause( float seconds )
	{
		Task wait = TaskSource.Create( CancellationToken.None ).DelayRealtimeSeconds( seconds );
		await wait;
	}

	public void Join( long id, string name, long bank, long wallet )
	{
		Names[id] = name;
		Banks[id] = bank;
		Wallets[id] = wallet;
	}

	public long Total => Banks.Values.Sum() + Wallets.Values.Sum() + Collected;

	public override List<long> Players() => Names.Keys.ToList();
	public override string NameOf( long id ) => Names[id];
	public override bool Connected( long id ) => Names.ContainsKey( id );
	public override bool CanAct( long id ) => Names.ContainsKey( id );
	public override bool EconomyOpen() => Open;
	public override long Bank( long id ) => Banks[id];
	public override long Wallet( long id ) => Wallets[id];
	public override int TaxOn( long id, int amount ) => Tax;
	public override void CollectTax( int amount ) { Collected += amount; }
	public override int PoliceCount() => Police;
	public override bool IsPolice( long id ) => id == Officer;
	public long Boss;
	public override bool IsAdmin( long id ) => id == Boss;

	public override async Task<bool> Charge( long id, int amount, string reason, bool bank )
	{
		if ( Slow > 0 ) await Pause( Slow );
		if ( !Next() ) return false;
		var from = bank ? Banks : Wallets;
		if ( from[id] < amount ) return false;
		from[id] -= amount;
		return true;
	}

	public override async Task<bool> Credit( long id, int amount, string reason, bool bank )
	{
		if ( Slow > 0 ) await Pause( Slow );
		if ( !Next() ) return false;
		var to = bank ? Banks : Wallets;
		to[id] += amount;
		return true;
	}

	bool Next()
	{
		Calls++;
		if ( During != null ) During();
		if ( Crash.Contains( Calls ) ) throw new InvalidOperationException( "panne simulée" );
		return !Refused.Contains( Calls );
	}
}

public class UbFakeStore : UbStore
{
	public int FailFrom = int.MaxValue;
	public int Saves;
	/// <summary>Seul ce fichier échoue, si renseigné.</summary>
	public string FailPath;
	public override bool Write( string path, string data )
	{
		Saves++;
		return Saves < FailFrom && (FailPath == null || !path.Contains( FailPath )) && base.Write( path, data );
	}
}

public static class UbTests
{
	const long A = 76561198000000001;
	const long B = 76561198000000002;

	static void Check( bool value, string message ) { if ( !value ) throw new Exception( message ); }
	// Breen refuse Task.Result ; avec le faux jeu, tout se termine immédiatement.
	static async Task Keep( Task<UbReply> task, UbReply[] box ) { var reply = await task; box[0] = reply; }
	static UbReply Run( Task<UbReply> task )
	{
		var box = new UbReply[1];
		_ = Keep( task, box );
		return box[0];
	}
	static UbFakeGame Game()
	{
		var game = new UbFakeGame();
		game.Join( A, "Lina", 1000, 500 );
		game.Join( B, "Marc", 200, 0 );
		return game;
	}
	static UbBank Bank( UbFakeGame game, UbStore store ) => new UbBank( game, new UbPurse { Game = game }, store, new UbSettings().Fix() );
	static UbBank WithCard( UbFakeGame game, UbStore store )
	{
		var bank = Bank( game, store );
		Check( Run( bank.BuyCard( A, 0 ) ).Ok, "carte obtenue" );
		return bank;
	}
	static string Last( UbBank bank ) => bank.Account( A ).History.Last().Status;

	public static void T01_sans_carte_tout_est_refuse()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		Check( !Run( bank.Deposit( A, 100 ) ).Ok && !Run( bank.Withdraw( A, 100 ) ).Ok && !Run( bank.Transfer( A, "Marc", 100 ) ).Ok, "refus" );
		Check( game.Calls == 0, "aucun appel d'argent" );
	}

	public static void T02_depot_retrait()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		Check( Run( bank.Deposit( A, 300 ) ).Ok && game.Banks[A] == 1300 && game.Wallets[A] == 200, "dépôt" );
		Check( Run( bank.Withdraw( A, 1300 ) ).Ok && game.Banks[A] == 0 && game.Wallets[A] == 1500, "retrait" );
		Check( !Run( bank.Withdraw( A, 1 ) ).Ok && !Run( bank.Deposit( A, 1501 ) ).Ok && game.Total == 1700, "jamais plus que le solde" );
	}

	public static void T03_montants_invalides()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		foreach ( var amount in new int[] { 0, -1, int.MinValue, int.MaxValue, 1000001 } )
			Check( !Run( bank.Deposit( A, amount ) ).Ok && !Run( bank.Withdraw( A, amount ) ).Ok && !Run( bank.Transfer( A, "Marc", amount ) ).Ok, "refus de " + amount );
		Check( game.Calls == 0, "aucun appel d'argent" );
	}

	public static void T04_virement()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		Check( Run( bank.Transfer( A, " marc ", 400 ) ).Ok && game.Banks[A] == 600 && game.Banks[B] == 600, "par nom" );
		Check( Run( bank.Transfer( A, B.ToString(), 100 ) ).Ok && game.Banks[B] == 700, "par SteamID" );
		Check( !Run( bank.Transfer( A, "Lina", 10 ) ).Ok && !Run( bank.Transfer( A, "Personne", 10 ) ).Ok && !Run( bank.Transfer( A, "", 10 ) ).Ok, "refus" );
		game.Join( 76561198000000003, "Marc", 0, 0 );
		Check( !Run( bank.Transfer( A, "Marc", 10 ) ).Ok, "nom porté par deux joueurs" );
		Check( bank.Account( B ).History.Count( x => x.Kind == "received" ) == 2, "historique du destinataire" );
	}

	public static void T05_refus_au_credit_rembourse()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		game.Refused.Add( 2 );
		Check( !Run( bank.Deposit( A, 100 ) ).Ok && Last( bank ) == "refunded" && game.Wallets[A] == 500 && game.Total == 1700, "dépôt" );
		game.Refused.Add( 5 );
		Check( !Run( bank.Withdraw( A, 100 ) ).Ok && Last( bank ) == "refunded" && game.Banks[A] == 1000 && game.Total == 1700, "retrait" );
		game.Refused.Add( 8 );
		Check( !Run( bank.Transfer( A, "Marc", 100 ) ).Ok && Last( bank ) == "refunded" && game.Total == 1700, "virement" );
	}

	public static void T06_panne_ne_cree_pas_d_argent()
	{
		for ( int call = 1; call <= 2; call++ )
			for ( int kind = 0; kind < 3; kind++ )
			{
				var game = Game();
				var bank = WithCard( game, new UbStore() );
				game.Crash.Add( call );
				var reply = kind == 0 ? Run( bank.Deposit( A, 100 ) ) : kind == 1 ? Run( bank.Withdraw( A, 100 ) ) : Run( bank.Transfer( A, "Marc", 100 ) );
				Check( !reply.Ok && Last( bank ) == "A_VERIFIER" && game.Total <= 1700, $"opération {kind}, appel {call}" );
				Check( Run( bank.Withdraw( A, 1 ) ).Ok, "le verrou est rendu" );
			}
	}

	public static void T07_double_demande_en_meme_temps()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		UbReply second = null;
		game.During = () => { game.During = null; second = Run( bank.Withdraw( A, 1000 ) ); };
		Check( Run( bank.Withdraw( A, 1000 ) ).Ok && !second.Ok && game.Wallets[A] == 1500 && game.Banks[A] == 0, "une seule passe" );
	}

	public static void T08_sauvegarde_impossible_rien_ne_bouge()
	{
		var game = Game();
		var store = new UbFakeStore();
		var bank = WithCard( game, store );
		store.FailFrom = 0;
		Check( !Run( bank.Deposit( A, 100 ) ).Ok && !Run( bank.Withdraw( A, 100 ) ).Ok && game.Calls == 0 && game.Total == 1700, "aucun mouvement" );
		Check( !bank.PayRobber( A, 500 ).Ok && bank.Account( A ).Dirty == 0, "pas de butin" );
	}

	public static void T09_taxe()
	{
		var game = Game();
		game.Tax = 20;
		var bank = WithCard( game, new UbStore() );
		Check( Run( bank.Deposit( A, 100 ) ).Ok && game.Banks[A] == 1080 && game.Collected == 20 && game.Total == 1700, "taxe versée" );
	}

	public static void T10_economie_fermee()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		game.Open = false;
		Check( !Run( bank.Deposit( A, 100 ) ).Ok && !Run( bank.Withdraw( A, 100 ) ).Ok && !Run( bank.Launder( A, "x", 100, 0 ) ).Ok && !bank.PayRobber( A, 10 ).Ok && game.Calls == 0, "tout est refusé" );
	}

	public static void T11_carte_payante()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		bank.Settings.CardPrice = 150;
		Check( Run( bank.BuyCard( A, 0 ) ).Ok && game.Banks[A] == 850, "payée une fois" );
		Check( Run( bank.BuyCard( A, 0 ) ).Ok && game.Banks[A] == 850, "pas deux" );
		bank.Settings.CardPrice = 201;
		Check( !Run( bank.BuyCard( B, 0 ) ).Ok && game.Banks[B] == 200, "trop chère" );
	}

	static string Dealer( UbBank bank, int reserve )
	{
		Check( bank.Book.Create( bank.Settings, false, "carte", new Vector3( 1, 2, 3 ), 90, "test" ).Ok, "création" );
		var id = bank.Book.Data.Dealers.Last().Id;
		Check( bank.Book.Change( () => bank.Book.Find( id ).Reserve = reserve ), "réserve" );
		return id;
	}

	public static void T12_blanchiment()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		var id = Dealer( bank, 800 );
		Check( bank.PayRobber( A, 2000 ).Ok && bank.Account( A ).Dirty == 2000, "butin sale" );
		Check( !Run( bank.Launder( A, id, 1200, 1000 ) ).Ok && bank.Account( A ).Dirty == 2000, "réserve trop petite : rien ne bouge" );
		Check( !Run( bank.Launder( A, id, 99, 1000 ) ).Ok && !Run( bank.Launder( A, id, -5, 1000 ) ).Ok && !Run( bank.Launder( A, id, 2001, 1000 ) ).Ok && !Run( bank.Launder( A, "absent", 500, 1000 ) ).Ok, "montants et contact invalides" );
		Check( Run( bank.Launder( A, id, 1000, 1000 ) ).Ok && bank.Account( A ).Dirty == 1000 && bank.Account( A ).LaunderPayout == 700, "dépôt moins 30 %" );
		Check( bank.Book.Find( id ).Reserve == 100 && bank.Book.Find( id ).Owed == 700, "réserve retenue dès le dépôt" );
		Check( !Run( bank.Launder( A, id, 1000, 1299 ) ).Ok && game.Wallets[A] == 500, "pas avant l'heure" );
		// Redémarrage : une nouvelle banque relit les fichiers.
		bank = Bank( game, new UbStore() );
		Check( Run( bank.Launder( A, id, 0, 1300 ) ).Ok && game.Wallets[A] == 1200, "récupéré après redémarrage" );
		Check( bank.Book.Find( id ).Owed == 0 && bank.Book.Find( id ).Reserve == 100 && bank.Book.Find( id ).DirtyIn == 1000 && bank.Book.Find( id ).CleanOut == 700, "totaux" );
		Check( !Run( bank.Launder( A, id, 100, 1400 ) ).Ok && game.Wallets[A] == 1200, "délai avant le suivant" );
		Check( Run( bank.Launder( A, id, 100, 1900 ) ).Ok && bank.Book.Find( id ).Reserve == 30, "puis de nouveau possible" );
	}

	public static void T13_blanchiment_refuse_garde_le_gain()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		var id = Dealer( bank, 5000 );
		var other = Dealer( bank, 5000 );
		bank.PayRobber( A, 1000 );
		bank.Launder( A, id, 1000, 0 );
		game.Refused.Add( 1 );
		Check( !Run( bank.Launder( A, other, 0, 400 ) ).Ok && game.Calls == 0, "pas chez un autre contact" );
		Check( !Run( bank.Launder( A, id, 0, 400 ) ).Ok && bank.Account( A ).LaunderPayout == 700 && bank.Book.Find( id ).Owed == 700, "gain gardé" );
		Check( Run( bank.Launder( A, id, 0, 400 ) ).Ok && game.Wallets[A] == 1200, "payé ensuite" );
		game.Officer = A;
		Check( !Run( bank.Launder( A, id, 500, 9000 ) ).Ok, "policier refusé" );
	}

	public static void T14_persistance_et_fichier_abime()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		bank.PayRobber( A, 50 );
		var path = UbStore.Root + "/accounts/" + A + ".json";
		// Dernière copie abîmée : la précédente est reprise.
		FileSystem.Data.WriteAllText( path + ".0", "abimé" );
		bank = Bank( game, new UbStore() );
		Check( bank.Account( A ).HasCard, "copie précédente reprise" );
		FileSystem.Data.WriteAllText( path + ".1", "abimé" );
		bank = Bank( game, new UbStore() );
		Check( bank.Account( A ) == null && !Run( bank.BuyCard( A, 0 ) ).Ok, "illisible : refus" );
		Check( FileSystem.Data.ReadAllText( path + ".1" ) == "abimé", "jamais écrasé" );
	}

	public static void T15_conditions_du_braquage()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		Check( bank.RobberyRefusal( A ) != null, "pas assez de policiers" );
		game.Police = 2;
		Check( bank.RobberyRefusal( A ) == null, "autorisé" );
		game.Officer = A;
		Check( bank.RobberyRefusal( A ) != null, "policier refusé" );
		game.Officer = 0;
		bank.Settings.RobberyEnabled = false;
		Check( bank.RobberyRefusal( A ) != null, "désactivé" );
	}

	public static void T16_chronometre_du_coffre()
	{
		var clock = new UbClock();
		Check( !clock.TryStart( 10, 180, 50 ) && clock.TryStart( 50, 180, 50 ) && !clock.TryStart( 60, 180, 0 ), "une fois, après l'attente générale" );
		Check( clock.State( 100, 0 ) == 1 && clock.Percent( 140 ) == 50 && !clock.Done( 229 ) && clock.Done( 230 ), "durée" );
		clock.Stop( 230, 100 );
		Check( clock.State( 300, 0 ) == 2 && clock.Remaining( 300, 0 ) == 30 && clock.State( 330, 0 ) == 0, "attente" );
	}

	public static void T17_reglages_impossibles()
	{
		var fixedUp = new UbSettings { LaunderFeePercent = -50, LaunderMinimum = -5, CardPrice = -9, RewardMinimum = 900, RewardMaximum = 10, HistorySize = 0, RobberyRadius = float.NaN }.Fix();
		Check( fixedUp.LaunderFeePercent == 0 && fixedUp.LaunderMinimum == 1 && fixedUp.CardPrice == 0 && fixedUp.RewardMaximum == 900 && fixedUp.HistorySize == 1 && fixedUp.RobberyRadius == 250f, "corrigés" );
	}

	public static void T18_historique_limite()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		bank.Settings.HistorySize = 5;
		game.Crash.Add( 2 );
		bank.Deposit( A, 1 );
		for ( int i = 0; i < 20; i++ ) bank.Withdraw( A, 1 );
		var history = bank.Account( A ).History;
		Check( history.Count <= 6 && history.Any( x => x.Status == "A_VERIFIER" ), "limité, sans perdre l'opération à vérifier" );
		Check( bank.View( A, null ).History.Count <= 24, "vue" );
	}

	public static void T19_limite_de_demandes()
	{
		var limit = new UbLimiter();
		int passed = 0;
		for ( int i = 0; i < 20; i++ ) if ( limit.TryTake( 100 ) ) passed++;
		Check( passed == 5 && limit.TryTake( 101 ), "5 d'un coup, puis 2 par seconde" );
	}

	public static void T20_recharge_physique()
	{
		var game = Game();
		game.Boss = A;
		var bank = Bank( game, new UbStore() );
		bank.Settings.LaunderCapacity = 400;
		var id = Dealer( bank, 0 );
		Check( !Run( bank.Fund( B, id, 10 ) ).Ok && !Run( bank.TakeBack( B, id, 10 ) ).Ok, "réservé aux admins" );
		Check( Run( bank.Fund( A, id, 300 ) ).Ok && game.Wallets[A] == 200 && bank.Book.Find( id ).Reserve == 300, "billets vraiment retirés" );
		Check( !Run( bank.Fund( A, id, 101 ) ).Ok && !Run( bank.Fund( A, id, 0 ) ).Ok && !Run( bank.Fund( A, id, -50 ) ).Ok && game.Wallets[A] == 200, "capacité et montants" );
		Check( !bank.Book.Delete( id, "x" ).Ok, "pas supprimé avec une réserve" );
		Check( !Run( bank.TakeBack( A, id, 301 ) ).Ok && Run( bank.TakeBack( A, id, 300 ) ).Ok && game.Wallets[A] == 500, "reprise" );
		Check( bank.Book.Data.Admin.Count( x => x.Kind == "fund" ) == 1 && bank.Book.Data.Admin.Last( x => x.Kind == "fund" ).Who.Contains( A.ToString() ), "journal signé" );
		Check( bank.Book.Delete( id, "x" ).Ok && bank.Book.Find( id ) == null, "supprimé une fois vide" );
	}

	public static void T21_recharge_sans_enregistrement()
	{
		var game = Game();
		game.Boss = A;
		var store = new UbFakeStore();
		var bank = Bank( game, store );
		var id = Dealer( bank, 100 );
		store.FailPath = "blanchisseurs";
		Check( !Run( bank.Fund( A, id, 300 ) ).Ok && game.Wallets[A] == 500 && bank.Book.Find( id ).Reserve == 100, "billets rendus" );
		Check( !Run( bank.TakeBack( A, id, 50 ) ).Ok && game.Wallets[A] == 500 && bank.Book.Find( id ).Reserve == 100, "rien donné" );
		bank.PayRobber( A, 500 );
		Check( !Run( bank.Launder( A, id, 100, 0 ) ).Ok && bank.Account( A ).Dirty == 500, "argent sale gardé" );
		store.FailPath = null;
		game.Refused.Add( game.Calls + 1 );
		Check( !Run( bank.TakeBack( A, id, 50 ) ).Ok && bank.Book.Find( id ).Reserve == 100, "versement refusé : réserve remise" );
	}

	public static void T22_deplacement_et_reglages()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		var id = Dealer( bank, 700 );
		Check( bank.Book.Edit( id, new UbDealer { Name = " Le Grec ", FeePercent = 20, Capacity = 900, Minimum = 10, Maximum = 500, Look = 99, Open = true, Reserve = 999999, Owed = 5 }, "x" ).Ok, "réglages" );
		Check( bank.Book.Find( id ).Name == "Le Grec" && bank.Book.Find( id ).Reserve == 700 && bank.Book.Find( id ).Owed == 0 && bank.Book.Find( id ).Look == UbLooks.Count - 1, "la réserve ne se règle pas" );
		Check( !bank.Book.Edit( id, new UbDealer { Name = "x", FeePercent = 100, Capacity = 900, Minimum = 10, Maximum = 500 }, "x" ).Ok && !bank.Book.Edit( id, new UbDealer { Name = "x", FeePercent = 5, Capacity = 600, Minimum = 10, Maximum = 500 }, "x" ).Ok
			&& !bank.Book.Edit( id, new UbDealer { Name = "", FeePercent = 5, Capacity = 900, Minimum = 10, Maximum = 500 }, "x" ).Ok, "réglages impossibles" );
		Check( bank.Book.Move( id, "autre", new Vector3( 9, 8, 7 ), 45, "x" ).Ok, "déplacé" );
		bank = Bank( game, new UbStore() );
		var dealer = bank.Book.Find( id );
		Check( bank.Book.Data.Dealers.Count == 1 && dealer.Map == "autre" && dealer.X == 9 && dealer.Yaw == 45 && dealer.Reserve == 700 && dealer.FeePercent == 20, "tout est gardé après redémarrage" );
	}

	public static void T23_registre_abime()
	{
		var game = Game();
		game.Boss = A;
		var bank = Bank( game, new UbStore() );
		var id = Dealer( bank, 700 );
		FileSystem.Data.WriteAllText( UbStore.Dealers + ".0", "abimé" );
		FileSystem.Data.WriteAllText( UbStore.Dealers + ".1", "abimé" );
		bank = Bank( game, new UbStore() );
		Check( bank.Book.Data == null && !bank.Book.Create( bank.Settings, false, "c", Vector3.Zero, 0, "x" ).Ok && !Run( bank.Fund( A, id, 10 ) ).Ok && game.Wallets[A] == 500, "refus sans écraser" );
		Check( UbViews.Admin( bank, new UbStore(), A, null ).Allowed, "la console s'ouvre quand même" );
	}

	public static void T24_console_et_carte_bloquee()
	{
		var game = Game();
		game.Boss = B;
		var bank = WithCard( game, new UbStore() );
		Check( !UbViews.Admin( bank, new UbStore(), A, null ).Allowed && UbViews.Admin( bank, new UbStore(), A, null ).Players.Count == 0, "rien pour un joueur" );
		Check( bank.BlockCard( B, A, true ) && !Run( bank.Withdraw( A, 10 ) ).Ok && game.Calls == 0, "carte bloquée" );
		Check( bank.BlockCard( B, A, false ) && Run( bank.Withdraw( A, 10 ) ).Ok, "débloquée" );
		var view = UbViews.Admin( bank, new UbStore(), B, null );
		Check( view.Allowed && view.Accounts == 1 && view.Today == 1 && view.Volume == 10 && view.TotalBank == 1190 && view.TotalCash == 510 && view.Cards == 1, $"chiffres {view.Accounts} {view.Today} {view.Volume} {view.TotalBank} {view.TotalCash} {view.Cards}" );
		Check( view.Admin.Count == 2 && view.Journal.Count == 1 && view.Alerts.Count == 0, "journaux" );
		Check( bank.Book.SetAtm( "c:1:2:3", true, "x" ).Ok && bank.Book.AtmClosed( "c:1:2:3" ) && bank.Book.SetAtm( "c:1:2:3", false, "x" ).Ok && !bank.Book.AtmClosed( "c:1:2:3" ), "distributeur" );
	}

	public static void T25_ce_que_le_contact_affiche()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		var id = Dealer( bank, 699 );
		bank.PayRobber( A, 5000 );
		var view = UbViews.Dealer( bank, A, id, null, 0 );
		Check( view.Most == 999 && UbBank.PayoutOf( bank.Book.Find( id ), view.Most ) <= 699, $"maximum payable {view.Most}" );
		Check( !view.Admin && view.Reserve == 0 && view.Cash == 0, "réserve cachée aux joueurs" );
		Check( Run( bank.Launder( A, id, view.Most, 0 ) ).Ok, "accepté" );
	}

	static UbView ScreenView( string extra ) => Json.Deserialize<UbView>( "{\"Ready\":true,\"HasCard\":true,\"Name\":\"Ana\",\"Digits\":\"0001\",\"Bank\":1234,\"Cash\":50" + extra + "}" );

	public static void T26_pages_de_l_ecran()
	{
		var asked = new List<string>();
		int left = 0;
		var flow = new UbFlow { Ask = ( kind, target, amount ) => asked.Add( $"{kind}/{target}/{amount}" ), Leave = () => left++ };
		flow.Digit( "5" );
		Check( flow.Options().Count == 0 && flow.Digits == "", "rien avant la réponse du serveur" );
		var players = ",\"Players\":[{\"Id\":\"1\",\"Name\":\"A\"},{\"Id\":\"2\",\"Name\":\"B\"},{\"Id\":\"3\",\"Name\":\"C\"},{\"Id\":\"4\",\"Name\":\"D\"},{\"Id\":\"5\",\"Name\":\"E\"},{\"Id\":\"6\",\"Name\":\"F\"}]";
		flow.SetView( ScreenView( players ), 0 );
		Check( flow.Page == "home" && flow.Options().Count == 6, "accueil" );
		Check( !flow.Press( 0, false ), "bouton sans proposition" );
		flow.Press( 1, false );
		flow.Enter();
		Check( flow.Page == "withdraw" && asked.Count == 0, "montant vide refusé" );
		flow.Digit( "0" ); flow.Digit( "1" ); flow.Digit( "2" ); flow.Digit( "0" ); flow.Erase();
		Check( flow.Amount == 12, "pavé" );
		flow.SetView( ScreenView( players ), 0 );
		Check( flow.Page == "withdraw" && flow.Amount == 12, "une mise à jour ne change pas la page" );
		flow.Enter(); flow.Enter(); flow.Cancel();
		Check( flow.Page == "busy" && asked.Count == 1 && asked[0] == "withdraw//12", "une seule demande" );
		flow.SetView( ScreenView( players + ",\"Message\":\"ok\",\"Success\":true" ), 100 );
		flow.Tick( 101 );
		Check( flow.Page == "result" && flow.Ok, "résultat" );
		flow.Tick( 105 );
		Check( flow.Page == "home", "retour à l'accueil" );
		flow.Press( 2, false ); flow.Press( 2, true );
		Check( flow.Page == "deposit" && flow.Amount == 50, "tout le liquide" );
		for ( int i = 0; i < 20; i++ ) flow.Digit( "9" );
		Check( flow.Digits.Length <= 7, "montant borné" );
		flow.Cancel();
		flow.Press( 3, false ); flow.Press( 3, true ); flow.Press( 1, false );
		Check( flow.Page == "transfer" && flow.Target.Id == "6", "deuxième page de joueurs" );
		flow.Digit( "7" ); flow.Enter();
		Check( flow.Page == "confirm" && asked.Count == 1, "confirmation demandée" );
		flow.Press( 3, true );
		Check( asked.Count == 2 && asked[1] == "transfer/6/7", "virement" );
		flow.SetView( new UbView { Message = "occupé" }, 200 );
		flow.Tick( 205 );
		Check( left == 1, "sortie si le distributeur refuse" );
	}

	public static void T27_sans_carte_et_bloquee()
	{
		var asked = new List<string>();
		var flow = new UbFlow { Ask = ( kind, target, amount ) => asked.Add( kind ), Leave = () => { } };
		flow.SetView( new UbView { Ready = true, CardPrice = 500 }, 0 );
		Check( flow.Options().Count == 2 && !flow.Press( 1, false ) && flow.Press( 3, false ) && asked[0] == "card", "achat de carte seulement" );
		flow = new UbFlow { Ask = ( kind, target, amount ) => asked.Add( kind ), Leave = () => { } };
		flow.SetView( ScreenView( ",\"Blocked\":true" ), 0 );
		Check( flow.Options().Count == 3 && !flow.Press( 1, false ) && !flow.Press( 2, false ) && !flow.Press( 3, false ), "carte bloquée : aucune opération" );
	}

	static string Aim( Vector3 point )
	{
		var eye = new Vector3( 27f, 0.17f, 64f );
		return UbAtmModel.KeyAt( eye, (point - eye).Normal );
	}

	public static void T28_touches_du_modele()
	{
		var rows = new float[] { 58.42f, 56.08f, 53.66f, 51.25f };
		var depth = new float[] { -4.21f, -3.76f, -3.29f, -2.82f };
		for ( int i = 0; i < 4; i++ )
		{
			Check( Aim( new Vector3( depth[i], -11.7f, rows[i] ) ) == "G" + i, $"bouton gauche {i} : {Aim( new Vector3( depth[i], -11.7f, rows[i] ) )}" );
			Check( Aim( new Vector3( depth[i], 12.1f, rows[i] ) ) == "D" + i, $"bouton droit {i}" );
		}
		var lines = new float[] { 1.26f, 2.66f, 4.07f, 5.35f };
		var columns = new float[] { -7.35f, -5.45f, -3.85f, -1.05f };
		var keys = new string[] { "1", "2", "3", "CANCEL", "4", "5", "6", "CLEAR", "7", "8", "9", "ENTER", null, "0", null, null };
		for ( int i = 0; i < 16; i++ )
		{
			float x = lines[i / 4];
			var key = Aim( new Vector3( x, columns[i % 4], 43.02f - (x - 2.66f) * 0.149f ) );
			Check( key == keys[i], $"touche {keys[i]} : {key}" );
		}
		Check( Aim( new Vector3( 3f, 6.2f, 42.9f ) ) == null, "lecteur sans contact" );
		Check( UbAtmModel.KeyAt( new Vector3( -60f, 0f, 55f ), new Vector3( 1f, 0f, 0f ) ) == null, "derrière la machine" );
	}

	public static void T40_modeles_des_cartes()
	{
		Check( UbCards.Model( 0 ) == "models/union_bank/union_card_normale.vmdl" && UbCards.Model( 1 ) == "models/union_bank/union_card_iron.vmdl", "normale et iron" );
		Check( UbCards.Model( 2 ) == "models/union_bank/union_card_gold.vmdl" && UbCards.Model( 3 ) == "models/union_bank/union_card_diamant.vmdl", "gold et diamant" );
	}

	public static void T29_quatre_cartes()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		game.Banks[A] = 300000;
		game.Wallets[A] = 2000000;
		Check( !Run( bank.BuyCard( A, -1 ) ).Ok && !Run( bank.BuyCard( A, 4 ) ).Ok, "niveau inventé" );
		Check( Run( bank.BuyCard( A, 0 ) ).Ok && game.Banks[A] == 300000, "normale" );
		Check( !Run( bank.Deposit( A, 100001 ) ).Ok && Run( bank.Deposit( A, 100000 ) ).Ok && game.Banks[A] == 400000, "limite normale" );
		Check( Run( bank.BuyCard( A, 2 ) ).Ok && game.Banks[A] == 350000, "gold payée" );
		Check( !Run( bank.BuyCard( A, 1 ) ).Ok && Run( bank.BuyCard( A, 2 ) ).Ok && game.Banks[A] == 350000, "pas de retour en arrière ni de double achat" );
		Check( !Run( bank.Deposit( A, 450001 ) ).Ok && Run( bank.Deposit( A, 450000 ) ).Ok, "limite gold" );
		Check( Run( bank.BuyCard( A, 3 ) ).Ok && game.Banks[A] == 600000, "diamant" );
		Check( !Run( bank.Deposit( A, 1500001 ) ).Ok, "limite diamant" );
		bank = Bank( game, new UbStore() );
		Check( bank.Account( A ).CardTier == 3 && Run( bank.Deposit( A, 1400000 ) ).Ok, "gardée après redémarrage" );
		Check( !Run( bank.BuyCard( B, 3 ) ).Ok && bank.Account( B ).CardTier == 0 && game.Banks[B] == 200, "pas assez d'argent" );
	}

	public static void T30_carte_perdue_et_limite_de_solde()
	{
		var game = Game();
		var store = new UbFakeStore();
		var bank = Bank( game, store );
		game.Banks[A] = 300000;
		game.Wallets[A] = 500000;
		Check( Run( bank.BuyCard( A, 1 ) ).Ok && game.Banks[A] == 290000, "iron directement" );
		bank.Account( A ).HasCard = false;
		bank.Settings.CardPrice = 50;
		Check( Run( bank.BuyCard( A, 1 ) ).Ok && game.Banks[A] == 289950 && bank.Account( A ).CardTier == 1, "refaite au prix normal" );
		bank.Settings.LimitIsBalance = true;
		Check( !Run( bank.Deposit( A, 1 ) ).Ok, "solde déjà au-dessus de la limite" );
		game.Banks[A] = 100000;
		Check( !Run( bank.Deposit( A, 50001 ) ).Ok && Run( bank.Deposit( A, 50000 ) ).Ok, "limite de solde" );
		game.Banks[A] = 300000;
		store.FailPath = "accounts";
		Check( !Run( bank.BuyCard( A, 2 ) ).Ok && game.Banks[A] == 300000 && bank.Account( A ).CardTier == 1, "rien si l'écriture échoue" );
		store.FailPath = null;
		bank.BlockCard( B, A, true );
		Check( !Run( bank.BuyCard( A, 2 ) ).Ok, "une carte bloquée ne se remplace pas" );
	}

	public static void T31_conseiller()
	{
		var game = Game();
		game.Boss = A;
		var bank = Bank( game, new UbStore() );
		Check( bank.Book.Create( bank.Settings, true, "carte", Vector3.Zero, 0, "x" ).Ok, "création" );
		var id = bank.Book.Data.Dealers[0].Id;
		bank.PayRobber( A, 1000 );
		Check( !Run( bank.Launder( A, id, 500, 0 ) ).Ok && !Run( bank.Fund( A, id, 10 ) ).Ok && !Run( bank.TakeBack( A, id, 10 ) ).Ok && bank.Account( A ).Dirty == 1000, "ne blanchit pas" );
		Check( bank.Book.HasSeller( "carte" ) && !bank.Book.HasSeller( "autre" ), "présent sur sa carte" );
		var view = UbViews.Dealer( bank, A, id, null, 0 );
		Check( view.Seller && view.Cards.Count == 4 && view.Cards[3].Limit == 1500000 && view.Cards[0].State == 0, "étal" );
		Run( bank.BuyCard( A, 0 ) );
		view = UbViews.Dealer( bank, A, id, null, 0 );
		Check( view.Cards[0].State == 1 && view.Cards[1].State == 0, "carte actuelle" );
		Check( bank.Book.Edit( id, new UbDealer { Name = "Mme Roche", Open = true }, "x" ).Ok && bank.Book.Delete( id, "x" ).Ok, "réglage et suppression" );
	}

	public static void T32_terminal_de_paiement()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		var till = new UbTill();
		Check( !till.Ask( bank, B, 0, 0 ).Ok && !till.Ask( bank, B, -5, 0 ).Ok && !till.Ask( bank, B, 2000000, 0 ).Ok, "montants refusés" );
		Check( till.Ask( bank, B, 300, 0 ).Ok && !till.Ask( bank, A, 10, 0 ).Ok, "un seul vendeur" );
		Check( UbViews.Pay( bank, till, A, null ).State == "pay" && UbViews.Pay( bank, till, B, null ).State == "mine", "deux vues" );
		Check( !Run( till.Pay( bank, A, till.Number, 1 ) ).Ok && !Run( till.Pay( bank, A, till.Number + 1, 300 ) ).Ok && game.Calls == 0, "montant ou demande différents" );
		Check( !Run( till.Pay( bank, B, till.Number, 300 ) ).Ok && till.Waiting, "pas à soi-même, et sans carte" );
		long total = game.Total;
		int number = till.Number;
		Check( Run( till.Pay( bank, A, number, 300 ) ).Ok && game.Banks[A] == 700 && game.Banks[B] == 500 && game.Total == total, "payé" );
		Check( !till.Waiting && !Run( till.Pay( bank, A, number, 300 ) ).Ok && game.Banks[A] == 700, "une seule fois" );
		Check( bank.Account( A ).History.Last().Kind == "payment" && bank.Account( A ).History.Last().Other == "Marc" && bank.Account( B ).History.Last().Kind == "sale", "historiques" );
	}

	public static void T33_terminal_refus_et_expiration()
	{
		var game = Game();
		game.Boss = B;
		var bank = WithCard( game, new UbStore() );
		var till = new UbTill();
		till.Ask( bank, B, 5000, 0 );
		Check( !Run( till.Pay( bank, A, 1, 5000 ) ).Ok && till.Waiting && game.Banks[A] == 1000, "solde insuffisant : la demande reste" );
		Check( !till.Cancel( A ).Ok && till.Cancel( B ).Ok && !till.Waiting, "seul le vendeur annule" );
		till.Ask( bank, B, 100, 0 );
		bank.BlockCard( B, A, true );
		Check( !Run( till.Pay( bank, A, 2, 100 ) ).Ok, "carte bloquée" );
		bank.BlockCard( B, A, false );
		Check( !till.Expire( true, 119 ) && till.Expire( true, 120 ) && !till.Waiting, "expire" );
		till.Ask( bank, B, 100, 0 );
		Check( till.Expire( false, 1 ), "vendeur parti" );
		// Crédit du vendeur interrompu : rien n'est recréé, et la demande ne peut pas être repayée.
		till.Ask( bank, B, 100, 0 );
		game.Crash.Add( game.Calls + 2 );
		var reply = Run( till.Pay( bank, A, till.Number, 100 ) );
		Check( !reply.Ok && reply.Unsure && !till.Waiting && Last( bank ) == "A_VERIFIER", "issue inconnue" );
		// Crédit refusé : le client est remboursé.
		till.Ask( bank, B, 100, 0 );
		long before = game.Banks[A];
		game.Refused.Add( game.Calls + 2 );
		Check( !Run( till.Pay( bank, A, till.Number, 100 ) ).Ok && game.Banks[A] == before && till.Waiting, "remboursé" );
	}

	public static void T39_ecran_et_touches_du_terminal()
	{
		// Un rayon vertical au-dessus de chaque touche du modèle.
		var down = new Vector3( 0f, 0f, -1f );
		Check( UbTillModel.KeyAt( new Vector3( 1.12f, -1.32f, 9f ), down ) == "1" && UbTillModel.KeyAt( new Vector3( 1.88f, -0.53f, 9f ), down ) == "5" && UbTillModel.KeyAt( new Vector3( 2.65f, 0.26f, 9f ), down ) == "9", "chiffres" );
		Check( UbTillModel.KeyAt( new Vector3( 3.4f, -0.53f, 9f ), down ) == "0" && UbTillModel.KeyAt( new Vector3( 3.4f, 0.26f, 9f ), down ) == "00" && UbTillModel.KeyAt( new Vector3( 3.4f, -1.32f, 9f ), down ) == null && UbTillModel.KeyAt( new Vector3( 1.12f, 1.11f, 9f ), down ) == null, "zéro, double zéro, virgule et menu sans effet" );
		Check( UbTillModel.KeyAt( new Vector3( 1.88f, 1.11f, 9f ), down ) == "CANCEL" && UbTillModel.KeyAt( new Vector3( 2.65f, 1.11f, 9f ), down ) == "effacer" && UbTillModel.KeyAt( new Vector3( 3.4f, 1.11f, 9f ), down ) == "ENTER", "rouge, jaune, vert" );
		Check( UbTillModel.KeyAt( new Vector3( -1f, 0f, 9f ), down ) == null, "écran" );

		var asked = new List<string>();
		int left = 0;
		var flow = new UbTillFlow { Ask = ( kind, number, amount ) => asked.Add( $"{kind} {number} {amount}" ), Leave = () => left++ };
		flow.SetView( new UbPayView { State = "free" }, 0 );
		foreach ( var key in new string[] { "0", "1", "2", "5", "effacer", "0" } ) flow.Press( key );
		Check( flow.Page == "amount" && flow.Amount == 120, "montant tapé" );
		flow.Press( "00" );
		Check( flow.Amount == 12000, "double zéro" );
		flow.Press( "00" );
		Check( flow.Amount == 1200000, "sept chiffres" );
		flow.Press( "00" );
		Check( flow.Amount == 1200000, "pas plus de sept chiffres" );
		for ( int i = 0; i < 4; i++ ) flow.Press( "effacer" );
		flow.SetView( new UbPayView { State = "free" }, 1 );
		Check( flow.Amount == 120, "une mise à jour n'efface pas la saisie" );
		flow.Press( "ENTER" );
		Check( asked[0] == "bill 0 120" && flow.Page == "busy", "demande" );
		flow.SetView( new UbPayView { State = "mine", Number = 1, Amount = 120, Success = true, Message = "ok" }, 2 );
		flow.Tick( 4 );
		Check( left == 0, "encore affiché" );
		flow.Tick( 6 );
		Check( left == 1, "rend la caméra tout seul" );

		flow = new UbTillFlow { Ask = ( kind, number, amount ) => asked.Add( $"{kind} {number} {amount}" ), Leave = () => left++ };
		flow.SetView( new UbPayView { State = "pay", Number = 4, Amount = 70, Bank = 10, HasCard = true }, 0 );
		flow.Press( "ENTER" );
		Check( asked.Count == 1 && flow.Problem() != null, "solde insuffisant : rien n'est envoyé" );
		flow.SetView( new UbPayView { State = "pay", Number = 5, Amount = 80, Bank = 100, HasCard = true }, 0 );
		flow.Press( "7" );
		flow.Press( "ENTER" );
		Check( asked[1] == "pay 5 80", "le client ne change pas le montant" );
		flow.SetView( new UbPayView { State = "mine", Number = 6, Amount = 5 }, 0 );
		Check( flow.Page == "busy", "attend la réponse" );
	}

	public static void T34_braquage_d_un_distributeur()
	{
		var game = Game();
		var bank = Bank( game, new UbStore() );
		var rules = UbHeistRules.Atm( bank.Settings );
		var heist = new UbHeist();
		Check( heist.Start( bank, A, rules, "c:1", "Distributeur", 0, 1000 ) != null && bank.Book.WaitLeft( "c:1", 1000 ) == 0, "sans policier : refus, et il marche encore" );
		game.Police = 1;
		Check( heist.Start( bank, A, rules, "c:1", "Distributeur", 0, 1000 ) == null && heist.Running, "lancé" );
		Check( heist.Start( bank, B, rules, "c:1", "Distributeur", 1, 1001 ) != null && new UbHeist().Start( bank, B, rules, "c:2", "Distributeur", 1, 1001 ) != null, "un à la fois" );
		Check( heist.Tick( bank, true, 59 ) == null && bank.Account( A ).Dirty == 0, "pas encore" );
		var reply = heist.Tick( bank, true, 60 );
		int loot = bank.Account( A ).Dirty;
		Check( reply.Ok && loot >= 1000 && loot <= 4000 && heist.Tick( bank, true, 61 ) == null && bank.Account( A ).Dirty == loot, "payé une fois" );
		// Relance du serveur.
		var again = Bank( game, new UbStore() );
		Check( again.Book.WaitLeft( "c:1", 1060 ) == 1200 && new UbHeist().Start( again, A, rules, "c:1", "Distributeur", 0, 2000 ) != null, "fermé même après une relance" );
		Check( new UbHeist().Start( again, A, rules, "c:2", "Distributeur", 0, 1360 ) == null, "un autre après l'attente" );
		Check( again.Book.SetAtm( "c:1", false, "x" ).Ok && again.Book.WaitLeft( "c:1", 1400 ) == 0, "remis en service par un administrateur" );
		Check( new UbHeist().Start( again, A, UbHeistRules.Vault( again.Settings ), "coffre", "Coffre", 0, 1400 ) != null, "le coffre garde ses règles" );
	}

	public static void T35_braquage_abandonne_ou_interrompu()
	{
		var game = Game();
		game.Police = 2;
		var purse = new UbBrokenPurse { Game = game };
		var bank = new UbBank( game, purse, new UbStore(), new UbSettings().Fix() );
		var heist = new UbHeist();
		heist.Start( bank, A, UbHeistRules.Atm( bank.Settings ), "c:1", "Distributeur", 0, 1000 );
		Check( !heist.Tick( bank, false, 5 ).Ok && !heist.Running && bank.Account( A ).Dirty == 0 && bank.Book.WaitLeft( "c:1", 1005 ) > 0, "parti : rien, et machine fermée" );
		heist.Start( bank, A, UbHeistRules.Vault( bank.Settings ), "coffre", "Coffre", 10, 1010 );
		purse.Broken = true;
		var reply = heist.Tick( bank, true, 190 );
		Check( reply.Unsure && !heist.Running && purse.Tries == 1 && heist.Tick( bank, true, 191 ) == null && purse.Tries == 1 && Last( bank ) == "A_VERIFIER", "panne : un seul versement" );
	}

	public static void T36_operation_coupee_puis_reglee()
	{
		var game = Game();
		game.Boss = B;
		var store = new UbStore();
		store.Save( new UbAccount { SteamId = A, HasCard = true, History = new List<UbEntry> { new UbEntry { Id = "coupee", Kind = "withdraw", Amount = 50, Date = 5 } } } );
		var bank = Bank( game, store );
		var view = UbViews.Admin( bank, store, B, null );
		Check( view.Alerts.Count == 1 && view.Alerts[0].Status == "A_VERIFIER", "visible dans la console" );
		Check( !bank.Settle( A, "coupee" ).Ok && bank.Settle( B, "coupee" ).Ok && !bank.Settle( B, "coupee" ).Ok, "réglée par un administrateur, une fois" );
		Check( game.Calls == 0 && UbViews.Admin( bank, store, B, null ).Alerts.Count == 0, "aucun argent créé, plus d'alerte" );
		bank = Bank( game, store );
		Check( bank.Account( A ).History[0].Status == "settled" && UbViews.Admin( bank, store, B, null ).Alerts.Count == 0, "gardé après une relance" );
	}

	static void Interest( UbBank bank, long now ) { _ = bank.Interest( now ); }

	public static void T37_interets()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		bank.Account( A ).CardTier = 2;
		game.Banks[A] = 100000;
		Interest( bank, 0 );
		game.Banks[A] = 20000;
		Interest( bank, 60 );
		game.Banks[A] = 900000;
		Interest( bank, 3599 );
		Check( game.Banks[A] == 900000, "pas avant la fin" );
		Interest( bank, 3600 );
		Check( game.Banks[A] == 900100 && game.Banks[B] == 200, $"0,5 % du plus petit solde : {game.Banks[A]}" );
		Interest( bank, 7200 );
		Check( game.Banks[A] == 904600, $"période suivante : {game.Banks[A]}" );
		bank.Settings.GoldInterest = 50;
		Interest( bank, 10800 );
		Check( game.Banks[A] == 909600 && bank.Account( A ).History.Last().Kind == "interest", "plafond" );
		bank.Forget( A );
		Interest( bank, 20000 );
		Check( game.Banks[A] == 909600, "déconnexion : la période recommence" );
		bank.Settings.InterestEnabled = false;
		Interest( bank, 30000 );
		Check( game.Banks[A] == 909600, "désactivé" );
	}

	public static void T38_solde_maximum_partout()
	{
		var game = Game();
		var bank = WithCard( game, new UbStore() );
		bank.Settings.LimitIsBalance = true;
		game.Banks[B] = 99950;
		var till = new UbTill();
		Check( !Run( bank.Transfer( A, "Marc", 100 ) ).Ok && Run( bank.Transfer( A, "Marc", 50 ) ).Ok && !till.Ask( bank, B, 1, 0 ).Ok, "virement et terminal" );
	}

	// --- DXRP ne répond pas tout de suite : avec une clé serveur, chaque mouvement en banque attend son API.

	/// <summary>Attend une réponse en vérifiant qu'elle n'est pas immédiate et que le joueur reste verrouillé jusqu'au bout.</summary>
	static async Task<UbReply> Slow( UbBank bank, Task<UbReply> operation )
	{
		Check( !operation.IsCompleted, "l'opération attend DXRP" );
		Check( !Run( bank.Withdraw( A, 1 ) ).Ok, "verrouillé pendant l'attente" );
		for ( int i = 0; i < 200 && !operation.IsCompleted; i++ ) await UbFakeGame.Pause( 0.01f );
		Check( operation.IsCompleted, "l'opération se termine" );
		return await operation;
	}

	static UbFakeGame SlowGame()
	{
		var game = Game();
		game.Slow = 0.05f;
		return game;
	}

	/// <summary>Le joueur peut de nouveau utiliser sa banque.</summary>
	static async Task Free( UbBank bank )
	{
		var reply = await Slow( bank, bank.Withdraw( A, 1 ) );
		Check( reply.Ok, "le verrou est rendu : " + reply.Message );
	}

	public static async Task T41_attente_depot_retrait_virement()
	{
		var game = SlowGame();
		var bank = WithCard( game, new UbStore() );
		var deposit = await Slow( bank, bank.Deposit( A, 300 ) );
		Check( deposit.Ok && Last( bank ) == "done" && game.Banks[A] == 1300 && game.Wallets[A] == 200, "dépôt : " + deposit.Message );
		var withdraw = await Slow( bank, bank.Withdraw( A, 800 ) );
		Check( withdraw.Ok && Last( bank ) == "done" && game.Banks[A] == 500 && game.Wallets[A] == 1000, "retrait : " + withdraw.Message );
		var transfer = await Slow( bank, bank.Transfer( A, "Marc", 100 ) );
		Check( transfer.Ok && Last( bank ) == "done" && game.Banks[A] == 400 && game.Banks[B] == 300 && game.Total == 1700, "virement : " + transfer.Message );
		await Free( bank );
	}

	public static async Task T42_attente_puis_refus_rembourse()
	{
		for ( int kind = 0; kind < 3; kind++ )
		{
			var game = SlowGame();
			var bank = WithCard( game, new UbStore() );
			game.Refused.Add( 2 );
			var task = kind == 0 ? bank.Deposit( A, 100 ) : kind == 1 ? bank.Withdraw( A, 100 ) : bank.Transfer( A, "Marc", 100 );
			var reply = await Slow( bank, task );
			Check( !reply.Ok && Last( bank ) == "refunded" && game.Banks[A] == 1000 && game.Wallets[A] == 500 && game.Total == 1700, "remboursé, opération " + kind );
			await Free( bank );
		}
	}

	public static async Task T43_attente_puis_panne_a_verifier()
	{
		for ( int call = 1; call <= 2; call++ )
			for ( int kind = 0; kind < 3; kind++ )
			{
				var game = SlowGame();
				var bank = WithCard( game, new UbStore() );
				game.Crash.Add( call );
				var task = kind == 0 ? bank.Deposit( A, 100 ) : kind == 1 ? bank.Withdraw( A, 100 ) : bank.Transfer( A, "Marc", 100 );
				var reply = await Slow( bank, task );
				Check( !reply.Ok && reply.Unsure && Last( bank ) == "A_VERIFIER" && game.Total <= 1700, $"opération {kind}, appel {call}" );
				await Free( bank );
			}
	}

	public static async Task T44_attente_carte_terminal_interets()
	{
		var game = SlowGame();
		var bank = WithCard( game, new UbStore() );
		bank.Settings.IronPrice = 300;
		var card = await Slow( bank, bank.BuyCard( A, 1 ) );
		Check( card.Ok && bank.Account( A ).CardTier == 1 && game.Banks[A] == 700, "carte : " + card.Message );

		var till = new UbTill();
		Check( till.Ask( bank, B, 200, 0 ).Ok, "demande" );
		var paid = await Slow( bank, till.Pay( bank, A, till.Number, 200 ) );
		Check( paid.Ok && !till.Waiting && game.Banks[A] == 500 && game.Banks[B] == 400, "terminal : " + paid.Message );

		game.Banks[A] = 100000;
		await bank.Interest( 0 );
		Task interest = bank.Interest( 3600 );
		Check( !interest.IsCompleted && !Run( bank.Withdraw( A, 1 ) ).Ok, "versement en attente" );
		await interest;
		Check( game.Banks[A] == 100200 && Last( bank ) == "done", $"intérêts : {game.Banks[A]}" );
		await Free( bank );
	}

	public static async Task T45_depart_pendant_l_attente()
	{
		var game = SlowGame();
		var store = new UbStore();
		var bank = WithCard( game, store );
		var task = bank.Deposit( A, 100 );
		bank.Forget( A );
		var reply = await Slow( bank, task );
		Check( reply.Ok && game.Banks[A] == 1100 && game.Total == 1700, "dépôt terminé" );
		Check( Bank( game, store ).Account( A ).History.Last().Status == "done", "enregistré" );
		await Free( bank );
	}
}

/// <summary>L'argent sale est donné, puis l'inventaire tombe en panne.</summary>
public class UbBrokenPurse : UbPurse
{
	public bool Broken;
	public int Tries;
	public override bool ChangeDirty( UbAccount account, int delta )
	{
		if ( !Broken ) return base.ChangeDirty( account, delta );
		Tries++;
		throw new InvalidOperationException( "panne simulée" );
	}
}
