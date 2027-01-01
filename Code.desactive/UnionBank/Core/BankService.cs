using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace UnionBank;

public enum BankResult
{
	Ok, Busy, InvalidAmount, NotConnected, NotReady, NotEnoughCash, NotEnoughBank, NoRoom,
	SelfTransfer, InventoryFailed, PaymentFailed, Refunded, NeedsAdmin, JournalFailed
}

/// <summary>
/// Mouvements d'argent. Règle : en cas de doute, on ne crée jamais d'argent ; l'entrée reste
/// « pending » ou « A_VERIFIER » dans le journal pour qu'un administrateur rembourse à la main.
/// </summary>
public sealed class BankService
{
	readonly HashSet<long> _busy = new();
	readonly IBankJournal _journal;
	readonly Func<BankSettings> _settings;

	public BankService( IBankJournal journal, Func<BankSettings> settings )
	{
		_journal = journal;
		_settings = settings;
	}

	public bool IsBusy( long steamId ) => _busy.Contains( steamId );
	bool ValidAmount( int amount ) => amount > 0 && amount <= _settings().MaxTransaction;

	BankEntry Open( long steamId, string kind, int amount, long other = 0 )
	{
		var entry = new BankEntry
		{
			Id = Guid.NewGuid().ToString( "N" ), Date = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
			Kind = kind, Amount = amount, Other = other
		};
		return _journal.Save( steamId, entry ) ? entry : null;
	}

	BankResult Close( long steamId, BankEntry entry, string status, BankResult result )
	{
		entry.Status = status;
		_journal.Save( steamId, entry );
		return result;
	}

	/// <summary>Billets vers compte. <paramref name="tax"/> est retenue sur le montant crédité.</summary>
	public async Task<BankResult> DepositAsync( IBankAccount account, IMoneyInventory inventory, int amount, int tax = 0 )
	{
		if ( !ValidAmount( amount ) || tax < 0 || tax >= amount ) return BankResult.InvalidAmount;
		long id = account.SteamId;
		if ( !_busy.Add( id ) ) return BankResult.Busy;
		try
		{
			if ( !account.Connected ) return BankResult.NotConnected;
			if ( !inventory.Ready ) return BankResult.NotReady;
			if ( inventory.Count( BankItems.Cash ) < amount ) return BankResult.NotEnoughCash;
			var entry = Open( id, "deposit", amount );
			if ( entry == null ) return BankResult.JournalFailed;
			if ( !inventory.TryRemove( BankItems.Cash, amount ) ) return Close( id, entry, "cancelled", BankResult.InventoryFailed );

			bool paid;
			try { paid = await account.CreditAsync( amount - tax, "Union Bank : dépôt" ); }
			// Issue inconnue : la banque a peut-être encaissé, on ne rend pas les billets.
			catch ( Exception ) { return Close( id, entry, "A_VERIFIER", BankResult.NeedsAdmin ); }
			if ( paid ) return Close( id, entry, "done", BankResult.Ok );

			if ( inventory.Ready && inventory.TryAdd( BankItems.Cash, amount ) )
				return Close( id, entry, "refunded", BankResult.Refunded );
			bool wallet = false;
			try { wallet = await account.CreditWalletAsync( amount, "Union Bank : dépôt remboursé" ); }
			catch ( Exception ) { }
			return wallet
				? Close( id, entry, "refunded", BankResult.Refunded )
				: Close( id, entry, "A_VERIFIER", BankResult.NeedsAdmin );
		}
		finally { _busy.Remove( id ); }
	}

	/// <summary>Compte vers billets.</summary>
	public async Task<BankResult> WithdrawAsync( IBankAccount account, IMoneyInventory inventory, int amount, string item = BankItems.Cash )
	{
		if ( !ValidAmount( amount ) ) return BankResult.InvalidAmount;
		long id = account.SteamId;
		if ( !_busy.Add( id ) ) return BankResult.Busy;
		try
		{
			if ( !account.Connected ) return BankResult.NotConnected;
			if ( !inventory.Ready ) return BankResult.NotReady;
			if ( account.Balance < amount ) return BankResult.NotEnoughBank;
			if ( !inventory.CanAdd( item, amount ) ) return BankResult.NoRoom;
			var entry = Open( id, "withdraw", amount );
			if ( entry == null ) return BankResult.JournalFailed;

			bool debited;
			try { debited = await account.DebitAsync( amount, "Union Bank : retrait" ); }
			catch ( Exception ) { return Close( id, entry, "A_VERIFIER", BankResult.NeedsAdmin ); }
			if ( !debited ) return Close( id, entry, "cancelled", BankResult.PaymentFailed );

			// Le joueur a pu partir ou remplir son inventaire pendant le paiement.
			if ( account.Connected && inventory.Ready && inventory.TryAdd( item, amount ) )
				return Close( id, entry, "done", BankResult.Ok );
			return await Refund( account, id, entry, amount );
		}
		finally { _busy.Remove( id ); }
	}

	/// <summary>
	/// Achat d'un objet (la carte) : même protection qu'un retrait, pour une quantité de 1.
	/// </summary>
	public async Task<BankResult> BuyCardAsync( IBankAccount account, IMoneyInventory inventory, int price )
	{
		if ( price < 0 ) return BankResult.InvalidAmount;
		long id = account.SteamId;
		if ( !_busy.Add( id ) ) return BankResult.Busy;
		try
		{
			if ( !account.Connected ) return BankResult.NotConnected;
			if ( !inventory.Ready ) return BankResult.NotReady;
			if ( inventory.Count( BankItems.Card ) > 0 ) return BankResult.Ok;
			if ( !inventory.CanAdd( BankItems.Card, 1 ) ) return BankResult.NoRoom;
			if ( price == 0 ) return inventory.TryAdd( BankItems.Card, 1 ) ? BankResult.Ok : BankResult.InventoryFailed;
			if ( account.Balance < price ) return BankResult.NotEnoughBank;
			var entry = Open( id, "card", price );
			if ( entry == null ) return BankResult.JournalFailed;
			bool debited;
			try { debited = await account.DebitAsync( price, "Union Bank : carte bancaire" ); }
			catch ( Exception ) { return Close( id, entry, "A_VERIFIER", BankResult.NeedsAdmin ); }
			if ( !debited ) return Close( id, entry, "cancelled", BankResult.PaymentFailed );
			if ( account.Connected && inventory.Ready && inventory.TryAdd( BankItems.Card, 1 ) )
				return Close( id, entry, "done", BankResult.Ok );
			return await Refund( account, id, entry, price );
		}
		finally { _busy.Remove( id ); }
	}

	public async Task<BankResult> TransferAsync( IBankAccount from, IBankAccount to, int amount )
	{
		if ( !ValidAmount( amount ) ) return BankResult.InvalidAmount;
		long id = from.SteamId;
		if ( id == to.SteamId ) return BankResult.SelfTransfer;
		if ( !_busy.Add( id ) ) return BankResult.Busy;
		try
		{
			if ( !from.Connected || !to.Connected ) return BankResult.NotConnected;
			if ( from.Balance < amount ) return BankResult.NotEnoughBank;
			var entry = Open( id, "transfer", amount, to.SteamId );
			if ( entry == null ) return BankResult.JournalFailed;

			bool debited;
			try { debited = await from.DebitAsync( amount, $"Union Bank : virement vers {to.SteamId}" ); }
			catch ( Exception ) { return Close( id, entry, "A_VERIFIER", BankResult.NeedsAdmin ); }
			if ( !debited ) return Close( id, entry, "cancelled", BankResult.PaymentFailed );

			bool credited;
			try { credited = await to.CreditAsync( amount, $"Union Bank : virement de {id}" ); }
			catch ( Exception ) { return Close( id, entry, "A_VERIFIER", BankResult.NeedsAdmin ); }
			if ( !credited ) return await Refund( from, id, entry, amount );

			_journal.Save( to.SteamId, new BankEntry
			{
				Id = entry.Id, Date = entry.Date, Kind = "received", Amount = amount, Other = id, Status = "done"
			} );
			return Close( id, entry, "done", BankResult.Ok );
		}
		finally { _busy.Remove( id ); }
	}

	async Task<BankResult> Refund( IBankAccount account, long id, BankEntry entry, int amount )
	{
		bool refunded = false;
		try { refunded = await account.CreditAsync( amount, "Union Bank : remboursement" ); }
		catch ( Exception ) { }
		return refunded
			? Close( id, entry, "refunded", BankResult.Refunded )
			: Close( id, entry, "A_VERIFIER", BankResult.NeedsAdmin );
	}
}
