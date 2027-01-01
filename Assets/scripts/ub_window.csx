using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.UI;
using Dxura.RP.Game;

// Fenêtres construites en code : Breen ne prend pas en charge Razor. Elles affichent ce que le serveur envoie.

/// <summary>Porte la fenêtre du personnage ou la console, et la ferme quand elle n'a plus lieu d'être.</summary>
public class UbWindow : PanelComponent
{
	public UbService Service;
	Panel _root;
	RealTimeUntil _refresh;
	int _shown = -1;

	protected override void OnUpdate()
	{
		if ( !Service.IsValid() || !Panel.IsValid() ) return;
		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			Service.CloseAtm();
			return;
		}
		bool console = Service.AdminView != null;
		var target = Service.OpenedNpc;
		if ( !console && (!UbUse.LocalCanUse() || !target.IsValid() || !ModalInteractionRange.Contains( Player.Local, target )) )
		{
			Service.CloseAtm();
			return;
		}
		if ( !_root.IsValid() )
		{
			_root = console ? new UbConsolePanel( Service ) : new UbNpcPanel( Service );
			_root.Parent = Panel;
			_refresh = 5f;
		}
		if ( _shown != Service.WindowVersion )
		{
			_shown = Service.WindowVersion;
			if ( console ) ((UbConsolePanel)_root).Show( Service.AdminView );
			else if ( Service.NpcView != null ) ((UbNpcPanel)_root).Show( Service.NpcView );
		}
		// La console ne se recharge pas seule : cela effacerait ce qu'on est en train d'y taper.
		if ( console || !_refresh ) return;
		_refresh = 5f;
		target.AskTalk();
	}
}

public static class UbMake
{
	public static Panel Box( Panel parent, string classes )
	{
		var panel = new Panel();
		panel.Parent = parent;
		panel.AddClass( classes );
		return panel;
	}

	public static Label Text( Panel parent, string classes, string text )
	{
		var label = new Label();
		label.Parent = parent;
		label.AddClass( classes );
		label.Text = text ?? "";
		return label;
	}

	public static Label Button( Panel parent, string classes, string text, Action pressed )
	{
		var button = Text( parent, "button " + classes, text );
		button.AddEventListener( "onclick", pressed );
		return button;
	}

	public static TextEntry Entry( Panel parent, string text )
	{
		var entry = new TextEntry();
		entry.Parent = parent;
		entry.AddClass( "field" );
		entry.Text = text;
		return entry;
	}

	/// <summary>Nombre entier positif, espaces acceptés. -1 si ce n'en est pas un.</summary>
	public static int Number( TextEntry entry )
	{
		var text = (entry.Text ?? "").Replace( " ", "" );
		return int.TryParse( text, out var value ) && value >= 0 ? value : -1;
	}
}

/// <summary>Dialogue avec un blanchisseur, ou guichet du conseiller.</summary>
public class UbNpcPanel : Panel
{
	readonly UbService _service;
	readonly Panel _window;
	readonly Label _name;
	readonly Panel _body;
	readonly Panel _form;
	readonly TextEntry _amount;
	readonly Panel _presets;
	readonly Label _deposit;
	readonly Panel _admin;
	readonly Label _reserve;
	readonly TextEntry _bills;
	readonly Label _message;
	RealTimeUntil _hide;
	UbDealerView _view;

	public UbNpcPanel( UbService service )
	{
		_service = service;
		StyleSheet.Parse( UbWindowStyles.Sheet );
		AddClass( "ub-win" );
		_window = UbMake.Box( this, "dialog hidden" );
		var head = UbMake.Box( _window, "head" );
		_name = UbMake.Text( head, "title", "" );
		UbMake.Button( head, "plain", "Fermer", () => _service.CloseAtm() );
		_body = UbMake.Box( _window, "column" );

		// Les champs restent en place : une mise à jour ne doit pas effacer ce qui est tapé.
		_form = UbMake.Box( _window, "column hidden" );
		UbMake.Text( _form, "cap", "Argent sale à déposer" );
		_amount = UbMake.Entry( _form, "" );
		_presets = UbMake.Box( _form, "line" );
		_deposit = UbMake.Button( _form, "main", "Déposer l'argent sale", () => Ask( UbMake.Number( _amount ) ) );

		_admin = UbMake.Box( _window, "column admin hidden" );
		UbMake.Text( _admin, "cap", "Administrateur : réserve de ce blanchisseur" );
		_reserve = UbMake.Text( _admin, "strong", "" );
		_bills = UbMake.Entry( _admin, "" );
		var line = UbMake.Box( _admin, "line" );
		UbMake.Button( line, "main", "Remettre mes billets", () => Reserve( true ) );
		UbMake.Button( line, "", "Reprendre", () => Reserve( false ) );
		_message = UbMake.Text( _window, "message hidden", "" );
	}

	bool Ready => _service.IsValid() && _service.OpenedNpc.IsValid();

	void Say( string text, bool ok )
	{
		_message.Text = text;
		_message.SetClass( "hidden", false );
		_message.SetClass( "ok", ok );
		_message.SetClass( "bad", !ok );
		_hide = 6f;
	}

	void Ask( int amount )
	{
		if ( !Ready ) return;
		if ( amount <= 0 ) Say( "Tapez un montant en chiffres.", false );
		else _service.OpenedNpc.AskLaunder( amount );
	}

	void Reserve( bool give )
	{
		if ( !Ready ) return;
		int amount = UbMake.Number( _bills );
		if ( amount <= 0 ) Say( "Tapez un montant en chiffres.", false );
		else _service.OpenedNpc.AskReserve( amount, give );
	}

	public override void Tick()
	{
		if ( _hide && !_message.HasClass( "hidden" ) ) _message.SetClass( "hidden", true );
	}

	public void Show( UbDealerView view )
	{
		_view = view;
		_window.SetClass( "hidden", false );
		_window.SetClass( "wide", view.Seller );
		_name.Text = view.Name ?? "Personne";
		if ( !string.IsNullOrEmpty( view.Message ) ) Say( view.Message, view.Success );
		_body.DeleteChildren( true );
		_form.SetClass( "hidden", true );
		_admin.SetClass( "hidden", view.Seller || !view.Admin );
		if ( view.Seller ) ShowCards( view );
		else ShowLaundry( view );
	}

	void ShowCards( UbDealerView view )
	{
		UbMake.Text( _body, "info", view.Open ? $"Choisissez votre carte. Elle est payée avec votre compte : {UbText.Money( view.Bank )}." : "Le guichet est fermé pour le moment." );
		if ( view.Blocked ) UbMake.Text( _body, "warn", "Votre carte est bloquée. Voyez un administrateur." );
		var row = UbMake.Box( _body, "cards" );
		foreach ( var offer in view.Cards )
		{
			int tier = offer.Tier;
			var column = UbMake.Box( row, "offer" );
			var card = UbMake.Box( column, "bankcard " + UbCards.Style( tier ) );
			UbMake.Text( card, "bankname", "UNION BANK" );
			UbMake.Box( card, "chip" );
			UbMake.Text( card, "tier", UbCards.Name( tier ) );
			UbMake.Text( column, "cap", view.LimitIsBalance ? "Compte limité à" : "Dépôt maximum" );
			UbMake.Text( column, "strong", UbText.Money( offer.Limit ) );
			UbMake.Text( column, "cap", offer.Interest > 0 ? $"Intérêts : {UbText.Percent( offer.Interest )} / {view.InterestMinutes} min" : "Sans intérêts" );
			if ( offer.State == 1 ) UbMake.Text( column, "owned", "Votre carte" );
			else if ( offer.State == 2 ) UbMake.Text( column, "owned past", "Dépassée" );
			else if ( view.Open && !view.Blocked )
			{
				var price = offer.Price == 0 ? "gratuit" : UbText.Money( offer.Price );
				UbMake.Button( column, view.Bank >= offer.Price ? "main" : "off", offer.State == 3 ? $"Refaire : {price}" : $"Acheter : {price}", () => { if ( Ready ) _service.OpenedNpc.AskCard( tier ); } );
			}
		}
	}

	void ShowLaundry( UbDealerView view )
	{
		if ( view.Name == null ) { UbMake.Text( _body, "info", "Il n'y a plus personne ici." ); return; }
		if ( view.Admin ) _reserve.Text = $"{UbText.Money( view.Reserve )} sur {UbText.Money( view.Capacity )}. Vos billets : {UbText.Money( view.Cash )}";
		if ( view.Elsewhere != null ) UbMake.Text( _body, "info", $"Votre argent vous attend chez {view.Elsewhere}." );
		else if ( view.Payout > 0 )
		{
			UbMake.Text( _body, "cap", "Argent propre à récupérer" );
			UbMake.Text( _body, "big", UbText.Money( view.Payout ) );
			if ( view.ReadyIn > 0 ) UbMake.Text( _body, "info", $"Revenez dans {UbBank.Duration( view.ReadyIn )}." );
			else UbMake.Button( _body, "main", "Récupérer mon argent", () => { if ( Ready ) _service.OpenedNpc.AskLaunder( 0 ); } );
		}
		else if ( !view.Open ) UbMake.Text( _body, "info", "« Je ne prends rien en ce moment. »" );
		else if ( view.WaitIn > 0 ) UbMake.Text( _body, "info", $"« On s'est déjà vus. Reviens dans {UbBank.Duration( view.WaitIn )}. »" );
		else
		{
			UbMake.Text( _body, "info", $"« Je garde {view.FeePercent} %, et tu repasses dans {UbBank.Duration( view.DelaySeconds )}. »" );
			UbMake.Text( _body, "cap", "Votre argent sale" );
			UbMake.Text( _body, "big dirty", UbText.Money( view.Dirty ) );
			if ( view.Dirty < view.Minimum ) UbMake.Text( _body, "warn", $"Il prend au moins {UbText.Money( view.Minimum )}." );
			else if ( view.Most < view.Minimum ) UbMake.Text( _body, "warn", "« J'ai plus assez de liquide propre. Reviens plus tard. »" );
			else ShowForm( view );
		}
	}

	void ShowForm( UbDealerView view )
	{
		_form.SetClass( "hidden", false );
		_presets.DeleteChildren( true );
		foreach ( var part in new int[] { 4, 2, 1 } )
		{
			int value = Math.Max( view.Minimum, view.Most / part );
			UbMake.Button( _presets, "", part == 1 ? $"Tout : {UbText.Money( value )}" : UbText.Money( value ), () => _amount.Text = value.ToString() );
		}
	}
}

/// <summary>Console de gestion. Chaque bouton envoie une demande ; le serveur revérifie les droits et répond avec des données fraîches.</summary>
public class UbConsolePanel : Panel
{
	readonly UbService _service;
	readonly Panel _nav;
	readonly Label _heading;
	readonly Panel _page;
	readonly Label _message;
	string _tab = "Aperçu";
	string _editing;
	string _confirm;
	UbAdminView _view;

	static string[] Tabs() => new string[] { "Aperçu", "Comptes", "Cartes", "Transactions", "Distributeurs", "Braquages", "Personnages", "Journaux", "Réglages" };

	public UbConsolePanel( UbService service )
	{
		_service = service;
		StyleSheet.Parse( UbWindowStyles.Sheet );
		AddClass( "ub-win" );
		var window = UbMake.Box( this, "console" );
		_nav = UbMake.Box( window, "nav" );
		UbMake.Text( _nav, "logo", "Union Bank" );
		foreach ( var tab in Tabs() )
		{
			var name = tab;
			UbMake.Button( _nav, "tab", name, () => Go( name ) );
		}
		var main = UbMake.Box( window, "mainside" );
		var head = UbMake.Box( main, "head" );
		_heading = UbMake.Text( head, "title", "" );
		_message = UbMake.Text( head, "message hidden", "" );
		var tools = UbMake.Box( head, "line" );
		UbMake.Button( tools, "", "Actualiser", () => Ask( "", "", "" ) );
		UbMake.Button( tools, "plain", "Fermer", () => _service.CloseAtm() );
		_page = UbMake.Box( main, "page" );
	}

	void Ask( string action, string id, string data )
	{
		_confirm = null;
		if ( _service.IsValid() ) _service.AskConsole( action, id, data );
	}

	public void Go( string tab )
	{
		_tab = tab;
		_editing = null;
		_confirm = null;
		_message.SetClass( "hidden", true );
		Draw();
	}

	public void Show( UbAdminView view )
	{
		_view = view;
		bool said = !string.IsNullOrEmpty( view.Message );
		_message.Text = view.Message ?? "";
		_message.SetClass( "hidden", !said );
		_message.SetClass( "ok", view.Success );
		_message.SetClass( "bad", !view.Success );
		// Réglages refusés : la fiche reste ouverte avec les valeurs du serveur.
		if ( said && view.Success ) _editing = null;
		Draw();
	}

	void Draw()
	{
		if ( _view == null ) return;
		_heading.Text = _tab;
		foreach ( var child in _nav.Children ) if ( child is Label label && child.HasClass( "tab" ) ) child.SetClass( "active", label.Text == _tab );
		_page.DeleteChildren( true );
		if ( _tab == "Aperçu" ) Overview();
		else if ( _tab == "Comptes" ) Accounts();
		else if ( _tab == "Cartes" ) Cards();
		else if ( _tab == "Transactions" ) Entries( _view.Journal, "Aucune opération." );
		else if ( _tab == "Distributeurs" ) Atms();
		else if ( _tab == "Braquages" ) Robberies();
		else if ( _tab == "Personnages" ) People();
		else if ( _tab == "Journaux" ) Entries( _view.Admin, "Aucune action d'administrateur." );
		else Options();
	}

	void Figure( Panel parent, string title, string value )
	{
		var box = UbMake.Box( parent, "figure" );
		UbMake.Text( box, "cap", title );
		UbMake.Text( box, "strong", value );
	}

	static Panel Row( Panel parent, string classes, string[] cells )
	{
		var row = UbMake.Box( parent, "row " + classes );
		foreach ( var cell in cells ) UbMake.Text( row, "cell", cell );
		return row;
	}

	void Overview()
	{
		UbMake.Text( _page, "cap", $"Joueurs connectés : {_view.Players.Count}. DXRP garde les soldes : ceux des joueurs absents ne sont pas comptés." );
		var first = UbMake.Box( _page, "figures" );
		Figure( first, "En banque", UbText.Money( _view.TotalBank ) );
		Figure( first, "En liquide", UbText.Money( _view.TotalCash ) );
		Figure( first, "Argent sale", UbText.Money( _view.TotalDirty ) );
		Figure( first, "Cartes actives", _view.Cards.ToString() );
		var second = UbMake.Box( _page, "figures" );
		Figure( second, "Comptes enregistrés", _view.Accounts.ToString() );
		Figure( second, "Opérations du jour", _view.Today.ToString() );
		Figure( second, "Montant du jour", UbText.Money( _view.Volume ) );
		Figure( second, "Argent sale blanchi", UbText.Money( _view.Laundered ) );
		UbMake.Text( _page, "section", "Alertes" );
		UbMake.Text( _page, "cap", $"Braquages, opérations à vérifier, et montants à partir de {UbText.Money( _view.AlertAmount )}." );
		Entries( _view.Alerts, "Aucune alerte." );
	}

	void Accounts()
	{
		Row( _page, "top", new string[] { "Joueur", "Banque", "Liquide", "Argent sale", "Carte" } );
		foreach ( var player in _view.Players )
			Row( _page, "", new string[] { player.Name, UbText.Money( player.Bank ), UbText.Money( player.Cash ), UbText.Money( player.Dirty ), player.HasCard ? UbCards.Name( player.Tier ) : "Aucune" } );
	}

	void Cards()
	{
		Row( _page, "top", new string[] { "Joueur", "Carte", "État", "" } );
		foreach ( var player in _view.Players )
		{
			var id = player.Id;
			bool blocked = player.Blocked;
			var row = Row( _page, "", new string[] { player.Name, player.HasCard ? UbCards.Name( player.Tier ) : "Aucune", blocked ? "Bloquée" : player.HasCard ? "Active" : "-" } );
			UbMake.Button( UbMake.Box( row, "cell" ), blocked ? "main" : "danger", blocked ? "Débloquer" : "Bloquer", () => Ask( blocked ? "unblock" : "block", id, "" ) );
		}
	}

	void Entries( List<UbEntry> entries, string empty )
	{
		if ( entries.Count == 0 ) { UbMake.Text( _page, "info", empty ); return; }
		Row( _page, "top", new string[] { "Date", "Opération", "Montant", "Auteur", "État" } );
		foreach ( var entry in entries )
		{
			var status = entry.Status == "pending" ? "en cours" : UbText.Status( entry.Status );
			bool doubt = entry.Status == "A_VERIFIER";
			var cells = new List<string> { UbText.When( entry.Date ), UbText.Kind( entry ), entry.Amount == 0 ? "" : UbText.Money( entry.Amount ), entry.Who };
			if ( !doubt ) cells.Add( status == "" ? "fait" : status );
			var row = Row( _page, doubt ? "alert" : "", cells.ToArray() );
			if ( !doubt ) continue;
			var id = entry.Id;
			UbMake.Button( UbMake.Box( row, "cell" ), "main", "À vérifier : réglé", () => Ask( "settle", id, "" ) );
		}
	}

	void Atms()
	{
		if ( _view.Atms.Count == 0 ) { UbMake.Text( _page, "info", "Aucun distributeur sur cette carte." ); return; }
		Row( _page, "top", new string[] { "Distributeur", "Position", "État", "" } );
		foreach ( var atm in _view.Atms )
		{
			var key = atm.Key;
			bool closed = atm.Closed;
			var row = Row( _page, "", new string[] { atm.Label, atm.Position, atm.State } );
			UbMake.Button( UbMake.Box( row, "cell" ), closed ? "main" : "danger", closed ? "Remettre en service" : "Mettre hors service", () => Ask( closed ? "atmon" : "atmoff", key, "" ) );
		}
	}

	void Robberies()
	{
		if ( _view.Vaults.Count == 0 ) UbMake.Text( _page, "info", "Aucun coffre sur cette carte." );
		else Row( _page, "top", new string[] { "Coffre", "Position", "État" } );
		foreach ( var vault in _view.Vaults ) Row( _page, "", new string[] { vault.Label, vault.Position, vault.State } );
		if ( _view.Atms.Count > 0 ) Row( _page, "top", new string[] { "Distributeur", "Position", "État" } );
		foreach ( var atm in _view.Atms ) Row( _page, "", new string[] { atm.Label, atm.Position, atm.State } );
		UbMake.Text( _page, "section", "Derniers butins" );
		Entries( _view.Journal.Where( x => x.Kind == "robbery" ).ToList(), "Aucun braquage réussi récemment." );
	}

	void People()
	{
		if ( _editing != null )
		{
			var edited = _view.Dealers.FirstOrDefault( x => x.Id == _editing );
			if ( edited != null ) { Edit( edited ); return; }
			_editing = null;
		}
		var tools = UbMake.Box( _page, "line" );
		UbMake.Button( tools, "main", "Ajouter un blanchisseur", () => Ask( "create", "", "" ) );
		UbMake.Button( tools, "main", "Ajouter un conseiller (cartes)", () => Ask( "seller", "", "" ) );
		UbMake.Text( _page, "cap", "Le personnage apparaît devant vous. Sa réserve se remplit sur place : allez lui parler avec vos billets." );
		foreach ( var dealer in _view.Dealers )
		{
			var id = dealer.Id;
			bool here = dealer.Map == _view.Map;
			var box = UbMake.Box( _page, "person" );
			var about = UbMake.Box( box, "about" );
			UbMake.Text( about, "strong", dealer.Name );
			var place = here ? $"{MathF.Round( dealer.X )}, {MathF.Round( dealer.Y )}, {MathF.Round( dealer.Z )}" : $"autre carte ({dealer.Map})";
			UbMake.Text( about, "cap", $"{(dealer.Seller ? "Conseiller" : "Blanchisseur")}, {(dealer.Open ? "ouvert" : "fermé")}, {place}" );
			if ( !dealer.Seller )
			{
				UbMake.Text( about, "info", $"Réserve : {UbText.Money( dealer.Reserve )} sur {UbText.Money( dealer.Capacity )}" );
				UbMake.Text( about, "cap", $"Commission {dealer.FeePercent} %. À rendre : {UbText.Money( dealer.Owed )}. Sale reçu : {UbText.Money( dealer.DirtyIn )}. Propre rendu : {UbText.Money( dealer.CleanOut )}" );
			}
			var actions = UbMake.Box( box, "line" );
			UbMake.Button( actions, "", "Régler", () => { _editing = id; Draw(); } );
			UbMake.Button( actions, "", "Déplacer ici", () => Ask( "move", id, "" ) );
			if ( _confirm == id ) UbMake.Button( actions, "danger", "Confirmer la suppression", () => Ask( "delete", id, "" ) );
			else UbMake.Button( actions, "danger", "Supprimer", () => { _confirm = id; Draw(); } );
		}
		if ( _view.Dealers.Count == 0 ) UbMake.Text( _page, "info", "Aucun personnage pour le moment." );
	}

	static TextEntry Field( Panel parent, string title, string value )
	{
		var box = UbMake.Box( parent, "setting" );
		UbMake.Text( box, "cap", title );
		return UbMake.Entry( box, value );
	}

	void Edit( UbDealer dealer )
	{
		var id = dealer.Id;
		bool open = dealer.Open;
		int look = dealer.Look;
		var grid = UbMake.Box( _page, "grid" );
		var name = Field( grid, "Nom", dealer.Name );
		TextEntry fee = null, capacity = null, minimum = null, maximum = null, delay = null, cooldown = null;
		if ( !dealer.Seller )
		{
			fee = Field( grid, "Commission (%)", dealer.FeePercent.ToString() );
			capacity = Field( grid, "Réserve maximum ($)", dealer.Capacity.ToString() );
			minimum = Field( grid, "Dépôt minimum ($)", dealer.Minimum.ToString() );
			maximum = Field( grid, "Dépôt maximum ($)", dealer.Maximum.ToString() );
			delay = Field( grid, "Temps de blanchiment (s)", dealer.DelaySeconds.ToString() );
			cooldown = Field( grid, "Attente entre deux dépôts (s)", dealer.CooldownSeconds.ToString() );
		}
		var choices = UbMake.Box( _page, "line" );
		Label state = null;
		state = UbMake.Button( choices, "", open ? "Ouvert" : "Fermé", () => { open = !open; state.Text = open ? "Ouvert" : "Fermé"; } );
		Label outfit = null;
		outfit = UbMake.Button( choices, "", $"Tenue : {UbLooks.Name( look )}", () => { look = (look + 1) % UbLooks.Count; outfit.Text = $"Tenue : {UbLooks.Name( look )}"; } );
		var actions = UbMake.Box( _page, "line" );
		UbMake.Button( actions, "main", "Enregistrer", () =>
		{
			var wanted = new UbDealer { Name = name.Text, Open = open, Look = look };
			if ( fee != null )
			{
				wanted.FeePercent = UbMake.Number( fee );
				wanted.Capacity = UbMake.Number( capacity );
				wanted.Minimum = UbMake.Number( minimum );
				wanted.Maximum = UbMake.Number( maximum );
				wanted.DelaySeconds = UbMake.Number( delay );
				wanted.CooldownSeconds = UbMake.Number( cooldown );
			}
			Ask( "edit", id, Json.Serialize( wanted ) );
		} );
		UbMake.Button( actions, "", "Annuler", () => { _editing = null; Draw(); } );
		if ( dealer.Seller ) return;
		UbMake.Text( _page, "section", "Son historique" );
		Entries( dealer.Log, "Rien pour le moment." );
	}

	void Options()
	{
		var o = _view.Settings;
		UbMake.Text( _page, "cap", "Lecture seule : ces valeurs se changent dans la configuration de l'addon, sur le portail DXRP." );
		Row( _page, "top", new string[] { "Carte", "Prix", o.LimitIsBalance ? "Solde maximum" : "Dépôt maximum", "Intérêts" } );
		for ( int tier = 0; tier < UbCards.Count; tier++ ) Row( _page, "", new string[] { UbCards.Name( tier ), UbText.Money( UbCards.Price( o, tier ) ), UbText.Money( UbCards.Limit( o, tier ) ), UbText.Percent( UbCards.Rate( o, tier ) ) } );
		UbMake.Text( _page, "section", "Banque" );
		Row( _page, "", new string[] { "Opération maximum", UbText.Money( o.MaxTransaction ) } );
		Row( _page, "", new string[] { "Taxe du gouvernement", o.ApplyGovernmentTax ? "Oui" : "Non" } );
		Row( _page, "", new string[] { "Intérêts", o.InterestEnabled ? $"toutes les {o.InterestMinutes} min, {UbText.Money( o.InterestMaximum )} au plus" : "Non" } );
		Row( _page, "", new string[] { "Demande d'un terminal", $"expire après {UbBank.Duration( o.TerminalSeconds )}" } );
		UbMake.Text( _page, "section", "Blanchiment (valeurs d'un nouveau blanchisseur)" );
		Row( _page, "", new string[] { "Actif", o.LaunderingEnabled ? "Oui" : "Non" } );
		Row( _page, "", new string[] { "Commission et délai", $"{o.LaunderFeePercent} %, {UbBank.Duration( o.LaunderDelaySeconds )}" } );
		UbMake.Text( _page, "section", "Braquage d'un distributeur" );
		Row( _page, "", new string[] { "Actif", o.AtmRobberyEnabled ? "Oui" : "Non" } );
		Row( _page, "", new string[] { "Policiers nécessaires", o.AtmPoliceMinimum.ToString() } );
		Row( _page, "", new string[] { "Butin", $"{UbText.Money( o.AtmRewardMinimum )} à {UbText.Money( o.AtmRewardMaximum )}" } );
		Row( _page, "", new string[] { "Hors service ensuite", UbBank.Duration( o.AtmDownSeconds ) } );
		UbMake.Text( _page, "section", "Braquage du coffre" );
		Row( _page, "", new string[] { "Actif", o.RobberyEnabled ? "Oui" : "Non" } );
		Row( _page, "", new string[] { "Policiers nécessaires", o.PoliceMinimum.ToString() } );
		Row( _page, "", new string[] { "Butin", $"{UbText.Money( o.RewardMinimum )} à {UbText.Money( o.RewardMaximum )}" } );
	}
}

public static class UbWindowStyles
{
	public const string Sheet = @"
.ub-win {
	position: absolute; width: 100%; height: 100%; justify-content: center; align-items: center;
	pointer-events: all; color: #f1ede2; font-family: Poppins; font-size: 17px;

	.hidden { display: none; }
	.dialog { flex-direction: column; width: 540px; max-height: 92%; padding: 26px; gap: 16px; background-color: #0f141bf5; border-radius: 14px; }
	.dialog.wide { width: 1040px; }
	.console { width: 1240px; height: 760px; max-width: 96%; max-height: 92%; background-color: #0f141bfa; border-radius: 14px; overflow: hidden; }
	.nav { width: 220px; flex-shrink: 0; flex-direction: column; gap: 4px; padding: 24px 14px; background-color: #0a0e13; }
	.logo { font-size: 25px; font-weight: 800; margin-bottom: 18px; padding-left: 12px; }
	.mainside { flex-grow: 1; flex-shrink: 1; flex-direction: column; padding: 24px; gap: 16px; }
	.page { flex-direction: column; flex-grow: 1; flex-shrink: 1; gap: 8px; overflow-y: scroll; }

	.head { justify-content: space-between; align-items: center; gap: 14px; flex-shrink: 0; }
	.title { font-size: 28px; font-weight: 700; }
	.column { flex-direction: column; gap: 10px; flex-shrink: 0; }
	.line { gap: 8px; flex-shrink: 0; }
	.cap { font-size: 15px; color: #9fabb8; white-space: normal; flex-shrink: 0; }
	.info { font-size: 18px; white-space: normal; flex-shrink: 0; }
	.warn { font-size: 17px; color: #ffd479; white-space: normal; }
	.strong { font-size: 21px; font-weight: 600; flex-shrink: 0; }
	.big { font-size: 40px; font-weight: 700; }
	.dirty { color: #f0a070; }
	.section { font-size: 20px; font-weight: 600; margin-top: 16px; flex-shrink: 0; }
	.admin { padding: 16px; background-color: #1b2430; border-radius: 10px; }
	.field { height: 42px; padding: 0 12px; align-items: center; border-radius: 8px; background-color: #070a0e; border: 1px solid #3a4859; font-size: 18px; cursor: text; }

	.button { justify-content: center; align-items: center; text-align: center; padding: 9px 16px; border-radius: 8px; background-color: #2a3645; font-size: 16px; font-weight: 600; cursor: pointer; flex-shrink: 0; }
	.button:hover { background-color: #3a4a5e; }
	.main { background-color: #e9e2d0; color: #0f141b; }
	.main:hover { background-color: #ffffff; }
	.danger { background-color: #5a2526; }
	.danger:hover { background-color: #7c3132; }
	.off { background-color: #1b2430; color: #7c8895; }
	.plain { background-color: #0f141b00; color: #9fabb8; }
	.tab { justify-content: flex-start; text-align: left; background-color: #0a0e13; color: #b6c0cb; font-weight: 500; }
	.tab.active { background-color: #1b2430; color: #ffffff; }

	.message { padding: 8px 14px; border-radius: 8px; font-size: 16px; white-space: normal; }
	.ok { background-color: #17533a; }
	.bad { background-color: #7c3132; }

	.figures { gap: 10px; flex-shrink: 0; }
	.figure { flex-direction: column; flex-grow: 1; flex-basis: 0px; padding: 14px 16px; background-color: #1b2430; border-radius: 10px; }
	.row { flex-shrink: 0; align-items: center; min-height: 42px; padding: 4px 12px; border-bottom: 1px solid #222d3a; }
	.top { color: #9fabb8; font-size: 15px; }
	.alert { background-color: #4a3413; }
	.cell { padding-right: 10px; flex-grow: 1; flex-shrink: 1; flex-basis: 0px; overflow: hidden; }
	.person { justify-content: space-between; align-items: center; gap: 12px; padding: 14px 16px; background-color: #1b2430; border-radius: 10px; flex-shrink: 0; }
	.about { flex-direction: column; flex-shrink: 1; }
	.grid { flex-wrap: wrap; gap: 12px; flex-shrink: 0; }
	.setting { flex-direction: column; width: 300px; gap: 4px; }

	.cards { gap: 16px; }
	.offer { flex-direction: column; flex-grow: 1; flex-basis: 0px; gap: 6px; }
	.bankcard { height: 142px; padding: 14px; flex-direction: column; justify-content: space-between; border-radius: 12px; margin-bottom: 8px; }
	.bankname { font-size: 16px; font-weight: 800; }
	.chip { width: 36px; height: 26px; border-radius: 5px; background-color: #e0b75a; }
	.tier { font-size: 22px; font-weight: 600; }
	.normal { background-color: #1d4f86; }
	.iron { background-color: #5a6470; }
	.gold { background-color: #a87a1c; }
	.diamond { background-color: #1a8fa8; }
	.owned { justify-content: center; text-align: center; padding: 9px 16px; border-radius: 8px; font-size: 16px; font-weight: 600; background-color: #17533a; }
	.past { background-color: #1b2430; color: #7c8895; }
}
";
}
