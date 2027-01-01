using System;
using System.Linq;
using Dxura.RP.Game;
using Sandbox;
using UnionInventory;

namespace UnionBank;

/// <summary>
/// Coffre braquable. Le GameObject doit être en NetworkMode Object pour synchroniser son état.
/// Indépendant du braquage officiel DXRP (addon bankheist) : n'activez pas les deux sur le même coffre.
/// </summary>
[Title( "Union Bank - Coffre" ), Category( "Union Bank" ), Icon( "lock" )]
public sealed class UnionBankVault : UnionBankInteractable
{
	[Property] public string Label { get; set; } = "Union Bank";

	[Sync( SyncFlags.FromHost )] public RobberyState State { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int RemainingSeconds { get; private set; }

	readonly RobberyClock _clock = new();
	Player _robber;

	protected override string Title => $"Coffre - {Label}";
	protected override bool CanUse => State == RobberyState.Available;
	protected override string Hint => State switch
	{
		RobberyState.InProgress => $"Braquage : {Progress * 100f:N0} % ({RemainingSeconds} s)",
		RobberyState.Cooldown => $"Coffre fermé encore {RemainingSeconds} s",
		_ => "Braquer le coffre"
	};

	protected override void OnUse() => RequestStart();

	protected override void OnStart()
	{
		if ( Networking.IsHost && !GameObject.Network.Active ) GameObject.NetworkSpawn();
	}

	[Rpc.Host]
	public void RequestStart()
	{
		var player = Caller();
		if ( !CanAct( player ) || Throttled( player ) || !EconomyOpen( player ) ) return;
		var refusal = Refusal( player );
		if ( refusal != null )
		{
			player.Error( refusal );
			return;
		}

		var settings = Banking.Settings;
		if ( !_clock.TryStart( RealTime.Now, settings.RobberyDurationSeconds, Banking.GlobalRobberyCooldownUntil ) )
		{
			player.Error( "Ce coffre n'est pas disponible." );
			return;
		}
		_robber = player;
		Refresh();
		player.Warn( $"Braquage lancé : restez près du coffre {settings.RobberyDurationSeconds} s.", 8f );
		AlertPolice();
		if ( settings.AutoWanted && Governance.Current.IsValid() )
			Governance.Current.SystemWantedHost( player, $"Braquage : {Label}" );
		Log.Info( $"[Union Bank] {player.SteamId} braque « {Label} »." );
	}

	string Refusal( Player player )
	{
		var settings = Banking.Settings;
		if ( !settings.RobberyEnabled ) return "Les braquages sont désactivés.";
		if ( player.Job.HasTag( JobTag.Police ) || player.Job.IsGovernmentRole() )
			return "Votre métier ne permet pas de braquer une banque.";
		if ( Scene.GetAllComponents<UnionBankVault>().Any( v => v._clock.State( RealTime.Now, 0 ) == RobberyState.InProgress ) )
			return "Un braquage est déjà en cours.";
		int police = GameUtils.GetPlayersByJobTag( JobTag.Police ).Count( p => p.IsValid() && p.IsConnected );
		if ( police < settings.PoliceMinimum )
			return $"Pas assez de policiers ({police}/{settings.PoliceMinimum}).";
		var money = Money( player );
		if ( !money.Ready ) return "Inventaire pas encore sauvegardé. Réessayez dans un instant.";
		if ( !money.CanAdd( RewardItem, settings.RewardMaximum ) )
			return "Faites de la place dans votre inventaire avant de braquer.";
		return null;
	}

	string RewardItem => Banking.Settings.RewardDirtyMoney ? BankItems.DirtyMoney : BankItems.Cash;

	void AlertPolice()
	{
		var police = GameUtils.GetPlayersByJobTag( JobTag.Police ).Where( p => p.IsValid() && p.IsConnected ).ToList();
		if ( police.Count == 0 ) return;
		foreach ( var officer in police )
			officer.Warn( $"ALARME : braquage en cours à {Label} !", 10f );
		var ids = police.Select( p => p.ConnectionId ).ToHashSet();
		using ( Rpc.FilterInclude( c => ids.Contains( c.Id ) ) )
		{
			GameManager.Instance.BroadcastPanic( WorldPosition );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _clock.State( RealTime.Now, 0 ) != RobberyState.InProgress )
		{
			if ( State != RobberyState.Available ) Refresh();
			// Le cooldown global d'un autre coffre doit aussi apparaître ici.
			else if ( Banking.GlobalRobberyCooldownUntil > RealTime.Now ) Refresh();
			return;
		}

		if ( !_robber.IsValid() || !_robber.IsConnected || _robber.IsDead || _robber.Restricted ||
			_robber.HasStatus( Constants.StunStatus ) ||
			_robber.WorldPosition.Distance( WorldPosition ) > Banking.Settings.RobberyRadius )
		{
			Finish( "Braquage échoué.", false );
			return;
		}

		if ( _clock.IsDone( RealTime.Now ) ) Complete();
		else Refresh();
	}

	void Complete()
	{
		var settings = Banking.Settings;
		int reward = Random.Shared.Next( settings.RewardMinimum, settings.RewardMaximum + 1 );
		var item = RewardItem;
		if ( !Config.Current.Game.MoneyEnabled || AdminSystem.Current?.EconomyFrozen == true ||
			!Money( _robber ).TryAdd( item, reward ) )
		{
			Finish( "Braquage échoué : impossible d'emporter le butin.", false );
			return;
		}
		Banking.Storage.Save( _robber.SteamId, new BankEntry
		{
			Id = Guid.NewGuid().ToString( "N" ), Date = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
			Kind = "robbery", Amount = reward, Status = "done"
		} );
		Finish( item == BankItems.DirtyMoney
			? $"Coffre ouvert : {reward:N0} $ d'argent sale." : $"Coffre ouvert : {reward:N0} $.", true );
	}

	void Finish( string message, bool success )
	{
		var settings = Banking.Settings;
		_clock.Stop( RealTime.Now, settings.VaultCooldownSeconds );
		Banking.GlobalRobberyCooldownUntil = RealTime.Now + settings.GlobalCooldownSeconds;
		if ( _robber.IsValid() )
		{
			if ( success ) _robber.Success( message, 8f );
			else _robber.Error( message );
		}
		_robber = null;
		Refresh();
	}

	void Refresh()
	{
		double now = RealTime.Now, global = Banking.GlobalRobberyCooldownUntil;
		State = _clock.State( now, global );
		Progress = _clock.Progress( now );
		RemainingSeconds = _clock.Remaining( now, global );
	}
}
