using System;
using System.Threading.Tasks;
using Dxura.RP.Game;
using Sandbox;

namespace UnionBank;

/// <summary>Le compte Union Bank EST le solde bancaire DXRP, déjà sauvegardé par le mode de jeu.</summary>
public sealed class DxrpBankAccount : IBankAccount
{
	readonly Player _player;
	public long SteamId { get; }

	public DxrpBankAccount( Player player )
	{
		_player = player;
		SteamId = player.SteamId;
	}

	public bool Connected => _player.IsValid() && _player.IsConnected;
	public long Balance => _player.IsValid() ? _player.BankBalance : 0;

	public async Task<bool> DebitAsync( int amount, string reason )
	{
		if ( amount <= 0 || !Connected ) return false;
		bool ok = await _player.ChargeHost( (uint)amount, reason, true );
		await GameTask.MainThread();
		return ok;
	}

	// GameUtils.CreditAsync crédite aussi un joueur qui vient de partir.
	public async Task<bool> CreditAsync( int amount, string reason )
	{
		if ( amount <= 0 ) return false;
		bool ok = await GameUtils.CreditAsync( SteamId, (uint)amount, reason, true );
		await GameTask.MainThread();
		return ok;
	}

	public async Task<bool> CreditWalletAsync( int amount, string reason )
	{
		if ( amount <= 0 || !Connected ) return false;
		bool ok = await _player.PayHost( (uint)amount, reason, false );
		await GameTask.MainThread();
		return ok;
	}
}
