using System;

namespace UnionBank;

public sealed class LaunderJob
{
	public int Dirty { get; set; }
	public int Payout { get; set; }
	public long ReadyAt { get; set; }
}

public interface ILaunderStore
{
	/// <summary>false si le fichier existe mais est illisible : on ne doit alors rien écraser.</summary>
	bool TryGet( long steamId, out LaunderJob job );
	bool Save( long steamId, LaunderJob job );
	bool Remove( long steamId );
}

public enum LaunderResult { Started, Collected, Waiting, Disabled, NotReady, NotEnoughDirty, NoRoom, Failed }

/// <summary>Un dossier de blanchiment par joueur, conservé après déconnexion et redémarrage.</summary>
public sealed class LaunderService
{
	readonly ILaunderStore _store;
	public LaunderService( ILaunderStore store ) => _store = store;

	public static int Payout( int dirty, int feePercent ) => (int)((long)dirty * (100 - Math.Clamp( feePercent, 0, 100 )) / 100);

	/// <summary>Récupère le dossier en cours s'il y en a un, sinon en démarre un.</summary>
	public LaunderResult Use( long steamId, IMoneyInventory inventory, BankSettings settings, long now,
		out LaunderJob job )
	{
		job = null;
		if ( !inventory.Ready ) return LaunderResult.NotReady;
		if ( !_store.TryGet( steamId, out var current ) ) return LaunderResult.Failed;
		job = current;
		if ( current != null ) return Collect( steamId, inventory, current, now );

		// Désactiver le blanchiment n'empêche pas de récupérer un dossier déjà ouvert.
		if ( !settings.LaunderingEnabled ) return LaunderResult.Disabled;
		int dirty = Math.Min( inventory.Count( BankItems.DirtyMoney ), settings.LaunderMaximum );
		if ( dirty < settings.LaunderMinimum ) return LaunderResult.NotEnoughDirty;
		int payout = Payout( dirty, settings.LaunderFeePercent );
		if ( payout <= 0 ) return LaunderResult.Disabled;
		if ( !inventory.TryRemove( BankItems.DirtyMoney, dirty ) ) return LaunderResult.Failed;
		job = new LaunderJob { Dirty = dirty, Payout = payout, ReadyAt = now + settings.LaunderDelaySeconds };
		if ( _store.Save( steamId, job ) ) return LaunderResult.Started;
		inventory.TryAdd( BankItems.DirtyMoney, dirty );
		return LaunderResult.Failed;
	}

	LaunderResult Collect( long steamId, IMoneyInventory inventory, LaunderJob job, long now )
	{
		if ( now < job.ReadyAt ) return LaunderResult.Waiting;
		if ( !inventory.CanAdd( BankItems.Cash, job.Payout ) ) return LaunderResult.NoRoom;
		// Le dossier est fermé avant de payer : un arrêt brutal ne peut pas payer deux fois.
		if ( !_store.Remove( steamId ) ) return LaunderResult.Failed;
		if ( inventory.TryAdd( BankItems.Cash, job.Payout ) ) return LaunderResult.Collected;
		_store.Save( steamId, job );
		return LaunderResult.Failed;
	}
}
