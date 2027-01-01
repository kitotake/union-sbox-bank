using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Dxura.RP.Game;
using Dxura.RP.Game.Addons;
using Dxura.RP.Shared;

/// <summary>
/// Point d'entrée. DXRP découvre cette classe grâce à [AddonService], la crée sur le serveur et la réplique
/// aux joueurs. Bank n'existe que sur le serveur.
/// </summary>
[AddonService]
public class UbService : Component, IGameEvents
{
	public UbBank Bank;
	/// <summary>Chargé dès le démarrage : les personnages existent avant la première opération.</summary>
	public UbBook Book;
	readonly Dictionary<string, UbNpc> _npcs = new Dictionary<string, UbNpc>();
	readonly HashSet<string> _badNpcs = new HashSet<string>();
	RealTimeUntil _npcCheck;
	RealTimeUntil _interest;
	bool _paying;
	RealTimeSince _started = 0f;
	readonly Dictionary<long, UbLimiter> _limits = new Dictionary<long, UbLimiter>();

	// Côté joueur.
	public UbAtm OpenedAtm;
	public UbView View;
	public int ViewVersion;
	public UbNpc OpenedNpc;
	public UbDealerView NpcView;
	public UbTerminal OpenedTerminal;
	public UbAdminView AdminView;
	public int WindowVersion;
	GameObject _ui;
	RealTimeUntil _flush;

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		Book = new UbBook( new UbStore() );
		Log.Info( "[Union Bank] banque active" );
	}

	/// <summary>
	/// Le mode (avec ou sans inventaire) est choisi à la première demande d'un joueur, quand tous les addons sont chargés,
	/// puis reste fixe jusqu'au redémarrage : l'argent ne change jamais de place en route.
	/// </summary>
	public void StartHost( UbGame game, UbStore store )
	{
		if ( Bank != null ) return;
		bool items = UbLink.Available();
		UbPurse purse = items ? new UbItemPurse() : new UbPurse();
		purse.Game = game;
		Bank = new UbBank( game, purse, store, UbSettings.Read() );
		if ( Book != null ) Bank.Book = Book;
		Book = Bank.Book;
		Log.Info( items ? "[Union Bank] mode inventaire : cash, dirty_money et bankcard sont des objets"
			: "[Union Bank] mode autonome : portefeuille DXRP, argent sale et carte gérés par la banque" );
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && _npcCheck )
		{
			_npcCheck = 1f;
			SyncNpcs();
		}
		if ( Networking.IsHost && _interest && !_paying && _started > 120f )
		{
			_interest = 30f;
			StartHost( new UbDxrpGame(), new UbStore() );
			_ = PayInterest();
		}
		if ( Bank == null || !_flush ) return;
		_flush = 30f;
		Bank.Journal.Flush();
	}

	async Task PayInterest()
	{
		_paying = true;
		await UbTasks.Finish( Bank.Interest( UbBank.Now() ) );
		_paying = false;
	}

	void IGameEvents.OnGameModeUpdated( GameModeDto before, GameModeDto after )
	{
		if ( Bank != null ) Bank.Settings = UbSettings.Read();
	}

	void IGameEvents.OnPlayerDisconnectHost( long steamId )
	{
		if ( Bank != null ) Bank.Forget( steamId );
		_limits.Remove( steamId );
	}

	protected override void OnDestroy()
	{
		if ( Bank != null ) Bank.Journal.Flush();
		foreach ( var npc in _npcs.Values ) if ( npc.IsValid() ) npc.GameObject.Destroy();
		_npcs.Clear();
		if ( _ui.IsValid() ) _ui.Destroy();
	}

	/// <summary>Fait correspondre les personnages présents au registre : jamais deux fois le même, et seulement ceux de cette carte.</summary>
	public void SyncNpcs()
	{
		if ( Book == null || Book.Data == null ) return;
		var here = Book.Data.Dealers.Where( x => x.Map == Networking.MapName ).ToList();
		foreach ( var id in _npcs.Keys.ToList() )
		{
			if ( _npcs[id].IsValid() && here.Any( x => x.Id == id ) ) continue;
			if ( _npcs[id].IsValid() ) _npcs[id].GameObject.Destroy();
			_npcs.Remove( id );
		}
		foreach ( var dealer in here )
		{
			if ( _npcs.TryGetValue( dealer.Id, out var known ) ) known.Follow( dealer );
			else if ( !_badNpcs.Contains( dealer.Id ) )
			{
				var npc = UbNpc.Spawn( dealer );
				if ( npc.IsValid() ) _npcs[dealer.Id] = npc;
				else _badNpcs.Add( dealer.Id );
			}
		}
	}

	public static UbService Find( Scene scene ) => scene.IsValid() ? scene.GetAllComponents<UbService>().FirstOrDefault() : null;

	// --- Serveur

	/// <summary>
	/// SteamID du joueur qui appelle, s'il est vivant, libre de ses gestes et devant l'objet. 0 sinon.
	/// L'identité vient du réseau, jamais d'un paramètre envoyé par le joueur.
	/// </summary>
	public long CallerAt( Component target )
	{
		if ( !Networking.IsHost || !target.IsValid() ) return 0;
		var player = GameUtils.GetPlayerByConnectionId( Rpc.CallerId );
		if ( !player.IsValid() || !ModalInteractionRange.Contains( player, target ) ) return 0;
		long id = Caller();
		return id != 0 && Bank.Game.CanAct( id ) ? id : 0;
	}

	/// <summary>SteamID du joueur qui appelle, où qu'il soit. 0 s'il est inconnu ou va trop vite.</summary>
	long Caller()
	{
		if ( !Networking.IsHost ) return 0;
		StartHost( new UbDxrpGame(), new UbStore() );
		var player = GameUtils.GetPlayerByConnectionId( Rpc.CallerId );
		if ( !player.IsValid() || player.SteamId <= 0 ) return 0;
		if ( !_limits.TryGetValue( player.SteamId, out var limit ) )
		{
			limit = new UbLimiter();
			_limits[player.SteamId] = limit;
		}
		return limit.TryTake( RealTime.Now ) ? player.SteamId : 0;
	}

	/// <summary>Attend la fin d'une opération du distributeur, puis envoie le résultat au joueur. true si elle a réussi.</summary>
	public async Task<bool> Answer( long steamId, Task<UbReply> operation )
	{
		bool finished = await UbTasks.Finish( operation );
		var reply = UbReply.No( "Erreur de la banque : prévenez un administrateur." );
		if ( finished ) reply = await operation;
		if ( this.IsValid() ) Send( steamId, reply );
		return reply.Ok;
	}

	/// <summary>Même chose devant un personnage.</summary>
	public async Task AnswerNpc( long steamId, string dealerId, Task<UbReply> operation )
	{
		bool finished = await UbTasks.Finish( operation );
		var reply = UbReply.No( "Erreur de la banque : prévenez un administrateur." );
		if ( finished ) reply = await operation;
		if ( this.IsValid() ) SendNpc( steamId, dealerId, reply );
	}

	public void SendNpc( long steamId, string dealerId, UbReply reply )
	{
		var connection = ConnectionOf( steamId );
		if ( connection == null ) return;
		var json = Json.Serialize( UbViews.Dealer( Bank, steamId, dealerId, reply, UbBank.Now() ) );
		using ( Rpc.FilterInclude( connection ) ) ReceiveNpc( json );
	}

	/// <summary>Même chose devant un terminal de paiement. Le vendeur est prévenu aussi, s'il regarde encore le terminal.</summary>
	/// <summary>Niveau de la carte à montrer. Normale si le compte ne peut pas être lu.</summary>
	public int CardTier( long steamId ) => Bank.Account( steamId )?.CardTier ?? 0;

	public async Task AnswerPay( UbTerminal terminal, long client, long seller, Task<UbReply> operation )
	{
		bool finished = await UbTasks.Finish( operation );
		var reply = UbReply.No( "Erreur de la banque : prévenez un administrateur." );
		if ( finished ) reply = await operation;
		if ( !this.IsValid() || !terminal.IsValid() ) return;
		terminal.Refresh();
		SendPay( terminal, client, reply );
		if ( !reply.Ok ) return;
		SendPay( terminal, seller, UbReply.Yes( "Paiement reçu." ) );
		terminal.ShowCard( CardTier( client ) );
	}

	public void SendPay( UbTerminal terminal, long steamId, UbReply reply )
	{
		var connection = ConnectionOf( steamId );
		if ( connection == null ) return;
		var view = UbViews.Pay( Bank, terminal.Till, steamId, reply );
		view.Id = terminal.GameObject.Id.ToString();
		using ( Rpc.FilterInclude( connection ) ) ReceivePay( Json.Serialize( view ) );
	}

	/// <summary>Lance un braquage ou dit pourquoi c'est impossible. refusal : motif déjà connu, ou null.</summary>
	public void StartHeist( UbHeist heist, UbHeistRules rules, string refusal, long steamId, Component target, string key, string label )
	{
		if ( refusal == null ) refusal = heist.Start( Bank, steamId, rules, key, label, RealTime.Now, UbBank.Now() );
		if ( refusal != null )
		{
			Bank.Game.Notify( steamId, refusal, false );
			return;
		}
		Log.Info( $"[Union Bank] {steamId} braque « {label} »." );
		Bank.Game.Notify( steamId, $"Braquage lancé : restez sur place {rules.Seconds} s.", true );
		Bank.Game.AlertPolice( target.WorldPosition, label );
		if ( Bank.Settings.AutoWanted ) Bank.Game.MarkWanted( steamId, $"Braquage : {label}" );
	}

	// --- Console. Chaque action revérifie les droits : avoir la fenêtre ouverte ne donne rien.

	public void OpenConsoleHost( long steamId )
	{
		if ( !Networking.IsHost ) return;
		StartHost( new UbDxrpGame(), new UbStore() );
		if ( Bank.Game.IsAdmin( steamId ) ) SendConsole( steamId, null );
		else Bank.Game.Notify( steamId, "Accès refusé : permission de gestion de l'économie requise.", false );
	}

	void SendConsole( long steamId, UbReply reply )
	{
		var connection = ConnectionOf( steamId );
		if ( connection == null ) return;
		var view = UbViews.Admin( Bank, new UbStore(), steamId, reply );
		if ( view.Allowed )
		{
			view.Map = Networking.MapName;
			foreach ( var atm in Scene.GetAllComponents<UbAtm>() )
				view.Atms.Add( new UbAdminPlace
				{
					Key = atm.Key, Label = $"Distributeur {view.Atms.Count + 1}", Position = Where( atm.WorldPosition ),
					Closed = Book.AtmClosed( atm.Key ) || (atm.State != 1 && Book.WaitLeft( atm.Key, UbBank.Now() ) > 0),
					State = atm.State == 1 ? $"Braquage en cours : {atm.Percent} %" : Book.AtmClosed( atm.Key ) ? "Hors service" : Book.WaitLeft( atm.Key, UbBank.Now() ) > 0 ? $"Braqué, retour dans {UbBank.Duration( Book.WaitLeft( atm.Key, UbBank.Now() ) )}" : atm.User != 0 ? $"Utilisé par {Bank.Game.NameOf( atm.User )}" : "Libre"
				} );
			foreach ( var vault in Scene.GetAllComponents<UbVault>() )
				view.Vaults.Add( new UbAdminPlace
				{
					Key = "", Label = vault.Label, Position = Where( vault.WorldPosition ),
					State = vault.State == 1 ? $"Braquage en cours : {vault.Percent} %" : vault.State == 2 ? $"Fermé encore {vault.Remaining} s" : "Prêt"
				} );
		}
		var json = Json.Serialize( view );
		using ( Rpc.FilterInclude( connection ) ) ReceiveConsole( json );
	}

	static string Where( Vector3 position ) => $"{MathF.Round( position.x )}, {MathF.Round( position.y )}, {MathF.Round( position.z )}";

	[Rpc.Host]
	public void AskConsole( string action, string id, string data )
	{
		long admin = Caller();
		if ( admin == 0 ) return;
		if ( !Bank.Game.IsAdmin( admin ) )
		{
			Bank.Game.Notify( admin, "Accès refusé.", false );
			return;
		}
		var reply = Manage( admin, action, id, data );
		SyncNpcs();
		SendConsole( admin, reply );
	}

	UbReply Manage( long admin, string action, string id, string data )
	{
		var who = Bank.Signature( admin );
		if ( action == "create" || action == "seller" || action == "move" )
		{
			var spot = UbSpot.Ahead( GameUtils.GetPlayerById( admin ) );
			if ( spot == null ) return UbReply.No( "Pas la place devant vous : reculez ou tournez-vous." );
			if ( action == "move" ) return Book.Move( id, Networking.MapName, spot.Position, spot.Yaw, who );
			return Book.Create( Bank.Settings, action == "seller", Networking.MapName, spot.Position, spot.Yaw, who );
		}
		if ( action == "delete" ) return Book.Delete( id, who );
		if ( action == "edit" )
		{
			UbDealer wanted = null;
			try { wanted = Json.Deserialize<UbDealer>( data ); }
			catch ( Exception ) { }
			return Book.Edit( id, wanted, who );
		}
		if ( action == "block" || action == "unblock" )
		{
			if ( !long.TryParse( id, out var target ) || !Bank.Game.Players().Contains( target ) ) return UbReply.No( "Joueur introuvable." );
			bool block = action == "block";
			return !Bank.BlockCard( admin, target, block ) ? UbReply.No( "Enregistrement impossible." ) : UbReply.Yes( block ? "Carte bloquée." : "Carte débloquée." );
		}
		if ( action == "atmoff" || action == "atmon" )
		{
			if ( !Scene.GetAllComponents<UbAtm>().Any( x => x.Key == id ) ) return UbReply.No( "Distributeur introuvable." );
			return Book.SetAtm( id, action == "atmoff", who );
		}
		if ( action == "settle" ) return Bank.Settle( admin, id );
		return null;
	}

	static Connection ConnectionOf( long steamId )
	{
		var player = GameUtils.GetPlayerById( steamId );
		return player.IsValid() ? Connection.All.FirstOrDefault( x => x.Id == player.ConnectionId ) : null;
	}

	public void Send( long steamId, UbReply reply )
	{
		var view = Bank.View( steamId, reply );
		view.SellerNearby = Book.HasSeller( Networking.MapName );
		Send( steamId, view );
	}

	/// <summary>Refus avant même de regarder le compte : Ready reste faux, l'écran se ferme après le message.</summary>
	public void Deny( long steamId, string message ) => Send( steamId, new UbView { Message = message } );

	void Send( long steamId, UbView view )
	{
		var connection = ConnectionOf( steamId );
		if ( connection == null ) return;
		using ( Rpc.FilterInclude( connection ) ) ReceiveView( Json.Serialize( view ) );
	}

	// --- Joueur

	// HostOnly : un joueur ne peut pas imiter le serveur.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void ReceiveView( string json )
	{
		if ( OpenedAtm == null ) return;
		var view = Json.Deserialize<UbView>( json );
		if ( view == null ) return;
		View = view;
		ViewVersion++;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void ReceiveNpc( string json )
	{
		if ( !OpenedNpc.IsValid() ) return;
		var view = Json.Deserialize<UbDealerView>( json );
		if ( view == null || view.Id != OpenedNpc.DealerId ) return;
		NpcView = view;
		WindowVersion++;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void ReceivePay( string json )
	{
		if ( !OpenedTerminal.IsValid() ) return;
		var view = Json.Deserialize<UbPayView>( json );
		if ( view == null || OpenedTerminal.Flow == null || view.Id != OpenedTerminal.GameObject.Id.ToString() ) return;
		OpenedTerminal.Flow.SetView( view, RealTime.Now );
		if ( OpenedTerminal.Flow.Page == "result" && !view.Success ) OpenedTerminal.Sound( "sounds/interaction/atm-error.sound" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void ReceiveConsole( string json )
	{
		var view = Json.Deserialize<UbAdminView>( json );
		if ( view == null || !view.Allowed ) return;
		if ( AdminView == null )
		{
			CloseAtm();
			OpenWindow();
		}
		AdminView = view;
		WindowVersion++;
	}

	public void OpenNpc( UbNpc npc )
	{
		CloseAtm();
		OpenedNpc = npc;
		OpenWindow();
		npc.AskTalk();
	}

	public void OpenTerminal( UbTerminal terminal )
	{
		CloseAtm();
		OpenedTerminal = terminal;
		terminal.Hover = null;
		terminal.Flow = new UbTillFlow
		{
			Leave = () => CloseAtm(),
			Ask = ( kind, number, amount ) =>
			{
				if ( !OpenedTerminal.IsValid() ) return;
				if ( kind == "bill" ) OpenedTerminal.AskBill( amount );
				else if ( kind == "cancel" ) OpenedTerminal.AskCancel();
				else OpenedTerminal.AskPay( number, amount );
			}
		};
		_ui = new GameObject( true, "Union Bank - terminal" );
		_ui.NetworkMode = NetworkMode.Never;
		_ui.Components.Create<ScreenPanel>().ZIndex = 150;
		var session = _ui.Components.Create<UbTerminalSession>();
		session.Service = this;
		session.Terminal = terminal;
		terminal.AskView();
	}

	void OpenWindow()
	{
		_ui = new GameObject( true, "Union Bank - fenêtre" );
		_ui.NetworkMode = NetworkMode.Never;
		_ui.Components.Create<ScreenPanel>().ZIndex = 150;
		_ui.Components.Create<UbWindow>().Service = this;
	}

	public void OpenAtm( UbAtm atm )
	{
		CloseAtm();
		OpenedAtm = atm;
		atm.Hover = null;
		atm.Flow = new UbFlow
		{
			Leave = () => CloseAtm(),
			Ask = ( kind, target, amount ) =>
			{
				if ( !OpenedAtm.IsValid() ) return;
				if ( kind == "withdraw" ) OpenedAtm.AskWithdraw( amount );
				else if ( kind == "deposit" ) OpenedAtm.AskDeposit( amount );
				else if ( kind == "transfer" ) OpenedAtm.AskTransfer( target, amount );
				else OpenedAtm.AskCard();
			}
		};
		_ui = new GameObject( true, "Union Bank - distributeur" );
		_ui.NetworkMode = NetworkMode.Never;
		_ui.Components.Create<ScreenPanel>().ZIndex = 150;
		var session = _ui.Components.Create<UbAtmSession>();
		session.Service = this;
		session.Atm = atm;
		atm.AskView();
	}

	/// <summary>Ferme le distributeur, le personnage ou la console : un seul à la fois.</summary>
	public void CloseAtm()
	{
		OpenedNpc = null;
		NpcView = null;
		if ( OpenedTerminal.IsValid() ) OpenedTerminal.Flow = null;
		OpenedTerminal = null;
		AdminView = null;
		if ( OpenedAtm.IsValid() )
		{
			OpenedAtm.Flow = null;
			OpenedAtm.AskLeave();
		}
		OpenedAtm = null;
		View = null;
		if ( _ui.IsValid() ) _ui.Destroy();
		_ui = null;
	}
}
