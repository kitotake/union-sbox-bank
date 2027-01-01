using System;
using System.Linq;
using Sandbox;
using Dxura.RP.Game;

/// <summary>
/// Blanchisseur ou conseiller de la banque. Créé par le serveur à partir du registre ; chaque joueur habille le corps
/// de son côté. Aucune réserve n'est envoyée ici : elle n'apparaît que dans la réponse faite à un administrateur.
/// </summary>
public class UbNpc : Component, Component.IPressable
{
	[Sync( SyncFlags.FromHost )] public string DealerId { get; set; }
	[Sync( SyncFlags.FromHost )] public string Title { get; set; }
	[Sync( SyncFlags.FromHost )] public int Look { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Open { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Seller { get; set; }

	GameObject _body;
	int _dressed = -1;

	/// <summary>Serveur : crée le personnage dans le monde. null si c'est impossible.</summary>
	public static UbNpc Spawn( UbDealer dealer )
	{
		GameObject go = null;
		try
		{
			go = new GameObject( false, "Union Bank - personnage" );
			var box = go.Components.Create<BoxCollider>();
			box.Scale = new Vector3( 26f, 26f, 72f );
			box.Center = new Vector3( 0f, 0f, 36f );
			box.Static = true;
			var npc = go.Components.Create<UbNpc>();
			npc.DealerId = dealer.Id;
			npc.Follow( dealer );
			go.Enabled = true;
			go.NetworkSpawn();
			return npc;
		}
		catch ( Exception e )
		{
			if ( go.IsValid() ) go.Destroy();
			Log.Error( $"[Union Bank] Personnage non créé : {e.Message}" );
			return null;
		}
	}

	/// <summary>Serveur : recopie le nom, la tenue et la position du registre.</summary>
	public void Follow( UbDealer dealer )
	{
		if ( Title != dealer.Name ) Title = dealer.Name;
		if ( Look != dealer.Look ) Look = dealer.Look;
		if ( Open != dealer.Open ) Open = dealer.Open;
		if ( Seller != dealer.Seller ) Seller = dealer.Seller;
		var place = new Vector3( dealer.X, dealer.Y, dealer.Z );
		if ( Vector3.DistanceBetween( WorldPosition, place ) > 0.5f ) WorldPosition = place;
		WorldRotation = Rotation.FromYaw( dealer.Yaw );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsDedicatedServer || _dressed == Look ) return;
		_dressed = Look;
		if ( _body.IsValid() ) _body.Destroy();
		_body = new GameObject( true, "Corps" );
		_body.NetworkMode = NetworkMode.Never;
		_body.SetParent( GameObject, false );
		var renderer = _body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "models/citizen/citizen.vmdl" );
		renderer.Set( "b_grounded", true );
		foreach ( var name in UbLooks.Clothes( Look ) )
		{
			var piece = new GameObject( true, "Vêtement" );
			piece.NetworkMode = NetworkMode.Never;
			piece.SetParent( _body, false );
			var cloth = piece.Components.Create<SkinnedModelRenderer>();
			cloth.Model = Model.Load( $"models/citizen_clothes/{name}.vmdl" );
			cloth.BoneMergeTarget = renderer;
		}
		// Corps caché sous les vêtements, sinon la peau passe au travers (1 = caché sur ce modèle).
		renderer.SetBodyGroup( "Legs", 1 );
		if ( Look != 1 ) renderer.SetBodyGroup( "Feet", 1 );
		renderer.SetBodyGroup( "Chest", 1 );
	}

	protected override void OnDestroy()
	{
		if ( _body.IsValid() ) _body.Destroy();
	}

	public bool CanPress( Component.IPressable.Event e ) => UbUse.LocalCanUse();

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e ) =>
		new Component.IPressable.Tooltip( Title ?? "", Seller ? "credit_card" : "person", Seller ? "Voir les cartes bancaires" : "Parler", true, this );

	public bool Press( Component.IPressable.Event e )
	{
		var service = UbService.Find( Scene );
		if ( !UbUse.LocalCanUse() || !service.IsValid() ) return false;
		service.OpenNpc( this );
		return true;
	}

	// --- Demandes. Le serveur retrouve le joueur par le réseau et vérifie qu'il est devant le personnage.

	[Rpc.Host]
	public void AskTalk()
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id != 0 ) service.SendNpc( id, DealerId, null );
	}

	[Rpc.Host]
	public void AskCard( int tier )
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id == 0 ) return;
		if ( !Seller || !Open ) service.SendNpc( id, DealerId, UbReply.No( "Le guichet est fermé." ) );
		else _ = service.AnswerNpc( id, DealerId, service.Bank.BuyCard( id, tier ) );
	}

	/// <summary>Dépose de l'argent sale, ou récupère l'argent propre en attente (montant ignoré).</summary>
	[Rpc.Host]
	public void AskLaunder( int amount )
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id != 0 ) _ = service.AnswerNpc( id, DealerId, service.Bank.Launder( id, DealerId, amount, UbBank.Now() ) );
	}

	/// <summary>Administrateur présent devant le blanchisseur : lui remet ses billets, ou en reprend.</summary>
	[Rpc.Host]
	public void AskReserve( int amount, bool give )
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id == 0 ) return;
		if ( give ) _ = service.AnswerNpc( id, DealerId, service.Bank.Fund( id, DealerId, amount ) );
		else _ = service.AnswerNpc( id, DealerId, service.Bank.TakeBack( id, DealerId, amount ) );
	}
}

/// <summary>/bankadmin : ouvre la console. Le serveur vérifie les droits à l'ouverture puis à chaque action.</summary>
public sealed class UbAdminCommand : ICommand
{
	public string Command => "bankadmin";
	public string Help => "Ouvre la console de gestion Union Bank.";

	public bool ExecuteHost( Player caller, string[] args, string raw )
	{
		var service = caller.IsValid() ? UbService.Find( caller.Scene ) : null;
		if ( !service.IsValid() ) return false;
		service.OpenConsoleHost( caller.SteamId );
		return true;
	}
}

/// <summary>Place libre devant un joueur, au sol, tournée vers lui.</summary>
public class UbSpot
{
	public Vector3 Position;
	public float Yaw;

	public static UbSpot Ahead( Player player )
	{
		if ( !player.IsValid() ) return null;
		var forward = player.WorldRotation.Forward.WithZ( 0f ).Normal;
		var start = player.WorldPosition + Vector3.Up * 40f;
		var ahead = player.Scene.Trace.Ray( start, start + forward * 70f ).Radius( 12f ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( ahead.Hit || ahead.StartedSolid ) return null;
		var place = start + forward * 56f;
		var ground = player.Scene.Trace.Ray( place, place - Vector3.Up * 130f ).Radius( 4f ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( !ground.Hit || ground.StartedSolid ) return null;
		return new UbSpot { Position = ground.EndPosition - Vector3.Up * 4f, Yaw = Rotation.LookAt( forward * -1f ).Yaw() };
	}
}
