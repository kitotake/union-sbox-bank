using System;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

/// <summary>
/// Seul endroit qui nomme les classes de l'inventaire Union. Sans lui, chaque appel lève une erreur, rattrapée par
/// UbLink : rien d'autre dans la banque ne dépend de l'inventaire. N'utilise que ce que l'inventaire rend public.
/// </summary>
public static class UbInventoryCalls
{
	public static bool KnowsItems()
	{
		var catalog = new UixCatalog();
		return catalog.Find( UbLink.Cash ) != null && catalog.Find( UbLink.Dirty ) != null && catalog.Find( UbLink.Card ) != null;
	}

	public static bool Ready( long steamId )
	{
		var service = Game.ActiveScene.GetAllComponents<UixService>().FirstOrDefault( x => x.Host != null );
		var inventory = service.IsValid() ? service.Host.Find( steamId ) : null;
		return inventory != null && !inventory.Closing;
	}

	public static int Count( long steamId, string id )
	{
		if ( !Ready( steamId ) ) return 0;
		var host = Game.ActiveScene.GetAllComponents<UixService>().First( x => x.Host != null ).Host;
		long total = 0;
		foreach ( var stack in host.Find( steamId ).Everything() ) if ( stack.Id == id ) total += stack.Count;
		return (int)Math.Min( total, int.MaxValue );
	}

	/// <summary>Retire tout le montant et l'enregistre, ou ne change rien.</summary>
	public static bool Take( long steamId, string id, int count )
	{
		if ( count <= 0 || Count( steamId, id ) < count ) return false;
		var host = Game.ActiveScene.GetAllComponents<UixService>().First( x => x.Host != null ).Host;
		var inventory = host.Find( steamId );
		var backup = inventory.Backup();
		int left = count;
		foreach ( var slots in new[] { inventory.Save.Pocket, inventory.Save.Pack, inventory.Save.Hands } )
		{
			if ( slots == null ) continue;
			for ( int i = 0; i < slots.Length && left > 0; i++ )
			{
				if ( slots[i] == null || slots[i].Id != id ) continue;
				int taken = Math.Min( left, slots[i].Count );
				slots[i].Count -= taken;
				left -= taken;
				if ( slots[i].Count == 0 ) slots[i] = null;
			}
		}
		if ( left > 0 || !UixStore.Write( steamId, inventory.Save ) )
		{
			inventory.Restore( backup );
			return false;
		}
		inventory.Dirty = false;
		inventory.Revision++;
		if ( host.Changed != null ) host.Changed( steamId );
		return true;
	}

	/// <summary>Passe par le ramassage de l'inventaire, qui vérifie place et poids, et enregistre.</summary>
	public static bool Give( long steamId, string id, int count )
	{
		if ( count <= 0 || !Ready( steamId ) ) return false;
		var host = Game.ActiveScene.GetAllComponents<UixService>().First( x => x.Host != null ).Host;
		var item = new UixCatalog().Find( id );
		return host.PickUp( steamId, new UixStack { Id = id, Label = item.Label, Count = count }, 0, RealTime.Now );
	}

	/// <summary>Même calcul que l'inventaire : tout doit tenir dans une seule zone.</summary>
	public static bool Fits( long steamId, string id, int count )
	{
		if ( !Ready( steamId ) ) return false;
		var view = Game.ActiveScene.GetAllComponents<UixService>().First( x => x.Host != null ).Host.View( steamId );
		var item = new UixCatalog().Find( id );
		long weight = (long)item.Weight * count;
		foreach ( var slots in new[] { view.Pocket, view.Hands, view.Pack } )
		{
			if ( slots == null ) continue;
			bool pack = slots == view.Pack;
			if ( (pack ? view.PackWeight : view.Weight) + weight > (pack ? view.PackMaxWeight : view.MaxWeight) ) continue;
			long room = 0;
			foreach ( var slot in slots ) room += slot == null ? item.MaxStack : slot.Id == id ? Math.Max( 0, item.MaxStack - slot.Count ) : 0;
			if ( room >= count ) return true;
		}
		return false;
	}
}

public static class UbLink
{
	public const string Cash = "cash";
	public const string Dirty = "dirty_money";
	public const string Card = "bankcard";

	/// <summary>L'inventaire est-il installé, et connaît-il les trois objets de la banque ?</summary>
	public static bool Available()
	{
		try { return UbInventoryCalls.KnowsItems(); }
		catch ( Exception ) { return false; }
	}

	static bool Failed( Exception e )
	{
		Log.Error( $"[Union Bank] Liaison avec l'inventaire en erreur : {e.Message}" );
		return false;
	}

	public static bool Ready( long steamId )
	{
		try { return UbInventoryCalls.Ready( steamId ); }
		catch ( Exception e ) { return Failed( e ); }
	}

	public static int Count( long steamId, string id )
	{
		try { return UbInventoryCalls.Count( steamId, id ); }
		catch ( Exception e ) { Failed( e ); return 0; }
	}

	public static bool Fits( long steamId, string id, int count )
	{
		try { return UbInventoryCalls.Fits( steamId, id, count ); }
		catch ( Exception e ) { return Failed( e ); }
	}

	// Une erreur ici laisse l'issue inconnue : elle remonte, et l'opération est marquée A_VERIFIER.
	public static bool Take( long steamId, string id, int count ) => UbInventoryCalls.Take( steamId, id, count );
	public static bool Give( long steamId, string id, int count ) => UbInventoryCalls.Give( steamId, id, count );
}

/// <summary>Argent liquide, argent sale et carte sous forme d'objets d'inventaire.</summary>
public class UbItemPurse : UbPurse
{
	public override bool Ready( long steamId ) => UbLink.Ready( steamId );
	public override long Cash( long steamId ) => UbLink.Count( steamId, UbLink.Cash );
	public override bool CanReceiveCash( long steamId, int amount ) => UbLink.Fits( steamId, UbLink.Cash, amount );
	public override async Task<bool> TakeCash( long steamId, int amount, string reason ) { return UbLink.Take( steamId, UbLink.Cash, amount ); }
	public override async Task<bool> GiveCash( long steamId, int amount, string reason ) { return UbLink.Give( steamId, UbLink.Cash, amount ); }

	public override bool HasCard( UbAccount account ) => UbLink.Count( account.SteamId, UbLink.Card ) > 0;
	public override bool SetCard( UbAccount account, bool owned ) =>
		owned ? UbLink.Give( account.SteamId, UbLink.Card, 1 ) : UbLink.Take( account.SteamId, UbLink.Card, 1 );

	public override int Dirty( UbAccount account ) => UbLink.Count( account.SteamId, UbLink.Dirty );
	public override bool CanReceiveDirty( long steamId, int amount ) => UbLink.Fits( steamId, UbLink.Dirty, amount );
	public override bool ChangeDirty( UbAccount account, int delta ) =>
		delta == 0 || (delta > 0 ? UbLink.Give( account.SteamId, UbLink.Dirty, delta ) : UbLink.Take( account.SteamId, UbLink.Dirty, -delta ));

	/// <summary>
	/// Ce que la banque gardait avant l'arrivée de l'inventaire devient des objets, une seule fois. Le compte est vidé
	/// et enregistré d'abord : un arrêt brutal entre les deux ne peut pas dupliquer.
	/// </summary>
	public override void Convert( UbAccount account, UbStore store )
	{
		int dirty = account.Dirty;
		if ( dirty > 0 && UbLink.Fits( account.SteamId, UbLink.Dirty, dirty ) )
		{
			account.Dirty = 0;
			if ( !store.Save( account ) ) account.Dirty = dirty;
			else if ( !UbLink.Give( account.SteamId, UbLink.Dirty, dirty ) )
			{
				account.Dirty = dirty;
				store.Save( account );
			}
		}
		if ( !account.HasCard ) return;
		bool needed = !HasCard( account );
		if ( needed && !UbLink.Fits( account.SteamId, UbLink.Card, 1 ) ) return;
		account.HasCard = false;
		if ( store.Save( account ) && (!needed || UbLink.Give( account.SteamId, UbLink.Card, 1 )) ) return;
		account.HasCard = true;
		store.Save( account );
	}
}
