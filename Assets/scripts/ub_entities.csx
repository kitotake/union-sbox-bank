using System;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Dxura.RP.Game;

// Les trois objets à poser sur la carte. Le joueur ne fait que demander : tout est revérifié par le serveur.

/// <summary>Distributeur. Un seul joueur à la fois ; son écran, ses boutons et son pavé sont ceux du modèle 3D.</summary>
public class UbAtm : Component, Component.IPressable
{
	/// <summary>SteamID du joueur qui utilise la machine, 0 si elle est libre.</summary>
	[Sync( SyncFlags.FromHost )] public long User { get; set; }
	/// <summary>Niveau de la carte du dernier utilisateur, pour montrer la bonne.</summary>
	[Sync( SyncFlags.FromHost )] public int CardTier { get; set; }
	/// <summary>Mis hors service par un administrateur.</summary>
	[Sync( SyncFlags.FromHost )] public bool Closed { get; set; }
	/// <summary>0 normal, 1 braquage en cours, 2 hors service après un braquage.</summary>
	[Sync( SyncFlags.FromHost )] public int State { get; set; }
	[Sync( SyncFlags.FromHost )] public int Percent { get; set; }
	/// <summary>Secondes avant la fin du braquage ou la remise en service.</summary>
	[Sync( SyncFlags.FromHost )] public int Remaining { get; set; }

	// Côté joueur.
	RealTimeUntil _alarm;
	public UbFlow Flow;
	public string Hover;
	/// <summary>Temps depuis le dernier passage de billets.</summary>
	public RealTimeSince CashTime = 100f;
	GameObject _screen;
	UbAtmProps _props;
	// Côté serveur : la place se libère si le joueur ne donne plus signe de vie.
	double _until;
	readonly UbHeist _heist = new UbHeist();
	RealTimeUntil _check;

	public bool Down => Closed || State != 0;
	public string Key => UbBook.AtmKey( Networking.MapName, WorldPosition );

	public string Idle() => State == 1 ? $"ALARME - Braquage {Percent} %" : Closed ? "Hors service" : State == 2 ? $"Hors service - retour dans {UbBank.Duration( Remaining )}" : User != 0 ? "En cours d'utilisation" : "Insérez votre carte";

	protected override void OnStart()
	{
		if ( Networking.IsDedicatedServer ) return;
		_props = Components.Create<UbAtmProps>();
		_props.Atm = this;
		_screen = new GameObject( true, "Écran Union Bank" );
		_screen.NetworkMode = NetworkMode.Never;
		_screen.SetParent( GameObject, false );
		_screen.LocalPosition = UbAtmModel.Screen();
		_screen.LocalRotation = Rotation.LookAt( UbAtmModel.Normal() );
		// Un panneau posé dans le monde mesure 0,05 unité par pixel et affiche ses styles à l'échelle 2.
		_screen.LocalScale = UbAtmModel.Pixel / 2f / 0.05f;
		_screen.Components.Create<Sandbox.WorldPanel>().PanelSize = new Vector2( UbAtmModel.Width, UbAtmModel.Height ) * 2f;
		_screen.Components.Create<UbAtmScreen>().Atm = this;
	}

	protected override void OnDestroy()
	{
		if ( _screen.IsValid() ) _screen.Destroy();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( User != 0 && RealTime.Now > _until ) User = 0;
		if ( !_check ) return;
		_check = 0.25f;
		var service = UbService.Find( Scene );
		if ( !service.IsValid() || service.Book == null ) return;
		if ( _heist.Running )
		{
			var reply = _heist.Tick( service.Bank, UbUse.Near( _heist.Robber, this, UbHeistRules.Atm( service.Bank.Settings ).Radius ), RealTime.Now );
			if ( reply != null ) service.Bank.Game.Notify( _heist.Robber, reply.Message, reply.Ok );
		}
		int left = service.Book.WaitLeft( Key, UbBank.Now() );
		Closed = service.Book.AtmClosed( Key );
		State = _heist.Running ? 1 : left > 0 ? 2 : 0;
		Percent = _heist.Percent( RealTime.Now );
		Remaining = _heist.Running ? _heist.Remaining( RealTime.Now ) : left;
	}

	protected override void OnUpdate()
	{
		if ( State != 1 || Networking.IsDedicatedServer || !_alarm ) return;
		_alarm = 1.2f;
		Sound( "sounds/interaction/atm-error.sound" );
	}

	public void Sound( string name ) => Sandbox.Sound.Play( name, WorldTransform.PointToWorld( UbAtmModel.Screen() ) );

	public bool CanPress( Component.IPressable.Event e ) => UbUse.LocalCanUse();

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e )
	{
		if ( Flow != null ) return null;
		return new Component.IPressable.Tooltip( "Union Bank", "atm", Down || User != 0 ? Idle() : UbUse.LocalDucks() ? "Braquer le distributeur" : "Utiliser (accroupi : braquer)", !Down && User == 0, this );
	}

	public bool Press( Component.IPressable.Event e )
	{
		var service = UbService.Find( Scene );
		if ( !UbUse.LocalCanUse() || !service.IsValid() || Down || User != 0 ) return false;
		if ( UbUse.LocalDucks() ) AskRob();
		else service.OpenAtm( this );
		return true;
	}

	/// <summary>SteamID du joueur si la machine est à lui, 0 sinon. Il est prévenu si elle est occupée.</summary>
	long Claim( UbService service )
	{
		if ( !service.IsValid() ) return 0;
		long id = service.CallerAt( this );
		if ( id == 0 ) return 0;
		bool down = Closed || _heist.Running || service.Book.WaitLeft( Key, UbBank.Now() ) > 0;
		if ( down || (User != 0 && User != id) )
		{
			service.Deny( id, down ? "Distributeur hors service." : "Distributeur déjà utilisé." );
			return 0;
		}
		CardTier = service.CardTier( id );
		User = id;
		_until = RealTime.Now + 10;
		return id;
	}

	[Rpc.Host]
	public void AskRob()
	{
		var service = UbService.Find( Scene );
		if ( !service.IsValid() ) return;
		long id = service.CallerAt( this );
		if ( id == 0 ) return;
		var refusal = Closed ? "Distributeur hors service." : User != 0 ? "Distributeur déjà utilisé." : null;
		service.StartHeist( _heist, UbHeistRules.Atm( service.Bank.Settings ), refusal, id, this, Key, "Distributeur" );
		_check = 0f;
	}

	[Rpc.Host]
	public void AskView()
	{
		var service = UbService.Find( Scene );
		long id = Claim( service );
		if ( id != 0 ) service.Send( id, null );
	}

	[Rpc.Host]
	public void AskLeave()
	{
		var player = GameUtils.GetPlayerByConnectionId( Rpc.CallerId );
		if ( player.IsValid() && player.SteamId == User ) User = 0;
	}

	[Rpc.Host]
	public void AskCard()
	{
		var service = UbService.Find( Scene );
		long id = Claim( service );
		if ( id == 0 ) return;
		if ( service.Book.HasSeller( Networking.MapName ) ) service.Send( id, UbReply.No( "Achetez votre carte au conseiller de la banque." ) );
		else _ = service.Answer( id, service.Bank.BuyCard( id, 0 ) );
	}

	[Rpc.Host]
	public void AskDeposit( int amount )
	{
		var service = UbService.Find( Scene );
		long id = Claim( service );
		if ( id != 0 ) _ = Move( service, id, service.Bank.Deposit( id, amount ), false );
	}

	[Rpc.Host]
	public void AskWithdraw( int amount )
	{
		var service = UbService.Find( Scene );
		long id = Claim( service );
		if ( id != 0 ) _ = Move( service, id, service.Bank.Withdraw( id, amount ), true );
	}

	[Rpc.Host]
	public void AskTransfer( string target, int amount )
	{
		var service = UbService.Find( Scene );
		long id = Claim( service );
		if ( id != 0 ) _ = service.Answer( id, service.Bank.Transfer( id, target, amount ) );
	}

	async Task Move( UbService service, long id, Task<UbReply> operation, bool outwards )
	{
		bool done = await service.Answer( id, operation );
		if ( done && this.IsValid() ) ShowCash( outwards );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void ShowCash( bool outwards )
	{
		if ( !_props.IsValid() ) return;
		_props.Cash( outwards );
		CashTime = 0f;
		Sound( "sounds/interaction/atm-withdraw.sound" );
	}
}

/// <summary>Coffre braquable. Indépendant du braquage officiel de DXRP.</summary>
public class UbVault : Component, Component.IPressable
{
	[Property] public string Label { get; set; } = "Union Bank";

	/// <summary>0 disponible, 1 braquage en cours, 2 en attente.</summary>
	[Sync( SyncFlags.FromHost )] public int State { get; set; }
	[Sync( SyncFlags.FromHost )] public int Percent { get; set; }
	[Sync( SyncFlags.FromHost )] public int Remaining { get; set; }

	readonly UbHeist _heist = new UbHeist();
	RealTimeUntil _check;

	string Key => "coffre:" + UbBook.AtmKey( Networking.MapName, WorldPosition );

	public bool CanPress( Component.IPressable.Event e ) => UbUse.LocalCanUse();

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e )
	{
		var hint = State == 1 ? $"Braquage : {Percent} % ({Remaining} s)" : State == 2 ? $"Coffre fermé encore {Remaining} s" : "Braquer le coffre";
		return new Component.IPressable.Tooltip( $"Coffre - {Label}", "lock", hint, State == 0, this );
	}

	public bool Press( Component.IPressable.Event e )
	{
		if ( State != 0 || !UbUse.LocalCanUse() ) return false;
		AskRob();
		return true;
	}

	[Rpc.Host]
	public void AskRob()
	{
		var service = UbService.Find( Scene );
		if ( !service.IsValid() ) return;
		long id = service.CallerAt( this );
		if ( id != 0 ) service.StartHeist( _heist, UbHeistRules.Vault( service.Bank.Settings ), null, id, this, Key, Label );
		_check = 0f;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_check ) return;
		_check = 0.25f;
		var service = UbService.Find( Scene );
		if ( !service.IsValid() || service.Book == null ) return;
		if ( _heist.Running )
		{
			var reply = _heist.Tick( service.Bank, UbUse.Near( _heist.Robber, this, UbHeistRules.Vault( service.Bank.Settings ).Radius ), RealTime.Now );
			if ( reply != null ) service.Bank.Game.Notify( _heist.Robber, reply.Message, reply.Ok );
		}
		int left = Math.Max( service.Book.WaitLeft( Key, UbBank.Now() ), service.Book.WaitLeft( "coffres", UbBank.Now() ) );
		State = _heist.Running ? 1 : left > 0 ? 2 : 0;
		Percent = _heist.Percent( RealTime.Now );
		Remaining = _heist.Running ? _heist.Remaining( RealTime.Now ) : left;
	}
}

public static class UbUse
{
	public static bool LocalCanUse()
	{
		var me = Player.Local;
		return me.IsValid() && !me.IsDead && !me.InVehicle;
	}

	public static bool LocalDucks()
	{
		var me = Player.Local;
		return me.IsValid() && me.Controller.IsValid() && me.Controller.IsDucking;
	}

	/// <summary>Côté serveur : ce joueur est-il à moins de radius de l'objet ?</summary>
	public static bool Near( long steamId, Component target, float radius )
	{
		var player = GameUtils.GetPlayerById( steamId );
		return player.IsValid() && player.WorldPosition.Distance( target.WorldPosition ) <= radius;
	}
}
