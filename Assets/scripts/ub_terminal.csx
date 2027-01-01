using System;
using System.Linq;
using Sandbox;
using Sandbox.UI;
using Dxura.RP.Game;

// Terminal de paiement : le vendeur tape un montant sur la machine, le client le paie avec sa carte.

/// <summary>Ce qu'un joueur voit du terminal.</summary>
public class UbPayView
{
	public string Id { get; set; }
	/// <summary>free : libre, mine : ma demande, pay : à payer.</summary>
	public string State { get; set; }
	public int Number { get; set; }
	public int Amount { get; set; }
	public string Seller { get; set; }
	public long Bank { get; set; }
	public bool HasCard { get; set; }
	public bool Blocked { get; set; }
	public string Message { get; set; }
	public bool Success { get; set; }
}

/// <summary>Pages et touches du terminal. Ne décide de rien : Ask envoie une demande, le serveur répond par SetView.</summary>
public class UbTillFlow
{
	/// <summary>wait, amount, mine, pay, busy ou result.</summary>
	public string Page = "wait";
	public string Digits = "";
	public UbPayView View;
	public string Message;
	public bool Ok;
	/// <summary>bill, cancel ou pay ; numéro de la demande ; montant.</summary>
	public Action<string, int, int> Ask;
	public Action Leave;
	/// <summary>Change à chaque modification : l'affichage se redessine.</summary>
	public int Version;
	double _until;

	public int Amount => Digits.Length == 0 ? 0 : int.Parse( Digits );

	void Go( string page )
	{
		Page = page;
		Version++;
	}

	void Home() => Go( View == null ? "wait" : View.State == "free" ? "amount" : View.State );

	public void SetView( UbPayView view, double now )
	{
		View = view;
		if ( !string.IsNullOrEmpty( view.Message ) )
		{
			Message = view.Message;
			Ok = view.Success;
			_until = now + 3;
			Go( "result" );
		}
		// Une simple mise à jour n'interrompt ni l'attente d'une réponse, ni un résultat.
		else if ( Page != "busy" && Page != "result" ) Home();
	}

	public void Tick( double now )
	{
		if ( now <= _until ) return;
		if ( Page == "busy" )
		{
			Message = "Pas de réponse. Vérifiez votre solde.";
			Ok = false;
			_until = now + 3;
			Go( "result" );
		}
		else if ( Page == "result" ) Finish();
	}

	/// <summary>Après une réussite, la caméra est rendue : le vendeur laisse la place au client.</summary>
	void Finish()
	{
		if ( Ok || View == null ) Leave();
		else Home();
	}

	void Send( string kind, int number, int amount )
	{
		_until = RealTime.Now + 10;
		Go( "busy" );
		Ask( kind, number, amount );
	}

	/// <summary>Ce qui empêche ce client de payer, ou null. Le serveur revérifie tout.</summary>
	public string Problem() => View == null ? null : !View.HasCard ? "Carte bancaire requise" : View.Blocked ? "Carte bloquée" : View.Bank < View.Amount ? "Solde insuffisant" : null;

	public void Press( string key )
	{
		if ( key == null || Page == "busy" ) return;
		if ( Page == "result" ) Finish();
		else if ( key == "CANCEL" )
		{
			if ( Page == "mine" ) Send( "cancel", View.Number, 0 );
			else Leave();
		}
		else if ( key == "ENTER" )
		{
			if ( Page == "amount" && Amount > 0 ) Send( "bill", 0, Amount );
			else if ( Page == "pay" && Problem() == null ) Send( "pay", View.Number, View.Amount );
			else if ( Page == "mine" ) Leave();
		}
		else if ( Page != "amount" ) return;
		else if ( key == "effacer" || key == "CLEAR" )
		{
			Digits = key == "CLEAR" || Digits.Length == 0 ? "" : Digits.Substring( 0, Digits.Length - 1 );
			Version++;
		}
		else
		{
			var next = (Digits + key).TrimStart( '0' );
			if ( next.Length > 7 ) return;
			Digits = next;
			Version++;
		}
	}
}

/// <summary>
/// Géométrie de models/union_bank/noma_tpe.vmdl, mesurée sur le modèle : bas du clavier vers +X, droite du joueur vers +Y.
/// </summary>
public static class UbTillModel
{
	public const float Width = 480f;
	public const float Height = 344f;
	/// <summary>Taille d'un pixel de l'écran dans le monde.</summary>
	public const float Pixel = 0.00649f;

	public static Vector3 Normal() => new Vector3( 0.1045f, 0f, 0.9945f );
	public static Vector3 Screen() => new Vector3( -0.905f, -0.095f, 1.805f ) + Normal() * 0.03f;
	/// <summary>Zone sans contact, derrière l'écran.</summary>
	public static Vector3 Tap() => new Vector3( -2.84f, 0f, 2.12f );

	static readonly string[] Keys = new string[]
	{
		"1", "2", "3", null,
		"4", "5", "6", "CANCEL",
		"7", "8", "9", "effacer",
		null, "0", "00", "ENTER"
	};

	/// <summary>« 0 » à « 9 », « 00 », « CANCEL » (rouge), « effacer » (jaune), « ENTER » (vert). null ailleurs, et pour la virgule et le menu. Rayon dans le repère du terminal.</summary>
	public static string KeyAt( Vector3 origin, Vector3 direction )
	{
		var hit = new Vector3[1];
		if ( !UbAtmModel.Hit( origin, direction, new Vector3( 1.883f, 0f, 1.627f ), Normal(), hit ) ) return null;
		int line = -1;
		for ( int i = 0; i < 4; i++ ) if ( MathF.Abs( hit[0].x - (1.122f + i * 0.7616f) ) <= 0.36f ) line = i;
		int column = -1;
		for ( int i = 0; i < 4; i++ ) if ( MathF.Abs( hit[0].y - (i == 3 ? 1.111f : -1.316f + i * 0.788f) ) <= 0.38f ) column = i;
		return line < 0 || column < 0 ? null : Keys[line * 4 + column];
	}
}

/// <summary>Terminal posé sur un comptoir. Le premier joueur qui tape un montant devient le vendeur, le temps d'un paiement.</summary>
public class UbTerminal : Component, Component.IPressable
{
	/// <summary>Distance au-delà de laquelle le vendeur abandonne sa demande.</summary>
	const float SellerRadius = 300f;

	[Sync( SyncFlags.FromHost )] public int Amount { get; set; }
	[Sync( SyncFlags.FromHost )] public string Seller { get; set; }

	// Côté joueur.
	public UbTillFlow Flow;
	public string Hover;
	GameObject _screen;
	GameObject _card;
	RealTimeSince _cardTime;
	/// <summary>Côté serveur.</summary>
	public readonly UbTill Till = new UbTill();
	RealTimeUntil _check;

	protected override void OnStart()
	{
		if ( Networking.IsDedicatedServer ) return;
		_screen = new GameObject( true, "Écran du terminal" );
		_screen.NetworkMode = NetworkMode.Never;
		_screen.SetParent( GameObject, false );
		_screen.LocalPosition = UbTillModel.Screen();
		_screen.LocalRotation = Rotation.LookAt( UbTillModel.Normal() );
		// Même règle que le distributeur : 0,05 unité par pixel, styles à l'échelle 2.
		_screen.LocalScale = UbTillModel.Pixel / 2f / 0.05f;
		_screen.Components.Create<Sandbox.WorldPanel>().PanelSize = new Vector2( UbTillModel.Width, UbTillModel.Height ) * 2f;
		_screen.Components.Create<UbTerminalScreen>().Terminal = this;
	}

	protected override void OnDestroy()
	{
		if ( _screen.IsValid() ) _screen.Destroy();
		if ( _card.IsValid() ) _card.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( !_card.IsValid() ) return;
		float t = _cardTime;
		if ( t > 1.5f ) { _card.Destroy(); return; }
		// La carte descend sur la zone sans contact, attend, puis repart.
		float away = t < 0.4f ? 1f - t / 0.4f : t > 1.1f ? (t - 1.1f) / 0.4f : 0f;
		_card.LocalPosition = UbTillModel.Tap() + new Vector3( -4f * away, 0f, 0.75f + 3f * away );
		_card.LocalRotation = Rotation.From( 20f + 10f * away, 0f, 0f );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_check ) return;
		_check = 0.5f;
		if ( Till.Waiting )
		{
			long seller = Till.Seller;
			var service = UbService.Find( Scene );
			if ( Till.Expire( UbUse.Near( seller, this, SellerRadius ), RealTime.Now ) && service.IsValid() && service.Bank != null )
				service.Bank.Game.Notify( seller, "Terminal : demande de paiement expirée.", false );
		}
		Refresh();
	}

	/// <summary>Serveur : ce que tout le monde lit sur l'écran.</summary>
	public void Refresh()
	{
		Amount = Till.Amount;
		var player = Till.Waiting ? GameUtils.GetPlayerById( Till.Seller ) : null;
		Seller = player.IsValid() ? player.DisplayName : "";
	}

	public void Sound( string name ) => Sandbox.Sound.Play( name, WorldPosition );

	public bool CanPress( Component.IPressable.Event e ) => UbUse.LocalCanUse();

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e )
	{
		if ( Flow != null ) return null;
		return new Component.IPressable.Tooltip( "Terminal de paiement", "credit_card", Amount > 0 ? $"{UbText.Money( Amount )} à payer à {Seller}" : "Encaisser un client", true, this );
	}

	public bool Press( Component.IPressable.Event e )
	{
		var service = UbService.Find( Scene );
		if ( !UbUse.LocalCanUse() || !service.IsValid() ) return false;
		service.OpenTerminal( this );
		return true;
	}

	// --- Demandes. Le serveur retrouve le joueur par le réseau et vérifie qu'il est devant le terminal.

	[Rpc.Host]
	public void AskView()
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id != 0 ) service.SendPay( this, id, null );
	}

	[Rpc.Host]
	public void AskBill( int amount )
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id == 0 ) return;
		var reply = Till.Ask( service.Bank, id, amount, RealTime.Now );
		Refresh();
		service.SendPay( this, id, reply );
	}

	[Rpc.Host]
	public void AskCancel()
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id == 0 ) return;
		var reply = Till.Cancel( id );
		Refresh();
		service.SendPay( this, id, reply );
	}

	[Rpc.Host]
	public void AskPay( int number, int amount )
	{
		var service = UbService.Find( Scene );
		long id = service.IsValid() ? service.CallerAt( this ) : 0;
		if ( id != 0 ) _ = service.AnswerPay( this, id, Till.Seller, Till.Pay( service.Bank, id, number, amount ) );
	}

	/// <summary>Paiement accepté : la carte passe devant le terminal, visible par tous.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void ShowCard( int tier )
	{
		if ( Networking.IsDedicatedServer ) return;
		if ( _card.IsValid() ) _card.Destroy();
		_card = UbAtmProps.MakeCard( tier );
		_card.SetParent( GameObject, false );
		_cardTime = 0f;
		Sound( "sounds/beep.sound" );
	}
}

/// <summary>Devant un terminal.</summary>
public class UbTerminalSession : UbSession
{
	public UbTerminal Terminal;

	protected override Component Machine() => Terminal;
	protected override bool Open() => Terminal.Flow != null;
	protected override bool Busy() => Terminal.Flow.Page == "busy";
	protected override Vector3 Eye() => new Vector3( 6.4f, -0.05f, 10f );
	protected override Vector3 Look() => new Vector3( 0.7f, -0.05f, 1.6f );
	protected override float Fov() => 62f;
	protected override string KeyAt( Vector3 origin, Vector3 direction ) => UbTillModel.KeyAt( origin, direction );
	protected override void SetHover( string key ) { Terminal.Hover = key; }
	protected override void AskView() => Terminal.AskView();
	protected override void Step() => Terminal.Flow.Tick( RealTime.Now );

	protected override void OnDestroy()
	{
		base.OnDestroy();
		if ( Terminal.IsValid() ) Terminal.Flow = null;
	}

	public override void Press( string key )
	{
		if ( key == null || Terminal.Flow == null ) return;
		Touched = 0f;
		Terminal.Sound( "sounds/beep.sound" );
		Terminal.Flow.Press( key );
	}
}

/// <summary>Écran posé sur le modèle. Seul celui qui s'en sert y voit son compte.</summary>
public class UbTerminalScreen : PanelComponent
{
	public UbTerminal Terminal;
	UbTillPanel _panel;

	protected override void OnUpdate()
	{
		if ( !Panel.IsValid() || !Terminal.IsValid() ) return;
		if ( !_panel.IsValid() )
		{
			_panel = new UbTillPanel();
			_panel.Parent = Panel;
		}
		_panel.Show( Terminal.Flow, Terminal.Amount, Terminal.Seller );
	}
}

public class UbTillPanel : Panel
{
	string _shown;

	public UbTillPanel()
	{
		StyleSheet.Parse( Sheet );
		AddClass( "ub-tpe" );
	}

	/// <summary>flow est null pour ceux qui passent devant : ils voient seulement le montant demandé.</summary>
	public void Show( UbTillFlow flow, int amount, string seller )
	{
		var state = flow == null ? $"{amount}#{seller}" : $"{flow.Page}#{flow.Version}";
		if ( state == _shown ) return;
		_shown = state;
		DeleteChildren( true );
		SetClass( "idle", flow == null && amount <= 0 );
		SetClass( "good", flow != null && flow.Page == "result" && flow.Ok );
		SetClass( "wrong", flow != null && flow.Page == "result" && !flow.Ok );
		if ( flow == null )
		{
			if ( amount > 0 ) Lines( "À payer", UbText.Money( amount ), $"à {UbText.Short( seller, 20 )}", "E : payer par carte" );
			else Lines( "UNION BANK", "Bienvenue", "Paiement par carte", "" );
			return;
		}
		var view = flow.View;
		if ( flow.Page == "wait" || flow.Page == "busy" ) Lines( "", "", flow.Page == "wait" ? "Connexion..." : "Veuillez patienter...", "" );
		else if ( flow.Page == "result" ) Lines( flow.Ok ? "C'est bon" : "Refusé", "", flow.Message, "" );
		else if ( flow.Page == "amount" ) Lines( "Montant à encaisser", UbText.Money( flow.Amount ), "", "Vert : valider   Jaune : effacer" );
		else if ( flow.Page == "mine" ) Lines( "En attente du client", UbText.Money( view.Amount ), "", "Rouge : annuler   Vert : fermer" );
		else
		{
			var problem = flow.Problem();
			Lines( $"À payer à {UbText.Short( view.Seller, 20 )}", UbText.Money( view.Amount ), problem ?? $"Votre compte : {UbText.Money( view.Bank )}", problem == null ? "Vert : payer   Rouge : refuser" : "Rouge : fermer" );
		}
	}

	void Lines( string top, string sum, string middle, string foot )
	{
		UbMake.Text( this, "tpe-top", top );
		UbMake.Text( this, "tpe-sum", sum );
		UbMake.Text( this, "tpe-mid", middle );
		UbMake.Text( this, "tpe-foot", foot );
	}

	const string Sheet = @"
.ub-tpe {
	position: absolute; width: 480px; height: 344px; border-radius: 22px; overflow: hidden; background-color: #0b4f97; color: #ffffff; font-family: Poppins;
	.tpe-top { position: absolute; top: 26px; width: 480px; justify-content: center; text-align: center; font-size: 32px; font-weight: 600; color: #bfe0ff; }
	.tpe-sum { position: absolute; top: 80px; width: 480px; justify-content: center; text-align: center; font-size: 72px; font-weight: 700; }
	.tpe-mid { position: absolute; top: 184px; left: 20px; width: 440px; justify-content: center; text-align: center; font-size: 29px; white-space: normal; }
	.tpe-foot { position: absolute; top: 290px; width: 480px; height: 54px; justify-content: center; align-items: center; text-align: center; font-size: 25px; background-color: #083a72; }
}
.ub-tpe.idle { background-color: #14283a; }
.ub-tpe.idle .tpe-foot { background-color: #14283a; }
.ub-tpe.good { background-color: #14774a; }
.ub-tpe.wrong { background-color: #a8322f; }
.ub-tpe.good .tpe-foot { background-color: #14774a; }
.ub-tpe.wrong .tpe-foot { background-color: #a8322f; }
";
}
