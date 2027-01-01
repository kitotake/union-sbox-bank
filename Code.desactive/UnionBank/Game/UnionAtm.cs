using System;
using System.Linq;
using System.Threading.Tasks;
using Dxura.RP.Game;
using Sandbox;

namespace UnionBank;

/// <summary>À placer sur le GameObject d'un distributeur, avec un Collider sur lui ou un enfant.</summary>
[Title( "Union Bank - Distributeur" ), Category( "Union Bank" ), Icon( "atm" )]
public sealed class UnionAtm : UnionBankInteractable
{
	/// <summary>Écran 3D décoratif posé sur le distributeur. L'interface s'ouvre avec E.</summary>
	[Property] public bool ShowScreen { get; set; } = true;
	[Property] public Vector3 ScreenPosition { get; set; } = new( -11.6f, 0.4f, 52f );
	[Property] public Angles ScreenAngles { get; set; } = new( 0, 180, 0 );
	[Property] public Vector2 ScreenSize { get; set; } = new( 560, 520 );

	GameObject _screen;

	protected override string Title => "Union Bank";
	protected override string Hint => "Ouvrir le distributeur";

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || !ShowScreen ) return;
		_screen = new GameObject( true, "Union Bank - écran" );
		_screen.NetworkMode = NetworkMode.Never;
		_screen.SetParent( GameObject, false );
		_screen.LocalPosition = ScreenPosition;
		_screen.LocalRotation = ScreenAngles.ToRotation();
		_screen.Components.Create<WorldPanel>().PanelSize = ScreenSize;
		_screen.Components.Create<AtmScreen>();
	}

	protected override void OnDestroy() => _screen?.Destroy();

	protected override void OnUse() => AtmPanel.Open( this );

	[Rpc.Host]
	public void RequestData()
	{
		var player = Caller();
		if ( !CanAct( player ) || Throttled( player, "data", 0.25f ) ) return;
		Send( player, "", true );
	}

	[Rpc.Host]
	public void RequestCard()
	{
		if ( !Prepare( false, out var player ) ) return;
		_ = Run( player, "Carte bancaire ajoutée à votre inventaire.", () =>
			Banking.Bank.BuyCardAsync( new DxrpBankAccount( player ), Money( player ), Banking.Settings.CardPrice ) );
	}

	[Rpc.Host]
	public void RequestDeposit( int amount )
	{
		if ( !Prepare( true, out var player ) ) return;
		int tax = Tax( player, amount );
		_ = Run( player, tax > 0 ? $"Dépôt effectué (taxe : {tax:N0} $)." : "Dépôt effectué.", async () =>
		{
			var result = await Banking.Bank.DepositAsync( new DxrpBankAccount( player ), Money( player ), amount, tax );
			if ( result == BankResult.Ok && tax > 0 ) Governance.Current.AddToGovernmentBalance( (uint)tax );
			return result;
		} );
	}

	[Rpc.Host]
	public void RequestWithdraw( int amount )
	{
		if ( !Prepare( true, out var player ) ) return;
		_ = Run( player, $"Retrait de {amount:N0} $ effectué.", () =>
			Banking.Bank.WithdrawAsync( new DxrpBankAccount( player ), Money( player ), amount ) );
	}

	/// <param name="target">SteamID64 ou nom d'un joueur connecté.</param>
	[Rpc.Host]
	public void RequestTransfer( string target, int amount )
	{
		if ( !Prepare( true, out var player ) ) return;
		var recipient = FindRecipient( player, target );
		if ( !recipient.IsValid() )
		{
			Report( player, "Destinataire introuvable (SteamID ou nom exact).", false );
			return;
		}
		var name = recipient.DisplayName;
		_ = Run( player, $"Virement de {amount:N0} $ envoyé à {name}.", async () =>
		{
			var result = await Banking.Bank.TransferAsync( new DxrpBankAccount( player ), new DxrpBankAccount( recipient ), amount );
			if ( result == BankResult.Ok && recipient.IsValid() )
				recipient.Success( $"Union Bank : {amount:N0} $ reçus de {player.DisplayName}." );
			return result;
		} );
	}

	bool Prepare( bool needsCard, out Player player )
	{
		player = Caller();
		if ( !CanAct( player ) ) return false;
		if ( Throttled( player ) )
		{
			Report( player, "Patientez un instant.", false );
			return false;
		}
		if ( !EconomyOpen( player ) ) return false;
		if ( needsCard && Money( player ).Count( BankItems.Card ) < 1 )
		{
			Report( player, "Carte bancaire requise.", false );
			return false;
		}
		return true;
	}

	static int Tax( Player player, int amount )
	{
		var governance = Governance.Current;
		if ( amount <= 1 || !UnionBankSystem.Current.Settings.ApplyGovernmentTax ||
			!Config.Current.Game.GovernanceTaxEnabled || !governance.IsValid() ||
			governance.TaxRate <= 0f || governance.IsExemptFromTax( player ) ) return 0;
		return Math.Clamp( (int)((double)amount * governance.TaxRate), 0, amount - 1 );
	}

	Player FindRecipient( Player sender, string target )
	{
		target = target?.Trim();
		if ( string.IsNullOrEmpty( target ) || target.Length > 64 ) return null;
		var others = Scene.GetAllComponents<Player>()
			.Where( p => p != sender && p.IsConnected && p.SteamId > 0 ).ToList();
		if ( long.TryParse( target, out var id ) ) return others.FirstOrDefault( p => p.SteamId == id );
		// Un nom ambigu est refusé : l'argent ne doit pas partir chez le mauvais joueur.
		var named = others.Where( p => string.Equals( p.DisplayName, target, StringComparison.OrdinalIgnoreCase ) ).ToList();
		return named.Count == 1 ? named[0] : null;
	}

	async Task Run( Player player, string success, Func<Task<BankResult>> operation )
	{
		try
		{
			var result = await operation();
			await GameTask.MainThread();
			if ( player.IsValid() && this.IsValid() ) Report( player, Describe( result, success ), result == BankResult.Ok );
		}
		catch ( Exception e )
		{
			Log.Error( $"[Union Bank] Opération interrompue : {e}" );
			if ( player.IsValid() ) player.Error( "Union Bank : erreur, prévenez un administrateur." );
		}
	}

	static string Describe( BankResult result, string success ) => result switch
	{
		BankResult.Ok => success,
		BankResult.Busy => "Une opération est déjà en cours.",
		BankResult.InvalidAmount => "Montant invalide.",
		BankResult.NotReady => "Inventaire pas encore sauvegardé. Réessayez dans un instant.",
		BankResult.NotEnoughCash => "Pas assez d'argent liquide.",
		BankResult.NotEnoughBank => "Solde bancaire insuffisant.",
		BankResult.NoRoom => "Pas assez de place dans l'inventaire.",
		BankResult.SelfTransfer => "Impossible de vous virer de l'argent.",
		BankResult.Refunded => "Opération annulée, argent remboursé.",
		BankResult.NeedsAdmin => "Opération incertaine : prévenez un administrateur.",
		_ => "Opération refusée."
	};

	void Report( Player player, string message, bool success )
	{
		if ( success ) player.Success( message );
		else player.Error( message );
		Send( player, message, success );
	}

	void Send( Player player, string message, bool success )
	{
		var money = Money( player );
		var players = Scene.GetAllComponents<Player>()
			.Where( p => p != player && p.IsConnected && p.SteamId > 0 )
			.Select( p => new AtmPlayer( p.DisplayName, p.SteamId ) ).Take( 64 ).ToArray();
		var history = Banking.Storage.Recent( player.SteamId, 6 )
			.Select( x => new AtmLine( x.Kind, x.Amount, x.Status, x.Date ) ).ToArray();
		var data = new AtmData( money.Count( BankItems.Card ) > 0, money.Ready, money.Count( BankItems.Cash ),
			money.Count( BankItems.DirtyMoney ), player.BankBalance, Banking.Settings.CardPrice,
			message, success, players, history );
		var json = Json.Serialize( data );
		using ( Rpc.FilterInclude( c => c.Id == player.ConnectionId ) )
		{
			ReceiveData( json );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void ReceiveData( string json ) => AtmPanel.Receive( this, Json.Deserialize<AtmData>( json ) );
}
