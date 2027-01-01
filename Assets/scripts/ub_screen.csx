using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

// Écran du distributeur : pages et touches (UbFlow), puis affichage sur la machine (UbScreenPanel).

/// <summary>Une proposition de l'écran, en face d'un bouton gris de la machine.</summary>
public class UbOption
{
	/// <summary>Rangée 0 à 3, de haut en bas.</summary>
	public int Row;
	public bool Right;
	public string Label;
	public Action Pressed;
}

/// <summary>
/// Navigation de l'écran. Ne connaît ni l'affichage ni le réseau, et ne décide de rien : Ask envoie une demande,
/// le serveur répond par SetView.
/// </summary>
public class UbFlow
{
	const int PlayersPerPage = 5;
	public const int HistoryPerPage = 4;

	/// <summary>wait, home, withdraw, deposit, players, transfer, confirm, history, card, busy ou result.</summary>
	public string Page = "wait";
	public string Digits = "";
	public UbContact Target;
	public int Offset;
	public UbView View;
	public string Message;
	public bool Ok;
	/// <summary>Opération, destinataire, montant.</summary>
	public Action<string, string, int> Ask;
	public Action Leave;
	/// <summary>Change à chaque modification : l'affichage se redessine.</summary>
	public int Version;
	double _until;

	public bool Typing => Page == "withdraw" || Page == "deposit" || Page == "transfer";
	public int Amount => Digits.Length == 0 ? 0 : int.Parse( Digits );

	void Go( string page )
	{
		Page = page;
		Version++;
	}

	void Open( string page )
	{
		Digits = "";
		Offset = 0;
		Go( page );
	}

	public void SetView( UbView view, double now )
	{
		View = view;
		if ( !string.IsNullOrEmpty( view.Message ) )
		{
			Message = view.Message;
			Ok = view.Success;
			_until = now + 4;
			Go( "result" );
		}
		else if ( Page == "wait" ) Open( "home" );
		else Version++;
	}

	/// <summary>Retour à l'accueil après un résultat, ou si le serveur ne répond pas.</summary>
	public void Tick( double now )
	{
		if ( Page == "busy" && now > _until )
		{
			Message = "Pas de réponse. Vérifiez votre solde.";
			Ok = false;
			_until = now + 3;
			Go( "result" );
		}
		else if ( Page == "result" && now > _until ) Finish();
	}

	void Finish()
	{
		if ( View == null || !View.Ready ) Leave();
		else Open( "home" );
	}

	void Send( string kind, string target, int amount )
	{
		_until = RealTime.Now + 10;
		Go( "busy" );
		Ask( kind, target, amount );
	}

	public void Digit( string digit )
	{
		if ( !Typing ) return;
		var next = (Digits + digit).TrimStart( '0' );
		if ( next.Length > 7 ) return;
		Digits = next;
		Version++;
	}

	public void Erase()
	{
		if ( !Typing || Digits.Length == 0 ) return;
		Digits = Digits.Substring( 0, Digits.Length - 1 );
		Version++;
	}

	public void Clear()
	{
		if ( !Typing ) return;
		Digits = "";
		Version++;
	}

	public void Enter()
	{
		if ( Page == "result" ) Finish();
		else if ( Page == "confirm" ) Send( "transfer", Target.Id, Amount );
		else if ( Typing && Amount > 0 )
		{
			if ( Page == "transfer" ) Go( "confirm" );
			else Send( Page, "", Amount );
		}
	}

	public void Cancel()
	{
		if ( Page == "busy" ) return;
		if ( Page == "result" ) Finish();
		else if ( Page == "confirm" ) Go( "transfer" );
		else if ( Page == "transfer" ) Open( "players" );
		else if ( Page == "home" || Page == "wait" ) Leave();
		else Open( "home" );
	}

	void Preset( long amount )
	{
		Digits = amount <= 0 ? "" : Math.Min( amount, 9999999 ).ToString();
		Version++;
	}

	void Scroll( int offset )
	{
		Offset = Math.Max( 0, offset );
		Version++;
	}

	static void Add( List<UbOption> options, int row, bool right, string label, Action pressed ) =>
		options.Add( new UbOption { Row = row, Right = right, Label = label, Pressed = pressed } );

	public List<UbOption> Options()
	{
		var options = new List<UbOption>();
		if ( Page == "home" && View.HasCard )
		{
			if ( !View.Blocked )
			{
				Add( options, 1, false, "Retirer", () => Open( "withdraw" ) );
				Add( options, 2, false, "Déposer", () => Open( "deposit" ) );
				Add( options, 3, false, "Virer", () => Open( "players" ) );
			}
			Add( options, 1, true, "Historique", () => Open( "history" ) );
			Add( options, 2, true, "Ma carte", () => Open( "card" ) );
			Add( options, 3, true, "Terminer", () => Leave() );
		}
		else if ( Page == "home" )
		{
			if ( !View.SellerNearby ) Add( options, 3, false, View.CardPrice > 0 ? $"Carte : {UbText.Money( View.CardPrice )}" : "Obtenir une carte", () => Send( "card", "", 0 ) );
			Add( options, 3, true, "Terminer", () => Leave() );
		}
		else if ( Typing )
		{
			long all = Page != "deposit" ? View.Bank : View.DepositLimit > 0 ? Math.Min( View.Cash, View.DepositLimit ) : View.Cash;
			Add( options, 1, false, UbText.Money( 100 ), () => Preset( 100 ) );
			Add( options, 2, false, UbText.Money( 500 ), () => Preset( 500 ) );
			Add( options, 3, false, UbText.Money( 1000 ), () => Preset( 1000 ) );
			Add( options, 1, true, UbText.Money( 5000 ), () => Preset( 5000 ) );
			Add( options, 2, true, "Tout", () => Preset( all ) );
			Add( options, 3, true, Page == "withdraw" ? "Retirer" : Page == "deposit" ? "Déposer" : "Continuer", () => Enter() );
		}
		else if ( Page == "players" )
		{
			for ( int i = 0; i < PlayersPerPage && Offset + i < View.Players.Count; i++ )
			{
				var player = View.Players[Offset + i];
				Add( options, 1 + i % 3, i >= 3, UbText.Short( player.Name, 15 ), () =>
				{
					Target = player;
					Open( "transfer" );
				} );
			}
			if ( View.Players.Count > PlayersPerPage ) Add( options, 3, true, "Suivants", () => Scroll( Offset + PlayersPerPage < View.Players.Count ? Offset + PlayersPerPage : 0 ) );
		}
		else if ( Page == "confirm" )
		{
			Add( options, 3, false, "Corriger", () => Cancel() );
			Add( options, 3, true, "Confirmer", () => Enter() );
		}
		else if ( Page == "history" )
		{
			if ( Offset > 0 ) Add( options, 3, false, "Plus récentes", () => Scroll( Offset - HistoryPerPage ) );
			if ( Offset + HistoryPerPage < View.History.Count ) Add( options, 3, true, "Plus anciennes", () => Scroll( Offset + HistoryPerPage ) );
		}
		return options;
	}

	/// <summary>Appuie sur un bouton gris, ou sur la proposition qui est en face.</summary>
	public bool Press( int row, bool right )
	{
		foreach ( var option in Options() )
			if ( option.Row == row && option.Right == right )
			{
				option.Pressed();
				return true;
			}
		return false;
	}
}

public static class UbText
{
	public static string Money( long value ) => value.ToString( "N0", System.Globalization.CultureInfo.InvariantCulture ).Replace( ',', ' ' ) + " $";
	public static string Short( string text, int size ) => text == null ? "" : text.Length <= size ? text : text.Substring( 0, size - 1 ) + "…";

	public static string When( long date )
	{
		long shift = (long)Math.Round( (DateTime.Now - DateTime.UtcNow).TotalSeconds );
		return DateTimeOffset.FromUnixTimeSeconds( date + shift ).ToString( "dd/MM HH:mm" );
	}

	public static string Kind( UbEntry entry )
	{
		var kind = entry.Kind;
		if ( kind == "deposit" ) return "Dépôt";
		if ( kind == "withdraw" ) return "Retrait";
		if ( kind == "transfer" ) return $"Virement à {entry.Other}";
		if ( kind == "received" ) return $"Reçu de {entry.Other}";
		if ( kind == "card" ) return string.IsNullOrEmpty( entry.Other ) ? "Carte bancaire" : $"Carte {entry.Other}";
		if ( kind == "create" ) return $"Création de {entry.Other}";
		if ( kind == "move" ) return $"Déplacement de {entry.Other}";
		if ( kind == "edit" ) return $"Réglage de {entry.Other}";
		if ( kind == "delete" ) return $"Suppression de {entry.Other}";
		if ( kind == "block" ) return $"Carte bloquée : {entry.Other}";
		if ( kind == "unblock" ) return $"Carte débloquée : {entry.Other}";
		if ( kind == "atmoff" ) return "Distributeur hors service";
		if ( kind == "atmon" ) return "Distributeur remis en service";
		if ( kind == "dirty" ) return "Argent sale reçu";
		if ( kind == "clean" ) return "Argent propre rendu";
		if ( kind == "launder" ) return "Blanchiment";
		if ( kind == "robbery" ) return string.IsNullOrEmpty( entry.Other ) ? "Butin" : $"Butin : {entry.Other}";
		if ( kind == "payment" ) return $"Payé à {entry.Other}";
		if ( kind == "sale" ) return $"Vente à {entry.Other}";
		if ( kind == "interest" ) return "Intérêts";
		if ( kind == "settle" ) return $"Opération réglée : {entry.Other}";
		if ( kind == "fund" ) return string.IsNullOrEmpty( entry.Other ) ? "Billets remis" : $"Remis à {entry.Other}";
		if ( kind == "takeback" ) return string.IsNullOrEmpty( entry.Other ) ? "Billets repris" : $"Repris à {entry.Other}";
		return kind;
	}

	public static string Percent( double value ) => value.ToString( "0.##", System.Globalization.CultureInfo.InvariantCulture ).Replace( '.', ',' ) + " %";
	public static string Status( string status ) => status == "done" ? "" : status == "settled" ? "réglé" : status == "cancelled" ? "annulé" : status == "refunded" ? "remboursé" : "à vérifier";

	/// <summary>Sens vu du compte en banque : 1 entrée, -1 sortie, 0 sans effet sur le compte.</summary>
	public static int Sign( string kind ) => kind == "deposit" || kind == "received" || kind == "sale" || kind == "interest" ? 1 : kind == "withdraw" || kind == "transfer" || kind == "payment" || kind == "card" ? -1 : 0;
}

/// <summary>
/// Géométrie du modèle atm/atm.vmdl, mesurée sur le modèle : face avant vers +X, droite du joueur vers +Y.
/// Transforme le rayon de la souris en touche.
/// </summary>
public static class UbAtmModel
{
	public const float Width = 780f;
	public const float Height = 500f;
	/// <summary>Taille d'un pixel de l'écran dans le monde.</summary>
	public const float Pixel = 0.0257f;

	public static Vector3 Screen() => new Vector3( -4f, 0.17f, 54.85f );
	public static Vector3 Normal() => new Vector3( 0.976f, 0f, 0.217f );
	static Vector3 Up() => new Vector3( -0.217f, 0f, 0.976f );
	/// <summary>Centre vertical d'une rangée de boutons, en pixels.</summary>
	public static float RowY( int row ) => 102f + row * 97f;

	public static Vector3 CardSlot() => new Vector3( -1.3f, 6.1f, 45.6f );
	public static Vector3 CashSlot() => new Vector3( 11.6f, 0.2f, 36f );

	public static bool Hit( Vector3 origin, Vector3 direction, Vector3 point, Vector3 normal, Vector3[] result )
	{
		float speed = Vector3.Dot( direction, normal );
		if ( speed > -0.001f ) return false;
		float distance = Vector3.Dot( point - origin, normal ) / speed;
		if ( distance <= 0f ) return false;
		result[0] = origin + direction * distance;
		return true;
	}

	/// <summary>
	/// « G0 » à « G3 », « D0 » à « D3 » pour les propositions et les boutons gris, « retour » pour le bas de l'écran,
	/// « 0 » à « 9 », « CANCEL », « CLEAR », « ENTER » pour le pavé. null ailleurs. Rayon dans le repère de la machine.
	/// </summary>
	public static string KeyAt( Vector3 origin, Vector3 direction )
	{
		var hit = new Vector3[1];
		if ( Hit( origin, direction, Screen(), Normal(), hit ) )
		{
			var offset = hit[0] - Screen();
			float x = Width / 2f + offset.y / Pixel;
			float y = Height / 2f - Vector3.Dot( offset, Up() ) / Pixel;
			if ( x >= 0f && x <= Width && y > 446f && y <= Height ) return "retour";
			bool left = x >= -130f && x <= 280f;
			bool right = x >= 500f && x <= 910f;
			if ( left || right )
				for ( int row = 0; row < 4; row++ )
					if ( MathF.Abs( y - RowY( row ) ) <= 40f ) return (left ? "G" : "D") + row;
			if ( x >= 0f && x <= Width && y >= 0f && y <= Height ) return null;
		}
		if ( !Hit( origin, direction, new Vector3( 2.66f, 0f, 43.02f ), new Vector3( 0.147f, 0f, 0.989f ), hit ) ) return null;
		var at = hit[0];
		int line = -1;
		for ( int i = 0; i < 4; i++ ) if ( MathF.Abs( at.x - (1.26f + i * 1.37f) ) <= 0.68f ) line = i;
		if ( line < 0 ) return null;
		if ( at.y >= -2.5f && at.y <= 0.4f ) return line == 0 ? "CANCEL" : line == 1 ? "CLEAR" : line == 2 ? "ENTER" : null;
		int column = at.y >= -8.3f && at.y < -6.4f ? 0 : at.y >= -6.4f && at.y < -4.55f ? 1 : at.y >= -4.55f && at.y <= -2.9f ? 2 : -1;
		if ( column < 0 ) return null;
		if ( line == 3 ) return column == 1 ? "0" : null;
		return (line * 3 + column + 1).ToString();
	}
}

/// <summary>Écran posé sur la machine, chez chaque joueur. Seul celui qui l'utilise y voit son compte.</summary>
public class UbAtmScreen : PanelComponent
{
	public UbAtm Atm;
	UbScreenPanel _panel;

	protected override void OnUpdate()
	{
		if ( !Panel.IsValid() || !Atm.IsValid() ) return;
		if ( !_panel.IsValid() )
		{
			_panel = new UbScreenPanel();
			_panel.Parent = Panel;
		}
		_panel.Show( Atm.Flow, Atm.Idle(), Atm.Hover );
	}
}

public class UbScreenPanel : Panel
{
	string _shown;
	string _hover;

	public UbScreenPanel()
	{
		StyleSheet.Parse( UbScreenStyles.Sheet );
		AddClass( "ub-atm" );
	}

	static Panel MakeBox( Panel parent, string classes )
	{
		var panel = new Panel();
		panel.Parent = parent;
		panel.AddClass( classes );
		return panel;
	}

	static Label Text( Panel parent, string classes, string text )
	{
		var label = new Label();
		label.Parent = parent;
		label.AddClass( classes );
		label.Text = text;
		return label;
	}

	/// <summary>flow est null quand personne n'utilise la machine depuis cet ordinateur : idle est alors affiché.</summary>
	public void Show( UbFlow flow, string idle, string hover )
	{
		var state = flow == null ? idle : $"{flow.Page}#{flow.Version}";
		if ( state != _shown )
		{
			_shown = state;
			_hover = null;
			DeleteChildren( true );
			if ( flow == null ) DrawIdle( idle );
			else Draw( flow );
		}
		if ( hover == _hover ) return;
		_hover = hover;
		foreach ( var child in Children ) if ( child.HasClass( "option" ) || child.HasClass( "foot" ) ) child.SetClass( "hover", hover != null && child.HasClass( "key-" + hover ) );
	}

	void DrawIdle( string idle )
	{
		Text( this, "brand", "UNION BANK" );
		Text( this, "idle", idle );
	}

	void Draw( UbFlow flow )
	{
		var view = flow.View;
		var page = flow.Page;
		var head = MakeBox( this, "head" );
		Text( head, "logo", "UNION BANK" );
		if ( view != null && view.Name != null ) Text( head, "who", UbText.Short( view.Name, 22 ) );

		if ( page == "wait" || page == "busy" ) Text( this, "center", page == "wait" ? "Lecture de la carte..." : "Opération en cours..." );
		else if ( page == "result" )
		{
			var box = MakeBox( this, flow.Ok ? "result ok" : "result bad" );
			Text( box, "verdict", flow.Ok ? "Opération réussie" : "Opération refusée" );
			Text( box, "reason", flow.Message );
		}
		else if ( page == "home" )
		{
			Text( this, "cap", view.HasCard ? "Solde du compte" : "Aucune carte bancaire" );
			Text( this, "big", view.HasCard ? UbText.Money( view.Bank ) : "Carte requise" );
			if ( view.HasCard ) Middle( "En liquide", UbText.Money( view.Cash ) );
			else if ( view.SellerNearby ) Text( this, "warning", "Achetez une carte au conseiller de la banque." );
			if ( view.Blocked ) Text( this, "warning", "Carte bloquée : adressez-vous à la banque." );
		}
		else if ( flow.Typing )
		{
			Text( this, "cap", page == "withdraw" ? "Montant à retirer" : page == "deposit" ? "Montant à déposer" : $"Montant pour {UbText.Short( flow.Target.Name, 20 )}" );
			Text( this, flow.Amount == 0 ? "big empty" : "big", UbText.Money( flow.Amount ) );
			if ( page == "deposit" && view.DepositLimit > 0 ) Text( this, "limit", $"Carte {UbCards.Name( view.Tier )} : maximum {UbText.Money( view.DepositLimit )}" );
			Middle( page == "deposit" ? "En liquide" : "Sur le compte", UbText.Money( page == "deposit" ? view.Cash : view.Bank ) );
		}
		else if ( page == "players" )
		{
			Text( this, "cap", "Virement" );
			Text( this, "big", view.Players.Count == 0 ? "Aucun autre joueur" : "À qui ?" );
		}
		else if ( page == "confirm" )
		{
			Text( this, "cap", $"Virement à {UbText.Short( flow.Target.Name, 28 )}" );
			Text( this, "big", UbText.Money( flow.Amount ) );
			Text( this, "warning", "Un virement ne peut pas être annulé." );
		}
		else if ( page == "card" ) DrawCard( view );
		else if ( page == "history" ) DrawHistory( flow );

		foreach ( var option in flow.Options() )
		{
			var key = (option.Right ? "D" : "G") + option.Row;
			var button = Text( this, $"option row{option.Row} {(option.Right ? "right" : "left")} key-{key}", option.Label );
			if ( (flow.Typing && option.Row == 3 && option.Right) || (page == "confirm" && option.Right) ) button.AddClass( "main" );
		}
		if ( page == "busy" || page == "wait" ) return;
		Text( this, "foot key-retour", page == "home" ? "CANCEL : reprendre la carte" : flow.Typing ? "Tapez le montant sur le pavé. CANCEL : retour" : "CANCEL : retour" );
	}

	void Middle( string title, string value )
	{
		var box = MakeBox( this, "middle" );
		Text( box, "small", title );
		Text( box, "value", value );
	}

	void DrawCard( UbView view )
	{
		var card = MakeBox( this, "card " + UbCards.Style( view.Tier ) );
		Text( card, "cardbank", $"UNION BANK  {UbCards.Name( view.Tier )}" );
		MakeBox( card, "chip" );
		Text( card, "number", $"••••  ••••  ••••  {view.Digits}" );
		Text( card, "holder", UbText.Short( view.Name, 24 ) );
		Text( this, view.Blocked ? "cardstate bad" : "cardstate", view.Blocked ? "Carte bloquée" : $"Dépôt max {UbText.Money( view.DepositLimit )}" );
		if ( view.Interest > 0 ) Text( this, "gain", $"Intérêts : {UbText.Percent( view.Interest )} toutes les {view.InterestMinutes} min" );
	}

	void DrawHistory( UbFlow flow )
	{
		var list = MakeBox( this, "list" );
		var history = flow.View.History;
		if ( history.Count == 0 ) Text( list, "center", "Aucune opération." );
		for ( int i = flow.Offset; i < history.Count && i < flow.Offset + UbFlow.HistoryPerPage; i++ )
		{
			var entry = history[i];
			var line = MakeBox( list, "entry" );
			var left = MakeBox( line, "about" );
			Text( left, "what", UbText.Short( UbText.Kind( entry ), 30 ) );
			var status = UbText.Status( entry.Status );
			Text( left, "small", UbText.When( entry.Date ) + (status == "" ? "" : " · " + status) );
			int sign = entry.Status == "done" ? UbText.Sign( entry.Kind ) : 0;
			Text( line, sign > 0 ? "sum in" : "sum", (sign > 0 ? "+ " : sign < 0 ? "- " : "") + UbText.Money( entry.Amount ) );
		}
	}
}

public static class UbScreenStyles
{
	// Bleu de l'enseigne du modèle. Les rangées tombent en face des boutons gris (UbAtmModel.RowY).
	public const string Sheet = @"
.ub-atm {
	position: absolute; width: 780px; height: 500px; overflow: hidden;
	background-color: #0b4f97; color: #ffffff; font-family: Poppins; font-size: 24px;

	.brand { position: absolute; width: 780px; top: 150px; justify-content: center; text-align: center; font-size: 76px; font-weight: 800; }
	.idle { position: absolute; width: 780px; top: 262px; justify-content: center; text-align: center; font-size: 34px; color: #bfe0ff; }

	.head { position: absolute; left: 0; top: 0; width: 780px; height: 50px; padding: 0 30px; background-color: #083a72; justify-content: space-between; align-items: center; }
	.logo { font-size: 24px; font-weight: 800; }
	.who { font-size: 22px; color: #bfe0ff; }
	.cap { position: absolute; width: 780px; top: 58px; justify-content: center; text-align: center; font-size: 24px; color: #bfe0ff; }
	.big { position: absolute; width: 780px; top: 84px; justify-content: center; text-align: center; font-size: 56px; font-weight: 700; }
	.empty { color: #6fa9df; }
	.center { position: absolute; width: 780px; top: 220px; justify-content: center; text-align: center; font-size: 36px; }
	.middle { position: absolute; left: 280px; width: 220px; top: 255px; flex-direction: column; align-items: center; }
	.small { font-size: 20px; color: #bfe0ff; }
	.value { font-size: 28px; font-weight: 600; }
	.warning { position: absolute; width: 780px; top: 205px; justify-content: center; text-align: center; font-size: 26px; color: #ffe08a; }

	.option { position: absolute; width: 272px; height: 74px; align-items: center; font-size: 30px; font-weight: 600; background-color: #1f78cf; }
	.left { left: 0; padding-left: 30px; justify-content: flex-start; border-radius: 0 12px 12px 0; }
	.right { left: 508px; padding-right: 30px; justify-content: flex-end; text-align: right; border-radius: 12px 0 0 12px; }
	.row0 { top: 65px; }
	.row1 { top: 162px; }
	.row2 { top: 259px; }
	.row3 { top: 356px; }
	.hover { background-color: #ffffff; color: #0b4f97; }
	.main { background-color: #1f9d62; }
	.main.hover { background-color: #ffffff; color: #14774a; }
	.foot { position: absolute; left: 0; top: 446px; width: 780px; height: 54px; justify-content: center; align-items: center; font-size: 22px; text-align: center; color: #bfe0ff; background-color: #083a72; }
	.foot.hover { background-color: #ffffff; color: #0b4f97; }

	.result { position: absolute; left: 60px; top: 120px; width: 660px; height: 250px; padding: 20px; flex-direction: column; justify-content: center; align-items: center; border-radius: 16px; }
	.ok { background-color: #14774a; }
	.bad { background-color: #a8322f; }
	.verdict { font-size: 42px; font-weight: 700; }
	.reason { margin-top: 10px; font-size: 27px; text-align: center; white-space: normal; }

	.card { position: absolute; left: 225px; top: 78px; width: 330px; height: 208px; padding: 20px; flex-direction: column; justify-content: space-between; border-radius: 16px; background-color: #10223a; }
	.limit { position: absolute; left: 280px; width: 220px; top: 168px; text-align: center; white-space: normal; font-size: 19px; color: #ffe08a; justify-content: center; }
	.iron { background-color: #5a6470; }
	.gold { background-color: #a87a1c; }
	.diamond { background-color: #1a8fa8; }
	.cardbank { font-size: 24px; font-weight: 800; }
	.chip { width: 44px; height: 32px; border-radius: 6px; background-color: #e0b75a; }
	.number { font-size: 24px; }
	.holder { font-size: 20px; color: #bfe0ff; }
	.cardstate { position: absolute; left: 225px; top: 316px; width: 330px; height: 50px; justify-content: center; align-items: center; border-radius: 25px; font-size: 25px; text-align: center; background-color: #14774a; }
	.cardstate.bad { background-color: #a8322f; }

	.gain { position: absolute; left: 0; top: 384px; width: 780px; justify-content: center; text-align: center; font-size: 24px; color: #8df0b9; }

	.list { position: absolute; left: 30px; top: 58px; width: 720px; height: 292px; flex-direction: column; }
	.list .center { left: 0; width: 720px; top: 110px; }
	.entry { width: 720px; height: 72px; justify-content: space-between; align-items: center; border-bottom: 1px solid #2f74b8; }
	.about { flex-direction: column; }
	.what { font-size: 25px; font-weight: 600; }
	.sum { font-size: 28px; font-weight: 600; }
	.in { color: #8df0b9; }
}
";
}
