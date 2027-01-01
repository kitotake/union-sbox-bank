using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sandbox;
using Dxura.RP.Game;
using Dxura.RP.Shared;

/// <summary>
/// Breen refuse « await » dans un try ou un finally : on attend la fin de la tâche, puis on regarde son état.
/// GameTask et Task.Delay n'existent pas dans Breen : l'erreur n'apparaît qu'à l'exécution. TaskSource, lui, est exposé aux scripts.
/// </summary>
public static class UbTasks
{
	public static async Task<bool> No() { return false; }

	public static async Task<bool> Finish( Task task )
	{
		if ( !task.IsCompleted )
		{
			// WhenAny rend la main quand la tâche est finie, même en échec, sans relancer son erreur.
			var tasks = new Task[] { task };
			Task wait = TaskSource.Create( CancellationToken.None ).WhenAny( tasks );
			await wait;
		}
		if ( task.IsCompletedSuccessfully ) return true;
		Log.Error( $"[Union Bank] Opération interrompue : {(task.Exception == null ? "annulée" : task.Exception.InnerException.Message)}" );
		return false;
	}

	/// <summary>1 réussi, 0 refusé, -1 issue inconnue.</summary>
	public static async Task<int> Try( Func<Task<bool>> operation )
	{
		Task<bool> task = null;
		try { task = operation(); }
		catch ( Exception e ) { Log.Error( $"[Union Bank] Opération interrompue : {e.Message}" ); }
		if ( task == null ) return -1;
		bool finished = await Finish( task );
		if ( !finished ) return -1;
		// Breen refuse Task.Result : attendre une tâche déjà finie rend la même valeur.
		bool ok = await task;
		return ok ? 1 : 0;
	}
}

/// <summary>Tout ce que la banque demande au mode de jeu. Les tests remplacent cette classe ; en jeu, c'est UbDxrpGame.</summary>
public class UbGame
{
	public virtual List<long> Players() => new List<long>();
	public virtual string NameOf( long steamId ) => steamId.ToString();
	public virtual bool Connected( long steamId ) => false;
	public virtual bool CanAct( long steamId ) => false;
	public virtual bool EconomyOpen() => false;
	public virtual long Bank( long steamId ) => 0;
	public virtual long Wallet( long steamId ) => 0;
	/// <summary>false : rien n'a été débité.</summary>
	public virtual Task<bool> Charge( long steamId, int amount, string reason, bool bank ) => UbTasks.No();
	/// <summary>Fonctionne aussi pour un joueur parti : DXRP verse alors en banque.</summary>
	public virtual Task<bool> Credit( long steamId, int amount, string reason, bool bank ) => UbTasks.No();
	public virtual int TaxOn( long steamId, int amount ) => 0;
	public virtual void CollectTax( int amount ) { }
	public virtual int PoliceCount() => 0;
	public virtual bool IsPolice( long steamId ) => false;
	public virtual bool IsGovernment( long steamId ) => false;
	/// <summary>Peut ouvrir la console de gestion.</summary>
	public virtual bool IsAdmin( long steamId ) => false;
	public virtual void AlertPolice( Vector3 position, string label ) { }
	public virtual void MarkWanted( long steamId, string reason ) { }
	public virtual void Notify( long steamId, string message, bool success ) { }
}

/// <summary>Liaison réelle. Chaque signature a été relevée dans package.dxura.rp.dll.</summary>
public class UbDxrpGame : UbGame
{
	static Player Find( long steamId ) => GameUtils.GetPlayerById( steamId );

	public override List<long> Players() => GameUtils.Players.Where( x => x.IsValid() && x.IsConnected && x.SteamId > 0 ).Select( x => x.SteamId ).ToList();

	public override string NameOf( long steamId )
	{
		var player = Find( steamId );
		return player.IsValid() ? player.DisplayName : steamId.ToString();
	}

	public override bool Connected( long steamId )
	{
		var player = Find( steamId );
		return player.IsValid() && player.IsConnected;
	}

	public override bool CanAct( long steamId )
	{
		var player = Find( steamId );
		return player.IsValid() && player.IsConnected && !player.IsDead && !player.Restricted && !player.HasStatus( Constants.StunStatus );
	}

	// DXRP répond « réussi » sans rien débiter quand l'argent est désactivé : la banque refuse alors tout.
	public override bool EconomyOpen()
	{
		if ( !Config.Current.Game.MoneyEnabled ) return false;
		var admin = SingletonComponent<AdminSystem>.Current;
		return !admin.IsValid() || !admin.EconomyFrozen;
	}

	public override long Bank( long steamId )
	{
		var player = Find( steamId );
		return player.IsValid() ? (long)player.BankBalance : 0;
	}

	public override long Wallet( long steamId )
	{
		var player = Find( steamId );
		return player.IsValid() ? (long)player.WalletBalance : 0;
	}

	public override async Task<bool> Charge( long steamId, int amount, string reason, bool bank )
	{
		var player = Find( steamId );
		if ( amount <= 0 || !player.IsValid() || !player.IsConnected ) return false;
		return await player.ChargeHost( (uint)amount, reason, bank );
	}

	public override async Task<bool> Credit( long steamId, int amount, string reason, bool bank )
	{
		if ( amount <= 0 ) return false;
		return await GameUtils.CreditAsync( steamId, (uint)amount, reason, bank );
	}

	public override int TaxOn( long steamId, int amount )
	{
		var governance = SingletonComponent<Governance>.Current;
		if ( amount <= 1 || !Config.Current.Game.GovernanceTaxEnabled || !governance.IsValid() || governance.TaxRate <= 0f ) return 0;
		if ( governance.IsExemptFromTax( Find( steamId ) ) ) return 0;
		return Math.Clamp( (int)((double)amount * governance.TaxRate), 0, amount - 1 );
	}

	public override void CollectTax( int amount )
	{
		var governance = SingletonComponent<Governance>.Current;
		if ( amount > 0 && governance.IsValid() ) governance.AddToGovernmentBalance( (uint)amount );
	}

	static List<Player> Police() => GameUtils.GetPlayersByJobTag( JobTag.Police ).Where( x => x.IsValid() && x.IsConnected ).ToList();

	public override int PoliceCount() => Police().Count;

	// Breen ne trouve pas les méthodes d'extension de DXRP sur un DTO : appel direct de la classe statique.
	public override bool IsPolice( long steamId )
	{
		var player = Find( steamId );
		return player.IsValid() && player.Job != null && GameModeJobDtoExtensions.HasTag( player.Job, JobTag.Police );
	}

	public override bool IsGovernment( long steamId )
	{
		var player = Find( steamId );
		return player.IsValid() && player.Job != null && GameModeJobDtoExtensions.IsGovernmentRole( player.Job );
	}

	// L'hôte d'une partie locale, ou un rang DXRP qui peut gérer l'économie.
	public override bool IsAdmin( long steamId )
	{
		var player = Find( steamId );
		if ( !player.IsValid() ) return false;
		if ( Connection.All.Any( x => x.Id == player.ConnectionId && x.IsHost ) ) return true;
		return RankSystem.HasPermission( steamId, Permission.ManageEconomy );
	}

	public override void AlertPolice( Vector3 position, string label )
	{
		var officers = Police();
		if ( officers.Count == 0 ) return;
		foreach ( var officer in officers ) PlayerExtensions.Warn( officer, $"ALARME : braquage en cours ({label}) !", 10f );
		var connections = Connection.All.Where( c => officers.Any( p => p.ConnectionId == c.Id ) ).ToList();
		using ( Rpc.FilterInclude( connections ) ) SingletonComponent<GameManager>.Instance.BroadcastPanic( position );
	}

	public override void MarkWanted( long steamId, string reason )
	{
		var governance = SingletonComponent<Governance>.Current;
		var player = Find( steamId );
		if ( governance.IsValid() && player.IsValid() ) governance.SystemWantedHost( player, reason );
	}

	public override void Notify( long steamId, string message, bool success )
	{
		var player = Find( steamId );
		if ( !player.IsValid() ) return;
		if ( success ) PlayerExtensions.Success( player, message, 6f );
		else PlayerExtensions.Error( player, message, 6f );
	}
}
