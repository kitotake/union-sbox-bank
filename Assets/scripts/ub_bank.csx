using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

/// <summary>
/// Règles de la banque, exécutées par le serveur seul. En cas de doute, on ne crée jamais d'argent :
/// l'entrée d'historique reste « pending » ou « A_VERIFIER » pour qu'un administrateur tranche.
/// </summary>
public class UbBank
{
	public readonly UbGame Game;
	public readonly UbPurse Purse;
	public UbBook Book;
	public readonly UbJournal Journal;
	readonly UbStore _store;
	public UbSettings Settings;
	readonly Dictionary<long, UbAccount> _accounts = new Dictionary<long, UbAccount>();
	readonly HashSet<long> _busy = new HashSet<long>();
	readonly Dictionary<long, UbSaving> _savings = new Dictionary<long, UbSaving>();

	public UbBank( UbGame game, UbPurse purse, UbStore store, UbSettings settings )
	{
		Game = game;
		Purse = purse;
		_store = store;
		Book = new UbBook( store );
		Journal = new UbJournal( store );
		Settings = settings;
	}

	public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

	/// <summary>null si la sauvegarde du joueur est illisible.</summary>
	public UbAccount Account( long steamId )
	{
		if ( steamId <= 0 ) return null;
		if ( _accounts.TryGetValue( steamId, out var known ) ) return known;
		var account = _store.Load( steamId );
		if ( account == null ) return null;
		_accounts[steamId] = account;
		// Lue sur le disque, une opération « en cours » a forcément été coupée par un arrêt du serveur.
		var cut = account.History.Where( x => x.Status == "pending" ).ToList();
		foreach ( var entry in cut ) Close( account, entry, "A_VERIFIER", null );
		return account;
	}

	/// <summary>Le joueur est parti : chaque changement est déjà sur le disque.</summary>
	public void Forget( long steamId )
	{
		_savings.Remove( steamId );
		if ( !_busy.Contains( steamId ) ) _accounts.Remove( steamId );
	}

	// --- Historique

	UbEntry Open( UbAccount account, string kind, int amount, string other )
	{
		var entry = new UbEntry { Id = Guid.NewGuid().ToString( "N" ), Date = Now(), Kind = kind, Amount = amount, Other = other };
		account.History.Add( entry );
		if ( _store.Save( account ) )
		{
			Trim( account );
			return entry;
		}
		account.History.Remove( entry );
		return null;
	}

	// Les opérations à vérifier ne sont jamais effacées.
	void Trim( UbAccount account )
	{
		for ( int i = 0; account.History.Count > Settings.HistorySize && i < account.History.Count; )
		{
			var status = account.History[i].Status;
			if ( status == "A_VERIFIER" || status == "pending" ) i++;
			else account.History.RemoveAt( i );
		}
	}

	UbReply Close( UbAccount account, UbEntry entry, string status, UbReply reply )
	{
		entry.Status = status;
		if ( status == "A_VERIFIER" ) Log.Warning( $"[Union Bank] À VÉRIFIER : {entry.Kind} de {entry.Amount} $ pour {account.SteamId} (réf. {entry.Id})." );
		_store.Save( account );
		Journal.Add( entry, Game.NameOf( account.SteamId ), account.SteamId );
		return reply;
	}

	public static UbReply Doubt() => new UbReply { Unsure = true, Message = "Opération incertaine : prévenez un administrateur." };
	static string Money( long amount ) => UbText.Money( amount );

	/// <summary>Contrôles communs. null si tout va bien.</summary>
	UbReply Refuse( long steamId, int amount, bool card ) => RefuseAbove( steamId, amount, card, Settings.MaxTransaction );

	UbReply RefuseAbove( long steamId, int amount, bool card, int maximum )
	{
		if ( amount <= 0 || amount > maximum ) return UbReply.No( $"Montant invalide (maximum {Money( maximum )})." );
		if ( _busy.Contains( steamId ) ) return UbReply.No( "Une opération est déjà en cours." );
		if ( !Game.EconomyOpen() ) return UbReply.No( "L'économie est fermée pour le moment." );
		if ( !Game.Connected( steamId ) ) return UbReply.No( "Joueur déconnecté." );
		var account = Account( steamId );
		if ( account == null ) return UbReply.No( "Compte illisible : prévenez un administrateur." );
		if ( !Purse.Ready( steamId ) ) return UbReply.No( "Inventaire pas encore chargé. Réessayez dans un instant." );
		Purse.Convert( account, _store );
		if ( card && !Purse.HasCard( account ) ) return UbReply.No( "Carte bancaire requise." );
		if ( card && account.CardBlocked ) return UbReply.No( "Carte bloquée : adressez-vous à la banque." );
		return null;
	}

	/// <summary>Une seule opération à la fois par joueur. Le verrou est rendu même si l'opération échoue.</summary>
	async Task<UbReply> Locked( long steamId, Func<Task<UbReply>> operation )
	{
		_busy.Add( steamId );
		Task<UbReply> task = null;
		try { task = operation(); }
		catch ( Exception e ) { Log.Error( $"[Union Bank] Opération interrompue : {e.Message}" ); }
		bool finished = false;
		if ( task != null ) finished = await UbTasks.Finish( task );
		_busy.Remove( steamId );
		if ( !finished ) return Doubt();
		return await task;
	}

	// --- Distributeur

	/// <summary>Une carte perdue se refait au prix de la carte normale, en gardant son niveau.</summary>
	public int PriceFor( UbAccount account, int tier ) =>
		account != null && tier > 0 && tier <= account.CardTier ? Settings.CardPrice : UbCards.Price( Settings, tier );

	/// <summary>Achète une carte, passe à un niveau supérieur, ou refait une carte perdue. Payé avec le compte bancaire.</summary>
	public async Task<UbReply> BuyCard( long steamId, int tier )
	{
		if ( tier < 0 || tier >= UbCards.Count ) return UbReply.No( "Carte inconnue." );
		var refusal = Refuse( steamId, 1, false );
		if ( refusal != null ) return refusal;
		var account = Account( steamId );
		if ( account.CardBlocked ) return UbReply.No( "Carte bloquée : voyez un administrateur." );
		bool owned = Purse.HasCard( account );
		if ( owned && tier == account.CardTier ) return UbReply.Yes( "Vous avez déjà cette carte." );
		if ( owned && tier < account.CardTier ) return UbReply.No( $"Vous avez déjà mieux : carte {UbCards.Name( account.CardTier )}." );
		int price = PriceFor( account, tier );
		int level = Math.Max( tier, account.CardTier );
		if ( Game.Bank( steamId ) < price ) return UbReply.No( $"Solde bancaire insuffisant : {Money( price )}." );
		var done = UbReply.Yes( $"Carte {UbCards.Name( level )} obtenue." );
		return await Locked( steamId, async () =>
		{
			if ( price == 0 ) return GrantCard( account, level ) ? done : UbReply.No( "Carte impossible à remettre." );
			var entry = Open( account, "card", price, UbCards.Name( level ) );
			if ( entry == null ) return UbReply.No( "Banque indisponible." );
			int paid = await UbTasks.Try( () => Game.Charge( steamId, price, $"Union Bank : carte {UbCards.Name( level )}", true ) );
			if ( paid < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( paid == 0 ) return Close( account, entry, "cancelled", UbReply.No( "Paiement refusé." ) );
			if ( GrantCard( account, level ) ) return Close( account, entry, "done", done );
			return await Refund( account, entry, price, true );
		} );
	}

	/// <summary>Le niveau est au compte ; l'objet, s'il y a un inventaire, n'est donné qu'une fois.</summary>
	bool GrantCard( UbAccount account, int tier )
	{
		int before = account.CardTier;
		bool added = !Purse.HasCard( account );
		if ( added && !Purse.SetCard( account, true ) ) return false;
		account.CardTier = tier;
		if ( _store.Save( account ) ) return true;
		account.CardTier = before;
		if ( added ) Purse.SetCard( account, false );
		return false;
	}

	/// <summary>Liquide vers compte. La taxe du gouvernement est retenue sur le montant crédité.</summary>
	public async Task<UbReply> Deposit( long steamId, int amount )
	{
		var refusal = RefuseAbove( steamId, amount, true, int.MaxValue );
		if ( refusal != null ) return refusal;
		var account = Account( steamId );
		int limit = UbCards.Limit( Settings, account.CardTier );
		if ( amount > limit ) return UbReply.No( $"Carte {UbCards.Name( account.CardTier )} : dépôt maximum {Money( limit )}." );
		if ( Settings.LimitIsBalance && Game.Bank( steamId ) + amount > limit ) return UbReply.No( $"Carte {UbCards.Name( account.CardTier )} : le compte est limité à {Money( limit )}." );
		if ( Purse.Cash( steamId ) < amount ) return UbReply.No( "Pas assez d'argent liquide." );
		int tax = Settings.ApplyGovernmentTax ? Math.Clamp( Game.TaxOn( steamId, amount ), 0, amount - 1 ) : 0;
		return await Locked( steamId, async () =>
		{
			var entry = Open( account, "deposit", amount, "" );
			if ( entry == null ) return UbReply.No( "Banque indisponible." );
			int taken = await UbTasks.Try( () => Purse.TakeCash( steamId, amount, "Union Bank : dépôt" ) );
			if ( taken < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( taken == 0 ) return Close( account, entry, "cancelled", UbReply.No( "Dépôt refusé." ) );

			// Issue inconnue : la banque a peut-être encaissé, on ne rend pas le liquide.
			int credited = await UbTasks.Try( () => Game.Credit( steamId, amount - tax, "Union Bank : dépôt", true ) );
			if ( credited < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( credited == 0 ) return await Refund( account, entry, amount, false );
			if ( tax > 0 ) Game.CollectTax( tax );
			return Close( account, entry, "done", UbReply.Yes( tax > 0 ? $"{Money( amount )} déposés, dont {Money( tax )} de taxe." : $"{Money( amount )} déposés." ) );
		} );
	}

	/// <summary>Compte vers liquide.</summary>
	public async Task<UbReply> Withdraw( long steamId, int amount )
	{
		var refusal = Refuse( steamId, amount, true );
		if ( refusal != null ) return refusal;
		if ( Game.Bank( steamId ) < amount ) return UbReply.No( "Solde bancaire insuffisant." );
		if ( !Purse.CanReceiveCash( steamId, amount ) ) return UbReply.No( "Pas assez de place pour cet argent." );
		var account = Account( steamId );
		return await Locked( steamId, async () =>
		{
			var entry = Open( account, "withdraw", amount, "" );
			if ( entry == null ) return UbReply.No( "Banque indisponible." );
			int debited = await UbTasks.Try( () => Game.Charge( steamId, amount, "Union Bank : retrait", true ) );
			if ( debited < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( debited == 0 ) return Close( account, entry, "cancelled", UbReply.No( "Retrait refusé." ) );

			int given = await UbTasks.Try( () => Purse.GiveCash( steamId, amount, "Union Bank : retrait" ) );
			if ( given < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( given == 1 ) return Close( account, entry, "done", UbReply.Yes( $"{Money( amount )} retirés." ) );
			return await Refund( account, entry, amount, true );
		} );
	}

	async Task<UbReply> Refund( UbAccount account, UbEntry entry, int amount, bool bank )
	{
		int refunded = bank
			? await UbTasks.Try( () => Game.Credit( account.SteamId, amount, "Union Bank : remboursement", true ) )
			: await UbTasks.Try( () => Purse.GiveCash( account.SteamId, amount, "Union Bank : remboursement" ) );
		return refunded == 1
			? Close( account, entry, "refunded", UbReply.No( "Opération annulée, argent remboursé." ) )
			: Close( account, entry, "A_VERIFIER", Doubt() );
	}

	// --- Virement

	/// <summary>Joueur connecté désigné par son SteamID ou son nom exact. 0 si introuvable ou si le nom est porté par plusieurs joueurs.</summary>
	public long FindRecipient( string target )
	{
		target = target == null ? "" : target.Trim();
		if ( target.Length == 0 || target.Length > 64 ) return 0;
		var players = Game.Players();
		if ( long.TryParse( target, out var id ) && players.Contains( id ) ) return id;
		var named = players.Where( x => string.Equals( Game.NameOf( x ), target, StringComparison.OrdinalIgnoreCase ) ).ToList();
		return named.Count == 1 ? named[0] : 0;
	}

	public async Task<UbReply> Transfer( long steamId, string target, int amount )
	{
		var refusal = Refuse( steamId, amount, true );
		if ( refusal != null ) return refusal;
		long to = FindRecipient( target );
		if ( to == 0 ) return UbReply.No( "Destinataire introuvable (SteamID ou nom exact)." );
		if ( to == steamId ) return UbReply.No( "Impossible de vous virer de l'argent." );
		return await Wire( steamId, to, amount, false );
	}

	/// <summary>Un client paie un vendeur avec sa carte, depuis un terminal.</summary>
	public async Task<UbReply> Pay( long steamId, long seller, int amount )
	{
		var refusal = Refuse( steamId, amount, true );
		if ( refusal != null ) return refusal;
		if ( seller == steamId ) return UbReply.No( "Vous ne pouvez pas vous payer vous-même." );
		if ( !Game.Connected( seller ) ) return UbReply.No( "Le vendeur est parti." );
		return await Wire( steamId, seller, amount, true );
	}

	/// <summary>Motif de refus si ce compte ne peut pas recevoir ce montant, sinon null.</summary>
	public string RoomRefusal( long steamId, int amount )
	{
		if ( !Settings.LimitIsBalance ) return null;
		var account = Account( steamId );
		int limit = UbCards.Limit( Settings, account == null ? 0 : account.CardTier );
		return Game.Bank( steamId ) + amount > limit ? $"Le compte de {Game.NameOf( steamId )} est limité à {Money( limit )}." : null;
	}

	/// <summary>De compte à compte. Les contrôles communs sont déjà passés.</summary>
	async Task<UbReply> Wire( long steamId, long to, int amount, bool sale )
	{
		if ( Game.Bank( steamId ) < amount ) return UbReply.No( "Solde bancaire insuffisant." );
		var full = RoomRefusal( to, amount );
		if ( full != null ) return UbReply.No( full );
		var account = Account( steamId );
		var name = Game.NameOf( to );
		var from = Game.NameOf( steamId );
		var what = sale ? "paiement" : "virement";
		return await Locked( steamId, async () =>
		{
			var entry = Open( account, sale ? "payment" : "transfer", amount, name );
			if ( entry == null ) return UbReply.No( "Banque indisponible." );
			int debited = await UbTasks.Try( () => Game.Charge( steamId, amount, $"Union Bank : {what} vers {to}", true ) );
			if ( debited < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( debited == 0 ) return Close( account, entry, "cancelled", UbReply.No( sale ? "Paiement refusé." : "Virement refusé." ) );

			int credited = await UbTasks.Try( () => Game.Credit( to, amount, $"Union Bank : {what} de {steamId}", true ) );
			if ( credited < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( credited == 0 ) return await Refund( account, entry, amount, true );

			Record( to, sale ? "sale" : "received", amount, from );
			Game.Notify( to, $"Union Bank : {Money( amount )} reçus de {from}.", true );
			return Close( account, entry, "done", UbReply.Yes( sale ? $"{Money( amount )} payés à {name}." : $"{Money( amount )} envoyés à {name}." ) );
		} );
	}

	// --- Intérêts

	/// <summary>
	/// À appeler régulièrement. Chaque joueur connecté avec une carte touche un pourcentage de son plus petit solde
	/// de la période : déposer juste avant le versement ne rapporte rien. Se déconnecter remet la période à zéro.
	/// </summary>
	public async Task Interest( long now )
	{
		if ( !Settings.InterestEnabled || !Game.EconomyOpen() ) return;
		// Breen refuse await dans un foreach.
		var players = Game.Players().ToList();
		for ( int i = 0; i < players.Count; i++ )
		{
			Task task = Save( players[i], now );
			await UbTasks.Finish( task );
		}
	}

	async Task Save( long steamId, long now )
	{
		var account = Account( steamId );
		if ( account == null || !Purse.Ready( steamId ) ) return;
		double rate = UbCards.Rate( Settings, account.CardTier );
		if ( rate <= 0 || account.CardBlocked || !Purse.HasCard( account ) )
		{
			_savings.Remove( steamId );
			return;
		}
		long balance = Game.Bank( steamId );
		if ( !_savings.TryGetValue( steamId, out var saving ) )
		{
			_savings[steamId] = new UbSaving { Since = now, Lowest = balance };
			return;
		}
		saving.Lowest = Math.Min( saving.Lowest, balance );
		if ( now - saving.Since < Settings.InterestMinutes * 60L || _busy.Contains( steamId ) ) return;
		long gain = Math.Min( (long)Math.Floor( saving.Lowest * rate / 100.0 ), Settings.InterestMaximum );
		if ( Settings.LimitIsBalance ) gain = Math.Min( gain, UbCards.Limit( Settings, account.CardTier ) - balance );
		saving.Since = now;
		saving.Lowest = balance;
		if ( gain <= 0 ) return;
		int amount = (int)gain;
		await Locked( steamId, async () =>
		{
			var entry = Open( account, "interest", amount, "" );
			if ( entry == null ) return UbReply.No( "Banque indisponible." );
			int paid = await UbTasks.Try( () => Game.Credit( steamId, amount, "Union Bank : intérêts", true ) );
			if ( paid < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( paid == 0 ) return Close( account, entry, "cancelled", UbReply.No( "Intérêts refusés." ) );
			Game.Notify( steamId, $"Union Bank : {Money( amount )} d'intérêts.", true );
			return Close( account, entry, "done", UbReply.Yes( "Intérêts versés." ) );
		} );
	}

	/// <summary>Un administrateur a vérifié une opération. Aucun argent ne bouge : il la sort seulement des alertes.</summary>
	public UbReply Settle( long admin, string entryId )
	{
		if ( !Game.IsAdmin( admin ) ) return UbReply.No( "Accès refusé." );
		var line = Journal.Unsettled( entryId );
		if ( line == null ) return UbReply.No( "Opération introuvable, ou déjà réglée." );
		long owner = UbJournal.OwnerOf( line );
		var account = Account( owner );
		if ( account == null ) return UbReply.No( "Compte illisible : opération laissée à vérifier." );
		var entry = account.History.FirstOrDefault( x => x.Id == entryId );
		if ( entry != null )
		{
			entry.Status = "settled";
			if ( !_store.Save( account ) )
			{
				entry.Status = "A_VERIFIER";
				return UbReply.No( "Enregistrement impossible." );
			}
		}
		if ( !Game.Connected( owner ) ) Forget( owner );
		Journal.Settle( line );
		Book.Change( () => UbBook.Note( Book.Data.Admin, UbBook.Entry( "settle", line.Amount, line.Who, Signature( admin ) ) ) );
		return UbReply.Yes( "Opération marquée comme réglée." );
	}

	void Record( long steamId, string kind, int amount, string other )
	{
		var account = Account( steamId );
		if ( account == null ) return;
		var entry = Open( account, kind, amount, other );
		if ( entry != null ) Close( account, entry, "done", null );
	}

	// --- Argent sale

	/// <summary>
	/// Dépose de l'argent sale chez un blanchisseur, ou récupère l'argent propre quand il est prêt (montant ignoré).
	/// L'argent propre sort de la réserve dès le dépôt : il ne peut pas être promis à deux joueurs.
	/// </summary>
	public async Task<UbReply> Launder( long steamId, string dealerId, int amount, long now )
	{
		var refusal = Refuse( steamId, 1, false );
		if ( refusal != null ) return refusal;
		if ( Game.IsPolice( steamId ) ) return UbReply.No( "Je ne parle pas à la police." );
		var account = Account( steamId );
		var dealer = Book.FindLaunderer( dealerId );
		if ( dealer == null ) return UbReply.No( "Blanchisseur indisponible." );
		if ( account.LaunderPayout > 0 )
		{
			// Si le blanchisseur a disparu, n'importe quel autre rend l'argent : il est déjà sorti de la réserve.
			var holder = Book.Find( account.LaunderAt );
			if ( holder != null && holder.Id != dealerId ) return UbReply.No( $"Votre argent vous attend chez {holder.Name}." );
			return await Collect( account, now );
		}
		if ( !Settings.LaunderingEnabled || !dealer.Open ) return UbReply.No( "Je ne prends rien en ce moment." );
		if ( now < account.LaunderNextAt ) return UbReply.No( $"Revenez dans {Duration( account.LaunderNextAt - now )}." );
		if ( amount < dealer.Minimum || amount > dealer.Maximum ) return UbReply.No( $"Je prends entre {Money( dealer.Minimum )} et {Money( dealer.Maximum )}." );
		if ( Purse.Dirty( account ) < amount ) return UbReply.No( "Vous n'avez pas autant d'argent sale." );
		int payout = PayoutOf( dealer, amount );
		if ( payout <= 0 ) return UbReply.No( "Montant trop faible." );
		if ( dealer.Reserve < payout ) return UbReply.No( "Je n'ai pas assez d'argent propre pour ça." );
		int delay = dealer.DelaySeconds;
		return await Locked( steamId, async () =>
		{
			if ( !Book.Change( () => Reserve( dealerId, -payout, payout ) ) ) return UbReply.No( "Blanchiment impossible pour le moment." );
			// Une erreur ici laisse la réserve diminuée : de l'argent peut manquer, jamais apparaître.
			if ( !Purse.ChangeDirty( account, -amount ) )
			{
				Book.Change( () => Reserve( dealerId, payout, -payout ) );
				return UbReply.No( "Blanchiment impossible pour le moment." );
			}
			account.LaunderPayout = payout;
			account.LaunderReadyAt = now + delay;
			account.LaunderAt = dealerId;
			if ( !_store.Save( account ) )
			{
				account.LaunderPayout = 0;
				account.LaunderReadyAt = 0;
				account.LaunderAt = null;
				Purse.ChangeDirty( account, amount );
				Book.Change( () => Reserve( dealerId, payout, -payout ) );
				return UbReply.No( "Blanchiment impossible pour le moment." );
			}
			var name = Signature( steamId );
			Book.Change( () =>
			{
				var found = Book.Find( dealerId );
				found.DirtyIn += amount;
				UbBook.Note( found.Log, UbBook.Entry( "dirty", amount, "", name ) );
			} );
			return UbReply.Yes( $"{Money( amount )} sales déposés. {Money( payout )} à récupérer dans {Duration( delay )}." );
		} );
	}

	public static int PayoutOf( UbDealer dealer, int amount ) => (int)((long)amount * (100 - dealer.FeePercent) / 100);

	void Reserve( string dealerId, int reserve, int owed )
	{
		var dealer = Book.Find( dealerId );
		dealer.Reserve += reserve;
		dealer.Owed = Math.Max( 0, dealer.Owed + owed );
	}

	async Task<UbReply> Collect( UbAccount account, long now )
	{
		if ( now < account.LaunderReadyAt ) return UbReply.No( $"Pas encore prêt : {Duration( account.LaunderReadyAt - now )}." );
		int payout = account.LaunderPayout;
		long readyAt = account.LaunderReadyAt;
		var at = account.LaunderAt;
		var dealer = Book.Find( at );
		if ( !Purse.CanReceiveCash( account.SteamId, payout ) ) return UbReply.No( "Pas assez de place pour cet argent." );
		return await Locked( account.SteamId, async () =>
		{
			// Fermé avant de payer : un arrêt brutal ne peut pas payer deux fois.
			account.LaunderPayout = 0;
			account.LaunderReadyAt = 0;
			account.LaunderAt = null;
			account.LaunderNextAt = now + (dealer == null ? 0 : dealer.CooldownSeconds);
			var entry = Open( account, "launder", payout, dealer == null ? "" : dealer.Name );
			if ( entry == null )
			{
				Restore( account, payout, readyAt, at );
				return UbReply.No( "Blanchiment impossible pour le moment." );
			}
			int paid = await UbTasks.Try( () => Purse.GiveCash( account.SteamId, payout, "Union Bank : blanchiment" ) );
			if ( paid < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( paid == 0 )
			{
				Restore( account, payout, readyAt, at );
				return Close( account, entry, "cancelled", UbReply.No( "Paiement refusé, réessayez." ) );
			}
			if ( Book.Find( at ) != null )
			{
				var name = Signature( account.SteamId );
				Book.Change( () =>
				{
					var found = Book.Find( at );
					found.Owed = Math.Max( 0, found.Owed - payout );
					found.CleanOut += payout;
					UbBook.Note( found.Log, UbBook.Entry( "clean", payout, "", name ) );
				} );
			}
			return Close( account, entry, "done", UbReply.Yes( $"{Money( payout )} propres récupérés." ) );
		} );
	}

	static void Restore( UbAccount account, int payout, long readyAt, string at )
	{
		account.LaunderPayout = payout;
		account.LaunderReadyAt = readyAt;
		account.LaunderAt = at;
		account.LaunderNextAt = 0;
	}

	/// <summary>Nom et SteamID : le nom seul peut changer.</summary>
	public string Signature( long steamId ) => $"{Game.NameOf( steamId )} ({steamId})";

	/// <summary>Un administrateur remet ses propres billets au blanchisseur. Rien n'est créé.</summary>
	public async Task<UbReply> Fund( long steamId, string dealerId, int amount )
	{
		if ( !Game.IsAdmin( steamId ) ) return UbReply.No( "Accès refusé." );
		var refusal = Refuse( steamId, amount, false );
		if ( refusal != null ) return refusal;
		var dealer = Book.FindLaunderer( dealerId );
		if ( dealer == null ) return UbReply.No( "Blanchisseur indisponible." );
		if ( (long)dealer.Reserve + amount > dealer.Capacity ) return UbReply.No( $"Réserve trop petite : il reste {Money( Math.Max( 0, dealer.Capacity - dealer.Reserve ) )} de place." );
		if ( Purse.Cash( steamId ) < amount ) return UbReply.No( "Pas assez d'argent liquide." );
		var account = Account( steamId );
		var name = Signature( steamId );
		return await Locked( steamId, async () =>
		{
			var entry = Open( account, "fund", amount, dealer.Name );
			if ( entry == null ) return UbReply.No( "Banque indisponible." );
			int taken = await UbTasks.Try( () => Purse.TakeCash( steamId, amount, "Union Bank : réserve de blanchisseur" ) );
			if ( taken < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( taken == 0 ) return Close( account, entry, "cancelled", UbReply.No( "Remise refusée." ) );
			// Relu après l'attente : un autre administrateur a pu remplir ou supprimer entre-temps.
			bool stored = false;
			var found = Book.Find( dealerId );
			if ( found != null && (long)found.Reserve + amount <= found.Capacity ) stored = Book.Change( () =>
			{
				var target = Book.Find( dealerId );
				target.Reserve += amount;
				UbBook.Note( target.Log, UbBook.Entry( "fund", amount, "", name ) );
				UbBook.Note( Book.Data.Admin, UbBook.Entry( "fund", amount, target.Name, name ) );
			} );
			if ( !stored ) return await Refund( account, entry, amount, false );
			return Close( account, entry, "done", UbReply.Yes( $"{Money( amount )} remis à {found.Name}." ) );
		} );
	}

	/// <summary>Un administrateur reprend des billets de la réserve.</summary>
	public async Task<UbReply> TakeBack( long steamId, string dealerId, int amount )
	{
		if ( !Game.IsAdmin( steamId ) ) return UbReply.No( "Accès refusé." );
		var refusal = Refuse( steamId, amount, false );
		if ( refusal != null ) return refusal;
		var dealer = Book.FindLaunderer( dealerId );
		if ( dealer == null ) return UbReply.No( "Blanchisseur indisponible." );
		if ( dealer.Reserve < amount ) return UbReply.No( "La réserve ne contient pas autant." );
		if ( !Purse.CanReceiveCash( steamId, amount ) ) return UbReply.No( "Pas assez de place pour cet argent." );
		var account = Account( steamId );
		var name = Signature( steamId );
		return await Locked( steamId, async () =>
		{
			var entry = Open( account, "takeback", amount, dealer.Name );
			if ( entry == null ) return UbReply.No( "Banque indisponible." );
			bool removed = Book.Change( () =>
			{
				var target = Book.Find( dealerId );
				target.Reserve -= amount;
				UbBook.Note( target.Log, UbBook.Entry( "takeback", amount, "", name ) );
				UbBook.Note( Book.Data.Admin, UbBook.Entry( "takeback", amount, target.Name, name ) );
			} );
			if ( !removed ) return Close( account, entry, "cancelled", UbReply.No( "Banque indisponible." ) );
			int given = await UbTasks.Try( () => Purse.GiveCash( steamId, amount, "Union Bank : réserve de blanchisseur" ) );
			if ( given < 0 ) return Close( account, entry, "A_VERIFIER", Doubt() );
			if ( given == 1 ) return Close( account, entry, "done", UbReply.Yes( $"{Money( amount )} repris." ) );
			if ( Book.Find( dealerId ) == null || !Book.Change( () => Book.Find( dealerId ).Reserve += amount ) ) return Close( account, entry, "A_VERIFIER", Doubt() );
			return Close( account, entry, "refunded", UbReply.No( "Opération annulée." ) );
		} );
	}

	public bool BlockCard( long admin, long target, bool blocked )
	{
		var account = Account( target );
		if ( account == null ) return false;
		bool before = account.CardBlocked;
		account.CardBlocked = blocked;
		if ( !_store.Save( account ) )
		{
			account.CardBlocked = before;
			return false;
		}
		Book.Change( () => UbBook.Note( Book.Data.Admin, UbBook.Entry( blocked ? "block" : "unblock", 0, Signature( target ), Signature( admin ) ) ) );
		return true;
	}

	public static string Duration( long seconds ) => seconds >= 60 ? $"{(seconds + 59) / 60} min" : $"{Math.Max( 0, seconds )} s";

	// --- Braquage

	/// <summary>Motif de refus, ou null si ce joueur peut braquer maintenant.</summary>
	public string RobberyRefusal( long steamId ) => RobberyRefusal( steamId, UbHeistRules.Vault( Settings ) );

	public string RobberyRefusal( long steamId, UbHeistRules rules )
	{
		if ( !rules.Enabled ) return "Les braquages sont désactivés.";
		if ( !Game.EconomyOpen() ) return "L'économie est fermée pour le moment.";
		if ( !Game.CanAct( steamId ) ) return "Impossible pour le moment.";
		if ( Game.IsPolice( steamId ) || Game.IsGovernment( steamId ) ) return "Votre métier ne permet pas de braquer une banque.";
		int police = Game.PoliceCount();
		if ( police < rules.Police ) return $"Pas assez de policiers ({police}/{rules.Police}).";
		if ( Account( steamId ) == null ) return "Compte illisible : prévenez un administrateur.";
		if ( !Purse.Ready( steamId ) ) return "Inventaire pas encore chargé. Réessayez dans un instant.";
		return Purse.CanReceiveDirty( steamId, rules.Maximum ) ? null : "Faites de la place dans votre inventaire avant de braquer.";
	}

	public UbReply PayRobber( long steamId, int reward ) => PayRobber( steamId, reward, "Union Bank" );

	public UbReply PayRobber( long steamId, int reward, string place )
	{
		var account = Account( steamId );
		if ( account == null || reward <= 0 || !Game.EconomyOpen() || !Purse.Ready( steamId ) ) return UbReply.No( "Braquage échoué : impossible d'emporter le butin." );
		bool taken = false;
		try { taken = Purse.ChangeDirty( account, reward ); }
		catch ( Exception e )
		{
			// Le butin est peut-être déjà dans l'inventaire : on ne recommence pas.
			Log.Error( $"[Union Bank] Butin interrompu : {e.Message}" );
			var doubt = Open( account, "robbery", reward, place );
			return doubt == null ? Doubt() : Close( account, doubt, "A_VERIFIER", Doubt() );
		}
		if ( !taken ) return UbReply.No( "Braquage échoué : impossible d'emporter le butin." );
		var entry = new UbEntry { Id = Guid.NewGuid().ToString( "N" ), Date = Now(), Kind = "robbery", Amount = reward, Other = place, Status = "done" };
		account.History.Add( entry );
		Trim( account );
		if ( _store.Save( account ) )
		{
			Journal.Add( entry, Game.NameOf( steamId ), steamId );
			return UbReply.Yes( $"Braquage réussi : {Money( reward )} d'argent sale." );
		}
		account.History.Remove( entry );
		Purse.ChangeDirty( account, -reward );
		return UbReply.No( "Braquage échoué : impossible d'emporter le butin." );
	}

	// --- Affichage

	public UbView View( long steamId, UbReply reply )
	{
		var view = new UbView { CardPrice = PriceFor( Account( steamId ), 0 ), Bank = Game.Bank( steamId ), Cash = Purse.Cash( steamId ) };
		if ( reply != null )
		{
			view.Message = reply.Message;
			view.Success = reply.Ok;
		}
		var account = Account( steamId );
		if ( account == null ) return view;
		view.Name = Game.NameOf( steamId );
		view.Digits = (steamId % 10000).ToString( "0000" );
		view.Blocked = account.CardBlocked;
		view.Tier = account.CardTier;
		view.DepositLimit = UbCards.Limit( Settings, account.CardTier );
		view.Interest = UbCards.Rate( Settings, account.CardTier );
		view.InterestMinutes = Settings.InterestMinutes;
		view.Ready = Purse.Ready( steamId );
		if ( view.Ready && !_busy.Contains( steamId ) ) Purse.Convert( account, _store );
		view.HasCard = Purse.HasCard( account );
		view.Dirty = Purse.Dirty( account );
		foreach ( var other in Game.Players() )
			if ( other != steamId && view.Players.Count < 64 ) view.Players.Add( new UbContact { Id = other.ToString(), Name = Game.NameOf( other ) } );
		for ( int i = account.History.Count - 1; i >= 0 && view.History.Count < 24; i-- ) view.History.Add( account.History[i] );
		return view;
	}
}
