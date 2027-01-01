using System;
using Sandbox;
using UnionInventory;

namespace UnionBank;

public sealed class UnionMoneyInventory : IMoneyInventory
{
	readonly InventoryComponent _inventory;
	public UnionMoneyInventory( InventoryComponent inventory ) => _inventory = inventory;

	// Sans personnage lié, l'inventaire n'est pas sauvegardé : y sortir de l'argent le perdrait.
	public bool Ready => _inventory.IsValid() && _inventory.PersistentCharacterId != Guid.Empty;
	public int Count( string itemId ) => _inventory.IsValid() ? _inventory.CountItem( itemId ) : 0;
	public bool CanAdd( string itemId, int amount ) => Ready && _inventory.CanReceive( itemId, amount );
	public bool TryAdd( string itemId, int amount ) => Ready && _inventory.TryReceive( itemId, amount );
	public bool TryRemove( string itemId, int amount ) => Ready && _inventory.TryRemoveItem( itemId, amount );
}
