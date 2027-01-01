using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.UI;
using Dxura.RP.Game;

/// <summary>
/// Le joueur local devant une machine : caméra rapprochée, joueur immobile, souris et clavier envoyés à la machine.
/// Tout est rendu à la destruction, quelle que soit la raison (touche, mort, éloignement, machine retirée).
/// </summary>
public class UbSession : PanelComponent
{
	const float MoveTime = 0.45f;
	/// <summary>Sans aucune touche, la machine est rendue aux autres.</summary>
	const float IdleTime = 60f;
	public UbService Service;
	protected RealTimeSince Touched;
	CameraComponent _camera;
	Player _player;
	PlayerController _paused;
	bool _lockedCamera;
	bool _lockedSwitch;
	bool _hidHud;
	Transform _from;
	float _fromFov;
	RealTimeSince _opened;
	RealTimeUntil _refresh;
	UbCatcher _catcher;

	// Ce qui change d'une machine à l'autre. Positions dans le repère de la machine.
	protected virtual Component Machine() => null;
	protected virtual bool Open() => false;
	protected virtual bool Busy() => false;
	protected virtual Vector3 Eye() => Vector3.Zero;
	protected virtual Vector3 Look() => Vector3.Zero;
	protected virtual float Fov() => 80f;
	protected virtual string KeyAt( Vector3 origin, Vector3 direction ) => null;
	protected virtual void SetHover( string key ) { }
	protected virtual void AskView() { }
	/// <summary>Peut fermer la session.</summary>
	protected virtual void Step() { }
	public virtual void Press( string key ) { }

	protected override void OnStart()
	{
		_player = Player.Local;
		var main = Scene.Camera;
		if ( !_player.IsValid() || !main.IsValid() || !Machine().IsValid() ) return;
		_from = main.WorldTransform;
		_fromFov = main.FieldOfView;
		_opened = 0f;
		Touched = 0f;
		_refresh = 3f;

		var go = new GameObject( true, "Union Bank - caméra" );
		go.NetworkMode = NetworkMode.Never;
		go.SetParent( GameObject, true );
		_camera = go.Components.Create<CameraComponent>();
		_camera.IsMainCamera = false;
		_camera.Priority = main.Priority + 10;
		_camera.ZNear = 1f;
		_camera.ZFar = main.ZFar;
		_camera.BackgroundColor = main.BackgroundColor;
		Place();

		if ( _player.Controller.IsValid() && _player.Controller.UseInputControls )
		{
			_paused = _player.Controller;
			_paused.UseInputControls = false;
			_paused.WishVelocity = Vector3.Zero;
		}
		if ( !_player.LockCamera ) { _lockedCamera = true; _player.LockCamera = true; }
		// L'inventaire laisse alors les chiffres à la machine.
		if ( !_player.CantSwitch ) { _lockedSwitch = true; _player.CantSwitch = true; }
		if ( !_player.HideHud ) { _hidHud = true; _player.HideHud = true; }
	}

	protected override void OnDestroy()
	{
		if ( _paused.IsValid() ) _paused.UseInputControls = true;
		if ( _player.IsValid() )
		{
			if ( _lockedCamera ) _player.LockCamera = false;
			if ( _lockedSwitch ) _player.CantSwitch = false;
			if ( _hidHud ) _player.HideHud = false;
		}
		if ( Machine().IsValid() ) SetHover( null );
	}

	void Place()
	{
		float t = Math.Clamp( _opened / MoveTime, 0f, 1f );
		t = t * t * (3f - 2f * t);
		var machine = Machine().WorldTransform;
		var eye = machine.PointToWorld( Eye() );
		var target = machine.PointToWorld( Look() );
		_camera.WorldPosition = Vector3.Lerp( _from.Position, eye, t );
		_camera.WorldRotation = Rotation.Slerp( _from.Rotation, Rotation.LookAt( target - eye ), t );
		_camera.FieldOfView = MathX.Lerp( _fromFov, Fov(), t );
	}

	protected override void OnUpdate()
	{
		if ( !Service.IsValid() ) return;
		if ( !UbUse.LocalCanUse() || !Machine().IsValid() || !_camera.IsValid() || !Open() || (Touched > IdleTime && !Busy()) || !ModalInteractionRange.Contains( Player.Local, Machine() ) )
		{
			Service.CloseAtm();
			return;
		}
		Place();
		if ( !_catcher.IsValid() && Panel.IsValid() )
		{
			_catcher = new UbCatcher();
			_catcher.Session = this;
			_catcher.Parent = Panel;
		}
		if ( _refresh )
		{
			_refresh = 3f;
			AskView();
		}
		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			Service.CloseAtm();
			return;
		}
		Step();
		// Step a pu terminer la session.
		if ( !Machine().IsValid() || !Open() ) return;
		var key = KeyUnderMouse();
		SetHover( key );
		if ( _catcher.IsValid() ) _catcher.SetClass( "point", key != null );
		Keyboard();
	}

	string KeyUnderMouse()
	{
		var ray = _camera.ScreenPixelToRay( Mouse.Position );
		var machine = Machine().WorldTransform;
		return KeyAt( machine.PointToLocal( ray.Position ), machine.NormalToLocal( ray.Forward ) );
	}

	public void Click()
	{
		if ( Machine().IsValid() && Open() && _camera.IsValid() ) Press( KeyUnderMouse() );
	}

	void Keyboard()
	{
		for ( int i = 0; i <= 9; i++ )
			if ( Input.Keyboard.Pressed( i.ToString() ) || Input.Keyboard.Pressed( "KP_" + i ) ) Press( i.ToString() );
		if ( Input.Keyboard.Pressed( "ENTER" ) || Input.Keyboard.Pressed( "KP_ENTER" ) ) Press( "ENTER" );
		if ( Input.Keyboard.Pressed( "BACKSPACE" ) ) Press( "effacer" );
		if ( Input.Keyboard.Pressed( "DEL" ) ) Press( "CLEAR" );
	}
}

/// <summary>Devant un distributeur.</summary>
public class UbAtmSession : UbSession
{
	public UbAtm Atm;
	int _seen;

	protected override Component Machine() => Atm;
	protected override bool Open() => Atm.Flow != null;
	protected override bool Busy() => Atm.Flow.Page == "busy";
	protected override Vector3 Eye() => new Vector3( 27f, 0.17f, 64f );
	protected override float Fov() => 80f;
	protected override string KeyAt( Vector3 origin, Vector3 direction ) => UbAtmModel.KeyAt( origin, direction );
	protected override void SetHover( string key ) { Atm.Hover = key; }
	protected override void AskView() => Atm.AskView();

	protected override Vector3 Look()
	{
		// Un coup d'œil vers la fente pendant que les billets passent.
		float cash = Atm.CashTime;
		float look = Math.Clamp( MathF.Min( cash / 0.3f, (1.9f - cash) / 0.4f ), 0f, 1f );
		return Vector3.Lerp( new Vector3( -2f, 0.17f, 51f ), new Vector3( 8f, 0.17f, 46f ), look );
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		if ( Atm.IsValid() ) Atm.Flow = null;
	}

	protected override void Step()
	{
		var flow = Atm.Flow;
		if ( _seen != Service.ViewVersion && Service.View != null )
		{
			_seen = Service.ViewVersion;
			flow.SetView( Service.View, RealTime.Now );
			if ( flow.Page == "result" && !flow.Ok ) Atm.Sound( "sounds/interaction/atm-error.sound" );
		}
		flow.Tick( RealTime.Now );
	}

	public override void Press( string key )
	{
		var flow = Atm.Flow;
		if ( key == null || flow == null ) return;
		Touched = 0f;
		Atm.Sound( "sounds/beep.sound" );
		if ( key == "ENTER" ) flow.Enter();
		else if ( key == "CANCEL" || key == "retour" ) flow.Cancel();
		else if ( key == "CLEAR" ) flow.Clear();
		else if ( key == "effacer" ) flow.Erase();
		else if ( key.Length == 1 ) flow.Digit( key );
		else flow.Press( key[1] - '0', key[0] == 'D' );
	}
}

/// <summary>Panneau invisible qui fait apparaître le curseur et reçoit les clics destinés à la machine.</summary>
public class UbCatcher : Panel
{
	public UbSession Session;

	public UbCatcher()
	{
		StyleSheet.Parse( ".ub-catcher { position: absolute; width: 100%; height: 100%; pointer-events: all; } .ub-catcher.point { cursor: pointer; }" );
		AddClass( "ub-catcher" );
		AddEventListener( "onmousedown", () => { if ( Session.IsValid() ) Session.Click(); } );
	}
}

/// <summary>Carte et billets, visibles par tous les joueurs proches. Purement visuel.</summary>
public class UbAtmProps : Component
{
	public UbAtm Atm;
	GameObject _card;
	/// <summary>La même carte, dans la main du personnage.</summary>
	GameObject _held;
	Player _holder;
	GameObject _cash;
	RealTimeSince _cardTime;
	RealTimeSince _cashTime;
	bool _cashOut;
	/// <summary>0 rien, 1 en main puis insérée, 2 dans la machine, 3 rendue.</summary>
	int _cardState;
	long _user;

	public static GameObject Part( GameObject parent, Vector3 position, Vector3 size, Color color )
	{
		var go = new GameObject( true, "pièce" );
		go.NetworkMode = NetworkMode.Never;
		go.SetParent( parent, false );
		go.LocalPosition = position;
		go.LocalScale = size / 50f;
		var model = go.Components.Create<ModelRenderer>();
		model.Model = Model.Load( "models/dev/box.vmdl" );
		model.MaterialOverride = Material.Load( "materials/default/white.vmat" );
		model.Tint = color;
		return go;
	}

	public static GameObject MakeCard()
	{
		var go = new GameObject( true, "Carte Union Bank" );
		go.NetworkMode = NetworkMode.Never;
		// Longueur X, largeur Y, épaisseur Z.
		Part( go, Vector3.Zero, new Vector3( 3.4f, 2.15f, 0.06f ), new Color( 0.06f, 0.14f, 0.25f ) );
		Part( go, new Vector3( 0.9f, 0f, 0.035f ), new Vector3( 0.5f, 0.42f, 0.03f ), new Color( 0.88f, 0.72f, 0.35f ) );
		Part( go, new Vector3( -0.6f, 0.75f, 0.035f ), new Vector3( 1.7f, 0.22f, 0.03f ), new Color( 0.75f, 0.88f, 1f ) );
		Part( go, new Vector3( -0.2f, -0.6f, 0.035f ), new Vector3( 2.4f, 0.14f, 0.03f ), new Color( 0.55f, 0.65f, 0.75f ) );
		return go;
	}

	GameObject MakeCash()
	{
		var go = new GameObject( true, "Billets" );
		go.NetworkMode = NetworkMode.Never;
		go.SetParent( GameObject, false );
		for ( int i = 0; i < 4; i++ )
			Part( go, new Vector3( i * 0.12f, (i % 2) * 0.1f, i * 0.07f ), new Vector3( 3.2f, 6f, 0.05f ), new Color( 0.16f + i * 0.02f, 0.3f + i * 0.03f, 0.17f ) );
		// Dessin du billet du dessus : cadre clair et médaillon.
		Part( go, new Vector3( 0.36f, 0.1f, 0.25f ), new Vector3( 2.7f, 5.4f, 0.02f ), new Color( 0.42f, 0.56f, 0.38f ) );
		Part( go, new Vector3( 0.36f, 0.1f, 0.265f ), new Vector3( 2.5f, 5.2f, 0.02f ), new Color( 0.22f, 0.36f, 0.21f ) );
		Part( go, new Vector3( 0.36f, 0.1f, 0.28f ), new Vector3( 1.5f, 1.3f, 0.02f ), new Color( 0.5f, 0.64f, 0.45f ) );
		return go;
	}

	public void Cash( bool outwards )
	{
		if ( _cash.IsValid() ) _cash.Destroy();
		_cash = MakeCash();
		_cashOut = outwards;
		_cashTime = 0f;
		MoveCash();
	}

	protected override void OnUpdate()
	{
		if ( !Atm.IsValid() ) return;
		if ( _user != Atm.User )
		{
			bool entering = Atm.User != 0;
			Hold( entering ? Atm.User : _user );
			_user = Atm.User;
			_cardTime = 0f;
			_cardState = entering ? 1 : 3;
			if ( !_card.IsValid() )
			{
				_card = MakeCard();
				_card.SetParent( GameObject, false );
			}
		}
		// En main le temps d'arriver à la fente, ou de la ranger.
		if ( _held.IsValid() && _cardTime > (_cardState == 3 ? 1.6f : 0.9f) ) Release();
		if ( _held.IsValid() && _holder.IsValid() && _holder.Renderer.IsValid() )
		{
			// Main tendue devant lui, paume vers le haut.
			var body = _holder.WorldTransform;
			_holder.Renderer.SetIk( "hand_right", new Transform( body.PointToWorld( new Vector3( 15f, -7f, 47f ) ), body.Rotation * Rotation.From( 0f, 0f, 180f ) ) );
		}
		MoveCard();
		MoveCash();
	}

	protected override void OnDestroy()
	{
		if ( _card.IsValid() ) _card.Destroy();
		Release();
		if ( _cash.IsValid() ) _cash.Destroy();
	}

	void Release()
	{
		if ( !_held.IsValid() ) return;
		_held.Destroy();
		_held = null;
		if ( _holder.IsValid() && _holder.Renderer.IsValid() ) _holder.Renderer.ClearIk( "hand_right" );
		_holder = null;
	}

	void Hold( long steamId )
	{
		Release();
		var player = Scene.GetAllComponents<Player>().FirstOrDefault( x => x.SteamId == steamId );
		if ( !player.IsValid() || !player.Renderer.IsValid() ) return;
		var hand = player.Renderer.GetBoneObject( "hold_R" );
		if ( !hand.IsValid() ) return;
		_holder = player;
		_held = MakeCard();
		_held.SetParent( hand, false );
	}

	void MoveCard()
	{
		if ( !_card.IsValid() ) return;
		// Devant la fente, puis à moitié dedans. La fente descend vers l'arrière.
		var slot = UbAtmModel.CardSlot();
		var away = new Vector3( 0.976f, 0f, 0.217f );
		float t = _cardTime;
		float distance;
		if ( _cardState == 1 )
		{
			distance = t < 0.9f ? 7f : MathX.Lerp( 7f, 0.4f, Math.Clamp( (t - 0.9f) / 0.5f, 0f, 1f ) );
			if ( t > 1.45f ) _cardState = 2;
		}
		else if ( _cardState == 2 ) distance = 0.4f;
		else
		{
			distance = MathX.Lerp( 0.4f, 8f, Math.Clamp( t / 0.5f, 0f, 1f ) );
			if ( t > 0.6f ) { _card.Destroy(); return; }
		}
		_card.LocalPosition = slot + away * distance;
		_card.LocalRotation = Rotation.From( 12.5f, 180f, 0f );
	}

	void MoveCash()
	{
		if ( !_cash.IsValid() ) return;
		float t = _cashTime;
		if ( t > 2.2f ) { _cash.Destroy(); return; }
		float outside = _cashOut ? Math.Clamp( t / 0.5f, 0f, 1f ) : 1f - Math.Clamp( (t - 0.3f) / 0.6f, 0f, 1f );
		_cash.LocalPosition = UbAtmModel.CashSlot() + new Vector3( MathX.Lerp( -2.2f, 1.6f, outside ), 0f, 0f );
	}
}
