using System;
using Dxura.RP.Game;
using Sandbox;

namespace UnionBank;

/// <summary>Point de blanchiment : un premier E dépose l'argent sale, un second récupère les billets.</summary>
[Title( "Union Bank - Blanchisseur" ), Category( "Union Bank" ), Icon( "local_laundry_service" )]
public sealed class UnionLaunderer : UnionBankInteractable
{
	protected override string Title => "Blanchisseur";
	protected override string Hint => "Déposer l'argent sale / récupérer les billets";

	protected override void OnUse() => RequestUse();

	[Rpc.Host]
	public void RequestUse()
	{
		var player = Caller();
		if ( !CanAct( player ) || Throttled( player ) || !EconomyOpen( player ) ) return;
		if ( player.Job.HasTag( JobTag.Police ) )
		{
			player.Error( "Le blanchisseur ne parle pas à la police." );
			return;
		}

		long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		var settings = Banking.Settings;
		var result = Banking.Launder.Use( player.SteamId, Money( player ), settings, now, out var job );
		switch ( result )
		{
			case LaunderResult.Started:
				player.Success( $"{job.Dirty:N0} $ sales déposés. {job.Payout:N0} $ à récupérer dans {Duration( job.ReadyAt - now )}.", 8f );
				break;
			case LaunderResult.Collected:
				player.Success( $"{job.Payout:N0} $ propres récupérés." );
				break;
			case LaunderResult.Waiting:
				player.Info( $"Pas encore prêt : encore {Duration( job.ReadyAt - now )}." );
				break;
			case LaunderResult.NotEnoughDirty:
				player.Error( $"Il faut au moins {settings.LaunderMinimum:N0} $ d'argent sale." );
				break;
			case LaunderResult.NoRoom:
				player.Error( "Faites de la place dans votre inventaire." );
				break;
			case LaunderResult.NotReady:
				player.Error( "Inventaire pas encore sauvegardé. Réessayez dans un instant." );
				break;
			case LaunderResult.Disabled:
				player.Error( "Le blanchiment est fermé." );
				break;
			default:
				player.Error( "Blanchiment impossible pour le moment." );
				break;
		}
	}

	static string Duration( long seconds ) => seconds >= 60 ? $"{(seconds + 59) / 60} min" : $"{Math.Max( 0, seconds )} s";
}
