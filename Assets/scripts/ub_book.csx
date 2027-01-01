using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

// Blanchisseurs, journal de la banque et données de la console.

/// <summary>Un blanchisseur. Le déplacer ne change que sa position.</summary>
public class UbDealer
{
	public string Id { get; set; }
	public string Name { get; set; }
	/// <summary>true : conseiller qui vend les cartes. false : blanchisseur.</summary>
	public bool Seller { get; set; }
	public string Map { get; set; }
	public float X { get; set; }
	public float Y { get; set; }
	public float Z { get; set; }
	public float Yaw { get; set; }
	/// <summary>Tenue, de 0 à UbLooks.Count - 1.</summary>
	public int Look { get; set; }
	public bool Open { get; set; } = true;
	public int Reserve { get; set; }
	public int Capacity { get; set; }
	public int FeePercent { get; set; }
	public int Minimum { get; set; }
	public int Maximum { get; set; }
	public int DelaySeconds { get; set; }
	public int CooldownSeconds { get; set; }
	/// <summary>Argent propre déjà sorti de la réserve, que des joueurs doivent encore venir chercher.</summary>
	public int Owed { get; set; }
	public long DirtyIn { get; set; }
	public long CleanOut { get; set; }
	public List<UbEntry> Log { get; set; } = new List<UbEntry>();
}

public class UbBookData
{
	public int Version { get; set; } = 1;
	public List<UbDealer> Dealers { get; set; } = new List<UbDealer>();
	public List<UbEntry> Admin { get; set; } = new List<UbEntry>();
	/// <summary>Distributeurs mis hors service, désignés par leur carte et leur position.</summary>
	public List<string> ClosedAtms { get; set; } = new List<string>();
	/// <summary>Attentes après un braquage. Gardées ici pour survivre à un redémarrage.</summary>
	public List<UbWait> Waits { get; set; } = new List<UbWait>();
}

public class UbWait
{
	public string Key { get; set; }
	/// <summary>Date Unix.</summary>
	public long Until { get; set; }
}

/// <summary>Registre des blanchisseurs, sur le serveur. Chaque changement est enregistré tout de suite, ou annulé.</summary>
public class UbBook
{
	const int LogSize = 200;
	const int DealerLimit = 32;
	readonly UbStore _store;
	/// <summary>null si le fichier existe mais ne peut pas être lu : tout est refusé, rien n'est écrasé.</summary>
	public UbBookData Data;

	public UbBook( UbStore store )
	{
		_store = store;
		try
		{
			if ( !store.Exists( UbStore.Dealers ) ) Data = new UbBookData();
			else
			{
				var text = store.Read( UbStore.Dealers );
				var data = text == null ? null : Json.Deserialize<UbBookData>( text );
				if ( data != null && data.Version == 1 && data.Dealers != null && data.Admin != null && data.ClosedAtms != null && data.Waits != null && data.Dealers.All( x => x.Reserve >= 0 && x.Log != null ) ) Data = data;
			}
		}
		catch ( Exception e ) { Log.Error( $"[Union Bank] Blanchisseurs : {e.Message}" ); }
		if ( Data == null ) Log.Error( "[Union Bank] Fichier des blanchisseurs illisible. Il n'est pas écrasé." );
	}

	public UbDealer Find( string id ) => Data == null || string.IsNullOrEmpty( id ) ? null : Data.Dealers.FirstOrDefault( x => x.Id == id );

	/// <summary>Seulement un blanchisseur : un conseiller ne touche jamais à l'argent sale.</summary>
	public UbDealer FindLaunderer( string id )
	{
		var dealer = Find( id );
		return dealer == null || dealer.Seller ? null : dealer;
	}

	public bool HasSeller( string map ) => Data != null && Data.Dealers.Any( x => x.Seller && x.Open && x.Map == map );

	/// <summary>Applique et enregistre, ou ne change rien. Les blanchisseurs doivent être retrouvés par Find après un échec.</summary>
	public bool Change( Action change )
	{
		if ( Data == null ) return false;
		var before = Json.Serialize( Data );
		try
		{
			change();
			if ( _store.Write( UbStore.Dealers, Json.Serialize( Data ) ) ) return true;
		}
		catch ( Exception e ) { Log.Error( $"[Union Bank] Blanchisseurs : {e.Message}" ); }
		Data = Json.Deserialize<UbBookData>( before );
		return false;
	}

	public static UbEntry Entry( string kind, int amount, string other, string who ) =>
		new UbEntry { Id = Guid.NewGuid().ToString( "N" ), Date = UbBank.Now(), Kind = kind, Amount = amount, Other = other, Who = who, Status = "done" };

	public static void Note( List<UbEntry> log, UbEntry entry )
	{
		log.Add( entry );
		if ( log.Count > LogSize ) log.RemoveRange( 0, log.Count - LogSize );
	}

	public UbReply Create( UbSettings settings, bool seller, string map, Vector3 position, float yaw, string who )
	{
		if ( Data == null ) return UbReply.No( "Fichier des blanchisseurs illisible." );
		if ( Data.Dealers.Count >= DealerLimit ) return UbReply.No( $"Maximum {DealerLimit} personnages." );
		var dealer = new UbDealer
		{
			Id = Guid.NewGuid().ToString( "N" ), Name = seller ? "Conseiller Union Bank" : $"Contact {Data.Dealers.Count + 1}", Seller = seller, Map = map, X = position.x, Y = position.y, Z = position.z, Yaw = yaw,
			Look = seller ? 1 : Data.Dealers.Count( x => !x.Seller ) % UbLooks.Count, Capacity = settings.LaunderCapacity, FeePercent = settings.LaunderFeePercent, Minimum = settings.LaunderMinimum,
			Maximum = settings.LaunderMaximum, DelaySeconds = settings.LaunderDelaySeconds, CooldownSeconds = settings.LaunderCooldownSeconds
		};
		bool done = Change( () =>
		{
			Data.Dealers.Add( dealer );
			Note( Data.Admin, Entry( "create", 0, dealer.Name, who ) );
		} );
		return done ? UbReply.Yes( seller ? $"{dealer.Name} est en place." : $"{dealer.Name} créé. Sa réserve est vide." ) : UbReply.No( "Enregistrement impossible." );
	}

	public UbReply Move( string id, string map, Vector3 position, float yaw, string who )
	{
		if ( Find( id ) == null ) return UbReply.No( "Blanchisseur introuvable." );
		bool done = Change( () =>
		{
			var dealer = Find( id );
			dealer.Map = map;
			dealer.X = position.x;
			dealer.Y = position.y;
			dealer.Z = position.z;
			dealer.Yaw = yaw;
			Note( Data.Admin, Entry( "move", 0, dealer.Name, who ) );
		} );
		return done ? UbReply.Yes( "Personnage déplacé." ) : UbReply.No( "Enregistrement impossible." );
	}

	/// <summary>Ne prend que les réglages de « wanted ». Réserve, totaux, position et journal ne viennent jamais du joueur.</summary>
	public UbReply Edit( string id, UbDealer wanted, string who )
	{
		var current = Find( id );
		if ( current == null || wanted == null ) return UbReply.No( "Blanchisseur introuvable." );
		var name = wanted.Name == null ? "" : wanted.Name.Trim();
		if ( name.Length < 1 || name.Length > 32 ) return UbReply.No( "Le nom doit faire entre 1 et 32 caractères." );
		if ( current.Seller )
		{
			// Un conseiller n'a ni réserve ni commission.
			wanted.FeePercent = current.FeePercent;
			wanted.Capacity = current.Capacity;
			wanted.Minimum = current.Minimum;
			wanted.Maximum = current.Maximum;
			wanted.DelaySeconds = current.DelaySeconds;
			wanted.CooldownSeconds = current.CooldownSeconds;
		}
		if ( wanted.FeePercent < 0 || wanted.FeePercent > 99 ) return UbReply.No( "La commission va de 0 à 99 %." );
		if ( wanted.Capacity < current.Reserve ) return UbReply.No( "La réserve maximale est plus petite que la réserve actuelle." );
		if ( wanted.Capacity < 1 || wanted.Capacity > 100000000 ) return UbReply.No( "Réserve maximale invalide." );
		if ( wanted.Minimum < 1 || wanted.Maximum < wanted.Minimum || wanted.Maximum > 100000000 ) return UbReply.No( "Le minimum et le maximum ne vont pas ensemble." );
		if ( wanted.DelaySeconds < 0 || wanted.DelaySeconds > 604800 || wanted.CooldownSeconds < 0 || wanted.CooldownSeconds > 604800 ) return UbReply.No( "Durée invalide." );
		bool done = Change( () =>
		{
			var dealer = Find( id );
			dealer.Name = name;
			dealer.FeePercent = wanted.FeePercent;
			dealer.Capacity = wanted.Capacity;
			dealer.Minimum = wanted.Minimum;
			dealer.Maximum = wanted.Maximum;
			dealer.DelaySeconds = wanted.DelaySeconds;
			dealer.CooldownSeconds = wanted.CooldownSeconds;
			dealer.Look = Math.Clamp( wanted.Look, 0, UbLooks.Count - 1 );
			dealer.Open = wanted.Open;
			Note( Data.Admin, Entry( "edit", 0, dealer.Name, who ) );
		} );
		return done ? UbReply.Yes( "Réglages enregistrés." ) : UbReply.No( "Enregistrement impossible." );
	}

	public UbReply Delete( string id, string who )
	{
		var dealer = Find( id );
		if ( dealer == null ) return UbReply.No( "Blanchisseur introuvable." );
		if ( dealer.Reserve > 0 ) return UbReply.No( $"Reprenez d'abord les {UbText.Money( dealer.Reserve )} de sa réserve." );
		if ( dealer.Owed > 0 ) return UbReply.No( $"Des joueurs doivent encore récupérer {UbText.Money( dealer.Owed )}. Désactivez-le en attendant." );
		bool done = Change( () =>
		{
			Data.Dealers.RemoveAll( x => x.Id == id );
			Note( Data.Admin, Entry( "delete", 0, dealer.Name, who ) );
		} );
		return done ? UbReply.Yes( $"{dealer.Name} supprimé." ) : UbReply.No( "Enregistrement impossible." );
	}

	public static string AtmKey( string map, Vector3 position ) => $"{map}:{MathF.Round( position.x )}:{MathF.Round( position.y )}:{MathF.Round( position.z )}";
	public bool AtmClosed( string key ) => Data != null && Data.ClosedAtms.Contains( key );

	/// <summary>Secondes restantes avant la réouverture, 0 si rien n'est en attente.</summary>
	public int WaitLeft( string key, long now )
	{
		if ( Data == null ) return 0;
		foreach ( var wait in Data.Waits ) if ( wait.Key == key ) return (int)Math.Clamp( wait.Until - now, 0, int.MaxValue );
		return 0;
	}

	/// <summary>Ferme un endroit braqué, et fait patienter tous ceux du même genre.</summary>
	public bool Hold( string key, long until, string group, long groupUntil, long now ) => Change( () =>
	{
		Data.Waits.RemoveAll( x => x.Until <= now || x.Key == key || x.Key == group );
		Data.Waits.Add( new UbWait { Key = key, Until = until } );
		Data.Waits.Add( new UbWait { Key = group, Until = groupUntil } );
	} );

	public UbReply SetAtm( string key, bool closed, string who )
	{
		bool done = Change( () =>
		{
			Data.ClosedAtms.Remove( key );
			if ( closed ) Data.ClosedAtms.Add( key );
			else Data.Waits.RemoveAll( x => x.Key == key );
			Note( Data.Admin, Entry( closed ? "atmoff" : "atmon", 0, key, who ) );
		} );
		return !done ? UbReply.No( "Enregistrement impossible." ) : UbReply.Yes( closed ? "Distributeur mis hors service." : "Distributeur remis en service." );
	}
}

public class UbJournalData
{
	public long Day { get; set; }
	public int Count { get; set; }
	public long Volume { get; set; }
	public List<UbEntry> Entries { get; set; } = new List<UbEntry>();
}

/// <summary>
/// Dernières opérations de toute la banque, pour la console. Pour information : chaque compte garde son propre
/// historique. Écrit toutes les 30 secondes au plus, et non à chaque opération.
/// </summary>
public class UbJournal
{
	const int Size = 400;
	readonly UbStore _store;
	public UbJournalData Data = new UbJournalData();
	bool _changed;

	public UbJournal( UbStore store )
	{
		_store = store;
		try
		{
			var text = store.Read( UbStore.Journal );
			var data = text == null ? null : Json.Deserialize<UbJournalData>( text );
			if ( data != null && data.Entries != null ) Data = data;
		}
		catch ( Exception e ) { Log.Warning( $"[Union Bank] Journal illisible : {e.Message}" ); }
	}

	public void Add( UbEntry entry, string name, long steamId )
	{
		Roll( entry.Date );
		if ( entry.Status == "done" )
		{
			Data.Count++;
			Data.Volume += entry.Amount;
		}
		Data.Entries.Add( new UbEntry { Id = entry.Id, Date = entry.Date, Kind = entry.Kind, Amount = entry.Amount, Other = entry.Other, Status = entry.Status, Who = $"{name} ({steamId})" } );
		// Une opération à vérifier reste jusqu'à ce qu'un administrateur la règle.
		if ( Data.Entries.Count > Size )
		{
			int oldest = Data.Entries.FindIndex( x => x.Status != "A_VERIFIER" );
			Data.Entries.RemoveAt( Math.Max( 0, oldest ) );
		}
		_changed = true;
		if ( entry.Status == "A_VERIFIER" ) Flush();
	}

	/// <summary>Une opération encore à vérifier, ou null.</summary>
	public UbEntry Unsettled( string id ) => Data.Entries.FirstOrDefault( x => x.Id == id && x.Status == "A_VERIFIER" );

	/// <summary>SteamID écrit entre parenthèses à la fin de l'auteur. 0 s'il est illisible.</summary>
	public static long OwnerOf( UbEntry entry )
	{
		var who = entry.Who ?? "";
		int start = who.LastIndexOf( '(' );
		return start >= 0 && long.TryParse( who.Substring( start + 1 ).TrimEnd( ')' ), out var id ) ? id : 0;
	}

	public void Settle( UbEntry entry )
	{
		entry.Status = "settled";
		_changed = true;
		Flush();
	}

	/// <summary>Remet les compteurs à zéro quand le jour (UTC) change.</summary>
	public void Roll( long now )
	{
		if ( Data.Day == now / 86400 ) return;
		Data.Day = now / 86400;
		Data.Count = 0;
		Data.Volume = 0;
	}

	public void Flush()
	{
		if ( !_changed ) return;
		_changed = false;
		_store.Write( UbStore.Journal, Json.Serialize( Data ) );
	}
}

/// <summary>Une carte proposée par le conseiller.</summary>
public class UbOffer
{
	public int Tier { get; set; }
	public int Price { get; set; }
	public int Limit { get; set; }
	public double Interest { get; set; }
	/// <summary>0 à acheter, 1 carte actuelle, 2 déjà dépassée, 3 perdue : à refaire.</summary>
	public int State { get; set; }
}

/// <summary>Ce que voit un joueur devant un blanchisseur ou un conseiller.</summary>
public class UbDealerView
{
	public string Id { get; set; }
	public string Name { get; set; }
	public bool Open { get; set; }
	public bool Seller { get; set; }
	public long Bank { get; set; }
	public bool Blocked { get; set; }
	public bool LimitIsBalance { get; set; }
	public int InterestMinutes { get; set; }
	public List<UbOffer> Cards { get; set; } = new List<UbOffer>();
	public int Dirty { get; set; }
	public int Minimum { get; set; }
	/// <summary>Le plus que ce joueur peut déposer maintenant.</summary>
	public int Most { get; set; }
	public int FeePercent { get; set; }
	public int DelaySeconds { get; set; }
	/// <summary>Argent propre en attente, et secondes restantes.</summary>
	public int Payout { get; set; }
	public int ReadyIn { get; set; }
	public int WaitIn { get; set; }
	/// <summary>Chez quel blanchisseur, si ce n'est pas celui-ci.</summary>
	public string Elsewhere { get; set; }
	public bool Admin { get; set; }
	public int Reserve { get; set; }
	public int Capacity { get; set; }
	public long Cash { get; set; }
	public string Message { get; set; }
	public bool Success { get; set; }
}

public class UbAdminPlayer
{
	public string Id { get; set; }
	public string Name { get; set; }
	public long Bank { get; set; }
	public long Cash { get; set; }
	public int Dirty { get; set; }
	public bool HasCard { get; set; }
	public int Tier { get; set; }
	public bool Blocked { get; set; }
}

/// <summary>Un distributeur ou un coffre posé sur la carte.</summary>
public class UbAdminPlace
{
	public string Key { get; set; }
	public string Label { get; set; }
	public string Position { get; set; }
	public bool Closed { get; set; }
	public string State { get; set; }
}

public class UbAdminView
{
	public bool Allowed { get; set; }
	public string Message { get; set; }
	public bool Success { get; set; }
	public string Map { get; set; }
	public int Accounts { get; set; }
	public int Today { get; set; }
	public long Volume { get; set; }
	public long TotalBank { get; set; }
	public long TotalCash { get; set; }
	public long TotalDirty { get; set; }
	public int Cards { get; set; }
	public long Laundered { get; set; }
	public int AlertAmount { get; set; }
	public long AdminCash { get; set; }
	public List<UbAdminPlayer> Players { get; set; } = new List<UbAdminPlayer>();
	public List<UbDealer> Dealers { get; set; } = new List<UbDealer>();
	public List<UbAdminPlace> Atms { get; set; } = new List<UbAdminPlace>();
	public List<UbAdminPlace> Vaults { get; set; } = new List<UbAdminPlace>();
	public List<UbEntry> Journal { get; set; } = new List<UbEntry>();
	public List<UbEntry> Alerts { get; set; } = new List<UbEntry>();
	public List<UbEntry> Admin { get; set; } = new List<UbEntry>();
	public UbSettings Settings { get; set; }
}

/// <summary>Prépare les données envoyées aux joueurs. L'appelant a déjà vérifié l'identité.</summary>
public static class UbViews
{
	public static UbDealerView Dealer( UbBank bank, long steamId, string dealerId, UbReply reply, long now )
	{
		var view = new UbDealerView { Id = dealerId };
		if ( reply != null )
		{
			view.Message = reply.Message;
			view.Success = reply.Ok;
		}
		var dealer = bank.Book.Find( dealerId );
		var account = bank.Account( steamId );
		if ( dealer == null || account == null ) return view;
		view.Name = dealer.Name;
		view.Seller = dealer.Seller;
		view.Open = dealer.Open && (dealer.Seller || bank.Settings.LaunderingEnabled);
		if ( dealer.Seller )
		{
			view.Bank = bank.Game.Bank( steamId );
			view.Blocked = account.CardBlocked;
			view.LimitIsBalance = bank.Settings.LimitIsBalance;
			view.InterestMinutes = bank.Settings.InterestMinutes;
			bool owned = bank.Purse.HasCard( account );
			for ( int tier = 0; tier < UbCards.Count; tier++ )
			{
				int state = owned ? (tier == account.CardTier ? 1 : tier < account.CardTier ? 2 : 0) : tier < account.CardTier ? 2 : tier == account.CardTier && tier > 0 ? 3 : 0;
				view.Cards.Add( new UbOffer { Tier = tier, State = state, Limit = UbCards.Limit( bank.Settings, tier ), Price = bank.PriceFor( account, tier ), Interest = UbCards.Rate( bank.Settings, tier ) } );
			}
			return view;
		}
		view.Dirty = bank.Purse.Dirty( account );
		view.Minimum = dealer.Minimum;
		view.FeePercent = dealer.FeePercent;
		view.DelaySeconds = dealer.DelaySeconds;
		// Plus gros dépôt que la réserve peut encore payer.
		long payable = dealer.FeePercent >= 100 ? 0 : ((long)dealer.Reserve * 100 + 99 - dealer.FeePercent) / (100 - dealer.FeePercent);
		view.Most = (int)Math.Min( Math.Min( (long)view.Dirty, dealer.Maximum ), payable );
		while ( view.Most > 0 && UbBank.PayoutOf( dealer, view.Most ) > dealer.Reserve ) view.Most--;
		view.Payout = account.LaunderPayout;
		view.ReadyIn = (int)Math.Max( 0, account.LaunderReadyAt - now );
		view.WaitIn = (int)Math.Max( 0, account.LaunderNextAt - now );
		var holder = account.LaunderPayout > 0 ? bank.Book.Find( account.LaunderAt ) : null;
		if ( holder != null && holder.Id != dealerId ) view.Elsewhere = holder.Name;
		view.Admin = bank.Game.IsAdmin( steamId );
		if ( !view.Admin ) return view;
		view.Reserve = dealer.Reserve;
		view.Capacity = dealer.Capacity;
		view.Cash = bank.Purse.Cash( steamId );
		return view;
	}

	public static UbPayView Pay( UbBank bank, UbTill till, long steamId, UbReply reply )
	{
		var view = new UbPayView
		{
			State = !till.Waiting ? "free" : till.Seller == steamId ? "mine" : "pay", Number = till.Number, Amount = till.Amount,
			Seller = till.Waiting ? bank.Game.NameOf( till.Seller ) : "", Bank = bank.Game.Bank( steamId )
		};
		if ( reply != null )
		{
			view.Message = reply.Message;
			view.Success = reply.Ok;
		}
		var account = bank.Account( steamId );
		if ( account == null ) return view;
		view.HasCard = bank.Purse.HasCard( account );
		view.Blocked = account.CardBlocked;
		return view;
	}

	public static UbAdminView Admin( UbBank bank, UbStore store, long steamId, UbReply reply )
	{
		if ( !bank.Game.IsAdmin( steamId ) ) return new UbAdminView { Message = "Accès refusé : permission de gestion de l'économie requise." };
		bank.Journal.Roll( UbBank.Now() );
		var view = new UbAdminView
		{
			Allowed = true, Accounts = store.Count(), Today = bank.Journal.Data.Count, Volume = bank.Journal.Data.Volume,
			AlertAmount = bank.Settings.AlertAmount, Settings = bank.Settings, AdminCash = bank.Purse.Cash( steamId )
		};
		if ( reply != null )
		{
			view.Message = reply.Message;
			view.Success = reply.Ok;
		}
		foreach ( var id in bank.Game.Players() )
		{
			var account = bank.Account( id );
			var player = new UbAdminPlayer { Id = id.ToString(), Name = bank.Game.NameOf( id ), Bank = bank.Game.Bank( id ), Cash = bank.Purse.Cash( id ) };
			if ( account != null )
			{
				player.Dirty = bank.Purse.Dirty( account );
				player.HasCard = bank.Purse.HasCard( account );
				player.Tier = account.CardTier;
				player.Blocked = account.CardBlocked;
			}
			view.Players.Add( player );
			view.TotalBank += player.Bank;
			view.TotalCash += player.Cash;
			view.TotalDirty += player.Dirty;
			if ( player.HasCard && !player.Blocked ) view.Cards++;
		}
		if ( bank.Book.Data != null )
		{
			foreach ( var dealer in bank.Book.Data.Dealers )
			{
				// Copie sans le journal complet, pour un envoi court.
				var copy = Json.Deserialize<UbDealer>( Json.Serialize( dealer ) );
				copy.Log = Last( dealer.Log, 24 );
				view.Dealers.Add( copy );
				view.Laundered += dealer.DirtyIn;
			}
			view.Admin = Last( bank.Book.Data.Admin, 60 );
		}
		var entries = bank.Journal.Data.Entries;
		view.Journal = Last( entries, 60 );
		// À régler d'abord : elles ne doivent pas être cachées par des alertes plus récentes.
		view.Alerts = Last( entries.Where( x => x.Status == "A_VERIFIER" ).ToList(), 40 );
		view.Alerts.AddRange( Last( entries.Where( x => x.Status != "A_VERIFIER" && (x.Kind == "robbery" || x.Amount >= bank.Settings.AlertAmount) ).ToList(), 40 ) );
		return view;
	}

	/// <summary>Les plus récentes d'abord.</summary>
	static List<UbEntry> Last( List<UbEntry> entries, int count )
	{
		var result = new List<UbEntry>();
		for ( int i = entries.Count - 1; i >= 0 && result.Count < count; i-- ) result.Add( entries[i] );
		return result;
	}
}

public static class UbLooks
{
	public const int Count = 4;
	public static string Name( int look ) => look == 1 ? "Costume" : look == 2 ? "Docker" : look == 3 ? "Sweat noir" : "Blouson";

	/// <summary>Modèles à superposer au corps. ClothingContainer n'existe pas pour les scripts : un addon publié ne peut pas s'en servir.</summary>
	public static string[] Clothes( int look )
	{
		if ( look == 1 ) return new string[] { "shirt/waistcoat_and_shirt/models/waistcoat_and_shirt", "trousers/smarttrousers/smarttrousers", "shoes/flatshoes/models/flat_shoes", "hat/fedora/models/fedora" };
		if ( look == 2 ) return new string[] { "shirt/tshirt/models/tshirt", "jacket/raincoat/models/raincoat", "trousers/cargopants/models/brown_cargo_pants", "shoes/boots/models/black_boots", "hat/beanie/models/beanie" };
		if ( look == 3 ) return new string[] { "jacket/hoodie/models/hoodie_black", "trousers/trackiebottoms/models/trackie_bottoms_black", "shoes/sneakers/models/sneakers", "hat/baseball_cap/model/baseball_cap_black" };
		return new string[] { "shirt/tshirt/models/tshirt", "jacket/brown_leather_jacket/models/black_leather_jacket", "trousers/jeans/models/jeans_black", "shoes/boots/models/black_boots", "hat/flatcap/models/flatcap" };
	}
}
