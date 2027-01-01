using Dxura.RP.Game;
using Sandbox;
using UnionInventory;

namespace UnionBank;

/// <summary>Base des objets de la banque : interaction avec E et contrôles communs côté hôte.</summary>
public abstract class UnionBankInteractable : Component, Component.IPressable
{
	protected abstract string Title { get; }
	protected abstract string Hint { get; }
	protected virtual bool CanUse => true;

	/// <summary>Sur la machine du joueur qui appuie.</summary>
	protected abstract void OnUse();

	bool Component.IPressable.Press( Component.IPressable.Event e )
	{
		if ( !CanUse || !ModalInteractionRange.Contains( Player.Local, this ) ) return false;
		OnUse();
		return true;
	}

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e ) =>
		new Component.IPressable.Tooltip( Title, "account_balance", Hint, CanUse );

	protected UnionBankSystem Banking => UnionBankSystem.Current;

	/// <summary>Hôte : le joueur qui a envoyé la demande, jamais un identifiant fourni par le client.</summary>
	protected Player Caller()
	{
		if ( !Networking.IsHost || !GameManager.Instance.IsValid() ) return null;
		var player = GameUtils.GetPlayerByConnectionId( Rpc.CallerId );
		return player.IsValid() && player.SteamId > 0 ? player : null;
	}

	protected bool CanAct( Player player ) =>
		player.IsValid() && !player.IsDead && !player.Restricted &&
		!player.HasStatus( Constants.StunStatus ) && ModalInteractionRange.Contains( player, this );

	protected bool Throttled( Player player, string action = "action", float? seconds = null ) =>
		Cooldown.Current.CheckAndStartCooldown( $"{player.SteamId}:unionbank:{action}",
			seconds ?? Banking.Settings.OperationCooldownSeconds, false );

	protected bool EconomyOpen( Player player )
	{
		// DXRP répond « réussi » sans rien débiter quand l'argent est désactivé : on refuse tout.
		if ( Config.Current.Game.MoneyEnabled && AdminSystem.Current?.EconomyFrozen != true ) return true;
		player.Error( "L'économie est fermée pour le moment." );
		return false;
	}

	protected static UnionMoneyInventory Money( Player player ) =>
		new( player.GetComponent<InventoryComponent>() );
}
