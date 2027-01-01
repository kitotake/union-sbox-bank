using System.Threading.Tasks;

namespace UnionBank;

public static class BankItems
{
	public const string Cash = "cash";
	public const string DirtyMoney = "dirty_money";
	public const string Card = "bankcard";
}

/// <summary>Compte bancaire d'un joueur (le solde bancaire DXRP en jeu).</summary>
public interface IBankAccount
{
	long SteamId { get; }
	bool Connected { get; }
	long Balance { get; }
	/// <summary>false : rien n'a été débité.</summary>
	Task<bool> DebitAsync( int amount, string reason );
	/// <summary>false : rien n'a été crédité. Doit aussi fonctionner si le joueur vient de partir.</summary>
	Task<bool> CreditAsync( int amount, string reason );
	/// <summary>Dernier recours d'un remboursement (portefeuille DXRP).</summary>
	Task<bool> CreditWalletAsync( int amount, string reason );
}

/// <summary>Billets physiques dans l'inventaire du joueur. Chaque opération est sauvegardée ou annulée.</summary>
public interface IMoneyInventory
{
	/// <summary>Vrai seulement si l'inventaire existe encore et sera sauvegardé.</summary>
	bool Ready { get; }
	int Count( string itemId );
	bool CanAdd( string itemId, int amount );
	bool TryAdd( string itemId, int amount );
	bool TryRemove( string itemId, int amount );
}

public sealed class BankEntry
{
	public string Id { get; set; } = "";
	public long Date { get; set; }
	public string Kind { get; set; } = "";
	public int Amount { get; set; }
	public long Other { get; set; }
	/// <summary>pending, done, cancelled, refunded ou A_VERIFIER.</summary>
	public string Status { get; set; } = "pending";
}

public interface IBankJournal
{
	/// <summary>Écrit l'entrée, ou remplace celle de même Id. false si l'écriture échoue.</summary>
	bool Save( long steamId, BankEntry entry );
}
