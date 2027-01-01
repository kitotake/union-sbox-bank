using System;
using System.Linq;
using Sandbox;

namespace UnionInventory;

// Extension de l'inventaire Union : aucun fichier de l'inventaire n'est modifié.
public sealed partial class InventoryComponent
{
	Container[] MoneyContainers() => Pack.Equipped
		? new[] { Bag, Pack.Content, Hands }
		: new[] { Bag, Hands };

	/// <summary>Hôte : quantité dans les poches, le sac équipé et la barre d'objets.</summary>
	public int CountItem( string itemId )
	{
		if ( !Networking.IsHost || !IsReady || string.IsNullOrWhiteSpace( itemId ) ) return 0;
		long total = MoneyContainers().Sum( c => (long)CountIn( c, itemId ) );
		return (int)Math.Min( total, int.MaxValue );
	}

	static int CountIn( Container container, string itemId )
	{
		long total = 0;
		foreach ( var stack in container.Slots )
			if ( stack != null && stack.Matches( itemId, null ) ) total += stack.Quantity;
		return (int)Math.Min( total, int.MaxValue );
	}

	static long SlotRoom( Container container, ItemType type )
	{
		if ( container.IsClosed ) return 0;
		long room = 0;
		foreach ( var s in container.Slots )
			room += s == null ? type.MaxStack : s.Matches( type.Id, null ) ? Math.Max( 0, type.MaxStack - s.Quantity ) : 0;
		return room;
	}

	/// <summary>Hôte : la quantité entière tient-elle ? Ne modifie rien.</summary>
	public bool CanReceive( string itemId, int quantity )
	{
		if ( !Networking.IsHost || !IsReady || quantity <= 0 || UnionItems.Find( itemId ) is not { } type ) return false;
		long total = 0;
		long sharedUsed = 0; // Les mains et les poches partagent la même limite de poids.
		foreach ( var container in MoneyContainers() )
		{
			long room = SlotRoom( container, type );
			if ( type.Weight > 0 )
			{
				bool shared = container.SharesLimitWith( Bag );
				long free = container.MaxWeight - container.Load - (shared ? sharedUsed : 0);
				room = Math.Min( room, Math.Max( 0, free / type.Weight ) );
				if ( shared ) sharedUsed += Math.Min( room, quantity - total ) * type.Weight;
			}
			total += room;
			if ( total >= quantity ) return true;
		}
		return false;
	}

	/// <summary>Hôte : ajoute toute la quantité (poches, sac, puis mains) et sauvegarde, ou ne change rien.</summary>
	public bool TryReceive( string itemId, int quantity )
	{
		if ( !CanReceive( itemId, quantity ) || UnionItems.Find( itemId ) is not { } type ) return false;
		return ChangeMoney( quantity, ( container, remaining ) =>
		{
			long room = SlotRoom( container, type );
			if ( type.Weight > 0 )
				room = Math.Min( room, Math.Max( 0, (container.MaxWeight - container.Load) / type.Weight ) );
			int n = (int)Math.Min( room, remaining );
			return n > 0 && container.Add( type, n ) ? n : 0;
		} );
	}

	/// <summary>Hôte : retire toute la quantité et sauvegarde, ou ne change rien.</summary>
	public bool TryRemoveItem( string itemId, int quantity )
	{
		if ( !Networking.IsHost || !IsReady || quantity <= 0 || CountItem( itemId ) < quantity ) return false;
		return ChangeMoney( quantity, ( container, remaining ) =>
		{
			int removed = 0;
			for ( int i = 0; i < container.Slots.Length && removed < remaining; i++ )
			{
				var stack = container.Slots[i];
				if ( stack == null || !stack.Matches( itemId, null ) ) continue;
				int n = Math.Min( remaining - removed, stack.Quantity );
				if ( TransferService.Remove( container, i, n, itemId ) == TransferResult.Ok ) removed += n;
			}
			return removed;
		} );
	}

	bool ChangeMoney( int quantity, Func<Container, int, int> change )
	{
		var containers = MoneyContainers();
		var undo = containers.Select( c => c.Snapshot() ).ToArray();
		void Restore() { foreach ( var u in undo ) u(); }

		int activeRevision = Hands.Revision( SelectedHand );
		int remaining = quantity;
		foreach ( var container in containers )
		{
			if ( remaining <= 0 ) break;
			remaining -= change( container, remaining );
		}
		if ( remaining != 0 ) Restore();
		bool ok = remaining == 0 && Commit( Restore );
		Push();
		NotifyHandIfChanged( activeRevision );
		return ok;
	}
}
